using System.Text;
using Reflux;
using Reflux.Api;

static class ApiTests
{
    public static void CheckExamples(string home, string temp)
    {
        var sdk = Path.Combine(home, "SDK", "Pukey.Game.dll");
        if (File.Exists(sdk))
        {
            using var example = PluginAssembly.Compile(Path.Combine(home, "examples", "GeneratedSdk", "Main.cs"), sdk);
            Console.WriteLine("PASS: generated SDK example against the local reflection snapshot.");
        }
        string[] schema = [
            "PUKEY\t1", "C\t/Script/Test.Base\tBase\t", "P\tAmount\tFloatProperty\t",
            "C\t/Script/Test.Example\tExample\t/Script/Test.Base",
            "F\tVerify\t67240963\tReturnValue\tBoolProperty\t", "F\tIgnore\t0", "END\t2\t0"
        ];
        var generated = SdkGenerator.Generate(schema, _ => {});
        if (!generated.Contains("class Example : Base") || !generated.Contains("UnrealVariable<float> Amount") ||
            !generated.Contains("Task<bool> Verify()") || generated.Contains("Ignore("))
            throw new Exception("Unexpected generated SDK members.");
        try { SdkGenerator.Generate(schema[..^1], _ => {}); throw new Exception("Accepted an incomplete capture."); }
        catch (InvalidDataException) { }
        Console.WriteLine("PASS: reflection inheritance, writable fields, function flags and incomplete snapshots.");
        using (PluginAssembly.Compile(Path.Combine(home, "examples", "LiveTest", "Main.cs"))) { }
        using (PluginAssembly.Compile(Path.Combine(home, "examples", "AssetTest", "Main.cs"))) { }
        using (PluginAssembly.Compile(Path.Combine(home, "examples", "SceneTest", "Main.cs"))) { }
        var guide = File.ReadAllText(Path.Combine(home, "MODDING.md")).ReplaceLineEndings("\n");
        var blocks = guide.Split("```csharp\n").Skip(1).Select(s => s.Split("\n```")[0]).ToArray();
        if (blocks.Length == 0) throw new InvalidDataException("Missing C# examples.");
        foreach (var block in blocks)
        {
            var code = block.Contains("public sealed class") ? block :
                "using Reflux.Api; public class Example : IMod { public void OnLoad(IModContext ctx) {\n" + block + "\n} }";
            var script = Path.Combine(temp, "Guide.cs");
            File.WriteAllText(script, code);
            using (PluginAssembly.Compile(script)) { }
        }
        Console.WriteLine($"PASS: LiveTest and {blocks.Length} C# examples in MODDING.md.");
    }

