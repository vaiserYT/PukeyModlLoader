using System.Globalization;
using System.Text.RegularExpressions;

namespace Reflux.Api;

/// <summary>Unreal coordinates in centimeters, or unitless factors when used for scale.</summary>
public readonly record struct WorldVector(double X, double Y, double Z)
{
    public static WorldVector One => new(1, 1, 1);
    internal string Wire => SceneObject.Triple(X, Y, Z);
}

/// <summary>Unreal angles in degrees.</summary>
public readonly record struct WorldRotation(double Pitch, double Yaw, double Roll)
{
    internal string Wire => SceneObject.Triple(Pitch, Yaw, Roll);
}

public readonly record struct WorldTransform(WorldVector Location, WorldRotation Rotation, WorldVector Scale)
{
    public static WorldTransform Identity => new(default, default, WorldVector.One);
}

internal interface ISceneBridge
{
    IGameObject Bind(bool component, string fullName, string token);
    IDisposable Watch(string path, int interval, Action<string> result, Action<string>? error);
}

/// <summary>Queries the current player's world. Paths must identify loaded Unreal classes.</summary>
public sealed class ActorService
{
    internal const string Actor = "/Script/Engine.Actor";
    internal const string Component = "/Script/Engine.ActorComponent";
    readonly ISceneBridge bridge;
    readonly IGameObject world;
    internal ActorService(ISceneBridge bridge, IGameObject world) => (this.bridge, this.world) = (bridge, world);

    internal static string ClassPath(string path)
    {
        if (path.Length > 512 || !Regex.IsMatch(path, @"\A/(Script|Game|Engine)/([\p{L}\p{N}_-]+/)*[\p{L}\p{N}_-]+\.[\p{L}\p{N}_]+\z"))
            throw new ArgumentException("Use a full Unreal class path such as /Script/Engine.Pawn.", nameof(path));
        return path;
    }

    internal static string[] Rows(string reply) => reply.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    internal IGameObject Bind(string row, bool component)
    {
        var parts = row.Split('\t');
        if (parts.Length != 2 || !parts[0].Contains(' ') || !ulong.TryParse(parts[1], NumberStyles.None,
                CultureInfo.InvariantCulture, out _)) throw new InvalidDataException("Invalid scene object.");
        return bridge.Bind(component, parts[0], parts[1]);
    }

    GameActor ActorFrom(string row) => new(this, Bind(row, false));

    public async Task<GameActor[]> FindAsync(string classPath = Actor) =>
        Rows(await world.RequestAsync("scene", "list", ClassPath(classPath))).Select(ActorFrom).ToArray();

    public async Task<GameActor?> FindFirstAsync(string classPath = Actor)
    {
        var row = await world.RequestAsync("scene", "first", ClassPath(classPath));
        return row == "" ? null : ActorFrom(row);
    }

    public Task<GameActor[]> FindAsync<T>() where T : UnrealView => FindAsync(Unreal.Metadata<T>().Path);
    public Task<GameActor?> FindFirstAsync<T>() where T : UnrealView => FindFirstAsync(Unreal.Metadata<T>().Path);

    public async Task<GameActor> SpawnAsync(string classPath, WorldVector location, WorldRotation rotation = default) =>
        ActorFrom(await world.RequestAsync("scene", "spawn", $"{ClassPath(classPath)}|{location.Wire}|{rotation.Wire}"));

    public Task<GameActor> SpawnAsync<T>(WorldVector location, WorldRotation rotation = default) where T : UnrealView =>
        SpawnAsync(Unreal.Metadata<T>().Path, location, rotation);

    /// <summary>Compare live snapshots. Disappearance includes level changes. Very short-lived actors may be missed.</summary>
    public IDisposable Watch(string classPath, Action<GameActor> appeared, Action<GameActor> disappeared,
        int intervalMs = 500, bool includeExisting = false, Action<string>? error = null)
    {
        ArgumentNullException.ThrowIfNull(appeared);
        ArgumentNullException.ThrowIfNull(disappeared);
        if (intervalMs < 100) throw new ArgumentOutOfRangeException(nameof(intervalMs));
        Dictionary<string,GameActor>? previous = null;
        return bridge.Watch(ClassPath(classPath), intervalMs, reply =>
        {
            var current = Rows(reply).ToDictionary(row => row, ActorFrom);
            if (previous != null)
                foreach (var (key, actor) in previous)
                    if (!current.ContainsKey(key)) disappeared(actor);
            if (previous != null || includeExisting)
                foreach (var (key, actor) in current)
                    if (previous == null || !previous.ContainsKey(key)) appeared(actor);
            previous = current;
        }, error);
    }
}

