using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Reflux;

static class Json
{
    internal static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.General)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true, AllowDuplicateProperties = false
    };

    public static T Read<T>(string path) where T : class
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? throw new JsonException("null"); }
        catch (JsonException ex) { throw new InvalidDataException($"{path}: {ex.Message}", ex); }
    }

    public static void Write<T>(string path, T value)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(value, Options));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }
}

record Settings
{
    public string Language { get; init; } = "en";
    public string[] AllowCode { get; init; } = [];
    public string[] Arguments { get; init; } = [];
}

record Manifest
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Version { get; init; }
    public required int Api { get; init; }
    public int Priority { get; init; }
    public string? Entry { get; init; }
    public Dictionary<string,string> Requires { get; init; } = [];
    public string[] Conflicts { get; init; } = [];
}

record Mod(string Directory, Manifest Info, string[] Packages)
{
    public string Id => Info.Id;
}

static class Mods
{
    public const string Suffix = ".disabled";
    public static bool Disabled(string dir) => dir.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase);
    public static bool IsId(string? name) => name != null &&
        Regex.IsMatch(name, @"\A[a-z][a-z0-9._-]{0,62}[a-z0-9_-]?\z") && !name.EndsWith('.') &&
        !Regex.IsMatch(name, @"^(con|prn|aux|nul|com[1-9]|lpt[1-9])(\.|$)");

    public static List<Mod> Discover(string folder, Settings settings, Action<string> log, string? checkOnly = null)
    {
        if (!Regex.IsMatch(settings.Language, @"\A[a-zA-Z0-9-]{1,24}\z") ||
            settings.AllowCode.Any(x => !IsId(x)) ||
            settings.Arguments.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Check language, mod IDs and arguments in loader.json.");
        var found = new Dictionary<string,Mod>();
        foreach (var dir in Directory.GetDirectories(folder).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (Disabled(dir) && checkOnly == null) continue;
            var path = Path.Combine(dir, "mod.json");
            if (!File.Exists(path)) { log($"Skipping {dir} (missing mod.json)"); continue; }
            var m = Json.Read<Manifest>(path);
            if (Disabled(dir) && checkOnly != m.Id) continue;
            if (!IsId(m.Id) || string.IsNullOrWhiteSpace(m.Name)) throw new InvalidDataException($"Invalid id or name in {path}");

            if (m.Api != 1 || !Version.TryParse(m.Version, out _))
                throw new InvalidDataException($"{m.Id}: requires API 1 and a numeric version such as 1.0.0");
            if (m.Entry != null)
            {
                if (!Regex.IsMatch(m.Entry, @"\A[A-Za-z0-9_-][A-Za-z0-9_.-]*\.(cs|dll)\z") ||
                    !File.Exists(Path.Combine(dir, m.Entry)))
                    throw new InvalidDataException($"{m.Id}: missing or invalid entry {m.Entry}");
                if (checkOnly != m.Id && !settings.AllowCode.Contains(m.Id))
                    { log($"[{m.Id}] Code not authorized. Use Mods to enable it."); continue; }
            }
            if (!found.TryAdd(m.Id, new(dir, m, Packages.Scan(dir))))
                throw new InvalidDataException($"Duplicate ID {m.Id}");
        }

        if (checkOnly != null && !found.ContainsKey(checkOnly))
            throw new InvalidDataException($"Mod not found: {checkOnly}");
        foreach (var mod in found.Values)
        {
            foreach (var id in mod.Info.Conflicts)
                if (found.ContainsKey(id)) throw new InvalidDataException($"{mod.Id} conflicts with {id}");
            foreach (var (id, min) in mod.Info.Requires)
                if (!found.TryGetValue(id, out var other) || !Version.TryParse(min, out var required)
                    || Version.Parse(other.Info.Version) < required)
                    throw new InvalidDataException($"{mod.Id}: requires {id} >= {min}");
        }

        var ordered = new List<Mod>();
        while (found.Count > 0)
        {
            var next = found.Values.Where(m => !m.Info.Requires.Keys.Any(found.ContainsKey))
                .OrderBy(m => m.Info.Priority).ThenBy(m => m.Id, StringComparer.Ordinal).FirstOrDefault()
                ?? throw new InvalidDataException($"Circular dependency: {string.Join(", ", found.Keys)}");
            ordered.Add(next);
            found.Remove(next.Id);
        }
        return ordered;
    }
}
