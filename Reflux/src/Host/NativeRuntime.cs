using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace Reflux;

// Manage only files deployed by this installation. Never unpack the sample mods.
sealed class NativeRuntime(string game, Action<string> log)
{
    internal const string Digest = "251AD0D1381A241750E036F5918CBF2B5D7EC58EBC608CB2DD09D459D0C81E45";
    internal const string ArchiveName = "UE4SS_v4.0.0.zip";
    const string Release = "https://github.com/UE4SS-RE/RE-UE4SS/releases/download/v4.0.0/" + ArchiveName;
    const string Scripts = "ue4ss/Mods/PukeyBridge/Scripts/";
    internal static readonly string[] Files = [
        "ue4ss/LICENSE", "ue4ss/UE4SS-settings.ini", "ue4ss/UE4SS.dll",
        "ue4ss/Mods/mods.txt", Scripts + "sdk.lua", Scripts + "content.lua", Scripts + "ui.lua",
        Scripts + "scene.lua", Scripts + "data.lua", Scripts + "menu.lua", Scripts + "main.lua", "dwmapi.dll"
    ];
    readonly string bin = Path.Combine(game, Program.Project, "Binaries", "Win64");
    readonly string sources = Path.Combine(game, "Reflux", "adapters");
    readonly string receipt = Path.Combine(game, "Reflux", "ue4ss-installation.json");

    Dictionary<string,string> Read() => File.Exists(receipt) ?
        Json.Read<Dictionary<string,string>>(receipt) : [];

    string Target(string name)
    {
        var path = Path.Combine(bin, name);
        for (string? p = path; p != null && p.Length > game.Length; p = Path.GetDirectoryName(p))
            if ((Directory.Exists(p) || File.Exists(p)) && File.GetAttributes(p).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"Unexpected link at {p}.");
        return path;
    }

    static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    static void Verify(Stream stream)
    {
        if (Convert.ToHexString(SHA256.HashData(stream)) != Digest)
            throw new InvalidDataException($"Unexpected UE4SS v4.0.0 checksum. Check adapters/{ArchiveName}.");
        stream.Position = 0;
    }

    // Only an explicit installation needs this dependency.
    internal void PrepareArchive()
    {
        if (!Directory.Exists(Path.Combine(sources, "UE4SS", "PukeyBridge", "Scripts")))
            throw new DirectoryNotFoundException("Missing PukeyBridge scripts. Copy the entire Reflux folder into the game directory.");
        string archive = Path.Combine(sources, ArchiveName);
        if (File.Exists(archive))
        {
            using var cached = File.OpenRead(archive);
            Verify(cached);
            return;
        }
        log($"Downloading {ArchiveName} from the official UE4SS release on GitHub.");
        string temp = archive + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using var client = new HttpClient { MaxResponseContentBufferSize = 64 * 1024 * 1024 };
            var bytes = client.GetByteArrayAsync(Release).GetAwaiter().GetResult();
            using var buffer = new MemoryStream(bytes);
            Verify(buffer);
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, archive);
            log("Verified UE4SS v4.0.0 SHA-256.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            throw new IOException($"Download failed. Save {Release} to {archive} and retry.", ex);
        }
        finally { File.Delete(temp); }
    }

    public void Install() => Install(null);

    internal void Install(Func<string, byte[]>? bundledScript)
    {
        string archive = Path.Combine(sources, ArchiveName);
        if (!Directory.Exists(sources)) { log("No adapters directory. Skipping native menu."); return; }
        using var stream = File.OpenRead(archive);
        Verify(stream);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        byte[] Payload(string name)
        {
            if (name.StartsWith(Scripts))
                return bundledScript?.Invoke(Path.GetFileName(name)) ??
                    File.ReadAllBytes(Path.Combine(sources, "UE4SS/PukeyBridge/Scripts", Path.GetFileName(name)));
            if (name == "ue4ss/Mods/mods.txt") return "PukeyBridge : 1\r\n"u8.ToArray();
            var entry = zip.GetEntry(name) ?? throw new InvalidDataException($"Missing {name}.");
            using var data = entry.Open();
            byte[] bytes = new byte[entry.Length];
            data.ReadExactly(bytes);
            return bytes;
        }

        var owned = Read();
        var updates = new List<(string Name, byte[] Bytes, string? Previous)>();
        foreach (string name in Files)
        {
            string file = Target(name);
            byte[] bytes = Payload(name);
            string? old = File.Exists(file) ? Hash(File.ReadAllBytes(file)) : null;
            if (old == Hash(bytes)) continue;
            if (old != null && old != owned.GetValueOrDefault(name))
                throw new IOException($"Existing UE4SS file differs. Preserved {file}.");
            updates.Add((name, bytes, old));
        }

        foreach (var (name, bytes, old) in updates)
        {
            string file = Target(name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, bytes);
                if (old != null && Hash(File.ReadAllBytes(file)) != old)
                    throw new IOException($"File changed during installation: {file}");
                File.Move(temp, file, old != null);
                owned[name] = Hash(bytes);
                Json.Write(receipt, owned);
            }
            finally { File.Delete(temp); }
        }
        log($"UE4SS v4.0.0 and PukeyBridge ready. Updated {updates.Count} file(s).");
    }

    public void Uninstall()
    {
        var owned = Read();
        foreach (string name in Files.Reverse())
        {
            if (!owned.TryGetValue(name, out string? expected)) continue;
            string file = Target(name);
            if (!File.Exists(file)) continue;
            if (Hash(File.ReadAllBytes(file)) == expected) File.Delete(file);
            else log($"Kept modified file: {file}");
        }
        File.Delete(receipt);
    }
}
