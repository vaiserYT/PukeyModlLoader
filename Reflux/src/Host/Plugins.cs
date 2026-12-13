using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Reflux.Api;

namespace Reflux;

sealed class PluginAssembly(string folder) : AssemblyLoadContext(isCollectible: true)
{
    static string Sdk => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "SDK", "Pukey.Game.dll"));
    protected override Assembly? Load(AssemblyName name)
    {
        if (name.Name == typeof(IMod).Assembly.GetName().Name) return typeof(IMod).Assembly;
        var path = name.Name == "Pukey.Game" ? Sdk : Path.Combine(folder, name.Name + ".dll");
        if (!File.Exists(path)) return null;
        using var stream = File.OpenRead(path);
        return LoadFromStream(stream);
    }

    internal static readonly Lazy<MetadataReference[]> References = new(() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(IMod).Assembly.Location).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray());

    public static MemoryStream Compile(string path, string? sdk = null)
    {
        var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path), path: path);
        sdk ??= Sdk;
        var refs = File.Exists(sdk) ? References.Value.Append(MetadataReference.CreateFromFile(sdk)) : References.Value;
        var compilation = CSharpCompilation.Create("Mod_" + Guid.NewGuid().ToString("N"),
            [tree], refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var buffer = new MemoryStream();
        var result = compilation.Emit(buffer);
        if (result.Success) { buffer.Position = 0; return buffer; }
        buffer.Dispose();
        throw new InvalidDataException(string.Join(Environment.NewLine,
            result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Take(12)));
    }

    public IMod Create(string path)
    {
        using Stream script = path.EndsWith(".cs", StringComparison.Ordinal) ? Compile(path) : File.OpenRead(path);
        Assembly assembly = LoadFromStream(script);
        var types = assembly.GetExportedTypes().Where(t => t.IsClass && !t.IsAbstract).ToArray();
        var classes = types.Where(t => typeof(IMod).IsAssignableFrom(t)).ToArray();
        var objects = types.Where(t => t.IsDefined(typeof(UClassAttribute), false)).ToArray();
        if (classes.Length > 1 || (classes.Length == 0 && objects.Length == 0))
            throw new InvalidDataException($"{path}: provide one public IMod or at least one public [UClass].");
        var entry = classes.Length == 1 ? (IMod)Activator.CreateInstance(classes[0])! : null;
        return objects.Length == 0 ? entry! : new ManagedMod(entry, objects);
    }
}

sealed class Context(Mod mod, string home, string language, Action<string> log) : IModContext
{
    public IHooks Hooks { get; init; } = null!;
    public GameServices.Scope Services { get; init; } = null!;
    public IGame Game => Services;
    public ITimers Timers => Services;
    ModUI? display;
    public IModUI UI => display ??= new(Services);
    internal ModUI? Display => display;
    internal ObjectRegistry Registry { get; } = new();
    public IModObjects Objects => Registry;
    public string Id => mod.Id;
    public string GameDirectory { get; } = Directory.GetParent(home)!.FullName;
    public string ModDirectory => mod.Directory;
    public string DataDirectory { get; } = Path.Combine(home, "Data", mod.Id);
    public string SavedDirectory { get; } = Path.Combine(Environment.GetFolderPath(
        Environment.SpecialFolder.LocalApplicationData), Program.Project, "Saved");
    public string Language => language;
    public Dictionary<string,(string Description, Action<string> Run)> Commands { get; } = [];
    public List<string> Arguments { get; } = [];
    public bool Initializing { get; set; } = true;
    Dictionary<string,string> texts = [];
    string Config => Path.Combine(DataDirectory, "config.json");

    public void Log(string message) => log($"[{Id}] {message}");
    public string Text(string key) => texts.GetValueOrDefault(key) ?? key;

    public void ReadTexts()
    {
        Dictionary<string,string> merged = [];
        foreach (string lang in new[] { "en", Language.Split('-')[0], Language }.Distinct())
        {
            string path = Path.Combine(ModDirectory, "Locales", lang + ".json");
            if (File.Exists(path))
                foreach (var (key, value) in Json.Read<Dictionary<string,string>>(path)) merged[key] = value;
        }
        texts = merged;
    }

    public void Command(string name, string description, Action<string> handler)
    {
        if (!Initializing || !Mods.IsId(name)) throw new ArgumentException($"Invalid command {name}.");
        Commands.Add(Id + "." + name, (description, handler));
    }

    public void AddLaunchArgument(string argument)
    {
        if (!Initializing || !argument.StartsWith('-') || argument.Contains('\0'))
            throw new ArgumentException("Pass a game option starting with a dash in OnLoad.");
        Arguments.Add(argument);
    }

    public T ReadConfig<T>() where T : class, new()
    {
        if (File.Exists(Config)) return Json.Read<T>(Config);
        T value = new();
        WriteConfig(value);
        return value;
    }

    public void WriteConfig<T>(T config) where T : class
    {
        Directory.CreateDirectory(DataDirectory);
        Json.Write(Config, config);
    }
}

