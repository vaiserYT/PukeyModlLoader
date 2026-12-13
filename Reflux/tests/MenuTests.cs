using Reflux;
using Reflux.Api;

static class MenuTests
{
    public static void Run(string game)
    {
        static void Check(bool pass) { if (!pass) throw new Exception("Mod manager assertion failed."); }
        string home = Directory.CreateDirectory(Path.Combine(game, "Reflux")).FullName;
        string mods = Directory.CreateDirectory(Path.Combine(game, "mods")).FullName;
        string fixture = Directory.CreateDirectory(Path.Combine(game, "Example")).FullName;
        var conf = Path.Combine(home, "loader.json");
        Json.Write(conf, new Settings());
        List<string> log = [];
        using var plugins = new Plugins(log.Add);
        var manager = new ModManager(home, plugins, new(0,true), log.Add);
        var hooks = manager.Hooks.For("test");
        var order = new List<string>();
        hooks.Subscribe(Events.Enable, Phase.Before, e => order.Add("before"));
        hooks.Subscribe(Events.Enable, Phase.After, e => order.Add("after"));
        Json.Write(Path.Combine(fixture, "mod.json"), new Manifest
            { Id = "sample", Name = "Sample", Version = "1.0", Entry = "Main.cs", Api = 1 });
        File.WriteAllText(Path.Combine(fixture, "Main.cs"), """
            using Reflux.Api;
            public class Example : IMod {
                public void OnLoad(IModContext ctx) {
                    ctx.Hooks.Subscribe(Events.OpenMods, Phase.After, e => ctx.Log("menu"));
                    ctx.Command("hello", "Test", a => ctx.Log("hello"));
                }
            }
            """);
        manager.Import(fixture);
        Check(Directory.Exists(Path.Combine(mods, "sample.disabled")) && !manager.Items().Single().Enabled);
        Check(Mods.Discover(mods, new Settings(), log.Add).Count == 0);
        manager.Toggle("sample", true, true);
        Check(plugins.Has("sample") && order.SequenceEqual(["before","after"]));
        plugins.Dispatch("sample.hello");
        Check(log.Last() == "[sample] hello");
        manager.Hooks.Invoke(Events.OpenMods, null, () => {});
        Check(log.Last() == "[sample] menu");
        using (hooks.Subscribe(Events.Disable, Phase.Before, e => e.Cancel()))
        {
            try { manager.Toggle("sample", false); } catch (InvalidOperationException) { }
            Check(plugins.Has("sample"));
        }
        manager.Toggle("sample", false);
        manager.Hooks.Invoke(Events.OpenMods, null, () => {});
        Check(log.Count(l => l == "[sample] menu") == 1 && !plugins.Has("sample"));
        Check(Directory.Exists(Path.Combine(mods, "sample.disabled")));
        manager.Toggle("sample", true);
        Check(plugins.Has("sample") && Directory.Exists(Path.Combine(mods, "sample")));
        manager.Remove("sample");
        Check(!plugins.Has("sample") && manager.Items().Length == 0 && Directory.Exists(fixture));
        Check(Directory.GetDirectories(Path.Combine(home,"Removed")).Length == 1);

        const string function = "/Script/Engine.PlayerController:ClientRestart";
        using var bridge = new UnrealBridge(home, manager.Hooks, log.Add);
        var menu = new NativeMenu(bridge.Folder, manager, log.Add);
        void Send(string request)
        {
            File.WriteAllText(Path.Combine(bridge.Folder, "menu.in"), request);
            menu.Poll();
        }
        string Snapshot() => File.ReadAllText(Path.Combine(bridge.Folder, "menu.tsv"));
        manager.Import(fixture);
        Send("title");
        Send("remove\tsample");
        Check(manager.Items().Length == 1);
        Send("open");
        Check(Snapshot().Contains("Disabled\tEnable\task\toff"));
        Send("enable\tsample");
        Check(!plugins.Has("sample"));
        Send("trust\tsample");
        Check(Snapshot().Contains("Enabled\tDisable\ttrusted\tactive"));
        Send("disable\tsample");
        Check(Directory.Exists(Path.Combine(mods, "sample.disabled")));
        Send("enable\tsample");
        Check(plugins.Has("sample"));
        Send("back");
        Send("remove\tsample");
        Check(plugins.Has("sample"));
        Send("open");
        Send("remove\tsample");
        Check(manager.Items().Length == 0 && !plugins.Has("sample"));
        Console.WriteLine("PASS: native menu requests, trust, snapshots, toggles, removal, closed menu guard.");
        UnrealCall? received = null;
        using (hooks.ObserveUnreal(function, Phase.After, call => received = call))
        {
            bridge.Poll();
            Check(File.ReadAllText(Path.Combine(bridge.Folder,"hooks.txt")) == function);
            File.WriteAllText(Path.Combine(bridge.Folder,"events.tsv"), $"After\t{function}\tobj\n");
            bridge.Poll();
            Check(received == new UnrealCall(function, Phase.After, "obj"));
        }
        bridge.Poll();
        Check(File.ReadAllText(Path.Combine(bridge.Folder,"hooks.txt")).Length == 0);
        string coins = Starter.Create(mods,"example.coins","--class");
        var script = Path.Combine(coins,"Main.cs");
        File.AppendAllText(script, """

            [UClass]
            public class Listener : UObject
            {
                [OnEvent(GameEvent.TitleOpened)]
                public void Title() => Context.Log("title replay");
                [OnUnreal("/Script/Engine.PlayerController:ClientRestart")]
                public void Restart(UnrealCall call) => Context.Objects.Get<MyGameManager>().AddCoins(1);
                [OnEvent(GameEvent.Unload)]
                public void Stop() => Context.Log("listener stopped");
            }
            """);
        Send("title");
        Send("open");
        Send("trust\texample.coins");
        Check(Snapshot().Contains("@button\texample.coins:MyGameManager.Claim") && Snapshot().Contains("Coins 150"));
        Check(log.Last(l => l.Contains("title replay")).StartsWith("[example.coins]"));
        Send("press\texample.coins:MyGameManager.Claim");
        Check(Snapshot().Contains("Coins 160"));
        Send("press\texample.coins:MyGameManager.AddCoins");
        Check(Snapshot().Contains("no longer available") && Snapshot().Contains("Coins 160"));
        plugins.Dispatch("set example.coins MyGameManager.Coins 21");
        plugins.Dispatch("call example.coins MyGameManager.AddCoins [20]");
        manager.Hooks.NotifyUnreal(new(function,Phase.After,"instance"));
        plugins.Dispatch("get example.coins MyGameManager.Coins");
        Check(log.Last()=="[example.coins] 42");
        Send("disable\texample.coins");
        Check(!Snapshot().Contains("@button") && !manager.Hooks.Functions.Any() && log.Any(l => l.Contains("listener stopped")));
        Send("enable\texample.coins");
        Check(Snapshot().Contains("Coins 150"));
        Send("disable\texample.coins");
        Send("back");
        Console.WriteLine("PASS: managed classes, scalar fields, calls, Unreal handlers, UMG actions, replay and unload.");
        Console.WriteLine("PASS: import, live enable/disable, suffixes, removal, hook order, veto, cleanup, simulated UE events.");
    }
}