/// <summary>A particular actor or component. Every request revalidates the instance on the game thread.</summary>
public abstract class SceneObject : UnrealView
{
    internal SceneObject(IGameObject target) : base(target, "") { }
    public string FullName => UnrealTarget.ObjectName;
    internal Task<string> Send(string op, string value = "") => UnrealTarget.RequestAsync("scene", op, value);
    internal static string Triple(double x, double y, double z)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z))
            throw new ArgumentException("Expected finite coordinates.");
        return FormattableString.Invariant($"{x:R},{y:R},{z:R}");
    }
    internal static bool Boolean(string reply) => bool.Parse(reply);

    /// <summary>Return a typed SDK view only after checking the live object's class.</summary>
    public async Task<T> AsAsync<T>() where T : UnrealView
    {
        await Send("require", ActorService.ClassPath(Unreal.Metadata<T>().Path));
        return Unreal.Create<T>(UnrealTarget);
    }

    /// <summary>World space. Components need to derive from SceneComponent.</summary>
    public async Task<WorldTransform> GetTransformAsync()
    {
        var values = (await Send("transform")).Split(',');
        if (values.Length != 9) throw new InvalidDataException("Invalid world transform.");
        var v = values.Select(s => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
        if (!v.All(double.IsFinite)) throw new InvalidDataException("Invalid world coordinates.");
        return new(new(v[0],v[1],v[2]), new(v[3],v[4],v[5]), new(v[6],v[7],v[8]));
    }
    public Task SetTransformAsync(WorldTransform value) =>
        Send("move", $"{value.Location.Wire}|{value.Rotation.Wire}|{value.Scale.Wire}");
    public Task SetLocationAsync(WorldVector value) => Send("location", value.Wire);
    public Task SetRotationAsync(WorldRotation value) => Send("rotation", value.Wire);
    public Task SetScaleAsync(WorldVector value) => Send("scale", value.Wire);
    public Task SetHiddenAsync(bool hidden) => Send("hidden", hidden ? "1" : "0");
    public async Task<bool> IsHiddenAsync() => Boolean(await Send("isHidden"));
    /// <summary>Request native destruction. A destroyed handle cannot be reused.</summary>
    public Task DestroyAsync() => Send("destroy");
}

public sealed class GameActor : SceneObject
{
    readonly ActorService actors;
    internal GameActor(ActorService actors, IGameObject target) : base(target) => this.actors = actors;
    GameComponent Wrap(string row) => new(this, actors.Bind(row, true));

    public async Task<GameComponent[]> ComponentsAsync(string classPath = ActorService.Component) =>
        ActorService.Rows(await Send("components", ActorService.ClassPath(classPath))).Select(Wrap).ToArray();

    public async Task<GameComponent?> ComponentAsync(string classPath)
    {
        string row = await Send("component", ActorService.ClassPath(classPath));
        return row == "" ? null : Wrap(row);
    }

    public Task<GameComponent[]> ComponentsAsync<T>() where T : UnrealView => ComponentsAsync(Unreal.Metadata<T>().Path);
    public Task<GameComponent?> ComponentAsync<T>() where T : UnrealView => ComponentAsync(Unreal.Metadata<T>().Path);

    /// <summary>Attach a loaded, concrete actor component with the identity relative transform.</summary>
    public async Task<GameComponent> AddComponentAsync(string classPath) =>
        Wrap(await Send("add", ActorService.ClassPath(classPath)));
    public Task<GameComponent> AddComponentAsync<T>() where T : UnrealView => AddComponentAsync(Unreal.Metadata<T>().Path);
}

public sealed class GameComponent : SceneObject
{
    internal GameComponent(GameActor owner, IGameObject target) : base(target) => Owner = owner;
    public GameActor Owner { get; }
    public async Task<bool> IsActiveAsync() => Boolean(await Send("isActive"));
    public Task SetActiveAsync(bool active) => Send("active", active ? "1" : "0");
    public async Task<bool> IsVisibleAsync() => Boolean(await Send("isVisible"));
    public Task SetVisibleAsync(bool visible) => Send("visible", visible ? "1" : "0");
}
