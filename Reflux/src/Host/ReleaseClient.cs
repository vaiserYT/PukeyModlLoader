using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace Reflux;

internal sealed class ReleaseClient(HttpClient http)
{
    // Pin the numeric ID so renaming or reusing a repository name cannot change the update source.
    internal const string Api = "https://api.github.com/repositories/1494597727/releases";
    const string Setup = UpdateProtocol.Installer;
    internal sealed record Release(Version Version, long AssetId, long Size, string Hash, long ChecksumId);
    static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(4);

    internal async Task<Release?> Latest(Version current, CancellationToken cancel = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(CheckTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, Api + "/latest");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.SendAsync(request, timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound) return null; // Before the first release.
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
        var root = json.RootElement;
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean()) return null;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (tag.StartsWith('v')) tag = tag[1..];
        if (!Version.TryParse(tag, out var version) || version.Build < 0 || version.Revision >= 0 ||
            version.ToString() != tag || version <= current) return null;

        (long Id, long Size, JsonElement Info) Asset(string name, long limit)
        {
            var items = root.GetProperty("assets").EnumerateArray()
                .Where(x => x.GetProperty("name").GetString() == name).ToArray();
            if (items.Length != 1 || items[0].GetProperty("state").GetString() != "uploaded")
                throw new InvalidDataException($"Release {version} needs one uploaded {name}.");
            long id = items[0].GetProperty("id").GetInt64(), size = items[0].GetProperty("size").GetInt64();
            if (id <= 0 || size < 1 || size > limit) throw new InvalidDataException("Invalid release asset.");
            return (id, size, items[0]);
        }
        var setup = Asset(Setup, 512L * 1024 * 1024);
        var checksum = Asset(Setup + ".sha256", 512);
        string digest = setup.Info.GetProperty("digest").GetString() ?? "";
        if (!digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71 ||
            !digest[7..].All(Uri.IsHexDigit)) throw new InvalidDataException("Missing GitHub SHA-256 digest.");
        return new(version, setup.Id, setup.Size, digest[7..], checksum.Id);
    }

    async Task<HttpResponseMessage> OpenAsset(long id, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Api}/assets/{id}");
        request.Headers.Accept.ParseAdd("application/octet-stream");
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode == HttpStatusCode.Found)
        {
            var location = response.Headers.Location;
            response.Dispose();
            if (location is not { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true } ||
                location.Host is not ("release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                throw new InvalidDataException("Unexpected GitHub download location.");
            response = await http.GetAsync(location, HttpCompletionOption.ResponseHeadersRead, token);
        }
        if (response.StatusCode == HttpStatusCode.OK) return response;
        response.Dispose();
        throw new IOException($"GitHub download failed ({(int)response.StatusCode}).");
    }

    internal async Task Download(Release release, Stream output, Action<int> progress, CancellationToken cancel = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        var token = timeout.Token;
        using (var checksum = await OpenAsset(release.ChecksumId, token))
        {
            await checksum.Content.LoadIntoBufferAsync(512, token);
            var line = (await checksum.Content.ReadAsStringAsync(token)).TrimEnd('\r','\n');
            if (!line.Equals(release.Hash + "  " + Setup, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Release checksum does not match GitHub.");
        }
        using var response = await OpenAsset(release.AssetId, token);
        if (response.Content.Headers.ContentLength is long length && length != release.Size)
            throw new InvalidDataException("Unexpected setup size.");
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long total = 0;
        int last = -1;
        using var overall = CancellationTokenSource.CreateLinkedTokenSource(token);
        overall.CancelAfter(TimeSpan.FromMinutes(5));
        while (true)
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            int count = await stream.ReadAsync(buffer, overall.Token);
            if (count == 0) break;
            total += count;
            if (total > release.Size) throw new InvalidDataException("Setup exceeds declared size.");
            hash.AppendData(buffer, 0, count);
            await output.WriteAsync(buffer.AsMemory(0, count), overall.Token);
            int step = (int)(total * 10 / release.Size);
            if (step > last) { last = step; progress(step * 10); }
        }
        if (total != release.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(release.Hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Downloaded setup failed SHA-256 verification.");
    }
}
