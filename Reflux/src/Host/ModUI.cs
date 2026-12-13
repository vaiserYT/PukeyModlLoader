using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Reflux.Api;

namespace Reflux;

sealed class ModUI(ITimers timers) : IModUI, IDisposable
{
    readonly List<WindowState> windows = [];
    bool stopped;
    internal bool Dirty { get; set; }

    static string Safe(string text)
    {
        if (text.Length > 512) throw new ArgumentException("UI text exceeds 512 characters.");
        return text.Replace('\t',' ').Replace('\n',' ').Replace('\r',' ').Replace('\0',' ');
    }

    public IUiWindow Window(string title, UiAnchor anchor, int x, int y, int width, string host)
    {
        ObjectDisposedException.ThrowIf(stopped, this);
        if (windows.Count >= 16 || !Enum.IsDefined(anchor) || x is < -8192 or > 8192 ||
            y is < -8192 or > 8192 || width is < 160 or > 1600 ||
            !Regex.IsMatch(host, @"\A[A-Za-z][A-Za-z0-9_]{0,127}\z"))
            throw new ArgumentException("Invalid window settings or more than 16 windows.");
        var w = new WindowState(this, Safe(title), anchor, x, y, width, host);
        windows.Add(w);
        Dirty = true;
        return w;
    }

    public IUiWindow Hud(UiAnchor anchor, int x, int y, int width, string host) =>
        Window("", anchor, x, y, width, host);

    public IDisposable Notify(string message, int milliseconds, string host)
    {
        if (milliseconds < 100) throw new ArgumentOutOfRangeException(nameof(milliseconds));
        var w = (WindowState)Window("", UiAnchor.BottomRight, 40, 60, 480, host);
        w.Toast = true;
        try
        {
            w.Text(message);
            timers.After(milliseconds, w.Dispose);
            return w;
        }
        catch { w.Dispose(); throw; }
    }

    interface IRow
    {
        string Serialize();
        void Input(string input);
    }

    sealed class Row<T>(WindowState window, string kind, string label, T initial, Func<T,string> encode,
        Func<string,T>? parse = null, Action<T>? handler = null, string options = "") : IUiValue<T>, IRow
    {
        T value = initial;
        string serialized = encode(initial);
        public T Value
        {
            get => value;
            set
            {
                ObjectDisposedException.ThrowIf(window.Disposed, window);
                string v = encode(value);
                if (v == serialized) return;
                this.value = value;
                serialized = v;
                window.Refresh();
            }
        }
        public string Serialize() => string.Join('\t', kind, label, serialized, options);
        public void Input(string input)
        {
            if (handler == null) return;
            if (parse != null) Value = parse(input);
            else if (input != "click") return;
            handler(value);
        }
    }

    sealed class WindowState(ModUI ui, string title, UiAnchor anchor, int x, int y, int width, string host) : IUiWindow
    {
        readonly List<IRow> rows = [];
        bool visible = true;
        string key = Guid.NewGuid().ToString("N");
        public bool Disposed { get; private set; }
        public bool Toast { get; set; }
        public void Refresh() => ui.Dirty = true;
        public bool Visible
        {
            get => visible && !Disposed;
            set
            {
                ObjectDisposedException.ThrowIf(Disposed, this);
                if (visible == value) return;
                visible = value;
                key = Guid.NewGuid().ToString("N");
                Refresh();
            }
        }

