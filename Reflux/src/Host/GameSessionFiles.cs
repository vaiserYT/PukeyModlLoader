using System.Diagnostics;

namespace Reflux;

static partial class Program
{
    public const string Project = "PUKEY_GODDESS_SHOT_TRICK";
    const string Shipping = Project + "-Win64-Shipping";

    internal static FileStream LockSession(string home, bool launch)
    {
        // Steam can relaunch us while the previous bootstrap is still unwinding.
        var clock = Stopwatch.StartNew();
        while (true)
        {
            try { return File.Open(Path.Combine(home, "session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException ex) when ((ex.HResult & 0xffff) == 32)
            {
                if (!launch || clock.ElapsedMilliseconds >= 5500)
                    throw new InvalidOperationException("Pukey Modloader is already running.");
                Thread.Sleep(120);
            }
        }
    }

    static Process? FindGame()
    {
        var processes = Process.GetProcessesByName(Shipping);
        foreach (var extra in processes.Skip(1)) extra.Dispose();
        return processes.FirstOrDefault();
    }

    internal static bool Running()
    {
        using var game = FindGame();
        if (game != null) return true;
        var launchers = Process.GetProcessesByName(Project).Concat(Process.GetProcessesByName(Project + ".exe")).ToArray();
        bool other = launchers.Any(p => p.Id != Environment.ProcessId);
        foreach (var p in launchers) p.Dispose();
        return other;
    }
}
