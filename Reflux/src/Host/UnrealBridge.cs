using Reflux.Api;

namespace Reflux;

sealed class UnrealBridge : IDisposable
{
    readonly Hooks hooks;
    readonly Action<string> log;
    readonly string subscriptions, events;
    string? requests;
    bool connected;
    long next;
    public string Folder { get; }

    public UnrealBridge(string home, Hooks hooks, Action<string> log)
    {
        this.hooks = hooks;
        this.log = log;
        Folder = Directory.CreateDirectory(Path.Combine(home, "Bridge", Guid.NewGuid().ToString("N"))).FullName;
        subscriptions = Path.Combine(Folder, "hooks.txt");
        events = Path.Combine(Folder, "events.tsv");
        Poll();
    }

    public void Poll()
    {
        if (Environment.TickCount64 < next) return;
        try
        {
            var wanted = string.Join('\n', hooks.Functions);
            if (requests != wanted)
            {
                File.WriteAllText(subscriptions + ".tmp", wanted);
                File.Move(subscriptions + ".tmp", subscriptions, true);
                requests = wanted;
                if (!connected && wanted.Length != 0) log("Unreal observers waiting for the optional UE4SS adapter.");
            }
            hooks.Data.Poll(Folder, Environment.TickCount64);
            if (!File.Exists(events)) return;
            if (new FileInfo(events).Length > 262144) { File.Delete(events); return; }
            var lines = File.ReadAllLines(events);
            File.Delete(events);
            if (!connected)
            {
                connected = true;
                hooks.Invoke(Events.UnrealReady, null, () => log("UE4SS adapter connected."));
            }
            foreach (var line in lines)
            {
                string[] fields = line.Split('\t', 3);
                if (fields.Length != 3) continue;
                if (fields[0] == "status") { log($"[UE4SS] {fields[1]} {fields[2]}"); continue; }
                if (fields[0] is "Before" or "After")
                    hooks.NotifyUnreal(new(fields[1], Enum.Parse<Phase>(fields[0]), fields[2]));
            }
        }
        catch (IOException e) { log($"Bridge busy: {e.Message}"); next = Environment.TickCount64 + 1000; }
    }

    public void Dispose()
    {
        try
        {
            foreach (var file in new[] { subscriptions, events, subscriptions + ".tmp", events + ".tmp",
                Path.Combine(Folder,"data.in"), Path.Combine(Folder,"data.in.tmp"),
                Path.Combine(Folder,"data.out"), Path.Combine(Folder,"data.out.tmp"),
                Path.Combine(Folder,"menu.in"), Path.Combine(Folder,"menu.in.tmp"),
                Path.Combine(Folder,"ui.in"), Path.Combine(Folder,"ui.in.tmp"),
                Path.Combine(Folder,"ui.tsv"), Path.Combine(Folder,"ui.tsv.tmp"),
                Path.Combine(Folder,"menu.tsv"), Path.Combine(Folder,"menu.tsv.tmp") })
                File.Delete(file);
            Directory.Delete(Folder);
        }
        catch (IOException e) { log("Bridge cleanup: " + e.Message); }
    }
}
