using System.Diagnostics;
using System.IO.Compression;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Reflux;

static class Pack
{
    [STAThread]
    static void Main(string[] args)
    {
        if (args is ["--hash", var file])
        {
            using var input = File.OpenRead(file);
            var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(input));
            File.WriteAllText(file + ".sha256", $"{hash}  {Path.GetFileName(file)}\n");
            return;
        }
        // Always use an empty publish folder, so a previous build cannot add files to the release.
        var host = Directory.CreateTempSubdirectory("PukeyPublish-");
        try
        {
            string runtime = args.Single();
            using var publish = Process.Start(new ProcessStartInfo("dotnet") {
                UseShellExecute = false,
                ArgumentList = { "publish", "Reflux/src/Host", "-c", "Release", "-r", "win-x64",
                    "--self-contained", "true", "-p:RuntimeFrameworkVersion=" + runtime,
                    "-p:DebugType=None", "-p:SatelliteResourceLanguages=en", "-o", host.FullName,
                    "--source", "https://api.nuget.org/v3/index.json" }
            })!;
            publish.WaitForExit();
            if (publish.ExitCode != 0) throw new IOException("Loader publish failed.");
            Bundle(runtime, host.FullName);
        }
        finally
        {
            if (host.Parent!.FullName.Equals(Path.TrimEndingDirectorySeparator(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase)
                && host.Name.StartsWith("PukeyPublish-",StringComparison.Ordinal) && host.LinkTarget == null) host.Delete(true);
        }
    }

    static void Bundle(string runtime, string host)
    {
        string root = Path.GetFullPath("Reflux");
        string work = Path.GetFullPath("installer/obj");
        Directory.CreateDirectory(work);
        string nuget = Environment.GetEnvironmentVariable("NUGET_PACKAGES") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        string core = Path.Combine(nuget, "microsoft.netcore.app.runtime.win-x64", runtime);
        string desktop = Path.Combine(nuget, "microsoft.windowsdesktop.app.runtime.win-x64", runtime);
        new NativeRuntime(Directory.GetCurrentDirectory(), Console.WriteLine).PrepareArchive();
        string path = Path.Combine(work, "payload.zip");
        using (var zip = ZipFile.Open(path + ".tmp-" + Environment.ProcessId, ZipArchiveMode.Create))
        {
            void Add(string source, string target, CompressionLevel level = CompressionLevel.Optimal)
            {
                zip.CreateEntryFromFile(source, target.Replace('\\','/'), level);
            }
            foreach (var file in Directory.GetFiles(host).Order(StringComparer.Ordinal))
            {
                if (Path.GetExtension(file) is ".dll" or ".exe" or ".GameHost" or ".json" or ".xml")
                    Add(file, "bin/" + Path.GetFileName(file));
            }
            foreach (var name in new[]{"loader.example.json","MODDING.md"})
                Add(Path.Combine(root,name), name);
            foreach (var name in NativeRuntime.Files.Where(n => n.EndsWith(".lua")))
            {
                var script = "adapters/UE4SS/PukeyBridge/Scripts/" + Path.GetFileName(name);
                Add(Path.Combine(root,script),script);
            }
            string adapter = "adapters/" + NativeRuntime.ArchiveName;
            Add(Path.Combine(root,adapter),adapter,CompressionLevel.NoCompression);
            foreach (string file in new[] { "SceneTest/Main.cs", "SceneTest/mod.json",
                "AssetTest/Main.cs", "AssetTest/mod.json", "GeneratedSdk/Main.cs",
                "GeneratedSdk/mod.json", "LiveTest/Main.cs", "LiveTest/mod.json", "PackTest/mod.json",
                "Session/Locales/en.json", "Session/Session.cs", "Session/mod.json",
                "Loose/" + Program.Project + "/Content/Reflux/Hello.txt" })
                Add(Path.Combine(root, "examples", file), "examples/" + file);
            Add(Path.Combine(core,"LICENSE.TXT"),"Notices/NET.txt");
            Add(Path.Combine(core,"THIRD-PARTY-NOTICES.TXT"),"Notices/NET-ThirdParty.txt");
            Add(Path.Combine(desktop,"LICENSE"),"Notices/WindowsDesktop.txt");
            Add("installer/Roslyn-LICENSE.txt","Notices/Roslyn.txt");
            using var ue = ZipFile.OpenRead(Path.Combine(root,adapter));
            using var license = ue.GetEntry("ue4ss/LICENSE")!.Open();
            using var dest = zip.CreateEntry("Notices/UE4SS.txt").Open();
            license.CopyTo(dest);
        }
        File.Move(path + ".tmp-" + Environment.ProcessId, path, true);
        Icon(Path.Combine(work,"setup.ico"));
        Console.WriteLine($"Packed {new FileInfo(path).Length / 1048576.0:F1} MiB");
    }

    static void Icon(string file)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(35,17,38)),null,new Rect(0,0,256,256),62,62);
            dc.DrawGeometry(new LinearGradientBrush(Color.FromRgb(255,138,171),Color.FromRgb(246,16,100),75), null,
                Geometry.Parse("M63,210 V51 H140 C225,51 225,166 140,166 H109 V210 Z M109,90 V128 H139 C165,128 165,90 139,90 Z"));
            dc.DrawGeometry(Brushes.White,null,Geometry.Parse("M177,154 Q179,182 205,185 Q179,189 177,214 Q173,189 149,185 Q173,182 177,154"));
        }
        var bmp = new RenderTargetBitmap(256,256,96,96,PixelFormats.Pbgra32);
        bmp.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var image = new MemoryStream();
        encoder.Save(image);
        using var w = new BinaryWriter(File.Create(file));
        w.Write(new byte[]{0,0,1,0,1,0,0,0,0,0,1,0,32,0});
        w.Write((int)image.Length); w.Write(22); w.Write(image.ToArray());
    }
}
