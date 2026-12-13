using Reflux;
using Reflux.Api;
using System.Text;

static class ContentTests
{
    static void Check(bool condition, string reason)
    {
        if (!condition) throw new Exception("UI/content: " + reason);
    }

    public static void Run(string game)
    {
        string home=Path.Combine(game,"Reflux"), mods=Path.Combine(game,"mods");
        var log=new List<string>();
        string sample=Starter.Create(mods,"test.ui","--ui");
        using var plugins=new Plugins(log.Add);
        using var bridge=new UnrealBridge(home,plugins.Hooks,log.Add);
        var ui=new UiBridge(bridge.Folder,plugins,log.Add);
        var manager=new ModManager(home,plugins,new(0,true),log.Add);
        manager.Toggle("test.ui",true,true);
        string[] Read()
        {
            ui.Poll();
            return File.ReadAllLines(Path.Combine(bridge.Folder,"ui.tsv"));
        }
        void Input(string data) => File.WriteAllText(Path.Combine(bridge.Folder,"ui.in"),data);
        string[] first=Read();
        string key=first[1].Split('\t')[1];
        Check(first.Length==8 && first[2].Contains("HELP_ICON.HELP_ICON"), "UI starter");
        Input($"{key}\t4\t0.3\n{key}\t5\t0\n{key}\t6\tclick");
        var updated=Read();
        Check(updated.Length==8 && updated[3].Contains("2 of 2") && updated[4].Contains("0.3")
            && updated[6].Contains("\t0\t") && updated[2].Contains("fam_serif"), "widget callbacks");
        Input($"{key}\t4\tNaN\n{key}\t5\t1\n{key}\t6\tclick");
        Check(Read().Length==10 && log.Any(l=>l.Contains("[UI]")), "bad input isolation and notification");
        plugins.Hooks.Data.Tick(Environment.TickCount64+4000);
        Check(Read().Length==8, "automatic toast removal");
        manager.Toggle("test.ui",false);
        Check(Read().Length==1 && Directory.Exists(sample),"unload cleanup");
        manager.Toggle("test.ui",true);
        Input($"{key}\t6\tclick");
        Check(Read()[3].Contains("1 of 2"),"stale input");
        manager.Toggle("test.ui",false);

        var target=new GameServices.Scope(plugins.Hooks.Data,"test").Find("BP_Board_C");
        plugins.Hooks.Data.Ready=true;
        var swap=target.SetAssetAsync("RuleIcon_Left",AssetKind.StaticMesh,"/Game/Dice");
        bridge.Poll();
        var request=File.ReadAllText(Path.Combine(bridge.Folder,"data.in")).Split('\t');
        Check(request[1]=="asset" && request[3]=="RuleIcon_Left" &&
            Encoding.UTF8.GetString(Convert.FromHexString(request[4]))=="StaticMesh|/Game/Dice.Dice|0|", "asset wire format");
        File.Delete(Path.Combine(bridge.Folder,"data.in"));
        File.WriteAllText(Path.Combine(bridge.Folder,"data.out"),request[0]+"\tok\t"+Convert.ToHexString("/Game/Old.Old"u8));
        bridge.Poll();
        Check(swap.IsCompletedSuccessfully && swap.Result=="/Game/Old.Old","previous asset reply");
        foreach(string bad in new[]{"/Game/../x","C:\\mesh","/Game/A\nB","/Game/T|X","/Game/Test.uasset.extra"})
        {
            try { GameAssets.ObjectPath(bad); throw new Exception("Invalid path accepted"); }
            catch(ArgumentException) {}
        }

        string content=Starter.Create(mods,"test.pack","--content");
        Check(!File.Exists(Path.Combine(content,"Main.cs")) &&
            Json.Read<Manifest>(Path.Combine(content,"mod.json")).Entry==null,"data-only template");
        string paks=Directory.CreateDirectory(Path.Combine(game,Reflux.Program.Project,"Content","Paks")).FullName;
        string original=Path.Combine(paks,Reflux.Program.Project+"-Windows.utoc");
        string modPak=Path.Combine(content,"Paks","Custom_P.pak");
        string toc=Path.ChangeExtension(modPak,".utoc");
        Index(original,"Chair");
        Index(toc,"Chair");
        File.WriteAllBytes(Path.ChangeExtension(modPak,".ucas"),[1]);
        string loose=Path.Combine(game,"Loose");
        Directory.CreateDirectory(Path.Combine(loose,Reflux.Program.Project));
        File.WriteAllText(Path.Combine(loose,Reflux.Program.Project,"sample.txt"),"sample");
        Pack.Create(loose,modPak);
        var mod=Mods.Discover(mods,new Settings(),log.Add,"test.pack").Single();
        Packages.Audit([mod],paks,log.Add,true);
        Check(log.Any(l=>l.Contains("Override  /Game/Props/Chair.Chair")), "mounted override");
        var deployment=new Deployment(home,paks,log.Add);
        deployment.Stage(Packages.Plan([mod],paks));
        Check(Directory.GetFiles(paks,"*",SearchOption.AllDirectories).Length==4,"staging");
        deployment.Clean();
        Check(Directory.GetFiles(paks,"*",SearchOption.AllDirectories).SequenceEqual([original]),"cleanup");
        string other=Path.Combine(game,"Different_P.utoc");
        Index(other,"chair");
        var second=new Mod(game,mod.Info with {Id="test.other"},[other]);
        try { Packages.Audit([mod,second],paks,log.Add,true); throw new Exception("Conflict not detected"); }
        catch(InvalidDataException ex) when(ex.Message.Contains("Asset conflict")) {}
        Index(other,"Table");
        Packages.Audit([mod,second],paks,log.Add,true);
        Check(log.Any(l=>l.Contains("New  /Game/Props/Table.Table")), "new object");
        Console.WriteLine("PASS: UI state, callbacks, unloading, asset requests, IoStore indexes, conflict checks and staging.");
    }

    // Directory-only fixture. No game assets are copied or cooked here.
    static void Index(string path,string asset)
    {
        using var w=new BinaryWriter(File.Create(path));
        void Str(string text) {w.Write(text.Length+1);w.Write(Encoding.ASCII.GetBytes(text+"\0"));}
        w.Write("-==--==--==--==-"u8);
        w.Write(8);
        w.Write(144);
        w.BaseStream.Position=80;
        w.Write(8);
        w.BaseStream.Position=144;
        Str("../../../"+Reflux.Program.Project+"/Content/Props/");
        w.Write(1);
        w.Write(-1);w.Write(-1);w.Write(-1);w.Write(0);
        w.Write(1);
        w.Write(0);w.Write(-1);w.Write(0);
        w.Write(1);
        Str(asset+".uasset");
    }
}
