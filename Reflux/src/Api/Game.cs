namespace Reflux.Api;

// All callbacks run on the loader thread. Disposing a subscription stops further delivery.
public interface IGame
{
    ActorService Actors => throw new NotSupportedException("This host does not support Actor API.");
    bool IsReady { get; }
    bool IsTitleOpen { get; }
    IGameObject Find(string className);
    Task<IGameObject[]> InstancesAsync(string className, string classPath, bool first);
    IGameObject Title => Find("WB_Title_C");
    IGameObject Settings => Find("BCS_GameUserSettings");
    IGameObject PlayerController => Find("PlayerController");
    GameProperty<string> Version => new(Title, "Version.Text");
    GameProperty<int> ScreenWidth => new(Settings, "ResolutionSizeX");
    GameProperty<int> ScreenHeight => new(Settings, "ResolutionSizeY");
    GameProperty<bool> VSync => new(Settings, "bUseVSync");
}

/// <summary>A typed path, resolved against a live object each time it is read.</summary>
public sealed record GameProperty<T>(IGameObject Target, string Path)
{
    public IDisposable Read(Action<T> result, Action<string>? error = null) => Target.Read(Path, result, error);
    public IDisposable Watch(Action<T> changed, int intervalMs = 500, Action<string>? error = null)
        => Target.Watch(Path, changed, intervalMs, error);
}

public sealed record GameObjectInfo(string FullName, string[] Properties, string[] Functions);

public interface IGameObject
{
    string ObjectName { get; }
    Task<string> RequestAsync(string operation, string path, string value);
    /// <summary>Queue one read on the game thread. For example, read Version.Text as a string.</summary>
    IDisposable Read<T>(string path, Action<T> result, Action<string>? error = null);
    /// <summary>Receive the initial value and sampled changes. The minimum interval is 100 ms.</summary>
    IDisposable Watch<T>(string path, Action<T> changed, int intervalMs = 500, Action<string>? error = null);
    /// <summary>List reflected properties and functions, including inherited members.</summary>
    IDisposable Inspect(Action<GameObjectInfo> result, string path = "", Action<string>? error = null);
    /// <summary>Set a UMG TextBlock's text. Use the widget path, for example Version.</summary>
    IDisposable SetText(string path, string text, Action? applied = null, Action<string>? error = null);
    /// <summary>Set a live widget's opacity from 0 to 1. An empty path selects the root.</summary>
    IDisposable SetOpacity(string path, float opacity, Action? applied = null, Action<string>? error = null);
}

public interface ITimers
{
    IDisposable After(int delayMs, Action callback);
    IDisposable Every(int intervalMs, Action callback);
}

public static class ModHelpers
{
    public static IDisposable Before(this IHooks hooks, string name, Action<HookCall> callback, int priority = 0)
        => hooks.Subscribe(name, Phase.Before, callback, priority);
    public static IDisposable After(this IHooks hooks, string name, Action<HookCall> callback, int priority = 0)
        => hooks.Subscribe(name, Phase.After, callback, priority);
    public static IDisposable OnUnrealReady(this IModContext ctx, Action callback)
    {
        var sub = ctx.Hooks.After(Events.UnrealReady, _ => callback());
        if (ctx.Game.IsReady) callback();
        return sub;
    }
    public static IDisposable OnTitleOpened(this IModContext ctx, Action callback)
    {
        var sub = ctx.Hooks.After(Events.Title, e => { if (e.Data is true) callback(); });
        if (ctx.Game.IsTitleOpen) callback();
        return sub;
    }
    public static IDisposable OnTitleClosed(this IModContext ctx, Action callback)
        => ctx.Hooks.After(Events.Title, e => { if (e.Data is false) callback(); });
    public static IDisposable OnModsOpened(this IModContext ctx, Action callback)
        => ctx.Hooks.After(Events.OpenMods, _ => callback());
    public static IDisposable OnModsClosed(this IModContext ctx, Action callback)
        => ctx.Hooks.After(Events.CloseMods, _ => callback());
    public static IDisposable OnModEnabled(this IModContext ctx, Action<string> callback)
        => ctx.Hooks.After(Events.Enable, e => callback((string)e.Data!));
    public static IDisposable OnModDisabled(this IModContext ctx, Action<string> callback)
        => ctx.Hooks.After(Events.Disable, e => callback((string)e.Data!));
    public static IDisposable OnUnreal(this IModContext ctx, string function, Action<UnrealCall> callback, Phase phase = Phase.After)
        => ctx.Hooks.ObserveUnreal(function, phase, callback);
    public static void Command(this IModContext ctx, string name, string description, Action handler)
        => ctx.Command(name, description, _ => handler());
    public static void Log(this IModContext ctx, string format, params object[] values)
        => ctx.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture, format, values));
}
