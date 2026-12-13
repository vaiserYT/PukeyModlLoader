using System.Diagnostics;
using System.Security.Cryptography;

namespace Reflux;

sealed class Installation(string game, Action<string> log)
{
    const string Name = Program.Project + ".exe";
    readonly string exe = Path.Combine(game, Name);
    readonly string backup = Path.Combine(game, Name + ".bak");
    readonly string launcher = Path.Combine(game, "Reflux", "bin", "Reflux.GameHost");
    readonly string receipt = Path.Combine(game, "Reflux", "installation.json");
    readonly NativeRuntime runtime = new(game, log);

    // During an update either hash is valid until the atomic replacement completes.
    sealed record State(string Original, string Launcher, string? Previous = null)
    {
        public bool IsLoader(string hash) => Launcher == hash || Previous == hash;
    }

    static string Hash(string path)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException($"Unexpected link: {path}");
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file));
    }

    static void RequireOriginal(string path)
    {
        var info = FileVersionInfo.GetVersionInfo(path);
        if (info.OriginalFilename != Name || info.CompanyName != "Alliance Arts Inc.")
            throw new InvalidDataException($"Unrecognized original executable: {path}. Verify the game files in Steam.");
    }

    State? Read() => File.Exists(receipt) ? Json.Read<State>(receipt) : null;

    void VerifyBackup(State state)
    {
        if (!File.Exists(backup) || Hash(backup) != state.Original)
            throw new InvalidDataException($"Backup missing or corrupt: {backup}. Operation cancelled.");
        RequireOriginal(backup);
    }

    public string Original()
    {
        string current = Hash(exe);
        var state = Read();
        if (state != null && state.IsLoader(current))
        {
            VerifyBackup(state);
            return backup;
        }
        RequireOriginal(exe);
        return exe;
    }

    public void Status()
    {
        string original = Original();
        log(original == backup ? "Pukey Modloader is installed." : "Original launcher installed.");
        log($"Original: {original} / SHA-256 {Hash(original)}");
    }

    static void CopyVerified(string source, string target, string hash, bool replace)
    {
        string tmp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.Copy(source, tmp);
            if (Hash(tmp) != hash) throw new IOException($"Could not verify copy of {source}.");
            if (replace) File.Replace(tmp, target, null);
            else File.Move(tmp, target);
        }
        finally { File.Delete(tmp); }
    }

    public void Install() => Install(null);

    internal void Install(Func<string, byte[]>? bundledScript)
    {
        var state = Read();
        string current = Hash(exe);
        string next = Hash(launcher);
        if (FileVersionInfo.GetVersionInfo(launcher).ProductName != "Reflux")
            throw new InvalidDataException($"Rebuild this file: {launcher}");

        bool installed = state?.IsLoader(current) == true;
        if (installed)
        {
            VerifyBackup(state!);
        }
        else
        {
            RequireOriginal(exe);
            if (File.Exists(backup) && Hash(backup) != current)
                throw new IOException($"A different backup exists at {backup}. Rename it before reinstalling.");
            if (!File.Exists(backup)) CopyVerified(exe, backup, current, false);
            log($"Backup saved: {backup} / SHA-256 {current}");
        }

        runtime.Install(bundledScript);
        if (installed && current == next) { log("Pukey Modloader is already installed. Backup preserved."); return; }
        var pending = new State(installed ? state!.Original : current, next, installed ? current : null);
        VerifyBackup(pending);
        Json.Write(receipt, pending);
        if (Hash(exe) != current) throw new IOException("The executable changed during installation. Verify the game files.");
        CopyVerified(launcher, exe, next, true);
        if (pending.Previous != null) Json.Write(receipt, pending with { Previous = null });
        Status();
    }

    public void Uninstall()
    {
        var state = Read();
        string current = Hash(exe);
        if (state == null || !state.IsLoader(current))
        {
            RequireOriginal(exe);
            runtime.Uninstall();
            log("Original launcher already in place.");
            return;
        }
        VerifyBackup(state);
        File.Replace(backup, exe, null);
        if (Hash(exe) != state.Original) throw new IOException("Restored executable failed verification.");
        File.Delete(receipt);
        runtime.Uninstall();
        log($"Original launcher restored. SHA-256 {state.Original}");
    }
}
