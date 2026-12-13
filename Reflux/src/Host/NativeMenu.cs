using System.Text;
using Reflux.Api;

namespace Reflux;

// The UI is part of WB_Title. Only trusted loader actions cross this boundary.
// Commands contain a loader operation and a mod ID or registered button key.
sealed class NativeMenu(string folder, ModManager manager, Action<string> log)
{
    readonly string command = Path.Combine(folder, "menu.in");
    readonly string state = Path.Combine(folder, "menu.tsv");
    int revision;
    bool open;

    public void Poll()
    {
        if (!File.Exists(command)) return;
        try
        {
            if (new FileInfo(command).Length > 512) { File.Delete(command); return; }
            var parts = File.ReadAllText(command).Trim().Split('\t', 2);
            File.Delete(command);
            string op = parts[0], id = parts.Length > 1 ? parts[1] : "";
            if (op == "title" || op == "leave")
            {
                Close();
                manager.Hooks.Invoke(Events.Title, op == "title", () => log($"[UMG] {op}"));
                return;
            }
            string note = "";
            switch (op)
            {
                case "open":
                    if (!manager.Hooks.Invoke(Events.OpenMods, null, () => open = true)) return;
                    log("[UMG] Mods opened.");
                    break;
                case "back": Close(); return;
                case "refresh" when open: break;
                case "press" when open:
                    note = manager.Press(id);
                    break;
                case "add" when open:
                    var picker = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder containing mod.json" };
                    if (picker.ShowDialog() == true) note = $"Added {manager.Import(picker.FolderName)}. Enable it when ready.";
                    break;
                case "enable" or "trust" or "disable" when open && Mods.IsId(id):
                    manager.Toggle(id, op != "disable", op == "trust");
                    break;
                case "remove" when open && Mods.IsId(id):
                    manager.Remove(id);
                    note = "Moved to Reflux/Removed. Your settings were kept.";
                    break;
                default: return;
            }
            Publish(note);
        }
        catch (Exception ex)
        {
            log($"[UMG] ERROR {ex.Message}");
            try { if (open) Publish(ex.Message, true); }
            catch (IOException e) { log($"[UMG] {e.Message}"); }
        }
    }

    void Close()
    {
        if (!open) return;
        open = false;
        manager.Hooks.Invoke(Events.CloseMods, null, () => { });
    }

    static string Safe(string s) => s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ').Replace('\0', ' ');

    void Publish(string message, bool error = false)
    {
        var rows = new StringBuilder();
        if (message.Length == 0)
            message = manager.RestartRequired ? "Restart the game to apply pending changes." :
                "Scripts switch immediately. Game packages apply on restart.";
        rows.Append(++revision).Append('\t').AppendLine(Safe(message));
        try
        {
            foreach (var item in manager.Items())
                rows.AppendLine(string.Join('\t', item.Info.Id, Safe(item.Info.Name), Safe(item.Info.Version),
                    item.Status, item.Action, item.Trusted ? "trusted" : "ask", item.Active ? "active" : "off"));
            foreach (var action in manager.Actions)
            {
                try
                {
                    rows.AppendLine(string.Join('\t', "@button", Safe(action.Key), Safe(action.Name),
                        Safe(action.Label), Safe(action.State())));
                }
                catch (Exception ex) { log($"[UMG] ERROR {action.Key}: {ex.GetBaseException().Message}"); }
            }
        }
        catch when (error) { }
        File.WriteAllText(state + ".tmp", rows.ToString());
        File.Move(state + ".tmp", state, true);
    }
}
