namespace Reflux.Api;

/// <summary>Register one managed object per enabled mod in Pukey.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class UClassAttribute : Attribute { }

/// <summary>Expose a public scalar field or property. Label also displays it next to menu actions.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class UPropertyAttribute : Attribute
{
    public string? Label { get; init; }
}

/// <summary>Expose a public instance method to Pukey. Button opts a parameterless method into Mods > Actions.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class UFunctionAttribute : Attribute
{
    public string? Button { get; init; }
}

public enum GameEvent
{
    Start, Exit, UnrealReady, TitleOpened, TitleClosed, ModsOpened, ModsClosed, ModEnabled, ModDisabled, Unload
}

[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class OnEventAttribute(GameEvent name) : Attribute
{
    public GameEvent Name { get; } = name;
}

/// <summary>Observe a reflected Unreal function asynchronously through the UE4SS adapter.</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class OnUnrealAttribute(string function, Phase phase = Phase.After) : Attribute
{
    public string Function { get; } = function;
    public Phase Phase { get; } = phase;
}

/// <summary>Optional base class for a managed Pukey object. It does not hold an Unreal pointer.</summary>
public abstract class UObject
{
    protected IModContext Context { get; private set; } = null!;
    internal void Attach(IModContext context) => Context = context;
}

public interface IModObjects
{
    T Get<T>() where T : class;
}
