using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Reflux;

static class Packages
{
    static readonly string[] Extensions = [".pak", ".utoc", ".ucas", ".sig"];

    public static void Audit(IEnumerable<Mod> mods, string paks, Action<string> log, bool details)
    {
        var files = mods.SelectMany(m => m.Packages.Where(p => p.EndsWith(".utoc", StringComparison.OrdinalIgnoreCase))
            .Select(p => (m.Id, Path: p))).ToArray();
        if (files.Length == 0) return;
        var original = Path.Combine(paks, Program.Project + "-Windows.utoc");
        var known = Assets.ObjectPaths(Assets.Io(original)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sources = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, path) in files)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            using var file = File.OpenRead(path);
            file.Position = 16;
            int version = file.ReadByte();
            file.Position = 80;
            if (version != 8 || (file.ReadByte() & 14) != 8)
            {
                log($"[{id}] {name} has no readable unsigned v8 index. Cannot check its overrides.");
                continue;
            }
            int added = 0, replaced = 0;
            foreach (var asset in Assets.ObjectPaths(Assets.Io(path)))
            {
                if (!sources.TryAdd(asset, $"{id}/{name}"))
                    throw new InvalidDataException($"Asset conflict at {asset} between {sources[asset]} and {id}/{name}.");
                bool existing = known.Contains(asset);
                if (existing) replaced++; else added++;
                if (details) log($"[{id}] {(existing ? "Override" : "New")}  {asset}");
            }
            log($"[{id}] {name}  /  {replaced} matching base asset(s), {added} new asset(s)");
            if (replaced > 0 && !name.EndsWith("_P", StringComparison.OrdinalIgnoreCase))
                log($"[{id}] Check patch priority. Use a patch container with a _P suffix for overrides.");
        }
    }

    public static string[] Scan(string dir)
    {
        string path = Path.Combine(dir, "Paks");
        if (!Directory.Exists(path)) return [];
        var files = Directory.GetFiles(path).Where(f => Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length == 0 || Directory.EnumerateDirectories(path).Any())
            throw new InvalidDataException($"{path}: place packages directly in Paks.");
        foreach (var file in files)
        {
            var stem = Path.GetFileNameWithoutExtension(file);
            if (stem.Equals("global", StringComparison.OrdinalIgnoreCase) || new FileInfo(file).Length == 0)
                throw new InvalidDataException($"Invalid container: {file}");
            bool Has(string ext) => File.Exists(Path.ChangeExtension(file, ext));
            if (!Has(".pak") || Has(".utoc") != Has(".ucas"))
                throw new InvalidDataException($"Expected .pak or matching .pak + .utoc + .ucas: {file}");
            if (file.EndsWith(".utoc", StringComparison.OrdinalIgnoreCase))
            {
                using var stream = File.OpenRead(file);
                Span<byte> header = new byte[16];
                stream.ReadExactly(header);
                if (!header.SequenceEqual("-==--==--==--==-"u8) || stream.Length < 144)
                    throw new InvalidDataException($"Invalid IoStore header: {file}");
            }
            if (file.EndsWith(".pak", StringComparison.OrdinalIgnoreCase))
            {
                using var stream = File.OpenRead(file);
                byte[] tail = new byte[Math.Min(256, stream.Length)];
                stream.Seek(-tail.Length, SeekOrigin.End);
                stream.ReadExactly(tail);
                if (tail.Length < 44 || !tail.AsSpan().Contains<byte>(0xe1) ||
                    tail.AsSpan().IndexOf(new byte[] { 0xe1, 0x12, 0x6f, 0x5a }) < 0)
                    throw new InvalidDataException($"Invalid PAK signature: {file}");
            }
        }
        return files;
    }

    public static string[] Plan(IEnumerable<Mod> mods, string paks)
    {
        var sources = mods.SelectMany(m => m.Packages).ToArray();
        if (sources.Length == 0) return [];
        var names = Directory.EnumerateFiles(paks, "*", SearchOption.AllDirectories)
            .Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var path in sources)
            if (!names.Add(Path.GetFileName(path))) throw new InvalidDataException($"Duplicate package: {path}");
        return sources;
    }
}

// Publish one directory atomically. The receipt is outside the game's search tree.
sealed class Deployment(string home, string paks, Action<string> log)
{
    record Receipt(string Folder, Dictionary<string,string> Hashes);
    readonly string receipt = Path.Combine(home, "deployment.json");
    static string Hash(string path)
    {
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    public void Stage(string[] files)
    {
        if (files.Length == 0) return;
        if (File.Exists(receipt)) throw new IOException("Run clean first.");
        string name = "~Reflux-" + Guid.NewGuid().ToString("N");
        string staging = Path.Combine(home, name);
        Directory.CreateDirectory(staging);
        var hashes = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var src in files)
            {
                string file = Path.GetFileName(src);
                string copy = Path.Combine(staging, file);
                File.Copy(src, copy);
                File.SetAttributes(copy, FileAttributes.Normal);
                hashes.Add(file, Hash(copy));
            }
            Json.Write(receipt, new Receipt(name, hashes));
            Directory.Move(staging, Path.Combine(paks, name));
            log($"Staged {hashes.Count} file(s) in {name}");
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                foreach (var file in hashes.Keys) File.Delete(Path.Combine(staging, file));
                if (!Directory.EnumerateFileSystemEntries(staging).Any()) Directory.Delete(staging);
            }
        }
    }

    public void Clean()
    {
        if (!File.Exists(receipt)) return;
        var state = Json.Read<Receipt>(receipt);
        if (!Regex.IsMatch(state.Folder, @"\A~Reflux-[a-f0-9]{32}\z")) throw new InvalidDataException(receipt);
        string folder = Path.Combine(paks, state.Folder);
        if (Directory.Exists(folder))
        {
            if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"Unexpected link: {folder}");
            var existing = Directory.GetFileSystemEntries(folder);
            foreach (var path in existing)
                if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
                    !state.Hashes.TryGetValue(Path.GetFileName(path), out var hash) || Hash(path) != hash)
                    throw new IOException($"Cleanup stopped. Unknown or modified file: {path}");
            foreach (var path in existing) File.Delete(path);
            Directory.Delete(folder);
        }
        File.Delete(receipt);
        log("Temporary packages removed.");
    }
}
