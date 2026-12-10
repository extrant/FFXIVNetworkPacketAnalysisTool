using Dalamud.Game;
using Dalamud.Game.ClientState.Objects;
using Dalamud.Game.Command;
using Dalamud.Interface.Windowing;
using Dalamud.IoC;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.InstanceContent;
using FFXIVClientStructs.FFXIV.Client.Network;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVNetworkPacketAnalysisTool.Utils;
using FFXIVNetworkPacketAnalysisTool.Windows;
using System;
using System.ComponentModel;
using System.IO;

namespace FFXIVNetworkPacketAnalysisTool;

public sealed class Plugin : IDalamudPlugin
{
    [PluginService] internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;
    [PluginService] internal static ITextureProvider TextureProvider { get; private set; } = null!;
    [PluginService] internal static ICommandManager CommandManager { get; private set; } = null!;
    [PluginService] public static IPluginLog Log { get; private set; } = null!;
    [PluginService] public static IDataManager DataManager { get; private set; } = null!;
    [PluginService] public static IObjectTable ObjectTable { get; private set; } = null!;
    [PluginService] public static ITargetManager TargetManager { get; private set; } = null!;
    [PluginService] public static IClientState ClientState { get; private set; } = null!;
    [PluginService] public static ISigScanner SigScanner { get; private set; } = null!;
    [PluginService] public static IGameInteropProvider Hook { get; private set; } = null!;
    [PluginService] public static ICondition Condition { get; private set; } = null!;
    [PluginService] public static IGameGui GameGui { get; private set; } = null!;
    [PluginService] public static IChatGui ChatGui { get; private set; } = null!;
    [PluginService] public static IAddonLifecycle AddonLifecycle { get; private set; } = null!;
    [PluginService] public static IFramework Framework { get; private set; } = null!;
    [PluginService] public static IKeyState KeyState { get; private set; } = null!;
    private const string CommandName = "/FFNPAT";



    public Configuration Configuration { get; init; }

    public readonly WindowSystem WindowSystem = new("FFXIVNetworkPacketAnalysisTool");
    private ConfigWindow ConfigWindow { get; init; }
    internal MainWindow MainWindow { get; init; }
    internal Mcp.McpService? Mcp { get; private set; }

    private OnlineOpcode onlineOpcode;
    public static Lumina.GameData LuminaGameData => DataManager.GameData;
    public NetRe MyNetRe { get; private set; } = null!;

    public static string IDAToDalamud(string str) => str.Replace("?", "??");

    public Plugin()
    {
        Configuration = PluginInterface.GetPluginConfig() as Configuration ?? new Configuration();
        Configuration.EnsureInitialized();

        // 界面语言要在创建窗口之前确定（窗口标题会用到）。
        Loc.Apply(Configuration.Language);
        PluginInterface.LanguageChanged += OnDalamudLanguageChanged;

        // you might normally want to embed resources and load them from the manifest stream
        var goatImagePath = Path.Combine(PluginInterface.AssemblyLocation.Directory?.FullName!, "background.png");


        ConfigWindow = new ConfigWindow(this);
        MainWindow = new MainWindow(this, goatImagePath);
        //ESP = new ESP(this, MainWindow);

        WindowSystem.AddWindow(ConfigWindow);
        WindowSystem.AddWindow(MainWindow);

        CommandManager.AddHandler(CommandName, new CommandInfo(OnCommand)
        {
            HelpMessage = Loc.T("command.help")
        });

        PluginInterface.UiBuilder.Draw += DrawUI;

        PluginInterface.UiBuilder.OpenConfigUi += ToggleConfigUI;

        PluginInterface.UiBuilder.OpenMainUi += ToggleMainUI;

        try
        {
            onlineOpcode = new OnlineOpcode(this);

            onlineOpcode.Run();

            MyNetRe = new NetRe(Configuration);

            Mcp = new Mcp.McpService(this);
        }
        catch
        {
            // 构造失败时 Dalamud 不会调用 Dispose，这里自己清理已经注册的窗口、命令和事件。
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        PluginInterface.LanguageChanged -= OnDalamudLanguageChanged;
        PluginInterface.UiBuilder.Draw -= DrawUI;
        PluginInterface.UiBuilder.OpenConfigUi -= ToggleConfigUI;
        PluginInterface.UiBuilder.OpenMainUi -= ToggleMainUI;

        Mcp?.Dispose();
        Mcp = null;

        WindowSystem.RemoveAllWindows();

        ConfigWindow.Dispose();
        MainWindow.Dispose();
        MyNetRe?.Dispose();
        CommandManager.RemoveHandler(CommandName);
    }

    private void OnCommand(string command, string args)
    {
        ToggleMainUI();
    }

    private void OnDalamudLanguageChanged(string langCode) => Loc.OnHostLanguageChanged();

    private void DrawUI() => WindowSystem.Draw();

    public void ToggleConfigUI() => ConfigWindow.Toggle();
    public void ToggleMainUI() => MainWindow.Toggle();

}