        IUiValue<T> Add<T>(Row<T> row)
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            if (rows.Count >= 32) throw new InvalidOperationException("At most 32 controls per window.");
            rows.Add(row);
            Refresh();
            return row;
        }
        public IUiValue<string> Text(string text) => Add<string>(new(this, "text", "", text, Safe));
        public IUiValue<string> Button(string caption, Action click) =>
            Add<string>(new(this, "button", "", caption, Safe, null, _ => click()));
        public IUiValue<bool> Toggle(string label, bool initial, Action<bool> changed) =>
            Add<bool>(new(this, "toggle", Safe(label), initial, b => b ? "1" : "0",
                s => s switch { "1" => true, "0" => false, _ => throw new FormatException("Bad toggle.") }, changed));
        static string Number(float value, float min, float max) =>
            float.IsFinite(value) && value >= min && value <= max
                ? value.ToString("R", CultureInfo.InvariantCulture) : throw new ArgumentOutOfRangeException(nameof(value));
        public IUiValue<float> Slider(string label, float initial, float min, float max, Action<float> changed)
        {
            if (!float.IsFinite(max - min) || min >= max) throw new ArgumentException("Invalid slider range.");
            return Add<float>(new(this, "slider", Safe(label), initial, v => Number(v,min,max),
                s => float.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture), changed,
                FormattableString.Invariant($"{min:R}\t{max:R}")));
        }
        public IUiValue<float> Progress(string label, float fraction) =>
            Add<float>(new(this, "progress", Safe(label), fraction, v => Number(v,0,1)));
        public IUiValue<string> Image(string texture, int height)
        {
            if (height is < 16 or > 1024) throw new ArgumentOutOfRangeException(nameof(height));
            return Add<string>(new(this, "image", "", texture, GameAssets.ObjectPath, options: height.ToString()));
        }
        internal void Append(StringBuilder output, Dictionary<string,int> toastOffsets)
        {
            if (!Visible) return;
            int offset = Toast ? toastOffsets.GetValueOrDefault(host) : 0;
            if (Toast) toastOffsets[host] = offset + 74;
            output.AppendLine(string.Join('\t', "window", key, host, anchor, x, y + offset, width, title));
            foreach (var row in rows) output.AppendLine(row.Serialize());
        }
        internal bool Dispatch(string id, int index, string input)
        {
            if (id != key || !Visible || index < 1 || index > rows.Count) return false;
            rows[index - 1].Input(input);
            return true;
        }
        public void Dispose()
        {
            if (Disposed) return;
            ui.windows.Remove(this);
            Disposed = true;
            rows.Clear();
            Refresh();
        }
    }

    public void Append(StringBuilder output, Dictionary<string,int> toastOffsets)
    {
        foreach (var window in windows) window.Append(output, toastOffsets);
    }
    public bool Dispatch(string id, int index, string input)
    {
        foreach (var window in windows)
            if (window.Dispatch(id, index, input)) return true;
        return false;
    }
    public void Dispose()
    {
        stopped = true;
        foreach (var w in windows.ToArray()) w.Dispose();
    }
}

sealed class UiBridge(string folder, Plugins plugins, Action<string> log)
{
    readonly string input = Path.Combine(folder, "ui.in"), output = Path.Combine(folder, "ui.tsv");
    ModUI[] previous = [];
    long version;
    public void Poll()
    {
        try
        {
            var clients = plugins.Displays.ToArray();
            if (File.Exists(input))
            {
                var lines = new FileInfo(input).Length <= 16384 ? File.ReadAllLines(input) : [];
                File.Delete(input);
                foreach (string line in lines.Take(128))
                {
                    var p = line.Split('\t');
                    if (p.Length != 3 || !int.TryParse(p[1], out int index)) continue;
                    foreach (var client in clients)
                    {
                        try { if (client.Dispatch(p[0], index, p[2])) break; }
                        catch (Exception ex) { log($"[UI] {ex.GetBaseException().Message}"); break; }
                    }
                }
            }
            if (clients.SequenceEqual(previous) && !clients.Any(c => c.Dirty)) return;
            var body = new StringBuilder().AppendLine((++version).ToString());
            var toastOffsets = new Dictionary<string,int>();
            foreach (var client in clients) client.Append(body, toastOffsets);
            File.WriteAllText(output + ".tmp", body.ToString());
            File.Move(output + ".tmp", output, true);
            foreach (var client in clients) client.Dirty = false;
            previous = clients;
        }
        catch (IOException ex) { log($"[UI] {ex.Message}"); }
    }
}
