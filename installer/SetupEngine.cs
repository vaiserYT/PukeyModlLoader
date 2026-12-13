using System.IO.Compression;
using System.Security.Cryptography;

namespace Reflux;

internal sealed class SetupEngine
{
    internal sealed class RecoveryException(string message) : IOException(message);
    const string Game = Program.Project;
    const string Exe = Game + ".exe";
    const string Win64 = Game + "/Binaries/Win64/";
    const string Receipt = "setup-files.json";
    readonly string game;
    readonly string home;
    readonly Installation installation;
    readonly Action<string> log;

    public SetupEngine(string path, Action<string> log)
    {
        game = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        home = Path.Combine(game, "Reflux");
        this.log = log;
        installation = new Installation(game, log);
    }

    internal static bool HasGame(string path) =>
        File.Exists(Path.Combine(path, Exe)) &&
        File.Exists(Path.Combine(path, Win64, Game + "-Win64-Shipping.exe")) &&
        Directory.Exists(Path.Combine(path, Game, "Content", "Paks"));

    static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    string Safe(string relative)
    {
        string path = Path.GetFullPath(Path.Combine(game, relative));
        if (!path.StartsWith(game + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException($"Unexpected path: {relative}");
        for (string? current = path; current != null && current.Length > game.Length; current = Path.GetDirectoryName(current))
        {
            if ((File.Exists(current) || Directory.Exists(current)) &&
                File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException($"Choose a folder without linked files: {current}");
        }
        return path;
    }

    string Local(string file) => Safe("Reflux/" + file);

    public bool Inspect()
    {
        if (!HasGame(game)) throw new IOException($"Choose the folder containing {Exe} and the game's Binaries and Content folders.");
        foreach (string path in new[] {Exe, Exe + ".bak", "Reflux/installation.json", "Reflux/ue4ss-installation.json",
            "Reflux/session.lock", "Reflux/loader.json", "Reflux/" + Receipt, "mods", Win64 + Game + "-Win64-Shipping.exe"})
            Safe(path);
        bool installed = installation.Original().EndsWith(".bak", StringComparison.OrdinalIgnoreCase);
        if (!installed && File.Exists(Safe(Exe + ".bak")) && Hash(Safe(Exe)) != Hash(Safe(Exe + ".bak")))
            throw new IOException("An existing launcher backup belongs to a different game version. Keep it safe and verify your Steam installation.");
        return installed;
    }

    internal static ZipArchive OpenPayload()
    {
        var data = typeof(SetupEngine).Assembly.GetManifestResourceStream("payload.zip")
            ?? throw new InvalidDataException("The setup package is missing. Download the installer again.");
        var zip = new ZipArchive(data, ZipArchiveMode.Read);
        foreach (var name in new[] { "bin/Reflux.GameHost", "bin/Reflux.exe", "bin/Reflux.dll", "bin/Reflux.Api.dll",
            "bin/hostfxr.dll", "bin/coreclr.dll", "loader.example.json", "adapters/" + NativeRuntime.ArchiveName,
            "adapters/UE4SS/PukeyBridge/Scripts/main.lua", "adapters/UE4SS/PukeyBridge/Scripts/scene.lua" })
            if (zip.GetEntry(name) is not { Length: > 0 }) throw new InvalidDataException($"Missing file in setup: {name}");
        return zip;
    }

    // Save the previous bytes of every file we may replace, including the native adapter and receipts.
    // Keep the originals for manual recovery if a rollback itself fails.
    sealed class Changes(string directory)
    {
        readonly Dictionary<string,string?> copies = new(StringComparer.OrdinalIgnoreCase);
        public void Remember(string file)
        {
            if (copies.ContainsKey(file)) return;
            if (!File.Exists(file)) { copies.Add(file,null); return; }
            string backup = Path.Combine(directory, copies.Count.ToString());
            File.Copy(file, backup);
            File.AppendAllText(Path.Combine(directory, "recovery.txt"), $"{Path.GetFileName(backup)}  {file}{Environment.NewLine}");
            copies.Add(file, backup);
        }

        public void Restore()
        {
            List<Exception> errors = [];
            foreach (var (file, backup) in copies.Reverse())
            {
                try
                {
                    if (backup == null)
                    {
                        if (File.Exists(file)) File.Delete(file);
                    }
                    else if (!File.Exists(file) || Hash(file) != Hash(backup))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                        File.Copy(backup, file, true);
                    }
                }
                catch (Exception ex) { errors.Add(ex); }
            }
            if (errors.Count != 0)
                throw new RecoveryException($"Recovery needs attention. Saved files are in {directory}. {errors[0].Message}");
        }
    }

    public void Apply(bool uninstall, Action<string,int> progress, bool automatic = false)
    {
        if (Program.Running()) throw new IOException("Close the game and its launcher, then try again.");
        bool installed = Inspect();
        if (uninstall && !installed) throw new IOException("The original launcher is already installed.");
        Directory.CreateDirectory(home);
        using var lease = Program.LockSession(home, false);
        if (Program.Running() || installed != Inspect()) throw new IOException("The game state changed. Close the game and retry.");
        if (automatic && (uninstall || !installed || UpdateProtocol.FileVersion(Safe(Exe), "Reflux") >= UpdateProtocol.Version))
            throw new IOException("Automatic setup requires an older installed launcher.");
        if (File.Exists(Local("deployment.json")))
            throw new IOException("An interrupted session left staged packages. Run Reflux\\bin\\Reflux.exe clean first.");
        using var zip = OpenPayload();
        var entries = zip.Entries.ToDictionary(e => e.FullName, StringComparer.OrdinalIgnoreCase);
        string receipt = Local(Receipt);
        var previous = File.Exists(receipt) ? Json.Read<Dictionary<string,string>>(receipt) : [];
        var owned = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        string work = Path.Combine(home, ".setup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var changes = new Changes(work);
        bool cleanup = true;
        try
        {
            progress("Checking the launcher and backup", 8);
            changes.Remember(Safe(Exe));
            changes.Remember(Safe(Exe + ".bak"));
            changes.Remember(Local("installation.json"));
            changes.Remember(Local("ue4ss-installation.json"));
            changes.Remember(receipt);
            foreach (var name in NativeRuntime.Files) changes.Remember(Safe(Win64 + name));

            if (uninstall)
            {
                progress("Restoring the original Steam launcher", 30);
                installation.Uninstall();
                progress("Removing unchanged setup files", 65);
                // Never take deletion paths directly from a writable receipt.
                foreach (var name in entries.Keys)
                {
                    if (!previous.TryGetValue(name, out var expected)) continue;
                    var target = Local(name);
                    if (!File.Exists(target)) continue;
                    if (Hash(target) != expected) { log($"Kept edited file: {name}"); continue; }
                    changes.Remember(target);
                    File.Delete(target);
                }
                File.Delete(receipt);
            }
            else
            {
                bool sourceInstall = installed && File.Exists(Local("src/Host/Reflux.csproj"));
                int i = 0;
                foreach (var (name,entry) in entries)
                {
                    var target = Local(name);
                    string temp = Path.Combine(work, "incoming");
                    progress("Installing the loader and local .NET runtime", 10 + 65 * i++ / entries.Count);
                    entry.ExtractToFile(temp);
                    string next = Hash(temp);
                    if (name == "adapters/" + NativeRuntime.ArchiveName && next != NativeRuntime.Digest)
                        throw new InvalidDataException("The bundled UE4SS checksum is invalid.");
                    bool managed = previous.TryGetValue(name, out var expected);
                    if (File.Exists(target))
                    {
                        string current = Hash(target);
                        if (current == next)
                        {
                            if (managed) owned[name] = next;
                            File.Delete(temp);
                            continue;
                        }
                        if (managed && current != expected)
                            throw new IOException($"Preserved a modified file. Back it up before updating: {target}");
                        if (!managed)
                        {
                            // An existing source installation owns its code, guides and build outputs.
                            if (name.StartsWith("examples/") || name == "MODDING.md" || name == "loader.example.json" ||
                                (sourceInstall && name.EndsWith(".lua")))
                            {
                                File.Delete(temp);
                                continue;
                            }
                            bool hostOutput = name.StartsWith("bin/Reflux.") ||
                                name is "bin/Microsoft.CodeAnalysis.dll" or "bin/Microsoft.CodeAnalysis.CSharp.dll";
                            if (!(sourceInstall && hostOutput))
                                throw new IOException($"A different file is already present. It has been preserved: {target}");
                        }
                    }
                    changes.Remember(target);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Move(temp, target, true);
                    owned.Add(name, next);
                }
                var config = Local("loader.json");
                if (!File.Exists(config))
                {
                    changes.Remember(config);
                    entries["loader.example.json"].ExtractToFile(config);
                }
                Directory.CreateDirectory(Safe("mods"));
                progress("Verifying UE4SS and installing the in-game menu", 82);
                new NativeRuntime(game,log).PrepareArchive();
                // Deploy the verified bridge without overwriting Lua sources in a developer checkout.
                installation.Install(script =>
                {
                    var entry = entries["adapters/UE4SS/PukeyBridge/Scripts/" + script];
                    using var stream = entry.Open();
                    var bytes = new byte[entry.Length];
                    stream.ReadExactly(bytes);
                    return bytes;
                });
                if (UpdateProtocol.FileVersion(Safe(Exe), "Reflux") != UpdateProtocol.Version ||
                    UpdateProtocol.FileVersion(Local("bin/Reflux.dll"), "Reflux") != UpdateProtocol.Version)
                    throw new InvalidDataException("The installed loader does not match setup.");
                Json.Write(receipt, owned);
            }
            progress("Verifying changes", 97);
            if (Inspect() == uninstall) throw new IOException("Launcher verification failed.");
            progress("Finished", 100);
        }
        catch
        {
            try { changes.Restore(); }
            catch { cleanup = false; throw; }
            throw;
        }
        finally
        {
            if (cleanup)
            {
                try
                {
                    foreach (var file in Directory.EnumerateFiles(work)) File.Delete(file);
                    Directory.Delete(work);
                }
                catch (Exception ex) { log($"Could not remove temporary files in {work}: {ex.Message}"); }
            }
        }
    }
}
