using System.Net;
using System.Net.Http;
using System.Text;
using Reflux;

internal static class UpdateTests
{
    static void Require(bool ok)
    {
        if (!ok) throw new Exception("Update check assertion failed.");
    }

    static void Refuse(Action action)
    {
        try { action(); }
        catch (Exception e) when (e is HttpRequestException or InvalidDataException) { return; }
        throw new Exception("Accepted a broken release");
    }

    internal static void Run(string game)
    {
        Require(!AutoUpdate.TryStart(game, false, [], _ => throw new Exception("Disabled update ran.")));
        string old = Path.Combine(game, "settings.json");
        File.WriteAllText(old, "{}");
        Require(Json.Read<Settings>(old).AutoUpdate);
        byte[] bytes = Encoding.ASCII.GetBytes("simulated update");
        var server = new TestRelease(bytes);
        using var http = new HttpClient(server);
        var client = new ReleaseClient(http);
        ReleaseClient.Release? Latest() => client.Latest(new Version(1,0,9)).GetAwaiter().GetResult();
        foreach (var tag in new[] { "v1.0.9","0.9.8","v1.0.10-beta","1.0","2.0.1.4","foo","02.3.4" })
        { server.Tag = tag; Require(Latest() == null); }
        server.Tag = "v1.0.10";
        server.Draft = true; Require(Latest() == null); server.Draft = false;
        server.Preview = true; Require(Latest() == null); server.Preview = false;
        server.Status = HttpStatusCode.NotFound; Require(Latest() == null);
        server.Status = HttpStatusCode.Forbidden; Refuse(() => Latest());
        Require(!AutoUpdate.Check(client, game, [], _ => {}));
        server.Status = HttpStatusCode.OK;
        server.Incomplete = true; Refuse(() => Latest()); server.Incomplete = false;
        var release = Latest()!;
        Require(release.Version == new Version(1,0,10));
        byte[] Download()
        {
            using var output = new MemoryStream();
            client.Download(release, output, _ => {}).GetAwaiter().GetResult();
            return output.ToArray();
        }
        Require(Download().SequenceEqual(bytes));
        server.OverrideChecksum = new string('f',64); Refuse(() => Download()); server.OverrideChecksum = null;
        server.RedirectOutside = true; Refuse(() => Download()); server.RedirectOutside = false;
        server.OverrideDownload = [0]; Refuse(() => Download());
        server.OverrideDownload = new byte[bytes.Length]; Refuse(() => Download());
        server.Hash = "unknown"; Refuse(() => Latest());
        Console.WriteLine("PASS: stable versions, opt-out, missing releases, rate limit, unsafe redirects, checksums and corrupted downloads.");
    }
}
