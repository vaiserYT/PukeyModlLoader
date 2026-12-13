using System.Globalization;
using System.Text;

namespace Reflux.Api;

[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class UnrealTypeAttribute(string path, string name) : Attribute
{
    public string Path { get; } = path;
    public string Name { get; } = name;
}

public static class Unreal
{
    internal static UnrealTypeAttribute Metadata<T>() => (UnrealTypeAttribute?)Attribute.GetCustomAttribute(
        typeof(T), typeof(UnrealTypeAttribute)) ?? throw new ArgumentException("Expected a generated UObject class.");

    /// <summary>Find the first live instance, or null. The wrapper tracks that instance by its Unreal path.</summary>
    public static async Task<T?> FindFirst<T>(this IGame game) where T : UnrealView
    {
        var meta = Metadata<T>();
        var matches = await game.InstancesAsync(meta.Name, meta.Path, true);
        return matches.Length == 0 ? null : Create<T>(matches[0]);
    }

    /// <summary>Find the currently loaded instances. Results over the bridge limit fail explicitly.</summary>
    public static async Task<T[]> FindAll<T>(this IGame game) where T : UnrealView
    {
        var meta = Metadata<T>();
        var matches = await game.InstancesAsync(meta.Name, meta.Path, false);
        return Array.ConvertAll(matches, Create<T>);
    }

    internal static T Create<T>(IGameObject target) => (T)Activator.CreateInstance(typeof(T), target, "")!;

    public static IDisposable OnTitleOpenedAsync(this IModContext ctx, Func<Task> action) =>
        ctx.OnTitleOpened(() => Run(ctx, action));

    public static async void Run(this IModContext ctx, Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { }
        catch (Exception e) { ctx.Log("ERROR " + e.GetBaseException().Message); }
    }

    internal static T ConvertResult<T>(string value) =>
        (T)Convert.ChangeType(value, typeof(T), CultureInfo.InvariantCulture);
    internal static string Encode(object value) => Convert.ToHexString(Encoding.UTF8.GetBytes(
        Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""));
}

public abstract class UnrealView(IGameObject target, string prefix)
{
    public IGameObject UnrealTarget { get; } = target;
    public string UnrealPath { get; } = prefix;
    protected string MemberPath(string name) => UnrealPath.Length == 0 ? name : UnrealPath + "." + name;
    protected Task<string> InvokeUE(string name, string signature, params object[] arguments) =>
        UnrealTarget.RequestAsync("call", MemberPath(name), signature + "|" + string.Join(',', arguments.Select(Unreal.Encode)));
    protected async Task<T> InvokeUE<T>(string name, string signature, params object[] arguments) =>
        Unreal.ConvertResult<T>(await InvokeUE(name, signature, arguments));
}

public class UnrealField<T>(IGameObject target, string path, string kind)
{
    public string Path { get; } = path;
    protected IGameObject Target { get; } = target;
    protected string Kind { get; } = kind;
    public async Task<T> Get() => Unreal.ConvertResult<T>(await Target.RequestAsync("get", Path, Kind));
    public IDisposable Watch(Action<T> callback, int intervalMs = 500, Action<string>? error = null)
        => Target.Watch(Path, callback, intervalMs, error);
}

public sealed class UnrealVariable<T>(IGameObject target, string path, string kind) : UnrealField<T>(target, path, kind)
{
    /// <summary>Change a reflected scalar directly. Prefer a game setter for fields with side effects.</summary>
    public Task Set(T value) => Target.RequestAsync("set", Path, Kind + "|" + Unreal.Encode(value!));
}
