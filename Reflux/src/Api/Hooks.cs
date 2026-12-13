namespace Reflux.Api;

public enum Phase { Before, After }

public static class Events
{
    public const string Launch = "game.launch";
    public const string UnrealReady = "game.unreal.ready";
    public const string Title = "menu.title";
    public const string OpenMods = "menu.mods";
    public const string CloseMods = "menu.mods.closed";
    public const string Enable = "mod.enable";
    public const string Disable = "mod.disable";
    public const string Import = "mod.import";
    public const string Remove = "mod.remove";
}

public sealed class HookCall(string name, object? data)
{
    public string Name { get; } = name;
    public object? Data { get; } = data;
    public bool Cancelled { get; private set; }
    public void Cancel() => Cancelled = true;
}

public record UnrealCall(string Function, Phase Phase, string ObjectName);

public interface IHooks
{
    IDisposable Subscribe(string name, Phase phase, Action<HookCall> handler, int priority = 0);
    bool Invoke(string name, object? data, Action original);
    IDisposable ObserveUnreal(string function, Phase phase, Action<UnrealCall> handler);
}
