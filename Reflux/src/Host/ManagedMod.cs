using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Reflux.Api;

namespace Reflux;

sealed record MenuAction(string Key, string Name, string Label, Func<string> State, Func<string> Invoke);

sealed class ObjectRegistry : IModObjects
{
    sealed record Variable(Type Type, Func<object?> Read, Action<object?>? Write, string? Label);
    sealed record Function(object Target, MethodInfo Method);
    readonly Dictionary<Type, object> objects = [];
    readonly Dictionary<string, Variable> variables = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, Function> functions = new(StringComparer.OrdinalIgnoreCase);
    readonly List<(GameEvent Event, Function Handler)> events = [];
    public List<MenuAction> Actions { get; } = [];

    public T Get<T>() where T : class => objects.TryGetValue(typeof(T), out var obj) ? (T)obj :
        throw new InvalidOperationException($"No active [UClass] named {typeof(T).Name} in this mod.");

    static bool Scalar(Type t) => t == typeof(string) || t == typeof(decimal) ||
        t.IsPrimitive && t != typeof(IntPtr) && t != typeof(UIntPtr) && t != typeof(void);

    static string Format(object? value) => value == null ? "OK" :
        Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "";

    static void Require(bool ok, string key, string message)
    {
        if (!ok) throw new InvalidDataException($"{key}: {message}");
    }

    static Type? Payload(GameEvent e) => e switch
    {
        GameEvent.Start => typeof(GameSession),
        GameEvent.Exit => typeof(int),
        GameEvent.ModEnabled or GameEvent.ModDisabled => typeof(string),
        _ => null
    };

    public void Register(IModContext ctx, IMod? entry, Type[] types)
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (var t in types.OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            Require(!t.ContainsGenericParameters && names.Add(t.Name), t.Name, "Expected a unique, non-generic [UClass].");
            var obj = t == entry?.GetType() ? entry : Activator.CreateInstance(t)!;
            objects.Add(t, obj);
            if (obj is UObject model) model.Attach(ctx);
            string prefix = t.Name + ".";
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            foreach (var m in t.GetMembers(flags))
            {
                if (m.GetCustomAttribute<UPropertyAttribute>() is not { } attr) continue;
                string key = prefix + m.Name;
                Variable prop = m switch
                {
                    FieldInfo f when f.IsPublic && !f.IsStatic =>
                        new(f.FieldType, () => f.GetValue(obj), f.IsInitOnly ? null : value => f.SetValue(obj,value), attr.Label),
                    PropertyInfo p when p.GetMethod is { IsPublic:true, IsStatic:false } && p.GetIndexParameters().Length==0 =>
                        new(p.PropertyType, () => p.GetValue(obj), p.SetMethod is { IsPublic:true } setter &&
                            !setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit))
                            ? value => p.SetValue(obj,value) : null, attr.Label),
                    _ => throw new InvalidDataException($"{key}: [UProperty] requires a public instance field or readable property.")
                };
                Require(Scalar(prop.Type),key,"Only scalar values and strings are supported.");
                variables.Add(key,prop);
            }
            foreach (var method in t.GetMethods(flags))
            {
                var function = method.GetCustomAttribute<UFunctionAttribute>();
                var handlers = method.GetCustomAttributes<OnEventAttribute>().ToArray();
                var observers = method.GetCustomAttributes<OnUnrealAttribute>().ToArray();
                if (function==null && handlers.Length==0 && observers.Length==0) continue;
                var key = prefix + method.Name;
                var args = method.GetParameters();
                var fn = new Function(obj,method);
                Require(!method.IsStatic && !method.IsGenericMethod && !method.IsSpecialName &&
                    !(method.ReturnType == typeof(void) && method.IsDefined(typeof(AsyncStateMachineAttribute))),
                    key,"Use an instance method. Use Task for asynchronous events.");
                if (function != null)
                {
                    Require(method.IsPublic && (method.ReturnType==typeof(void) || Scalar(method.ReturnType)) &&
                        args.All(a => Scalar(a.ParameterType)),key,"[UFunction] requires a public synchronous method with scalar arguments and a scalar or void return.");
                    functions.Add(key,fn);
                    if (function.Button is string label)
                    {
                        Require(args.Length==0 && !string.IsNullOrWhiteSpace(label) && label.Length<=22 &&
                            !key.Any(char.IsControl) && key.Length<=160,key,"Menu buttons require a short label and no parameters.");
                        Actions.Add(new(ctx.Id + ":" + key, t.Name, label,
                            () => string.Join("    ", variables.Where(v => v.Key.StartsWith(prefix,StringComparison.Ordinal)
                                && !string.IsNullOrEmpty(v.Value.Label)).Select(v => $"{v.Value.Label} {Format(v.Value.Read())}")),
                            () => {
                                string result = Format(method.Invoke(obj,null));
                                ctx.Log($"[UMG] {key} -> {result}");
                                return result;
                            }));
                    }
                }
                void Validate(Type? payload)
                {
                    Require((method.ReturnType==typeof(void) || method.ReturnType==typeof(Task)) &&
                        (args.Length==0 || args.Length==1 && args[0].ParameterType==payload),
                        key,"Invalid event handler signature.");
                }
                foreach (var h in handlers)
                {
                    Validate(Payload(h.Name));
                    if (h.Name is GameEvent.Exit or GameEvent.Unload)
                        Require(method.ReturnType==typeof(void),key,"Shutdown handlers must be synchronous.");
                    events.Add((h.Name,fn));
                }
                foreach (var h in observers)
                {
                    Validate(typeof(UnrealCall));
                    ctx.Hooks.ObserveUnreal(h.Function,h.Phase,call => Deliver(ctx,fn,call));
                }
            }
        }
    }

    static void Deliver(IModContext ctx, Function fn, object? payload)
    {
        try
        {
            var result = fn.Method.Invoke(fn.Target,fn.Method.GetParameters().Length==0 ? null : [payload]);
            if (result is Task task) ctx.Run(() => task);
        }
        catch (Exception e) { ctx.Log($"ERROR {fn.Method.Name}: {e.GetBaseException().Message}"); }
    }

    public void Send(IModContext ctx, GameEvent name, object? payload = null)
    {
        foreach (var h in events)
            if (h.Event == name) Deliver(ctx,h.Handler,payload);
    }

    public IEnumerable<string> Describe()
    {
        foreach (var (name,v) in variables)
            yield return $"{name} / {v.Type.Name} / {(v.Write == null ? "read only" : "read/write")}";
        foreach (var (name,f) in functions)
            yield return $"{name}({string.Join(", ", f.Method.GetParameters().Select(p => p.ParameterType.Name))})";
    }

    static object Parse(JsonElement element, Type type) =>
        element.Deserialize(type) ?? throw new ArgumentException("Null is not supported.");

    public string Dispatch(string op, string key, string json)
    {
        if (op=="call" && functions.TryGetValue(key,out var fn))
        {
            using var args = JsonDocument.Parse(json=="" ? "[]" : json);
            var parameters=fn.Method.GetParameters();
            Require(args.RootElement.ValueKind == JsonValueKind.Array && args.RootElement.GetArrayLength()==parameters.Length,
                key,$"Supply a JSON array with {parameters.Length} argument(s).");
            return Format(fn.Method.Invoke(fn.Target, parameters.Select((p,i) => Parse(args.RootElement[i],p.ParameterType)).ToArray()));
        }
        if (op is "get" or "set" && variables.TryGetValue(key, out var prop))
        {
            if (op=="set")
            {
                if (prop.Write==null) throw new InvalidOperationException($"{key} is read only.");
                using var value = JsonDocument.Parse(json);
                prop.Write(Parse(value.RootElement,prop.Type));
            }
            return Format(prop.Read());
        }
        throw new ArgumentException($"Unknown managed member {key}. Type objects to list registered members.");
    }

    public void Clear(IModContext ctx, IMod? entry)
    {
        foreach (var obj in objects.Values.Reverse())
            if (!ReferenceEquals(obj,entry) && obj is IDisposable disposable)
                try { disposable.Dispose(); } catch (Exception ex) { ctx.Log("ERROR Dispose: " + ex.Message); }
        objects.Clear(); variables.Clear(); functions.Clear(); events.Clear(); Actions.Clear();
    }
}

