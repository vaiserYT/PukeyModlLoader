using System.Diagnostics;

namespace Reflux;

// Shared by the Steam entry point and the single-file setup executable.
internal static class UpdateProtocol
{
    internal const string Installer = "PukeyModLoader-Setup.exe";
    internal const string Resume = "PUKEY_RESUME_UPDATE";
    internal static readonly Version Version = new(typeof(UpdateProtocol).Assembly.GetName().Version!.ToString(3));
    internal static string Ready(Guid id) => @"Local\PukeySetupReady-" + id.ToString("N");
    internal static string Accepted(Guid id) => @"Local\PukeySetupAccepted-" + id.ToString("N");
    internal static string Folder(Guid id) => Path.Combine(Path.GetTempPath(), "PukeyUpdate-" + id.ToString("N"));

    internal static Version FileVersion(string file, string product)
    {
        var info = FileVersionInfo.GetVersionInfo(file);
        if (info.ProductName != product || info.FilePrivatePart != 0)
            throw new InvalidDataException("Unexpected update product or build number.");
        return new Version(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart);
    }
}
