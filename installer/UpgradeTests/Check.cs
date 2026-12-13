using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Reflux;

// A disposable v0.0.0 installation. The HTTP handler is linked only into tests.
// The real release installer and the updated launcher run unchanged.
internal static class Check
{
    const string Name = Reflux.Program.Project;
    const string Shipping = Name + "-Win64-Shipping.exe";
    static readonly string[] Options = ["uninstall", "-flag=two words", "-lang=тест"];
    static void Require(bool ok, string error)
    {
        if (!ok) throw new InvalidOperationException(error);
    }

    static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    static int Main(string[] args)
    {
        if (Path.GetFileName(Environment.ProcessPath) == Name + ".exe")
        {
            // The previous version should resume if setup had to roll back.
            Require(!AutoUpdate.TryStart(Directory.GetCurrentDirectory(), true, args, Console.WriteLine), "Restart loop");
            File.WriteAllText(Environment.GetEnvironmentVariable("PUKEY_TEST_RESULT")!, JsonSerializer.Serialize(args));
            return 0;
        }
        if (Path.GetFileName(Environment.ProcessPath) == Shipping)
        {
            File.WriteAllText(Environment.GetEnvironmentVariable("PUKEY_TEST_RESULT")!, JsonSerializer.Serialize(args));
            Thread.Sleep(1000);
            return 0;
        }
        if (args is ["--previous", string setup])
        {
            var version = UpdateProtocol.FileVersion(setup, "PukeyModLoader Setup");
            using var http = new HttpClient(new TestRelease(File.ReadAllBytes(setup)) { Tag = "v" + version });
            using var session = Reflux.Program.LockSession("Reflux", false);
            return AutoUpdate.Check(new ReleaseClient(http), Directory.GetCurrentDirectory(), Options, Console.WriteLine) ? 0 : 1;
        }
        string package = Path.GetFullPath("installer/obj/published/" + UpdateProtocol.Installer);
        var next = UpdateProtocol.FileVersion(package, "PukeyModLoader Setup");
        Exercise(args.Single(), package, next, conflict: true);
        Exercise(args.Single(), package, next, conflict: false);
        return 0;
    }

    static void Exercise(string fixture, string package, Version next, bool conflict)
    {
        var temp = Directory.CreateTempSubdirectory("Pukey upgrade ");
        string PathIn(string file) => Path.Combine(temp.FullName, file);
        string logs = PathIn("Logs");
        try
        {
            string bin = PathIn("Reflux/bin");
            string win64 = PathIn(Name + "/Binaries/Win64");
            string exe = PathIn(Name + ".exe");
            Directory.CreateDirectory(bin);
            Directory.CreateDirectory(win64);
            Directory.CreateDirectory(PathIn(Name + "/Content/Paks"));
            Directory.CreateDirectory(PathIn("mods/preserved.disabled"));
            File.Copy(fixture, exe);
            var original = Hash(exe);
            var receipt = new Dictionary<string,string>();
            foreach (var filename in new[] {"Reflux.exe","Reflux.dll","Reflux.deps.json","Reflux.runtimeconfig.json","Reflux.GameHost"})
            {
                var source = Path.Combine(AppContext.BaseDirectory,filename);
                var target = Path.Combine(bin, filename);
                File.Copy(source,target);
                receipt["bin/"+filename] = Hash(target);
                if (filename != "Reflux.GameHost")
                    File.Copy(source, Path.Combine(win64, filename == "Reflux.exe" ? Shipping : filename));
            }
            Json.Write(PathIn("Reflux/setup-files.json"),receipt);
            string settings = PathIn("Reflux/loader.json");
            File.WriteAllText(settings, "{\"language\":\"en\",\"allowCode\":[]}");
            string config = Hash(settings);
            new Installation(temp.FullName, Console.WriteLine).Install();
            var guide = PathIn("Reflux/MODDING.md");
            if (conflict)
            {
                File.WriteAllText(guide,"old guide");
                receipt["MODDING.md"] = Hash(guide);
                Json.Write(PathIn("Reflux/setup-files.json"),receipt);
                File.WriteAllText(guide,"personal edits");
            }
            var script = PathIn("Reflux/adapters/UE4SS/PukeyBridge/Scripts/menu.lua");
            Directory.CreateDirectory(Path.GetDirectoryName(script)!);
            Directory.CreateDirectory(PathIn("Reflux/src/Host"));
            File.WriteAllText(PathIn("Reflux/src/Host/Reflux.csproj"),"example checkout");
            File.WriteAllText(script,"-- development copy");
            var result = PathIn("args.json");
            var start = new ProcessStartInfo(Path.Combine(bin,"Reflux.exe")) {
                WorkingDirectory = temp.FullName, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, ArgumentList = {"--previous", package}
            };
            start.Environment["PUKEY_TEST_RESULT"] = result;
            using var process = Process.Start(start)!;
            Require(process.WaitForExit(60000), "Old launcher timed out");
            if (process.ExitCode != 0)
                throw new Exception("Old launcher failed: " + process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd());
            Require(SpinWait.SpinUntil(() => File.Exists(result) && !Reflux.Program.Running(), 60000), "Restart timeout");
            Require(JsonSerializer.Deserialize<string[]>(File.ReadAllText(result))!.TakeLast(Options.Length).SequenceEqual(Options),
                "Launch arguments were lost");
            Require(Hash(exe+".bak")==original && Hash(settings)==config && Directory.Exists(PathIn("mods/preserved.disabled")),
                "Update changed the backup, mods or settings");
            string text=string.Join("\n",Directory.GetFiles(logs).Select(File.ReadAllText));
            Require(File.ReadAllText(script)=="-- development copy","Overwrote Lua source");
            if (conflict)
            {
                Require(UpdateProtocol.FileVersion(exe,"Reflux")==UpdateProtocol.Version &&
                    File.ReadAllText(guide)=="personal edits" && text.Contains("Update failed."), "Rollback failed");
                Console.WriteLine("PASS: modified file preserved, prior launcher restored and resumed after failed update.");
                return;
            }
            Require(UpdateProtocol.FileVersion(exe,"Reflux")==next, "Launcher version mismatch");
            Require(File.ReadAllText(Path.Combine(win64,"ue4ss/Mods/PukeyBridge/Scripts/menu.lua")).Contains("PUKEY_VERSION"),
                "Expected the bundled bridge in the game");
            Require(text.Contains("Update complete.") && text.Contains("Resuming after update.") &&
                !text.Contains("Checking GitHub"), "Missing restart guard");
            Console.WriteLine($"PASS: automatic upgrade 0.0.0 -> {next}, verified installer, session handoff, settings, backup and launch arguments.");
        }
        catch
        {
            if (Directory.Exists(logs))
                foreach (var file in Directory.GetFiles(logs)) Console.WriteLine(File.ReadAllText(file));
            throw;
        }
        finally
        {
            if (temp.Parent!.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)
                && temp.Name.StartsWith("Pukey upgrade ",StringComparison.Ordinal) && temp.LinkTarget == null)
                temp.Delete(true);
        }
    }
}