    public static void Run(string game)
    {
        static void Check(bool pass, string message)
        {
            if (!pass) throw new Exception("SDK: " + message);
        }
        var home = Path.Combine(game,"Reflux");
        var mods = Path.Combine(game,"mods");
        var dir = Starter.Create(mods, "example.sdk");
        Check(Mods.Disabled(dir) && File.Exists(Path.Combine(dir, "Mod.csproj")), "starter");
        try { Starter.Create(mods, "example.sdk"); throw new Exception("Overwrote starter"); }
        catch (IOException) { }
        var config = new Settings();
        Check(Mods.Discover(mods, config, _ => {}).Count == 0, "starter is disabled");
        var sample = Mods.Discover(mods, config, _ => {}, "example.sdk").Single();
        using (PluginAssembly.Compile(Path.Combine(dir,"Main.cs"))) { }
        Check(config.AllowCode.Length == 0, "check did not grant trust");

        List<string> log = [];
        using var plugins = new Plugins(log.Add);
        var hooks = plugins.Hooks;
        var service = hooks.Data;
        var context = new Context(sample, home, "en", log.Add)
            { Services = new(service, sample.Id), Hooks = hooks.For(sample.Id) };
        IModContext ctx = context;
        using var bridge = new UnrealBridge(home, hooks, log.Add);
        string input = Path.Combine(bridge.Folder, "data.in"), output = Path.Combine(bridge.Folder, "data.out");
        long now = Environment.TickCount64 + 500;
        void Poll() => service.Poll(bridge.Folder, now);
        void Reply(params string[] responses)
        {
            var lines = File.ReadAllLines(input);
            Check(lines.Length == responses.Length, "batch length");
            File.Delete(input);
            var body = responses.Select((r,i) => lines[i].Split('\t')[0] + (r.StartsWith('!') ? "\terror\t" : "\tok\t")
                + Convert.ToHexString(Encoding.UTF8.GetBytes(r.TrimStart('!'))));
            File.WriteAllLines(output, body.Reverse());
            Poll();
        }

        int ready=0, title=0, delayed=0, repeating=0;
        ctx.OnUnrealReady(() => ready++);
        hooks.Invoke(Events.UnrealReady, null, () => {});
        hooks.Invoke(Events.Title, true, () => {});
        ctx.OnTitleOpened(() => title++);
        ctx.OnTitleClosed(() => title--);
        Check(ctx.Game.IsReady && ctx.Game.IsTitleOpen && ready==1 && title==1, "ready and title replay");
        ctx.Timers.After(10, () => delayed++);
        using var timer = ctx.Timers.Every(100, () => repeating++);
        service.Tick(now); service.Tick(now+200);
        Check(delayed==1 && repeating==2, "timers");
        timer.Dispose();

        string? version=null, error=null;
        int width=0;
        GameObjectInfo? obj=null;
        List<bool> changes = [];
        ctx.Game.Version.Read(x => version=x);
        ctx.Game.ScreenWidth.Read(x => width=x);
        ctx.Game.Title.Inspect(x => obj=x);
        ctx.Game.Title.Read<int>("Missing", _ => throw new Exception(), e => error=e);
        using var watch = ctx.Game.VSync.Watch(changes.Add, 100);
        Poll();
        Check(File.ReadAllText(input).Contains("read\tWB_Title_C\tVersion.Text"), "version lookup");
        Reply("v1\t世界\n", "1920", "Title\nVersion\tButton_Exit\nQuit", "!missing", "true");
        Check(version=="v1\t世界\n" && width==1920 && error=="missing" && obj?.Properties.Length==2, "typed replies");
        now+=110; Poll(); Reply("true");
        now+=110; Poll(); Reply("false");
        Check(changes.SequenceEqual([true,false]), "watch deduplication");
        watch.Dispose();

        int applied=0;
        ctx.Game.Title.SetText("Version", "Demo\t✓", () => applied++);
        ctx.Game.Title.SetOpacity("Version", 0.75f, () => applied++);
        Poll(); Reply("", "");
        Check(applied==2, "widget acknowledgments");
        try { ctx.Game.Title.SetOpacity("", float.NaN); throw new Exception("Invalid opacity"); }
        catch (ArgumentOutOfRangeException) { }
        try { ctx.Game.Title.Read<string>("x\ny", _ => {}); throw new Exception("Invalid path"); }
        catch (ArgumentException) { }

        ctx.Game.Version.Read(_ => applied++, e => error=e);
        Poll(); now+=5100; Poll();
        Check(error?.Contains("timed out")==true, "timeout");
        ctx.Game.Version.Read(_ => applied++);
        ctx.Timers.After(5, () => delayed++);
        Poll();
        hooks.Remove(sample.Id);
        Reply("late response");
        hooks.Invoke(Events.Title, false, () => {});
        service.Tick(now+100);
        Check(applied==2 && delayed==1 && title==1 && !ctx.Game.IsTitleOpen, "unload cleanup");
        Check(!log.Any(x => x.Contains("ERROR")), "unexpected errors");
        Console.WriteLine("PASS: C# starter, game reads, watch, inspect, writes, timers, events, timeout and unload.");
    }
}