sealed class Plugins(Action<string> log) : IDisposable
{
    public Hooks Hooks { get; } = new(log);
    public bool Has(string id) => loaded.Any(p => p.Context.Id == id && !p.Faulted);
    public bool NeedsRestart(string id) => loaded.Any(p => p.Context.Id == id && p.Context.Arguments.Count > 0);
    sealed record Loaded(Context Context, PluginAssembly? Assembly, IMod? Instance)
    {
        public bool Faulted;
    }
    readonly List<Loaded> loaded = [];
    internal IEnumerable<ModUI> Displays => loaded.Where(p => !p.Faulted).Select(p => p.Context.Display).OfType<ModUI>();
    internal IEnumerable<MenuAction> Actions => loaded.Where(p => !p.Faulted).SelectMany(p => p.Context.Registry.Actions);
    internal string Press(string key) => Actions.SingleOrDefault(a => a.Key == key)?.Invoke()
        ?? throw new InvalidOperationException("This action is no longer available.");
    public IEnumerable<string> Arguments => loaded.SelectMany(p => p.Context.Arguments);
    public int Failures => loaded.Count(p => p.Faulted);

    public void Load(IEnumerable<Mod> mods, string home, string language)
    {
        foreach (var mod in mods)
        {
            var context = new Context(mod, home, language, log)
                { Hooks = Hooks.For(mod.Id), Services = new(Hooks.Data, mod.Id) };
            context.ReadTexts();
            PluginAssembly? assembly = null;
            IMod? plugin = null;
            try
            {
                if (mod.Info.Entry != null)
                {
                    assembly = new(mod.Directory);
                    plugin = assembly.Create(Path.Combine(mod.Directory, mod.Info.Entry));
                }
                loaded.Add(new(context, assembly, plugin));
                plugin?.OnLoad(context);
                context.Initializing = false;
                context.Log("Loaded.");
            }
            catch (Exception ex)
            {
                if (plugin == null) assembly?.Unload();
                else Unload(mod.Id);
                throw new InvalidOperationException($"Failed to load {mod.Id}: {ex.GetBaseException().Message}", ex);
            }
        }
    }

    public void Send(Action<IMod> call)
    {
        foreach (var p in loaded)
        {
            if (p.Faulted || p.Instance == null) continue;
            try { call(p.Instance); }
            catch (Exception ex)
            {
                p.Faulted = true;
                p.Context.Display?.Dispose();
                Hooks.Remove(p.Context.Id);
                p.Context.Log($"ERROR Mod stopped for the rest of this session. {ex}");
            }
        }
    }

    public void Dispatch(string input)
    {
        string[] tokens = input.Trim().Split(' ', 2, StringSplitOptions.TrimEntries);
        string arg = tokens.Length == 2 ? tokens[1] : "";
        string key = tokens[0].ToLowerInvariant();
        if (key == "help") log("help | mods | objects | get/set/call <mod> <Class.Member> [JSON] | inspect <class> [path] | read <class> <path> | lang | text <id> <key> | exit (console mode only)");
        if (key == "objects")
        {
            foreach (var p in loaded.Where(p => !p.Faulted))
                foreach (string line in p.Context.Registry.Describe()) p.Context.Log(line);
            return;
        }
        if (key is "get" or "set" or "call")
        {
            var args = arg.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            if (args.Length < 2) throw new ArgumentException("Expected a mod ID and Class.Member.");
            var ctx = loaded.SingleOrDefault(p => p.Context.Id == args[0] && !p.Faulted)?.Context
                ?? throw new InvalidOperationException("Mod is not active.");
            ctx.Log(ctx.Registry.Dispatch(key, args[1], args.Length == 3 ? args[2] : ""));
            return;
        }
        if (key is "inspect" or "read")
        {
            if (!Hooks.Data.Ready) { log("Game data requires a running game with UE4SS connected."); return; }
            var parts = arg.Split(' ', 2, StringSplitOptions.TrimEntries);
            var target = new GameServices.Scope(Hooks.Data, "console").Find(parts[0]);
            string path = parts.Length == 2 ? parts[1] : "";
            if (key == "read") target.Read<string>(path, value => log($"{arg} = {value}"));
            else target.Inspect(info =>
            {
                log(info.FullName);
                log("Properties: " + string.Join(", ", info.Properties));
                log("Functions: " + string.Join(", ", info.Functions));
            }, path);
            return;
        }
        foreach (var p in loaded)
        {
            var ctx = p.Context;
            switch (key)
            {
                case "help":
                    foreach (var (name, command) in ctx.Commands) log($"{name}  {command.Description}");
                    break;
                case "mods": ctx.Log(p.Faulted ? "Stopped" : "Loaded"); break;
                case "lang": ctx.ReadTexts(); ctx.Log($"Reloaded language {ctx.Language}"); break;
                case "text" when arg.StartsWith(ctx.Id + " ", StringComparison.Ordinal):
                    ctx.Log(ctx.Text(arg[(ctx.Id.Length + 1)..])); return;
                default:
                    if (p.Faulted || !ctx.Commands.TryGetValue(key, out var cmd)) continue;
                    cmd.Run(arg);
                    return;
            }
        }
        if (key is not ("help" or "mods" or "lang" or "")) log("Unknown mod or command. Type help.");
    }

    public void Start(Mod mod, string home, string language, GameSession session)
    {
        Load([mod], home, language);
        try { loaded.Single(p => p.Context.Id == mod.Id).Instance?.OnGameStarted(session); }
        catch { Unload(mod.Id); throw; }
    }

    public void Unload(string id)
    {
        var p = loaded.Find(p => p.Context.Id == id);
        if (p == null) return;
        loaded.Remove(p);
        try { p.Instance?.OnUnload(); }
        catch (Exception ex) { p.Context.Log($"ERROR OnUnload: {ex}"); }
        finally
        {
            Hooks.Remove(id);
            p.Context.Display?.Dispose();
            p.Assembly?.Unload();
            p.Context.Log("Unloaded.");
        }
    }

    public void Dispose()
    {
        while (loaded.Count > 0) Unload(loaded[^1].Context.Id);
    }
}
