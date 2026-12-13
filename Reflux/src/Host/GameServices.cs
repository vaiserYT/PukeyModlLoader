using Reflux.Api;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Reflux;

// A mod owns its callbacks, including pending replies. No UObject survives a request.
sealed class GameServices(Action<string> log)
{
    public bool Ready { get; set; }
    public bool TitleOpen { get; set; }
    int sequence;
    readonly List<Job> jobs = [];
    readonly Dictionary<int,Job> pending = [];
    readonly HashSet<string> sceneOwners = [];
    long sentAt;
    const int TimeoutMs = 5000;
    const int BatchSize = 16;

    sealed class Job(string owner, int interval, string? request, Action<string> result, Action<string>? error) : IDisposable
    {
        public readonly string Owner = owner;
        public readonly int Interval = interval;
        public readonly string? Request = request;
        public readonly Action<string> Result = result;
        public readonly Action<string>? Error = error;
        public long Due;
        public bool Cancelled;
        public Action? Cancel;
        public string? Last, LastError;
        public void Dispose() => Cancelled = true;
    }

    public void Remove(string id)
    {
        var removed = jobs.Where(j => j.Owner == id).ToArray();
        foreach (var job in removed) job.Dispose();
        jobs.RemoveAll(j => j.Cancelled);
        foreach (var job in pending.Values.Where(j => j.Owner == id)) job.Dispose();
        // Run after already dispatched spawns, before any requests from a reloaded mod.
        if (sceneOwners.Remove(id) && Ready)
        {
            var value = Convert.ToHexString(Encoding.UTF8.GetBytes(id + "|"));
            Schedule("", 0, 0, $"scene\tActor\trelease\t{value}", _ => {},
                message => log($"[{id}] Scene cleanup: {message}"));
        }
        foreach (var job in removed) job.Cancel?.Invoke();
    }

    IDisposable Schedule(string owner, int delay, int interval, string? request, Action<string> result, Action<string>? error)
    {
        if (delay < 0 || interval < 0) throw new ArgumentOutOfRangeException(nameof(delay));
        if (jobs.Count(j => j.Owner == owner && !j.Cancelled) >= 128)
            throw new InvalidOperationException("At most 128 active timers and game requests per mod.");
        var job = new Job(owner, interval, request, result, error) { Due = Environment.TickCount64 + delay };
        jobs.Add(job);
        return job;
    }

    public sealed class Scope(GameServices service, string owner) : IGame, ITimers, ISceneBridge
    {
        ActorService? actors;
        public ActorService Actors => actors ??= new(this, Find("Actor"));
        IGameObject ISceneBridge.Bind(bool component, string fullName, string token) =>
            new Target(service, owner, component ? "ActorComponent" : "Actor", fullName,
                component ? ActorService.Component : ActorService.Actor, token);
        IDisposable ISceneBridge.Watch(string path, int interval, Action<string> result, Action<string>? error) =>
            new Target(service, owner, "Actor").Send("scene", "list", path, result, error, interval);
        public bool IsReady => service.Ready;
        public bool IsTitleOpen => service.TitleOpen;
        public IGameObject Find(string className)
        {
            if (!Name(className)) throw new ArgumentException("Expected an Unreal class name.", nameof(className));
            return new Target(service, owner, className);
        }
        public async Task<IGameObject[]> InstancesAsync(string className, string classPath, bool first)
        {
            var query = Find(className);
            string names = await query.RequestAsync(first ? "first" : "all", "", classPath);
            return names.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(s => (IGameObject)new Target(service, owner, className, s, classPath)).ToArray();
        }
        public IDisposable After(int delayMs, Action callback) =>
            service.Schedule(owner, delayMs, 0, null, _ => callback(), null);
        public IDisposable Every(int intervalMs, Action callback)
        {
            if (intervalMs < 100) throw new ArgumentOutOfRangeException(nameof(intervalMs), "Minimum interval is 100 ms.");
            return service.Schedule(owner, intervalMs, intervalMs, null, _ => callback(), null);
        }
    }

    static bool Name(string name) => Regex.IsMatch(name, @"\A[A-Za-z][A-Za-z0-9_]{0,127}\z");
    sealed class Target(GameServices service, string owner, string type, string instance = "", string classPath = "", string token = "") : IGameObject
    {
        public string ObjectName => instance;
        public Task<string> RequestAsync(string operation, string path, string value)
        {
            if (!service.Ready) throw new InvalidOperationException("Wait for the Unreal adapter to connect.");
            if (operation is not ("first" or "all" or "get" or "set" or "call" or "asset" or "preview" or "scene"))
                throw new ArgumentException("Unknown SDK operation.");
            var reply = new TaskCompletionSource<string>();
            var job = (Job)Send(operation, path, value, v => reply.TrySetResult(v),
                e => reply.TrySetException(new InvalidOperationException($"{type}.{path}: {e}")));
            job.Cancel = () => reply.TrySetCanceled();
            return reply.Task;
        }
        internal IDisposable Send(string op, string path, string value, Action<string> result, Action<string>? error, int period = 0)
        {
            string[] parts = path.Split('.');
            if (path.Length > 384 || parts.Length > 12 || (path.Length != 0 && !parts.All(Name)) ||
                (op == "read" && path.Length == 0))
                throw new ArgumentException("Use a dot-separated property path such as Version.Text.", nameof(path));
            if (op == "scene")
            {
                if (path is "spawn" or "add") service.sceneOwners.Add(owner);
                value = owner + "|" + value;
            }
            if (Encoding.UTF8.GetByteCount(value) > 4096 || value.Contains('\0'))
                throw new ArgumentException("Expected at most 4096 UTF-8 bytes and no NUL characters.");
            string request = $"{op}\t{type}\t{path}\t{Convert.ToHexString(Encoding.UTF8.GetBytes(value))}";
            if (instance.Length != 0)
            {
                var key = Encoding.UTF8.GetBytes(classPath + "\n" + instance + (token == "" ? "" : "\n" + token));
                if (key.Length > 1024) throw new InvalidDataException("Object path exceeds 1024 bytes.");
                request += "\t" + Convert.ToHexString(key);
            }
            return service.Schedule(owner, 0, period, request, result, error);
        }

