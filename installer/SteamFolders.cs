using Microsoft.Win32;
using System.Text.RegularExpressions;

namespace Reflux;

internal static class SteamFolders
{
    private static IEnumerable<string> Values(string file, string key)
    {
        if (!File.Exists(file)) return [];
        string pattern = "(?im)^\\s*\"" + key + "\"\\s*\"((?:\\\\.|[^\"\\\\])*)\"";
        return Regex.Matches(File.ReadAllText(file), pattern).Select(m => m.Groups[1].Value.Replace(@"\\", @"\"));
    }

    internal static IEnumerable<string> Candidates(string steam)
    {
        string apps = Path.Combine(steam, "steamapps");
        var libraries = new[] { steam }.Concat(Values(Path.Combine(apps,"libraryfolders.vdf"), "path"))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (string library in libraries)
        {
            if (!Path.IsPathFullyQualified(library)) continue;
            string root = Path.Combine(library, "steamapps");
            string file = Path.Combine(root, $"appmanifest_{SteamLaunch.AppId}.acf");
            string? name = Values(file,"installdir").FirstOrDefault();
            if (name is null || name is "." or ".." || name.Length == 0 || Path.GetFileName(name) != name) continue;
            yield return Path.GetFullPath(Path.Combine(root, "common", name));
        }
    }

    internal static string? Detect()
    {
        foreach (var (key,value) in new[] {
            (@"HKEY_CURRENT_USER\Software\Valve\Steam","SteamPath"),
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam","InstallPath"),
            (@"HKEY_LOCAL_MACHINE\SOFTWARE\Valve\Steam","InstallPath")
        })
        {
            try
            {
                if (Registry.GetValue(key,value,null) is not string steam) continue;
                foreach (var dir in Candidates(steam))
                    if (SetupEngine.HasGame(dir)) return dir;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException) { }
        }
        return null;
    }
}
