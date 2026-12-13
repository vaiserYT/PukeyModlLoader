using System.Diagnostics;

namespace Reflux;

internal static class AutomaticSetup
{
    internal static int Run(string[] args)
    {
        if (args.Length < 4 || !Guid.TryParseExact(args[1], "N", out var id) ||
            !int.TryParse(args[2], out var pid) || !Path.IsPathFullyQualified(args[3])) return 2;

        StreamWriter? output = null;
        void Log(string text) => output?.WriteLine($"{DateTime.Now:HH:mm:ss.fff}  {text}");
        try
        {
            var game = Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[3]));
            var launcher = Path.Combine(game, Program.Project + ".exe");
            var host = Path.Combine(game, "Reflux", "bin", "Reflux.exe");
            using var ready = EventWaitHandle.OpenExisting(UpdateProtocol.Ready(id));
            using var accepted = EventWaitHandle.OpenExisting(UpdateProtocol.Accepted(id));
            using var parent = Process.GetProcessById(pid);
            var caller = parent.MainModule?.FileName;
            if (!string.Equals(caller, launcher, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(caller, host, StringComparison.OrdinalIgnoreCase)) return 2;

            var logs = Directory.CreateDirectory(Path.Combine(game, "Logs"));
            if (logs.Attributes.HasFlag(FileAttributes.ReparsePoint)) return 2;
            output = new StreamWriter(File.Open(Path.Combine(logs.FullName,
                $"setup-{DateTime.Now:yyyyMMdd-HHmmss}-{id:N}.log"), FileMode.CreateNew, FileAccess.Write, FileShare.Read))
                { AutoFlush = true };
            var engine = new SetupEngine(game, Log);
            var current = UpdateProtocol.FileVersion(launcher, "Reflux");
            if (!engine.Inspect() || current >= UpdateProtocol.Version) return 2;
            Log($"Updating PukeyModLoader {current} to {UpdateProtocol.Version}.");
            using (SetupEngine.OpenPayload()) { }
            ready.Set();
            if (!accepted.WaitOne(10000) || !parent.WaitForExit(30000)) return 2;

            // Windows releases the launcher and runtime files only after the old host has exited.
            try
            {
                engine.Apply(false, (_,_) => {}, automatic: true);
                Log("Update complete.");
            }
            catch (SetupEngine.RecoveryException) { throw; }
            catch (Exception e) { Log($"Update failed. Keeping the installed version. {e.Message}"); }
            if (!engine.Inspect() || Program.Running()) return 1;
            var start = new ProcessStartInfo(launcher) { WorkingDirectory = game, UseShellExecute = false };
            start.Environment[UpdateProtocol.Resume] = id.ToString("N");
            foreach (var arg in args.Skip(4)) start.ArgumentList.Add(arg);
            using var restarted = Process.Start(start) ?? throw new IOException("Could not restart the launcher.");
            Log("Resumed game launch.");
            return 0;
        }
        catch (Exception e)
        {
            try { Log("Setup stopped: " + e.Message); } catch (IOException) { }
            return 1;
        }
        finally { output?.Dispose(); }
    }
}