        static T Parse<T>(string text)
        {
            var t = typeof(T);
            if (t.IsEnum) return (T)Enum.Parse(t, text, true);
            if (t != typeof(string) && t != typeof(bool) && (!t.IsPrimitive || t == typeof(char)) && t != typeof(decimal))
                throw new InvalidCastException("Read a numeric, Boolean, enum or string value.");
            return (T)Convert.ChangeType(text, t, CultureInfo.InvariantCulture);
        }

        public IDisposable Read<T>(string path, Action<T> result, Action<string>? error = null) =>
            Send("read", path, "", text => result(Parse<T>(text)), error);
        public IDisposable Watch<T>(string path, Action<T> changed, int intervalMs = 500, Action<string>? error = null)
        {
            if (intervalMs < 100) throw new ArgumentOutOfRangeException(nameof(intervalMs), "Minimum interval is 100 ms.");
            return Send("read", path, "", text => changed(Parse<T>(text)), error, intervalMs);
        }
        public IDisposable Inspect(Action<GameObjectInfo> result, string path = "", Action<string>? error = null) =>
            Send("inspect", path, "", text =>
            {
                var lines = text.Split('\n');
                if (lines.Length != 3) throw new InvalidDataException("Invalid object description.");
                result(new(lines[0], lines[1].Split('\t', StringSplitOptions.RemoveEmptyEntries),
                    lines[2].Split('\t', StringSplitOptions.RemoveEmptyEntries)));
            }, error);
        public IDisposable SetText(string path, string text, Action? applied = null, Action<string>? error = null) =>
            Send("text", path, text, _ => applied?.Invoke(), error);
        public IDisposable SetOpacity(string path, float opacity, Action? applied = null, Action<string>? error = null)
        {
            if (!float.IsFinite(opacity) || opacity < 0 || opacity > 1) throw new ArgumentOutOfRangeException(nameof(opacity));
            return Send("opacity", path, opacity.ToString(CultureInfo.InvariantCulture), _ => applied?.Invoke(), error);
        }
    }

    void Complete(Job job, long now, string value, bool failed = false)
    {
        if (job.Cancelled) return;
        if (job.Interval == 0) job.Dispose();
        else job.Due = now + job.Interval;
        try
        {
            if (failed)
            {
                job.Last = null;
                if (job.LastError == value) return;
                job.LastError = value;
                if (job.Error != null) job.Error(value);
                else log($"[{job.Owner}] Game data: {value}");
                return;
            }
            if (job.Request != null && job.Last == value) return;
            job.LastError = null;
            job.Last = value;
            job.Result(value);
        }
        catch (Exception e)
        {
            job.Dispose();
            log($"[{job.Owner}] ERROR Callback stopped: {e.GetBaseException().Message}");
        }
    }

    public void Tick(long now)
    {
        foreach (var job in jobs.Where(j => j.Request == null && j.Due <= now).ToArray())
            Complete(job, now, "");
        jobs.RemoveAll(j => j.Cancelled);
    }

    public void Poll(string folder, long now)
    {
        string input = Path.Combine(folder, "data.in"), output = Path.Combine(folder, "data.out");
        if (pending.Count == 0 && !Ready) return;
        if (File.Exists(output))
        {
            var lines = new FileInfo(output).Length <= 1048576 ? File.ReadAllLines(output) : [];
            File.Delete(output);
            foreach (var line in lines)
            {
                var fields = line.Split('\t');
                if (fields.Length != 3 || !int.TryParse(fields[0], out int id) || !pending.Remove(id, out var job)) continue;
                try { Complete(job, now, Encoding.UTF8.GetString(Convert.FromHexString(fields[2])), fields[1] != "ok"); }
                catch (FormatException) { Complete(job, now, "Invalid data reply.", true); }
            }
        }
        if (pending.Count > 0)
        {
            if (now - sentAt < TimeoutMs) return;
            File.Delete(input);
            foreach (var job in pending.Values.ToArray()) Complete(job, now, "UE4SS request timed out.", true);
            pending.Clear();
        }

        var batch = jobs.Where(j => !j.Cancelled && j.Request != null && j.Due <= now)
            .OrderBy(j => j.Due).Take(BatchSize).ToArray();
        if (batch.Length == 0) return;
        var linesOut = batch.Select(j => $"{++sequence}\t{j.Request}").ToArray();
        File.WriteAllText(input + ".tmp", string.Join('\n', linesOut));
        File.Move(input + ".tmp", input, true);
        sentAt = now;
        for (int i = 0; i < batch.Length; i++)
            pending[sequence - batch.Length + i + 1] = batch[i];
    }
}