sealed class ManagedMod(IMod? entry, Type[] types) : IMod
{
    Context ctx = null!;
    bool loaded;

    public void OnLoad(IModContext context)
    {
        ctx = (Context)context;
        ctx.Registry.Register(ctx,entry,types);
        entry?.OnLoad(ctx);
        loaded=true;
    }

    public void OnGameStarted(GameSession game)
    {
        entry?.OnGameStarted(game);
        void Send(GameEvent e) => ctx.Registry.Send(ctx,e);
        ctx.Registry.Send(ctx,GameEvent.Start,game);
        ctx.OnUnrealReady(() => Send(GameEvent.UnrealReady));
        ctx.OnTitleOpened(() => Send(GameEvent.TitleOpened));
        ctx.OnTitleClosed(() => Send(GameEvent.TitleClosed));
        ctx.OnModsOpened(() => Send(GameEvent.ModsOpened));
        ctx.OnModsClosed(() => Send(GameEvent.ModsClosed));
        ctx.OnModEnabled(id => ctx.Registry.Send(ctx,GameEvent.ModEnabled,id));
        ctx.OnModDisabled(id => ctx.Registry.Send(ctx,GameEvent.ModDisabled,id));
    }

    public void OnTick(TimeSpan elapsed) => entry?.OnTick(elapsed);
    public void OnFileChanged(string path) => entry?.OnFileChanged(path);
    public void OnGameExited(int code)
    {
        ctx.Registry.Send(ctx,GameEvent.Exit,code);
        entry?.OnGameExited(code);
    }
    public void OnUnload()
    {
        try
        {
            if (loaded) ctx.Registry.Send(ctx,GameEvent.Unload);
            entry?.OnUnload();
        }
        finally { ctx.Registry.Clear(ctx,entry); }
    }
}
