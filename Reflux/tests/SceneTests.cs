using System.Text;
using Reflux;
using Reflux.Api;

internal static class SceneTests
{
    [UnrealType("/Script/Engine.Pawn", "Pawn")]
    sealed class Pawn(IGameObject obj, string path) : UnrealView(obj, path) { }

    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException("Scene API: " + message);
    }

    public static void Run(string folder)
    {
        var errors = new List<string>();
        var service = new GameServices(errors.Add) { Ready = true };
        var actors = new GameServices.Scope(service, "sample.scene").Actors;
        string input = Path.Combine(folder, "data.in"), output = Path.Combine(folder, "data.out");
        long now = Environment.TickCount64 + 500;
        void Poll() => service.Poll(folder, now);
        string Reply(string op, string body = "", bool failure = false, string token = "")
        {
            Poll();
            var request = File.ReadAllLines(input).Single().Split('\t');
            File.Delete(input);
            Check(request[1] == "scene" && request[3] == op, string.Join(" ", request));
            if (token.Length > 0)
                Check(Encoding.UTF8.GetString(Convert.FromHexString(request[5])).EndsWith("\n"+token), "Instance binding");
            var value = Encoding.UTF8.GetString(Convert.FromHexString(request[4]));
            Check(value.StartsWith("sample.scene|"), "Owner missing");
            File.WriteAllText(output, request[0] + (failure ? "\terror\t" : "\tok\t") + Convert.ToHexString(Encoding.UTF8.GetBytes(body)));
            Poll();
            return value.Split('|',2)[1];
        }

        const string path = "/Script/Engine.Pawn";
        const string name = "Pawn /Game/Scene.Scene:PersistentLevel.Pawn_0";
        const string a = name + "\t11", b = name + "\t12";
        const string c = "SceneComponent /Game/Scene.Scene:PersistentLevel.Pawn_0.Root\t13";
        var find = actors.FindFirstAsync<Pawn>();
        Check(Reply("first",a) == path,"SDK type");
        var player = find.Result!;
        var view = player.AsAsync<Pawn>();
        Check(Reply("require",token:"11")==path && view.Result.UnrealTarget.ObjectName==name, "SDK view");
        var list = player.ComponentsAsync();
        Reply("components",c,token:"11");
        var root = list.Result.Single();
        Check(root.Owner==player,"Component owner");
        var transform = root.GetTransformAsync();
        Reply("transform","1.125,-2,3,4,90,6,1,1,1",token:"13");
        var t=transform.Result;
        Check(t.Location.X==1.125 && t.Rotation.Yaw==90 && t.Scale==WorldVector.One, "Transform");
        var move=player.SetTransformAsync(t);
        Check(Reply("move",token:"11")=="1.125,-2,3|4,90,6|1,1,1" && move.IsCompletedSuccessfully,"Move");
        var active=root.IsActiveAsync();
        Reply("isActive","true",token:"13");
        Check(active.Result, "Active");
        var hide=root.SetVisibleAsync(false);
        Check(Reply("visible",token:"13")=="0" && hide.IsCompletedSuccessfully,"Visibility");
        var stale=root.GetTransformAsync();
        Reply("transform","The scene object has expired",true,"13");
        Check(stale.Exception?.GetBaseException().Message.Contains("expired")==true,"Expired object");
        Check(actors.FindAsync("bad|class").IsFaulted,"Bad class");
        try { player.SetLocationAsync(new(double.NaN,0,0)); throw new Exception("Invalid vector"); }
        catch (ArgumentException) { }

        List<string> seen=[];
        using var watch = actors.Watch(path,x=>seen.Add("+"+x.FullName),x=>seen.Add("-"+x.FullName),100);
        Reply("list",a);
        now+=100; Reply("list",a);
        now+=100; Reply("list",b);
        Check(seen.SequenceEqual(["-"+name,"+"+name]), "Replacement with reused name");
        watch.Dispose();
        var spawn=actors.SpawnAsync<Pawn>(new(1,2,3));
        Check(Reply("spawn",b)==path+"|1,2,3|0,0,0", "Spawn");
        var add=spawn.Result.AddComponentAsync("/Script/Engine.SceneComponent");
        Reply("add",c,token:"12");
        var destroy=add.Result.DestroyAsync();
        Reply("destroy",token:"13");
        Check(destroy.IsCompletedSuccessfully, "Destroy");
        var pending=spawn.Result.GetTransformAsync();
        Poll();
        service.Remove("sample.scene");
        Reply("transform","1,2,3,4,5,6,1,1,1",token:"12");
        Reply("release");
        Check(pending.IsCanceled && !File.Exists(input) && errors.Count==0,"Unload cleanup");
        Console.WriteLine("PASS: actor identity, typed queries, transforms, component lifecycle, actor watches and unload.");
    }
}
