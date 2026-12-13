using Microsoft.Win32;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Reflux;

static partial class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.FirstOrDefault() == "--update") return AutomaticSetup.Run(args);
        // A read-only packaging check.
        if (args is ["--verify"])
        {
            try
            {
                var window = new SetupWindow();
                var layout = (FrameworkElement)window.Content;
                layout.Measure(new Size(696, 480));
                layout.Arrange(new Rect(0, 0, 696, 480));
                layout.UpdateLayout();
                using var zip = SetupEngine.OpenPayload();
                foreach (var entry in zip.Entries)
                {
                    using var stream = entry.Open();
                    if (entry.FullName == "adapters/" + NativeRuntime.ArchiveName)
                    {
                        if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)) != NativeRuntime.Digest)
                            return 1;
                    }
                    else stream.CopyTo(Stream.Null);
                }
                return 0;
            }
            catch { return 1; }
        }
        var app = new Application();
        return app.Run(new SetupWindow());
    }
}

public partial class SetupWindow : Window
{
    enum Mode { Choose, Confirm, Busy, Installed, Removed }
    Mode mode;
    bool installed;
    string? detected;
    readonly System.Windows.Threading.DispatcherTimer delay = new() { Interval = TimeSpan.FromMilliseconds(250) };

    public SetupWindow()
    {
        InitializeComponent();
        VersionTag.Text = "v" + typeof(SetupWindow).Assembly.GetName().Version!.ToString(3) + "   •   x64";
        delay.Tick += (_,_) => { delay.Stop(); Evaluate(); };
        Loaded += async (_,_) =>
        {
            MaxHeight = SystemParameters.WorkArea.Height;
            Evaluate();
            detected = await Task.Run(SteamFolders.Detect);
            if (mode == Mode.Choose && Folder.Text.Length == 0 && detected != null) SetFolder(detected);
        };
    }

    internal void SetFolder(string path)
    {
        Folder.Text = path;
        Folder.ToolTip = path;
        Folder.CaretIndex = path.Length;
        delay.Stop();
        Evaluate();
    }

    void Changed(object sender, TextChangedEventArgs e)
    {
        if (!IsInitialized) return;
        Folder.ToolTip = Folder.Text;
        Primary.IsEnabled = false;
        Remove.Visibility = Visibility.Collapsed;
        delay.Stop();
        delay.Start();
    }

