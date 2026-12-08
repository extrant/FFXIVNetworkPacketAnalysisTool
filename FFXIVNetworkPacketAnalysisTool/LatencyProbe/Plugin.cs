using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVLatencyProbe.Utils;
using FFXIVLatencyProbe.Windows;
using System.Diagnostics;

namespace FFXIVLatencyProbe;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] public static IPluginLog Log { get; private set; } = null!;
    [PluginService] public static IGameInteropProvider Hook { get; private set; } = null!;
    [PluginService] public static ISigScanner SigScanner { get; private set; } = null!;
    [PluginService] public static IFramework Framework { get; private set; } = null!;
    [PluginService] public static IObjectTable ObjectTable { get; private set; } = null!;

    private const string CommandName = "/latencyprobe";
    public Configuration Configuration { get; }
    public WindowSystem WindowSystem { get; } = new("FFXIVLatencyProbe");
    public LatencyMonitor Monitor { get; }
    private readonly LatencyWindow window;

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        if (Configuration.Migrate()) Configuration.Save();
        Monitor = new LatencyMonitor(Configuration);
        window = new LatencyWindow(this);
        WindowSystem.AddWindow(window);
        CommandManager.AddHandler(CommandName, new CommandInfo((_, _) => window.Toggle()) { HelpMessage = "打开延迟测试窗口" });
        PluginInterface.UiBuilder.Draw += Draw;
        PluginInterface.UiBuilder.OpenMainUi += window.Toggle;
        Framework.Update += Update;
    }

    private void Update(IFramework framework) => Monitor.Tick(Stopwatch.GetTimestamp());
    private void Draw() => WindowSystem.Draw();

    public void Dispose()
    {
        Framework.Update -= Update;
        PluginInterface.UiBuilder.Draw -= Draw;
        PluginInterface.UiBuilder.OpenMainUi -= window.Toggle;
        CommandManager.RemoveHandler(CommandName);
        WindowSystem.RemoveAllWindows();
        Monitor.Dispose();
    }
}
