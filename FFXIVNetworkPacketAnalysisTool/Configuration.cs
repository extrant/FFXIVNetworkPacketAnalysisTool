using Dalamud.Configuration;
using Dalamud.Plugin;
using FFXIVNetworkPacketAnalysisTool.Utils;
using System;
using System.Collections.Generic;

namespace FFXIVNetworkPacketAnalysisTool;

[Serializable]
public class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 0;
    public string GameVersion { get; set; } = "";

    public Dictionary<int, string> UpOpcodes { get; set; } = new();
    public Dictionary<int, string> DownOpcodes { get; set; } = new();

    // UI 设置 - 包分析工具
    public bool ShowSendPackets { get; set; } = true;
    public bool ShowReceivePackets { get; set; } = true;
    public bool ShowZonePackets { get; set; } = true;
    public bool ShowChatPackets { get; set; } = true;
    public bool ShowLobbyPackets { get; set; } = true;
    public bool ShowOnlyKnownOpcodes { get; set; } = false;
    public bool AutoScroll { get; set; } = true;
    public bool CaptureEnabled { get; set; } = true;
    public bool LogSendPacketNativeCallstack { get; set; } = false;
    public string LogSendPacketOpcodeFilter { get; set; } = "";

    // 界面
    public UiLanguage Language { get; set; } = UiLanguage.Auto; // Auto = 跟随 Dalamud 界面语言
    public bool CompactToolbar { get; set; } = false;           // 工具栏只显示图标
    public float ListPanelRatio { get; set; } = 0.5f;           // 包列表占分栏的比例

    // 性能设置
    public int MaxPacketsPerSession { get; set; } = 5000; // 单个会话最大包数量

    // 保存配置
    public void Save()
    {
        Plugin.PluginInterface.SavePluginConfig(this);
    }

    public void EnsureInitialized()
    {
        UpOpcodes ??= [];
        DownOpcodes ??= [];

        LogSendPacketOpcodeFilter ??= string.Empty;

        if (!Enum.IsDefined(Language))
            Language = UiLanguage.Auto;
        if (float.IsNaN(ListPanelRatio) || ListPanelRatio < 0.15f || ListPanelRatio > 0.85f)
            ListPanelRatio = 0.5f;
        if (MaxPacketsPerSession < 100)
            MaxPacketsPerSession = 100;
    }
}
