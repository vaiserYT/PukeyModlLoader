using System;
using Reflux.Api;

public sealed class Session : IMod
{
    public sealed class Options
    {
        public bool LogSettings { get; set; } = true;
        public int ReminderMinutes { get; set; } = 0;
    }

    private IModContext ctx;
    private Options settings;
    private TimeSpan elapsed;
    private int changes;
    private int lastMinute;

    public void OnLoad(IModContext context)
    {
        ctx = context;
        settings = ctx.ReadConfig<Options>();
        ctx.Command("stats", ctx.Text("stats"), args => Stats());
    }

    public void OnGameStarted(GameSession game)
    {
        ctx.Log(ctx.Text("ready") + " / " + (game.Simulated ? ctx.Text("test") : $"PID {game.ProcessId}"));
    }

    public void OnTick(TimeSpan time)
    {
        elapsed = time;
        int minute = (int)time.TotalMinutes;
        if (settings.ReminderMinutes > 0 && minute != lastMinute && minute % settings.ReminderMinutes == 0)
            Stats();
        lastMinute = minute;
    }

    public void OnFileChanged(string path)
    {
        changes++;
        if (settings.LogSettings && path.EndsWith(".ini", StringComparison.OrdinalIgnoreCase))
            ctx.Log($"Saved/{path}");
    }

    private void Stats() => ctx.Log($"{ctx.Text("time")} {elapsed:hh\\:mm\\:ss} / {ctx.Text("changes")} {changes}");
    public void OnGameExited(int code) { Stats(); ctx.Log($"{ctx.Text("ended")} ({code})"); }
}
