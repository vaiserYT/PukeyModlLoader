using System.Runtime.InteropServices;

namespace Reflux;

internal static class SteamLaunch
{
    internal const uint AppId = 4150720;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    delegate bool RestartAppIfNecessary(uint appId);

    // Ask the copy of Steamworks shipped with the game *before* loading mods,
    // taking the session lock, staging packages or starting the UE bootstrap.
    internal static bool HandOff(string game, Action<string> log)
    {
        string root = Path.Combine(game, "Engine", "Binaries", "ThirdParty", "Steamworks");
        if (!Directory.Exists(root)) return false; // portable test fixture
        string dll = Directory.GetDirectories(root, "Steamv*")
            .Select(d => Path.Combine(d, "Win64", "steam_api64.dll"))
            .OrderDescending(StringComparer.OrdinalIgnoreCase).FirstOrDefault(File.Exists)
            ?? throw new FileNotFoundException("Steamworks is missing. Verify the game files in Steam.");
        nint library = NativeLibrary.Load(dll);
        try
        {
            var restart = Marshal.GetDelegateForFunctionPointer<RestartAppIfNecessary>(
                NativeLibrary.GetExport(library, "SteamAPI_RestartAppIfNecessary"));
            bool requested = restart(AppId);
            log(requested ? "Launch handed to Steam. No game process started here."
                          : "Steam launch check complete.");
            return requested;
        }
        finally { NativeLibrary.Free(library); }
    }
}
