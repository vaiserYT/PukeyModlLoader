using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Reflux.Api;

namespace Reflux;

static class Program
{
    public const string Project = "PUKEY_GODDESS_SHOT_TRICK";
    const string Shipping = Project + "-Win64-Shipping";
    static volatile bool stop;

    [STAThread]
    static int Main(string[] args)
    {
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        Console.OutputEncoding = Encoding.UTF8;
        Console.InputEncoding = Encoding.UTF8;
        if (!Console.IsOutputRedirected && OperatingSystem.IsWindows()) Console.Title = "Pukey Modloader 0.0.1 ver  /  Drunken Goddess Reflux";
        try
        {
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "loader.json"))) root = root.Parent;
            if (root?.Parent == null) throw new FileNotFoundException("Cannot find Reflux/loader.json above the bin directory.");
            string home = root.FullName;
            string logs = Directory.CreateDirectory(Path.Combine(root.Parent.FullName, "Logs")).FullName;
            var file = Path.Combine(logs, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Environment.ProcessId}.log");
            using var stream = new StreamWriter(file, false, new UTF8Encoding(false)) { AutoFlush = true };
            var gate = new object();
            void Log(string message)
            {
                lock (gate)
                {
                    string line = $"{DateTime.Now:HH:mm:ss.fff}  {message}";
                    stream.WriteLine(line);
                    if (!Console.IsOutputRedirected)
                        Console.ForegroundColor = message.Contains("ERROR") ? ConsoleColor.Red :
                            message.StartsWith('[') ? ConsoleColor.Cyan : ConsoleColor.Gray;
                    Console.WriteLine(line);
                    if (!Console.IsOutputRedirected) Console.ResetColor();
                }
            }
            Log("Pukey Modloader 0.0.1 ver  /  Drunken Goddess Reflux  /  API 1");
            // The Steam entry point treats every argument as game input, never a CLI command.
            if (string.Equals(Path.GetFileName(Environment.ProcessPath), Project + ".exe", StringComparison.OrdinalIgnoreCase))
                args = ["run", .. args];
            try { return Execute(home, root.Parent.FullName, args, Log); }
            catch (Exception ex)
            {
                Log("ERROR " + ex.Message + (ex.InnerException == null ? "" : " " + ex.GetBaseException().Message));
                stream.WriteLine(ex);
                Console.Error.WriteLine(file);
                return 1;
            }
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }

    static FileStream LockSession(string home, bool launch)
    {
        // Steam can relaunch us while the previous bootstrap is still unwinding.
        var clock = Stopwatch.StartNew();
        while (true)
        {
            try { return File.Open(Path.Combine(home, "session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException ex) when ((ex.HResult & 0xffff) == 32)
            {
                if (!launch || clock.ElapsedMilliseconds >= 5500)
                    throw new InvalidOperationException("Pukey Modloader is already running.");
                Thread.Sleep(120);
            }
        }
    }

    static int Execute(string home, string game, string[] args, Action<string> log)
    {
        string mode = args.Length == 0 ? "run" : args[0].ToLowerInvariant();
        var paks = Path.Combine(game, Project, "Content", "Paks");
        var installation = new Installation(game, log);
        var binary = Path.Combine(game, Project, "Binaries", "Win64", Shipping + ".exe");
        if (mode == "sdk")
        {
            SdkGenerator.Run(home, args.Length == 2 ? args[1] : "", log);
            return 0;
        }
        if (mode is not ("new" or "check" or "clean" or "console" or "run" or "assets" or "pack" or "install" or "uninstall" or "status"))
        {
            log("Reflux run [game options] | install | uninstall | status | sdk capture | sdk generate | new <id> [--class|--ui|--content] | check [id] | console | clean | assets [--objects] [filter] | pack <directory> <name_P.pak>");
            return mode is "help" or "--help" or "-h" ? 0 : 2;
        }
        if (mode == "pack")
        {
            if (args.Length != 3) throw new ArgumentException("pack <directory> <name_P.pak>");
            Pack.Create(args[1], args[2]);
            log($"Created {Path.GetFullPath(args[2])}");
            return 0;
        }
        var deployment = new Deployment(home, paks, log);
        if (mode == "status") { installation.Status(); return 0; }
        if (mode == "run" && File.Exists(binary) && File.Exists(Path.Combine(home, "installation.json"))
            && SteamLaunch.HandOff(game, log)) return 0;
        using var lease = mode is "run" or "clean" or "console" or "install" or "uninstall"
            ? LockSession(home, mode == "run") : null;
        if (mode is "run" or "clean" or "install" or "uninstall")
        {
            if (mode == "run")
                for (int retry = 0; retry < 10 && Running(); retry++) Thread.Sleep(120);
            if (Running()) throw new InvalidOperationException("Close the game first.");
            deployment.Clean();
            if (mode == "clean") return 0;
            if (mode == "uninstall") { installation.Uninstall(); return 0; }
        }
        if (!File.Exists(binary) || !Directory.Exists(paks))
            throw new FileNotFoundException($"Game not found in {game}");
        log($"Game {FileVersionInfo.GetVersionInfo(binary).FileVersion}  /  {game}");
        if (mode == "assets")
        {
            string stem = Path.Combine(paks, Project + "-Windows");
            bool objects = args.ElementAtOrDefault(1) == "--objects";
            string filter = string.Join(' ', args.Skip(objects ? 2 : 1));
            var io = Assets.Io(stem + ".utoc");
            var entries = objects ? Assets.ObjectPaths(io) :
                io.Select(p => "IO   " + p).Concat(Assets.Pak(stem + ".pak").Select(p => "PAK  " + p));
            var matches = entries.Where(p => p.Contains(filter, StringComparison.OrdinalIgnoreCase))
                .Order(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var path in matches) log(path);
            log($"Matches: {matches.Count}");
            return 0;
        }

        var settings = Json.Read<Settings>(Path.Combine(home, "loader.json"));
        string modRoot = Directory.CreateDirectory(Path.Combine(game, "mods")).FullName;
        if (mode == "new")
        {
            if (args.Length != 2 && !(args.Length == 3 && args[2] is "--class" or "--ui" or "--content"))
                throw new ArgumentException("Usage: new <id> [--class|--ui|--content]");
            string template = args.Length == 3 ? args[2] : "";
            log($"Created {Starter.Create(modRoot, args[1], template)}");
            log((template == "--content" ? "Put cooked packages in Paks" : "Edit Main.cs") +
                $", run Reflux.exe check {args[1]}, then enable the mod in Mods.");
            return 0;
        }
        string? include = mode == "check" && args.Length > 1 ? args[1] : null;
        if (include != null && (args.Length != 2 || !Mods.IsId(include))) throw new ArgumentException("Usage: check [id]");
        var mods = Mods.Discover(modRoot, settings, log, include);
        var files = Packages.Plan(mods, paks);
        Packages.Audit(mods, paks, log, mode == "check");
        foreach (var m in mods) log($"[{m.Id}] {m.Info.Name} {m.Info.Version}  /  {m.Info.Entry ?? "content"}  /  package files: {m.Packages.Length}");
        if (mode is "check" or "install")
        {
            foreach (var mod in mods)
            {
                new Context(mod, home, settings.Language, log).ReadTexts();
                if (mod.Info.Entry is not string entry) continue;
                string path = Path.Combine(mod.Directory, entry);
                if (entry.EndsWith(".cs")) PluginAssembly.Compile(path).Dispose();
                else _ = System.Reflection.AssemblyName.GetAssemblyName(path);
            }
            log($"Checked {mods.Count} mod(s) without executing their code.");
            if (mode == "install")
            {
                new NativeRuntime(game, log).PrepareArchive();
                installation.Install();
            }
            return 0;
        }
        var exe = mode == "run" ? installation.Original() : "";
        using var plugins = new Plugins(log);
        plugins.Load(mods, home, settings.Language);
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            if (mode == "console") stop = true;
            else Console.WriteLine("Close the game to end this session and remove temporary packages.");
        };
        if (mode == "console")
        {
            log("Test session without the game or staged packages. Type exit to quit.");
            return Loop(plugins, null, log, home, null);
        }
        var info = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = game };
        using var bridge = new UnrealBridge(home, plugins.Hooks, log);
        info.Environment["PUKEY_HOOKS"] = bridge.Folder;
        foreach (var arg in settings.Arguments.Concat(plugins.Arguments).Concat(args.Skip(1))) info.ArgumentList.Add(arg);
        try
        {
            deployment.Stage(files);
            log("Starting game...");
            Process? started = null;
            if (!plugins.Hooks.Invoke(Events.Launch, info.ArgumentList, () =>
                started = Process.Start(info) ?? throw new IOException("Could not start the game.")))
            { log("Launch cancelled by a mod."); return 0; }
            using var bootstrap = started!;
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed < TimeSpan.FromSeconds(90))
            {
                using var process = FindGame();
                if (process != null)
                {
                    // Shipping is a grandchild. Keep its handle open so ExitCode is available after exit.
                    _ = process.SafeHandle;
                    log($"Win64-Shipping PID {process.Id}");
                    int code = Loop(plugins, process, log, home, bridge);
                    // The outer Windows launcher can remain alive briefly after Shipping exits.
                    bootstrap.WaitForExit(5000);
                    return code;
                }
                if (bootstrap.HasExited && timer.Elapsed.TotalSeconds > 12)
                    throw new IOException($"Game process not found. Launcher exit code {bootstrap.ExitCode}. Check Steam.");
                Thread.Sleep(150);
            }
            throw new TimeoutException("Timed out waiting for the game.");
        }
        finally
        {
            using var runningGame = FindGame();
            if (runningGame == null) deployment.Clean();
            else if (files.Length > 0) log("Game still running. Run clean after closing it.");
        }
    }

    static Process? FindGame()
    {
        var processes = Process.GetProcessesByName(Shipping);
        foreach (var extra in processes.Skip(1)) extra.Dispose();
        return processes.FirstOrDefault();
    }

    static bool Running()
    {
        using var game = FindGame();
        if (game != null) return true;
        var launchers = Process.GetProcessesByName(Project).Concat(Process.GetProcessesByName(Project + ".exe")).ToArray();
        bool other = launchers.Any(p => p.Id != Environment.ProcessId);
        foreach (var p in launchers) p.Dispose();
        return other;
    }

    static int Loop(Plugins plugins, Process? process, Action<string> log, string home, UnrealBridge? bridge)
    {
        using var input = new BlockingCollection<string>(128);
        var reader = new Thread(() =>
        {
            try
            {
                while (Console.ReadLine() is string line) input.Add(line);
                input.CompleteAdding();
            }
            catch (ObjectDisposedException) { }
            catch (IOException) { input.CompleteAdding(); }
        }) { IsBackground = true };
        var changes = new ConcurrentDictionary<string,byte>(StringComparer.OrdinalIgnoreCase);
        string saved = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Project, "Saved");
        using var watch = process != null && Directory.Exists(saved) ? new FileSystemWatcher(saved) : null;
        if (watch != null)
        {
            watch.IncludeSubdirectories = true;
            watch.NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName;
            void Changed(object sender, FileSystemEventArgs e)
            {
                if (e.Name != null && changes.Count < 2048) changes.TryAdd(e.Name.Replace('\\', '/'), 0);
            }
            watch.Created += Changed;
            watch.Changed += Changed;
            watch.Renamed += Changed;
            watch.Deleted += Changed;
            watch.EnableRaisingEvents = true;
        }
        var session = new GameSession(process?.Id ?? 0, process == null);
        plugins.Send(m => m.OnGameStarted(session));
        var manager = new ModManager(home, plugins, session, log);
        var menu = bridge == null ? null : new NativeMenu(bridge.Folder, manager, log);
        var ui = bridge == null ? null : new UiBridge(bridge.Folder, plugins, log);
        if (menu != null) log("Choose Mods on the title screen or press F10 there.");
        log("Type help for commands.");
        reader.Start();
        var clock = Stopwatch.StartNew();
        TimeSpan next = TimeSpan.Zero;
        while (!stop && (process == null ? !input.IsCompleted : !process.HasExited))
        {
            menu?.Poll();
            if (clock.Elapsed >= next)
            {
                var now = clock.Elapsed;
                bridge?.Poll();
                ui?.Poll();
                plugins.Hooks.Data.Tick(Environment.TickCount64);
                plugins.Send(m => m.OnTick(now));
                next = now + TimeSpan.FromMilliseconds(100);
                foreach (var path in changes.Keys)
                    if (changes.TryRemove(path, out _)) plugins.Send(m => m.OnFileChanged(path));
            }
            if (input.IsCompleted) { Thread.Sleep(20); continue; }
            if (!input.TryTake(out string? line, 20)) continue;
            if (line.Trim().Equals("exit", StringComparison.OrdinalIgnoreCase))
            {
                if (process == null) break;
                log("Close the game to end the session.");
                continue;
            }
            try { plugins.Dispatch(line); }
            catch (Exception ex) { log($"ERROR {ex}"); }
        }
        int code = process?.ExitCode ?? 0;
        plugins.Send(m => m.OnGameExited(code));
        log($"Session ended. Exit code {code}. Mod failures: {plugins.Failures}.");
        return code != 0 ? code : plugins.Failures == 0 ? 0 : 1;
    }
}
