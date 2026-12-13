using System;
using Reflux.Api;

public sealed class Main : IMod
{
    public void OnLoad(IModContext ctx)
    {
        IDisposable? opacityWatch = null;
        ctx.OnUnrealReady(() => ctx.Log("Connected"));
        ctx.OnTitleClosed(() => ctx.Log("Title closed"));
        ctx.OnModsOpened(() => ctx.Log("Mods opened"));
        ctx.OnModsClosed(() => ctx.Log("Mods closed"));
        ctx.OnTitleOpened(() =>
        {
            ctx.Log("Title opened");
            var title = ctx.Game.Title;
            title.Inspect(info => ctx.Log($"{info.FullName} / {info.Properties.Length} properties, {info.Functions.Length} functions"));
            title.Read<string>("Version.Text", version =>
            {
                ctx.Log("Version = " + version);
                title.SetText("Version", version, () => ctx.Log("Text round trip OK"));
            });
            ctx.Game.Settings.Read<int>("ResolutionSizeX", x => ctx.Log("Width = " + x));
            ctx.Game.Settings.Read<int>("ResolutionSizeY", y => ctx.Log("Height = " + y));
            ctx.Game.Settings.Read<bool>("bUseVSync", value => ctx.Log("VSync = " + value));
            ctx.Game.Settings.Inspect(info => ctx.Log("Settings object = " + info.FullName));
            opacityWatch?.Dispose();
            opacityWatch = title.Watch<float>("Version.RenderOpacity", alpha => ctx.Log("Alpha = " + alpha), 200);
            ctx.Timers.After(1200, () => title.Read<float>("Version.RenderOpacity", alpha =>
                title.SetOpacity("Version", alpha, () => ctx.Log("Opacity round trip OK"))));
        });
    }
}
