using Dalamud.Configuration;
using Dalamud.Plugin;
using FFXIVNetworkPacketAnalysisTool.Utils;
using System;
using System.Collections.Generic;

namespace FFXIVNetworkPacketAnalysisTool;

/// <summary>保存的过滤方案：过滤栏当时的全部条件加一个名字。</summary>
[Serializable]
public class FilterPreset
{
    public string Name { get; set; } = "";
    public string Filter { get; set; } = "";
    public string ActorControlFilter { get; set; } = "";
    public bool ShowSend { get; set; } = true;
    public bool ShowReceive { get; set; } = true;
    public bool ShowZone { get; set; } = true;
    public bool ShowChat { get; set; } = true;
    public bool ShowLobby { get; set; } = true;
    public bool KnownOnly { get; set; } = false;

    public PacketFilterSpec ToSpec() =>
        new PacketFilterSpec(Filter ?? "", ActorControlFilter ?? "", ShowSend, ShowReceive, ShowZone, ShowChat, ShowLobby, KnownOnly)
            .Normalized();

    public static FilterPreset FromSpec(string name, PacketFilterSpec spec) => new()
    {
        Name = name,
        Filter = spec.Text,
        ActorControlFilter = spec.ActorControl,
        ShowSend = spec.Send,
        ShowReceive = spec.Receive,
        ShowZone = spec.Zone,
        ShowChat = spec.Chat,
        ShowLobby = spec.Lobby,
        KnownOnly = spec.KnownOnly,
    };
}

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

    // 过滤：上次的过滤框内容（重启后保留）和保存的过滤方案
    public string FilterText { get; set; } = "";
    public string ActorControlFilterText { get; set; } = "";
    public List<FilterPreset> FilterPresets { get; set; } = new();
    public bool FilterPresetsSeeded { get; set; } = false; // 是否已添加过内置示例方案

    // 界面
    public UiLanguage Language { get; set; } = UiLanguage.Auto; // Auto = 跟随 Dalamud 界面语言
    public bool CompactToolbar { get; set; } = false;           // 工具栏只显示图标
    public float ListPanelRatio { get; set; } = 0.5f;           // 包列表占分栏的比例

    // MCP（默认关闭）
    public bool McpEnabled { get; set; } = false;
    public int McpPort { get; set; } = 18778;     // 只监听 127.0.0.1；DalamudMCP 默认用 18777
    public string McpToken { get; set; } = "";    // 留空 = 不验证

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
        FilterText ??= string.Empty;
        ActorControlFilterText ??= string.Empty;
        FilterPresets ??= [];
        FilterPresets.RemoveAll(preset => preset == null || string.IsNullOrWhiteSpace(preset.Name));

        if (!Enum.IsDefined(Language))
            Language = UiLanguage.Auto;
        if (float.IsNaN(ListPanelRatio) || ListPanelRatio < 0.15f || ListPanelRatio > 0.85f)
            ListPanelRatio = 0.5f;
        McpToken ??= string.Empty;
        if (McpPort < 1024 || McpPort > 65535)
            McpPort = 18778;
        if (MaxPacketsPerSession < 100)
            MaxPacketsPerSession = 100;
    }
}
