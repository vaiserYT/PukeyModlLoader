using Reflux.Api;
using System.Text.RegularExpressions;

namespace Reflux;

sealed class Hooks(Action<string> log)
{
    public GameServices Data { get; } = new(log);
    sealed class Subscription(Action remove) : IDisposable
    {
        Action? dispose = remove;
        public void Dispose() => Interlocked.Exchange(ref dispose, null)?.Invoke();
    }
    sealed record Handler(string Owner, string Name, Phase Phase, int Priority, Action<HookCall> Callback);
    readonly List<Handler> handlers = [];
    readonly HashSet<string> active = [];
    const string Prefix = "ue:";
    public IEnumerable<string> Functions => handlers.Where(h => h.Name.StartsWith(Prefix))
        .Select(h => h.Name[Prefix.Length..]).Distinct().Order(StringComparer.Ordinal);

    public IHooks For(string id) => new Scope(this, id);
    public void Remove(string id)
    {
        handlers.RemoveAll(h => h.Owner == id);
        Data.Remove(id);
    }

    sealed class Scope(Hooks hooks, string owner) : IHooks
    {
        public IDisposable Subscribe(string name, Phase phase, Action<HookCall> handler, int priority = 0)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            if (name.StartsWith(Prefix)) throw new ArgumentException("Use ObserveUnreal.");
            return hooks.Add(new(owner, name, phase, priority, handler));
        }
        public bool Invoke(string name, object? data, Action original)
        {
            if (!name.StartsWith(owner + ".", StringComparison.Ordinal))
                throw new ArgumentException("Custom event names must start with your mod ID and a dot.");
            return hooks.Invoke(name, data, original);
        }
        public IDisposable ObserveUnreal(string function, Phase phase, Action<UnrealCall> handler)
        {
            if (!Regex.IsMatch(function, @"\A/[A-Za-z0-9_./]+:[A-Za-z0-9_]+\z") ||
                (phase == Phase.Before && !function.StartsWith("/Script/", StringComparison.Ordinal)))
                throw new ArgumentException("Expected /Script/Module.Class:Function or a Blueprint function (After only).");
            return hooks.Add(new(owner, Prefix + function, phase, 0, call => handler((UnrealCall)call.Data!)));
        }
    }

    IDisposable Add(Handler handler)
    {
        handlers.Add(handler);
        return new Subscription(() => handlers.Remove(handler));
    }

    void Send(HookCall call, Phase phase)
    {
        var matches = handlers.Where(h => h.Name == call.Name && h.Phase == phase)
            .OrderByDescending(h => h.Priority).ToArray();
        foreach (var h in matches)
        {
            if (!handlers.Contains(h)) continue;
            try { h.Callback(call); }
            catch (Exception ex) { log($"[{h.Owner}] ERROR {call.Name}: {ex.Message}"); }
        }
    }

    public bool Invoke(string name, object? data, Action original)
    {
        if (!active.Add(name)) throw new InvalidOperationException($"Recursive hook: {name}");
        try
        {
            var call = new HookCall(name, data);
            Send(call, Phase.Before);
            // These are notifications about transitions that already occurred in Unreal.
            if (call.Cancelled && name is not (Events.UnrealReady or Events.Title or Events.CloseMods)) return false;
            original();
            if (name == Events.Title) Data.TitleOpen = data is true;
            if (name == Events.UnrealReady) Data.Ready = true;
            Send(call, Phase.After);
            return true;
        }
        finally { active.Remove(name); }
    }

    public void NotifyUnreal(UnrealCall call) => Send(new(Prefix + call.Function, call), call.Phase);
}
