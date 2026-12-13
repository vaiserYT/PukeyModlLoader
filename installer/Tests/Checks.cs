using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Reflux;

internal static class Checks
{
    const string Name = Reflux.Program.Project;
    static void Require(bool ok,string reason)
    {
        if (!ok) throw new Exception(reason);
    }

    static string Hash(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
    static void Refuse(Action operation)
    {
        try { operation(); }
        catch(Exception e) when (e is IOException or InvalidDataException or InvalidOperationException)
        {
            Require(!e.Message.StartsWith("Recovery needs attention"), e.Message);
            Console.WriteLine("Expected refusal: " + e.Message);
            return;
        }
        throw new Exception("Expected refusal");
    }

    static void Render()
    {
        var window = new SetupWindow();
        window.SetFolder(@"D:\SteamLibrary\steamapps\common\" + Name);
        string? found = SteamFolders.Detect();
        if (found != null)
        {
            Console.WriteLine($"PASS: detected {found}");
            window.SetFolder(found);
        }
        var root = (FrameworkElement)window.Content;
        root.Measure(new Size(696, double.PositiveInfinity));
        var size = new Size(696, Math.Ceiling(root.DesiredSize.Height));
        Require(size.Height is > 400 and < 850, "Unexpected default window height");
        root.Arrange(new Rect(size));
        root.UpdateLayout();
        var target = new RenderTargetBitmap(696,(int)size.Height,96,96,PixelFormats.Pbgra32);
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen())
        {
            dc.DrawRectangle(window.Background,null,new Rect(size));
            dc.DrawRectangle(new VisualBrush(root),null,new Rect(size));
        }
        target.Render(v);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(target));
        using var stream = File.Create("installer/obj/preview.png");
        png.Save(stream);
        root.Width = 552;
        root.Height = 420;
        root.Measure(new Size(552,420));
        root.Arrange(new Rect(0,0,552,420));
        root.UpdateLayout();
        var primary = (FrameworkElement)window.FindName("Primary");
        double bottom = primary.TranslatePoint(new Point(0,primary.ActualHeight),root).Y;
        Require(bottom is > 350 and <= 420, $"Install button clipped at {bottom}, size {root.RenderSize}");
        Console.WriteLine("PASS: WPF layout and resources.");
    }

