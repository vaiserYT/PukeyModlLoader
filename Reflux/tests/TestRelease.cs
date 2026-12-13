using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using Reflux;

internal sealed class TestRelease(byte[] bytes) : HttpMessageHandler
{
    internal string Tag = "v1.1.0";
    internal bool Draft { get; set; }
    internal bool Preview { get; set; }
    internal bool Incomplete { get; set; }
    internal bool RedirectOutside { get; set; }
    internal HttpStatusCode Status = HttpStatusCode.OK;
    internal string Hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
    internal string? OverrideChecksum { get; set; }
    internal byte[]? OverrideDownload { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        const string setup = UpdateProtocol.Installer;
        var response = new HttpResponseMessage(Status);
        if (Status != HttpStatusCode.OK) return Task.FromResult(response);
        switch (request.RequestUri!.AbsoluteUri)
        {
            case ReleaseClient.Api + "/latest":
                var assets = new List<object> {
                    new {name=setup, state="uploaded", id=1, size=bytes.Length, digest="sha256:" + Hash}
                };
                if (!Incomplete) assets.Add(new {name=setup+".sha256", state="uploaded", id=2, size=96});
                response.Content = new StringContent(JsonSerializer.Serialize(new {
                    tag_name=Tag, draft=Draft, prerelease=Preview, assets
                }));
                break;
            case ReleaseClient.Api + "/assets/2":
                response.Content = new StringContent($"{OverrideChecksum ?? Hash}  {setup}\n");
                break;
            case ReleaseClient.Api + "/assets/1":
                response.StatusCode = HttpStatusCode.Found;
                response.Headers.Location = new Uri(RedirectOutside ? "https://example.org/untrusted" :
                    "https://release-assets.githubusercontent.com/test");
                break;
            case "https://release-assets.githubusercontent.com/test":
                response.Content = new ByteArrayContent(OverrideDownload ?? bytes);
                break;
            default: throw new Exception("Unexpected request " + request.RequestUri);
        }
        return Task.FromResult(response);
    }
}
