using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Reflux;

internal static class Tests
{
    const string Project = Reflux.Program.Project;
    const string Shipping = Project + "-Win64-Shipping.exe";

    static string Hash(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
    static void Assert(bool ok, string reason)
    {
        if (!ok) throw new InvalidOperationException(reason);
    }

    static void MustRefuse(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException) { return; }
        throw new InvalidOperationException("Expected operation to be refused.");
    }

    static int Main(string[] args)
    {
        // Integration fixture: a short-lived console process in place of the actual game.
        if (Path.GetFileName(Environment.ProcessPath) == Shipping)
        {
            var output = Environment.GetEnvironmentVariable("REFLUX_TEST_OUTPUT")!;
            File.WriteAllText(output, JsonSerializer.Serialize(args));
            Thread.Sleep(900);
            return 0;
        }

        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Reflux.slnx"))) root = root.Parent;
        string home = root!.FullName;
        string source = Path.Combine(root.Parent!.FullName, Project + ".exe");
        if (File.Exists(source + ".bak") && FileVersionInfo.GetVersionInfo(source).ProductName == "Reflux")
            source += ".bak";
        var tmp = Directory.CreateTempSubdirectory("Reflux tests ");
        try
        {
            string game = tmp.FullName;
            UpdateTests.Run(game);
            SceneTests.Run(game);
            MenuTests.Run(game);
            ApiTests.Run(game);
            ApiTests.CheckExamples(home, game);
            ContentTests.Run(game);
            TestLogLocation(game, home);
            bool integration = args.Contains("--integration");
            bool hasAdapter = File.Exists(Path.Combine(home, "adapters", NativeRuntime.ArchiveName));
            if (integration && (!File.Exists(source) || !hasAdapter))
                throw new InvalidOperationException("Integration requires the local Steam launcher and verified UE4SS archive.");
            if (!File.Exists(source))
            {
                Console.WriteLine("SKIP: Steam launcher tests require a local game installation.");
                if (hasAdapter) TestNativeRuntime(game, home);
                return 0;
            }
            string exe = Path.Combine(game, Project + ".exe");
            string backup = exe + ".bak";
            string bin = Directory.CreateDirectory(Path.Combine(game, "Reflux", "bin")).FullName;
            string template = Path.Combine(bin, "Reflux.GameHost");
            File.Copy(Path.Combine(home, "bin", "Reflux.GameHost"), template);
            File.Copy(source, exe);
            var installer = new Installation(game, _ => { });
            string initial = Hash(exe);

            File.WriteAllText(backup, "other backup");
            MustRefuse(installer.Install);
            Assert(Hash(exe) == initial && File.ReadAllText(backup) == "other backup", "Backup collision");
            File.Delete(backup);
            installer.Install();
            Assert(Hash(backup) == initial && Hash(exe) == Hash(template), "Initial installation");
            installer.Install();
            Assert(installer.Original() == backup && Hash(backup) == initial, "Idempotent install");
            if (integration) RunFixture(game, home, exe, bin);

            File.AppendAllText(backup, "damaged");
            MustRefuse(() => installer.Original());
            MustRefuse(installer.Uninstall);
            MustRefuse(installer.Install);
            File.Copy(source, backup, true);
            File.AppendAllText(exe, "unknown");
            MustRefuse(installer.Uninstall);
            MustRefuse(installer.Install);
            File.Copy(template, exe, true);
            File.AppendAllText(template, "test update");
            installer.Install();
            Assert(Hash(exe) == Hash(template) && Hash(backup) == initial, "Upgrade");
            installer.Uninstall();
            installer.Uninstall();
            Assert(Hash(exe) == initial && !File.Exists(backup) && installer.Original() == exe, "Restore");
            Console.WriteLine("PASS: backup, install, reinstall, tamper checks, upgrade, restore.");
            if (hasAdapter) TestNativeRuntime(game, home);
            else Console.WriteLine("SKIP: UE4SS install tests require the local archive.");
            return 0;
        }
        finally
        {
            // The temporary directory was created by this process and contains only test fixtures.
            if (tmp.Parent!.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase)
                && tmp.Name.StartsWith("Reflux tests ", StringComparison.Ordinal)) tmp.Delete(true);
        }
    }

    static void TestLogLocation(string game, string home)
    {
        var root = Path.Combine(game, "CLI test");
        var dir = Directory.CreateDirectory(Path.Combine(root, "Reflux", "bin")).FullName;
        File.Copy(Path.Combine(home, "loader.example.json"), Path.Combine(root, "Reflux", "loader.json"));
        foreach (var file in Directory.EnumerateFiles(Path.Combine(home, "bin")))
            File.Copy(file, Path.Combine(dir, Path.GetFileName(file)));
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(dir, "Reflux.exe"), "--help")
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = game,
            RedirectStandardOutput = true, RedirectStandardError = true
        })!;
        Assert(process.WaitForExit(15000) && process.ExitCode == 0, "CLI help failed");
        string log = Directory.GetFiles(Path.Combine(root, "Logs"), "*.log").Single();
        Assert(File.ReadAllText(log).Contains("Pukey Modloader") &&
            !Directory.Exists(Path.Combine(root, "Reflux", "Logs")), "Expected logs at game root");
        Console.WriteLine("PASS: CLI logs beside Reflux, independent of the working directory.");
    }

    static void TestNativeRuntime(string game, string home)
    {
        var installer = new NativeRuntime(game, _ => {});
        var source = Path.Combine(home, "adapters");
        if (!Directory.Exists(source)) return;
        var adapters = Path.Combine(game, "Reflux", "adapters");
        const string scripts = "UE4SS/PukeyBridge/Scripts/";
        Directory.CreateDirectory(Path.Combine(adapters, scripts));
        foreach (var file in new[] { NativeRuntime.ArchiveName, scripts + "main.lua", scripts + "menu.lua", scripts + "data.lua",
            scripts + "ui.lua", scripts + "content.lua", scripts + "sdk.lua", scripts + "scene.lua" })
            File.Copy(Path.Combine(source, file), Path.Combine(adapters, file));
        string archive = Path.Combine(adapters, NativeRuntime.ArchiveName);
        File.AppendAllText(archive, "bad checksum");
        MustRefuse(installer.PrepareArchive);
        File.Copy(Path.Combine(source, NativeRuntime.ArchiveName), archive, true);
        installer.PrepareArchive();
        var folder = Directory.CreateDirectory(Path.Combine(game, Project, "Binaries", "Win64")).FullName;
        string proxy = Path.Combine(folder, "dwmapi.dll");
        string settings = Path.Combine(folder, "ue4ss/UE4SS-settings.ini");
        string menu = Path.Combine(folder, "ue4ss/Mods/PukeyBridge/Scripts/menu.lua");
        File.WriteAllText(proxy, "unrelated");
        MustRefuse(installer.Install);
        Assert(File.ReadAllText(proxy) == "unrelated" && !File.Exists(menu), "Runtime collision");
        File.Delete(proxy);
        installer.Install();
        File.AppendAllText(Path.Combine(adapters, scripts, "menu.lua"), "\n-- update");
        installer.Install();
        Assert(File.ReadAllText(menu).EndsWith("-- update") && File.Exists(proxy), "Adapter update");
        File.AppendAllText(settings, "\n; customized");
        installer.Uninstall();
        Assert(!File.Exists(proxy) && !File.Exists(menu) && File.Exists(settings), "Runtime cleanup");
        Console.WriteLine("PASS: UE4SS install, collision handling, bridge update, restore with custom settings.");
    }

    static void RunFixture(string game, string home, string exe, string bin)
    {
        foreach (var file in Directory.GetFiles(Path.Combine(home, "bin")))
            if (!File.Exists(Path.Combine(bin, Path.GetFileName(file))))
                File.Copy(file, Path.Combine(bin, Path.GetFileName(file)));
        File.WriteAllText(Path.Combine(game, "Reflux", "loader.json"), "{\"autoUpdate\":false}");
        var win64 = Directory.CreateDirectory(Path.Combine(game, Project, "Binaries", "Win64")).FullName;
        Directory.CreateDirectory(Path.Combine(game, Project, "Content", "Paks"));
        foreach (string name in new[] { "Reflux.Tests.exe", "Reflux.Tests.dll", "Reflux.Tests.runtimeconfig.json",
            "Reflux.Tests.deps.json", "Reflux.dll", "Reflux.Api.dll" })
            File.Copy(Path.Combine(AppContext.BaseDirectory, name), Path.Combine(win64, name.EndsWith(".exe") ? Shipping : name));
        string result = Path.Combine(game, "args.json");
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = game,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.Environment["REFLUX_TEST_OUTPUT"] = result;
        start.ArgumentList.Add("uninstall");
        start.ArgumentList.Add("-flag=two words");
        start.ArgumentList.Add("-lang=тест");
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        Assert(process.WaitForExit(25000), "Launch timeout");
        string log = process.StandardOutput.ReadToEnd();
        Console.WriteLine(log + process.StandardError.ReadToEnd());
        Assert(process.ExitCode == 0 && log.Contains("Win64-Shipping PID") && File.Exists(result), "Launch chain");
        Assert(Directory.GetFiles(Path.Combine(game, "Logs"), "*.log").Length == 1 &&
            !Directory.Exists(Path.Combine(game, "Reflux", "Logs")), "Game launch log location");
        string[] actual = JsonSerializer.Deserialize<string[]>(File.ReadAllText(result))!;
        Console.WriteLine(JsonSerializer.Serialize(actual));
        Assert(actual.TakeLast(3).SequenceEqual(start.ArgumentList) && File.Exists(exe + ".bak"), "Game arguments");
        Console.WriteLine("PASS: installed entry -> Reflux -> original .bak -> test shipping process.");
    }
}
