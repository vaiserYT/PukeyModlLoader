namespace Reflux.Api;

public interface IMod
{
    void OnLoad(IModContext context);
    void OnGameStarted(GameSession game) { }
    void OnTick(TimeSpan elapsed) { }
    void OnFileChanged(string relativePath) { }
    void OnGameExited(int exitCode) { }
    void OnUnload() { }
}

public record GameSession(int ProcessId, bool Simulated);

public interface IModContext
{
    IHooks Hooks { get; }
    IGame Game { get; }
    IModUI UI { get; }
    ITimers Timers { get; }
    IModObjects Objects { get; }
    string Id { get; }
    string GameDirectory { get; }
    string ModDirectory { get; }
    string DataDirectory { get; }
    string SavedDirectory { get; }
    string Language { get; }
    void Log(string message);
    string Text(string key);
    void Command(string name, string description, Action<string> handler);
    void AddLaunchArgument(string argument);
    T ReadConfig<T>() where T : class, new();
    void WriteConfig<T>(T config) where T : class;
}