    static string Cli(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(exe,args){
            WorkingDirectory=Path.GetDirectoryName(exe)!, UseShellExecute=false, CreateNoWindow=true,
            RedirectStandardError=true, RedirectStandardOutput=true
        })!;
        Require(p.WaitForExit(30000),"Loader timeout");
        string text = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
        Require(p.ExitCode == 0, text);
        return text;
    }

    [STAThread]
    static void Main(string[] args)
    {
        Render();
        using var zip = SetupEngine.OpenPayload();
        Require(zip.Entries.All(e => !e.FullName.Contains("..") && !e.FullName.StartsWith("/") &&
            !e.FullName.EndsWith(".bak") && !e.FullName.EndsWith(".log") && !e.FullName.StartsWith("SDK/")), "Unexpected payload");
        string? fixture = args.FirstOrDefault();
        var temp = Directory.CreateTempSubdirectory("PukeySetup ");
        try
        {
            var library = Path.Combine(temp.FullName,"Distant library");
            var game = Path.Combine(library,"steamapps","common",Name);
            string PathIn(string name)=>Path.Combine(game,name);
            var win64 = $"{Name}/Binaries/Win64/";
            Directory.CreateDirectory(PathIn(win64));
            Directory.CreateDirectory(PathIn($"{Name}/Content/Paks"));
            Directory.CreateDirectory(Path.Combine(temp.FullName,"steamapps"));
            File.WriteAllText(Path.Combine(temp.FullName,"steamapps/libraryfolders.vdf"),
                "\"path\" \"" + library.Replace(@"\",@"\\") + "\"");
            File.WriteAllText(Path.Combine(library,"steamapps",$"appmanifest_{SteamLaunch.AppId}.acf"), $"\"installdir\" \"{Name}\"");
            Require(SteamFolders.Candidates(temp.FullName).Single()==game,"Library discovery");
            var engine = new SetupEngine(game,Console.WriteLine);
            string exe=PathIn(Name+".exe"), bak=exe+".bak";
            string proxy=PathIn(win64+"dwmapi.dll"), cli=PathIn("Reflux/bin/Reflux.exe");
            void Apply(bool remove=false)=>engine.Apply(remove,(_,_)=>{});
            File.WriteAllText(exe,"invalid");
            File.WriteAllText(PathIn(win64+Name+"-Win64-Shipping.exe"),"test fixture");
            Refuse(()=>Apply());
            Require(!File.Exists(bak) && !Directory.Exists(PathIn("Reflux")),"Invalid game mutated");
            if (fixture == null)
            {
                Console.WriteLine("SKIP: supply a local original game launcher for installation lifecycle tests.");
                return;
            }
            File.Copy(fixture,exe,true);
            string original=Hash(exe);
            File.WriteAllText(proxy,"other adapter");
            Refuse(()=>Apply());
            Require(Hash(exe)==original && File.ReadAllText(proxy)=="other adapter" && !File.Exists(cli) && !File.Exists(bak),"Conflict rollback");
            Require(!Directory.EnumerateDirectories(PathIn("Reflux"), ".setup-*").Any(), "Incomplete rollback");
            File.Delete(proxy);
            Directory.CreateDirectory(PathIn("mods/untouched.disabled"));
            File.WriteAllText(PathIn("mods/untouched.disabled/test.txt"),"keep");
            Apply();
            string installed=Hash(exe);
            Require(engine.Inspect() && File.Exists(proxy) && Hash(bak)==original && installed!=original,"Installation failed");
            Require(Cli(cli,"status").Contains("is installed"),"CLI status");
            string config = PathIn("Reflux/loader.json");
            Require(File.ReadAllText(config).Contains("\"allowCode\": []"),"Unexpected code trust");
            File.WriteAllText(config,"{\"language\":\"en\",\"allowCode\":[],\"arguments\":[\"-example\"]}");
            string settings=Hash(config);
            Cli(cli,"new sample.test --ui");
            Require(Cli(cli,"check sample.test").Contains("Checked 1 mod"),"Bundled compiler");
            string apphost=PathIn("launcher-test.exe");
            File.Copy(exe,apphost);
            string trace=PathIn("host.trace");
            Environment.SetEnvironmentVariable("DOTNET_HOST_TRACEFILE",trace);
            Environment.SetEnvironmentVariable("DOTNET_HOST_TRACE","1");
            try { Cli(apphost,"--help"); }
            finally
            {
                Environment.SetEnvironmentVariable("DOTNET_HOST_TRACE",null);
                Environment.SetEnvironmentVariable("DOTNET_HOST_TRACEFILE",null);
            }
            Require(File.ReadAllText(trace).Contains(PathIn(@"Reflux\bin\hostfxr.dll")),"Runtime resolution");
            var api=PathIn("Reflux/bin/Reflux.Api.dll");
            File.Delete(api);
            Apply();
            Require(File.Exists(api) && Hash(exe)==installed && Hash(config)==settings, "Repair");
            using (Reflux.Program.LockSession(PathIn("Reflux"),false)) Refuse(()=>Apply(true));
            File.AppendAllText(bak,"tampered");
            Refuse(()=>Apply(true));
            Require(Hash(exe)==installed, "Backup failure");
            File.Copy(fixture,bak,true);
            try
            {
                engine.Apply(true,(_,percent)=>{ if(percent==97) throw new IOException("Simulated interrupted removal"); });
                throw new Exception("Fault not triggered");
            }
            catch(IOException e) when (e.Message=="Simulated interrupted removal") {}
            Require(engine.Inspect() && File.Exists(api) && File.Exists(proxy) && Hash(exe)==installed && Hash(bak)==original,"Uninstall rollback");
            File.AppendAllText(PathIn("Reflux/MODDING.md"),"local changes");
            Apply(true);
            Require(!engine.Inspect() && !File.Exists(cli) && Hash(exe)==original && !File.Exists(bak) && !File.Exists(proxy),"Uninstall");
            Require(Hash(config)==settings && File.Exists(PathIn("mods/untouched.disabled/test.txt")) &&
                File.Exists(PathIn("Reflux/MODDING.md")) && File.Exists(PathIn("mods/sample.test.disabled/Main.cs")), "Personal data");
            Console.WriteLine("PASS: conflict rollback, installation, local runtime, UI mod compilation, repair, locks, tamper checks, rollback and uninstall.");
        }
        finally
        {
            if (temp.Parent!.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)
                && temp.Name.StartsWith("PukeySetup ",StringComparison.Ordinal) && temp.LinkTarget==null) temp.Delete(true);
        }
    }
}
