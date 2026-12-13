using Reflux.Api;

namespace Reflux;

record Item(string Folder, Manifest Info, bool Enabled, bool Active, bool Trusted, bool Content)
{
    public string Status => Enabled != Active ? "Restart pending" : Active ? "Enabled" : "Disabled";
    public string Action => Enabled ? "Disable" : "Enable";
}

sealed class ModManager(string home, Plugins plugins, GameSession session, Action<string> log)
{
    readonly string config = Path.Combine(home, "loader.json");
    readonly string folder = Path.Combine(Directory.GetParent(home)!.FullName, "mods");
    readonly HashSet<string> changes = [];
    public bool RestartRequired => changes.Count != 0;
    public Hooks Hooks => plugins.Hooks;
    public IEnumerable<MenuAction> Actions => plugins.Actions;
    public string Press(string key) => plugins.Press(key);

    public Item[] Items()
    {
        var settings = Json.Read<Settings>(config);
        return Directory.GetDirectories(folder).Where(d => File.Exists(Path.Combine(d, "mod.json")))
            .Select(d =>
            {
                var m = Json.Read<Manifest>(Path.Combine(d, "mod.json"));
                bool trusted = m.Entry == null || settings.AllowCode.Contains(m.Id);
                return new Item(d, m, !Mods.Disabled(d) && trusted, plugins.Has(m.Id),
                    trusted, Directory.Exists(Path.Combine(d, "Paks")));
            }).OrderBy(i => i.Info.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    void Run(string name, string value, Action perform)
    {
        if (!Hooks.Invoke(name, value, perform)) throw new InvalidOperationException("Cancelled by a mod.");
        log($"{name}  {value}");
    }

    public void Toggle(string id, bool enable, bool allow = false)
    {
        var item = Items().Single(i => i.Info.Id == id);
        if (enable == item.Enabled) return;
        if (enable && !allow && !item.Trusted) throw new InvalidOperationException("Only enable code you trust.");
        Run(enable ? Events.Enable : Events.Disable, id, () =>
        {
            var before = Json.Read<Settings>(config);
            var next = enable && !item.Trusted
                ? before with { AllowCode = before.AllowCode.Union([id]).ToArray() } : before;
            string target = enable
                ? (Mods.Disabled(item.Folder) ? item.Folder[..^Mods.Suffix.Length] : item.Folder)
                : item.Folder + Mods.Suffix;
            if (Path.GetFileName(target) is "" or "." or ".." || (enable && Mods.Disabled(target)))
                throw new IOException("Invalid mod folder name.");
            if (target != item.Folder) Directory.Move(item.Folder, target);
            try
            {
                var plan = Mods.Discover(folder, next, _ => {});
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var paks = Path.Combine(home, "..", Program.Project, "Content", "Paks");
                if (enable && item.Content) Packages.Audit(plan, paks, log, false);
                foreach (string path in plan.SelectMany(m => m.Packages))
                {
                    string file = Path.GetFileName(path);
                    if (!names.Add(file) || File.Exists(Path.Combine(paks, file)))
                        throw new InvalidDataException($"Duplicate package: {file}");
                }
                var mod = plan.SingleOrDefault(m => m.Id == id);
                bool defer = item.Content || plugins.NeedsRestart(id) ||
                    (enable && mod!.Info.Requires.Keys.Any(key => !plugins.Has(key)));
                if (next != before) Json.Write(config, next);
                if (enable != item.Active && !defer)
                {
                    if (enable) plugins.Start(mod!, home, next.Language, session);
                    else plugins.Unload(id);
                }
                if (enable != plugins.Has(id) || (enable && plugins.NeedsRestart(id) && !item.Active))
                    changes.Add(id);
                else changes.Remove(id);
            }
            catch
            {
                if (target != item.Folder) Directory.Move(target, item.Folder);
                if (next != before) Json.Write(config, before);
                throw;
            }
        });
    }

    public string Import(string source)
    {
        source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
        var m = Json.Read<Manifest>(Path.Combine(source, "mod.json"));
        if (!Mods.IsId(m.Id) || m.Api != 1 || !Version.TryParse(m.Version, out _) || string.IsNullOrWhiteSpace(m.Name))
            throw new InvalidDataException("Invalid manifest. Expected a mod ID, name, numeric version and API 1.");
        if (Items().Any(i => i.Info.Id == m.Id) || plugins.Has(m.Id))
            throw new IOException($"Already installed or still active: {m.Id}");
        var target = Path.Combine(folder, m.Id + Mods.Suffix);
        if (Directory.Exists(target) || Directory.Exists(Path.Combine(folder, m.Id)) || home.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || string.Equals(source, home, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose a separate mod folder.");
        Run(Events.Import, m.Id, () =>
        {
            var before = Json.Read<Settings>(config);
            var temp = Path.Combine(home, "Import-" + Guid.NewGuid().ToString("N"));
            try
            {
                CopyTree(source, temp);
                if (m.Entry != null && (Path.GetFileName(m.Entry) != m.Entry ||
                    Path.GetExtension(m.Entry) is not (".dll" or ".cs") || !File.Exists(Path.Combine(temp, m.Entry))))
                    throw new InvalidDataException("Missing or invalid script or DLL.");
                _ = Packages.Scan(temp);
                Json.Write(config, before with {
                    AllowCode = before.AllowCode.Except([m.Id]).ToArray() });
                try { Directory.Move(temp, target); }
                catch { Json.Write(config, before); throw; }
            }
            finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
        });
        return m.Name;
    }

    static void CopyTree(string source, string dest)
    {
        if (File.GetAttributes(source).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException($"Links are not supported: {source}");
        Directory.CreateDirectory(dest);
        foreach (string file in Directory.GetFiles(source))
        {
            if (File.GetAttributes(file).HasFlag(FileAttributes.ReparsePoint))
                throw new InvalidDataException($"Links are not supported: {file}");
            File.Copy(file, Path.Combine(dest, Path.GetFileName(file)));
        }
        foreach (string dir in Directory.GetDirectories(source))
            CopyTree(dir, Path.Combine(dest, Path.GetFileName(dir)));
    }

    public void Remove(string id)
    {
        var item = Items().Single(i => i.Info.Id == id);
        Run(Events.Remove, id, () =>
        {
            string archive = Directory.CreateDirectory(Path.Combine(home, "Removed")).FullName;
            string target = Path.Combine(archive, Path.GetFileName(item.Folder) + "-" + Guid.NewGuid().ToString("N")[..8]);
            if (item.Enabled) { Toggle(id, false); item = Items().Single(i => i.Info.Id == id); }
            var settings = Json.Read<Settings>(config);
            Directory.Move(item.Folder, target);
            try
            {
                Json.Write(config, settings with { AllowCode = settings.AllowCode.Except([id]).ToArray() });
            }
            catch { Directory.Move(target, item.Folder); throw; }
            if (plugins.Has(id)) { plugins.Unload(id); changes.Add(id); }
        });
    }
}
