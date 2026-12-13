using Reflux.Api;
using Pukey.Game;
using System.Threading.Tasks;

public sealed class Example : IMod
{
    public void OnLoad(IModContext ctx)
    {
        ctx.OnTitleOpenedAsync(async () =>
        {
            var titles = await ctx.Game.FindAll<WB_Title_C>();
            ctx.Log($"Live title widgets = {titles.Length}");
            var title = await ctx.Game.FindFirst<WB_Title_C>();
            if (title == null) return;
            ctx.Log("Title = " + title.UnrealTarget.ObjectName);
            string previous = await title.Version.Text.Get();
            ctx.Log("Version field = " + previous);
            try
            {
                await title.Version.SetText("Pukey SDK test");
                ctx.Log("Visible label = " + await title.Version.GetText());
                var delay = new TaskCompletionSource();
                using var timer = ctx.Timers.After(22000, () => delay.TrySetResult());
                await delay.Task;
            }
            finally
            {
                await title.Version.SetText(previous);
                ctx.Log("Restored label = " + await title.Version.Text.Get());
            }
            var settings = await ctx.Game.FindFirst<BCS_GameUserSettings>();
            if (settings != null)
            {
                ctx.Log("Width = " + await settings.ResolutionSizeX.Get());
                ctx.Log("VSync field = " + await settings.bUseVSync.Get());
                ctx.Log("VSync method = " + await settings.IsVSyncEnabled());
            }
            ctx.Log("Version method = " + await title.Version.GetText());
            float original = await title.Version.GetRenderOpacity();
            try
            {
                await title.Version.RenderOpacity.Set(0.65f);
                ctx.Log("After field write = " + await title.Version.RenderOpacity.Get());
                await title.Version.SetRenderOpacity(0.85f);
                ctx.Log("After method call = " + await title.Version.GetRenderOpacity());
            }
            finally
            {
                await title.Version.SetRenderOpacity(original);
                ctx.Log("Restored opacity = " + await title.Version.GetRenderOpacity());
            }
        });
    }
}