    void Choose(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "Choose the Drunken Goddess Reflux game folder" };
        if (picker.ShowDialog(this) == true) SetFolder(picker.FolderName);
    }

    string Selected => Folder.Text.Trim().Trim('"');
    void Notice(string text, bool error = false)
    {
        Message.Foreground = error ? Brushes.LightPink : Brushes.LightGray;
        Message.Text = text;
        Message.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void Evaluate()
    {
        if (mode != Mode.Choose) return;
        string path = Selected;
        string? error = null;
        installed = false;
        try
        {
            if (path != "")
            {
                if (!Path.IsPathFullyQualified(path)) throw new IOException("Choose the full path to the game folder.");
                installed = new SetupEngine(path, _ => {}).Inspect();
            }
        }
        catch (Exception ex) { error = ex.Message; }

        bool valid = path.Length > 0 && error == null;
        Source.Text = valid ? (string.Equals(path,detected,StringComparison.OrdinalIgnoreCase) ? "Found in Steam" : "Game found") : "";
        Heading.Text = installed ? "Manage PukeyModLoader" : "Install PukeyModLoader";
        Hint.Text = installed ? "The loader is installed. Repair it with this version or restore the original launcher." :
            "Close the game, then check the folder below. You can also browse to the game in your Steam library.";
        TitleLine.Text = installed ? "Your mods and settings stay in place" : "Your original launcher will be backed up";
        Details.Text = installed ? "Repair restores missing files and updates setup files. Uninstall switches Steam back to the original launcher." :
            "Setup adds the Mods menu and keeps a verified .bak copy of the launcher. Run this installer again to uninstall.";
        Primary.Content = installed ? "_Update / Repair" : "_Install";
        Secondary.Content = "_Cancel";
        Remove.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
        Primary.IsEnabled = valid;
        Browse.IsEnabled = Folder.IsEnabled = true;
        Notice(error ?? "Includes .NET 10 and UE4SS 4.0.0. The loader checks GitHub for updates on launch.", error != null);
    }

    void ConfirmRemoval(object sender, RoutedEventArgs e)
    {
        mode = Mode.Confirm;
        Heading.Text = "Uninstall PukeyModLoader?";
        Hint.Text = "Steam will use the original game launcher again.";
        TitleLine.Text = "Keep mods, settings and logs";
        Details.Text = "Setup removes its unchanged files. Your mods will stay on disk and will no longer load with the game.";
        Browse.IsEnabled = Folder.IsEnabled = false;
        Remove.Visibility = Visibility.Collapsed;
        Primary.Content = "_Uninstall";
        Secondary.Content = "_Back";
        Notice("Close the game and the loader console before continuing.");
    }

    void Dismiss(object sender, RoutedEventArgs e)
    {
        if (mode == Mode.Confirm) { mode = Mode.Choose; Evaluate(); }
        else Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (mode == Mode.Busy) e.Cancel = true;
        base.OnClosing(e);
    }

    async void Proceed(object sender, RoutedEventArgs e)
    {
        if (mode == Mode.Installed)
        {
            try { Process.Start(new ProcessStartInfo(Path.Combine(Selected,"mods")) { UseShellExecute = true }); }
            catch (Exception ex) { Notice(ex.Message,true); }
            return;
        }
        if (mode == Mode.Removed) { Close(); return; }
        if (mode == Mode.Busy) return;
        bool uninstall = mode == Mode.Confirm;
        mode = Mode.Busy;
        string path = Selected;
        delay.Stop();
        Browse.IsEnabled = Folder.IsEnabled = Primary.IsEnabled = Secondary.IsEnabled = false;
        Remove.Visibility = Visibility.Collapsed;
        Progress.Visibility = Visibility.Visible;
        Progress.Value = 0;
        Heading.Text = uninstall ? "Restoring your launcher…" : "Installing PukeyModLoader…";
        Hint.Text = "Please keep the game closed until setup finishes.";
        var report = new Progress<(string Text,int Percent)>(p =>
        {
            if (mode == Mode.Busy) { Notice(p.Text); Progress.Value = p.Percent; }
        });
        var details = new List<string>();
        try
        {
            await Task.Run(() => new SetupEngine(path, details.Add).Apply(uninstall,
                (text,n) => ((IProgress<(string,int)>)report).Report((text,n))));
            mode = uninstall ? Mode.Removed : Mode.Installed;
            Heading.Text = uninstall ? "Original launcher restored" : "Ready to play";
            Hint.Text = uninstall ? "You can launch the game normally from Steam." : "Start Drunken Goddess Reflux from your Steam library.";
            TitleLine.Text = uninstall ? "Your files are still available" : "Open Mods on the title screen";
            Details.Text = uninstall ? "Your mods and settings will be available if you install PukeyModLoader again." :
                "Select Mods or press F10. Choose Add mod and select a folder with mod.json. Only enable code you trust.";
            Primary.Content = uninstall ? "_Finish" : "Open _mods folder";
            Secondary.Content = "_Close";
            Secondary.Visibility = uninstall ? Visibility.Collapsed : Visibility.Visible;
            Primary.IsEnabled = Secondary.IsEnabled = true;
            Notice(string.Join("\n",details.Where(x => x.StartsWith("Kept ") || x.StartsWith("Could not remove")).Take(2)));
        }
        catch (Exception ex)
        {
            mode = Mode.Choose;
            Secondary.IsEnabled = true;
            Evaluate();
            Notice(ex.Message,true);
        }
        finally { Progress.Visibility = Visibility.Collapsed; }
    }
}
