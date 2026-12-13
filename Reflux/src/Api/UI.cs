namespace Reflux.Api;

public enum UiAnchor { TopLeft, TopRight, BottomLeft, BottomRight, Center }

public interface IModUI
{
    /// <summary>Attach to a live UserWidget with a CanvasPanel root. Offsets are inward from a corner.</summary>
    IUiWindow Window(string title, UiAnchor anchor = UiAnchor.TopRight, int x = 152, int y = 270,
        int width = 380, string host = "WB_Title_C");
    IUiWindow Hud(UiAnchor anchor = UiAnchor.TopLeft, int x = 40, int y = 60,
        int width = 380, string host = "WB_Title_C");
    IDisposable Notify(string message, int milliseconds = 3000, string host = "WB_Title_C");
}

public interface IUiWindow : IDisposable
{
    bool Visible { get; set; }
    IUiValue<string> Text(string text);
    IUiValue<string> Button(string caption, Action click);
    IUiValue<bool> Toggle(string label, bool initial, Action<bool> changed);
    IUiValue<float> Slider(string label, float initial, float min, float max, Action<float> changed);
    IUiValue<float> Progress(string label, float fraction);
    IUiValue<string> Image(string texture, int height = 96);
}

/// <summary>Setting Value updates the display without calling the input handler.</summary>
public interface IUiValue<T>
{
    T Value { get; set; }
}
