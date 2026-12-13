using System.Diagnostics;
using System.Net.Http;
using System.Security.Cryptography;

namespace Reflux;

internal static class AutoUpdate
{
    internal static bool TryStart(string game, bool enabled, string[] args, Action<string> log)
    {
        var resume = Environment.GetEnvironmentVariable(UpdateProtocol.Resume);
        Environment.SetEnvironmentVariable(UpdateProtocol.Resume, null);
        if (Guid.TryParseExact(resume, "N", out var previous))
        {
            Cleanup(previous);
            log("Resuming after update. See the setup log in Logs for details.");
            return false;
        }
        if (!enabled) return false;
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        {
            MaxResponseContentBufferSize = 1024 * 1024
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PukeyModLoader/" + UpdateProtocol.Version);
        return Check(new ReleaseClient(http), game, args, log);
    }

    internal static bool Check(ReleaseClient client, string game, string[] args, Action<string> log)
    {
        var id = Guid.NewGuid();
        bool handedOff = false;
        try
        {
            log("Checking GitHub for a stable PukeyModLoader release...");
            var release = client.Latest(UpdateProtocol.Version).GetAwaiter().GetResult();
            if (release == null) { log("No newer stable release available."); return false; }
            log($"Updating {UpdateProtocol.Version} to {release.Version} ({release.Size / 1048576.0:F1} MiB).");
            var directory = Directory.CreateDirectory(UpdateProtocol.Folder(id));
            if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Unexpected update folder.");
            string path = Path.Combine(directory.FullName, UpdateProtocol.Installer);
            using (var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                client.Download(release, file, pct => log($"Downloading setup: {pct}%")).GetAwaiter().GetResult();

            // Keep a read lease from verification through process startup.
            using var lease = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!Convert.ToHexString(SHA256.HashData(lease)).Equals(release.Hash, StringComparison.OrdinalIgnoreCase) ||
                UpdateProtocol.FileVersion(path, "PukeyModLoader Setup") != release.Version)
                throw new InvalidDataException("Setup does not match the published release.");
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, UpdateProtocol.Ready(id));
            using var accepted = new EventWaitHandle(false, EventResetMode.ManualReset, UpdateProtocol.Accepted(id));
            var start = new ProcessStartInfo(path) {
                WorkingDirectory = directory.FullName, UseShellExecute = false,
                ArgumentList = { "--update", id.ToString("N"), Environment.ProcessId.ToString(), game }
            };
            foreach (string arg in args) start.ArgumentList.Add(arg);
            using var updater = Process.Start(start) ?? throw new IOException("Could not start setup.");
            var clock = Stopwatch.StartNew();
            while (!ready.WaitOne(100))
                if (updater.HasExited || clock.Elapsed > TimeSpan.FromSeconds(20))
                    throw new IOException("Setup did not accept this installation.");
            log("Verified setup is ready. The game will launch automatically after the update.");
            handedOff = accepted.Set();
            return handedOff;
        }
        catch (Exception ex)
        {
            string reason = ex is OperationCanceledException ? "Request timed out." : ex.Message;
            log("Update skipped. Continuing with the installed version. " + reason);
            return false;
        }
        finally { if (!handedOff) Cleanup(id); }
    }

    static void Cleanup(Guid id)
    {
        var folder = UpdateProtocol.Folder(id);
        for (int retry = 0; retry < 10; retry++)
        {
            try
            {
                if (!Directory.Exists(folder) || File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)) return;
                File.Delete(Path.Combine(folder, UpdateProtocol.Installer));
                Directory.Delete(folder);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }
}
