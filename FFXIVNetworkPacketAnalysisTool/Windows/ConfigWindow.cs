using System;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Dalamud.Utility;
using FFXIVNetworkPacketAnalysisTool.Utils;

namespace FFXIVNetworkPacketAnalysisTool.Windows;

/// <summary>
/// 设置窗口：语言 / 界面、抓包、Opcode 数据来源、快捷键说明、关于。
/// 所有设置修改后立即生效并保存，不需要「应用」按钮。
/// </summary>
public class ConfigWindow : Window, IDisposable
{
    private const string WindowId = "###FFXIVNPAToolSettings";

    private const string RepoUrl = "https://github.com/extrant/FFXIVNetworkPacketAnalysisTool";
    private const string YarukonUrl = "https://github.com/Yarukon";
    private const string OpcodeRepoUrl = "https://github.com/Yarukon/FFXIVNetworkOpcodes";
    private const string DiscordUrl = "https://discord.gg/g8QKPAnCBa";

    private static readonly Vector4 WarnColor = new(1.00f, 0.76f, 0.30f, 1f);

    private readonly Plugin Plugin;
    private Configuration Configuration => Plugin.Configuration;

    private static readonly string VersionText =
        Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "?";

    public ConfigWindow(Plugin plugin) : base(BuildWindowTitle())
    {
        Plugin = plugin;

        Size = new Vector2(560, 460);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(380, 300),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };

        Loc.Changed += OnLanguageChanged;
    }

    private static string BuildWindowTitle() => $"{Loc.T("settings.title")}{WindowId}";

    private void OnLanguageChanged() => WindowName = BuildWindowTitle();

    public void Dispose()
    {
        Loc.Changed -= OnLanguageChanged;
    }

    public override void Draw()
    {
        if (!ImGui.BeginTabBar("SettingsTabs"))
            return;

        if (ImGui.BeginTabItem($"{Loc.T("settings.tab.general")}###tabGeneral"))
        {
            DrawTabBody("general", DrawGeneralTab);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{Loc.T("settings.tab.capture")}###tabCapture"))
        {
            DrawTabBody("capture", DrawCaptureTab);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem("Opcode###tabOpcode"))
        {
            DrawTabBody("opcode", DrawOpcodeTab);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{Loc.T("settings.tab.help")}###tabHelp"))
        {
            DrawTabBody("help", DrawHelpTab);
            ImGui.EndTabItem();
        }

        if (ImGui.BeginTabItem($"{Loc.T("settings.tab.about")}###tabAbout"))
        {
            DrawTabBody("about", DrawAboutTab);
            ImGui.EndTabItem();
        }

        ImGui.EndTabBar();
    }

    private static void DrawTabBody(string id, Action draw)
    {
        // 每个标签页自己滚动，窗口缩小时内容不会被裁掉。
        ImGui.BeginChild($"###settingsBody_{id}", new Vector2(0, 0), false);
        ImGuiHelpers.ScaledDummy(new Vector2(0, 2));
        draw();
        ImGui.EndChild();
    }

    // ---------------------------------------------------------------- 小工具

    private static void Description(string text)
    {
        ImGui.PushTextWrapPos(0f);
        ImGui.TextDisabled(text);
        ImGui.PopTextWrapPos();
    }

    private static void Section(string title)
    {
        ImGuiHelpers.ScaledDummy(new Vector2(0, 4));
        ImGui.TextUnformatted(title);
        ImGui.Separator();
    }

    private static void Tooltip(string text)
    {
        if (string.IsNullOrEmpty(text) || !ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            return;

        ImGui.BeginTooltip();
        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 28f);
        ImGui.TextUnformatted(text);
        ImGui.PopTextWrapPos();
        ImGui.EndTooltip();
    }

    private static void LinkButton(string id, FontAwesomeIcon icon, string label, string url)
    {
        if (ImGuiComponents.IconButtonWithText(icon, $"{label}###{id}"))
            Util.OpenLink(url);
        Tooltip(url);
    }

    private static float InputWidth() =>
        Math.Min(ImGui.GetFontSize() * 16f, ImGui.GetContentRegionAvail().X * 0.6f);

    // ---------------------------------------------------------------- 常规

    private void DrawGeneralTab()
    {
        Section(Loc.T("settings.language"));

        // 标签固定带上 "Language"：就算当前语言看不懂，也能找到这一项。
        var setting = Configuration.Language;
        var currentNative = Loc.Languages.FirstOrDefault(l => l.Language == Loc.Current).NativeName ?? "";
        var preview = setting == UiLanguage.Auto
            ? Loc.F("lang.auto.current", currentNative)
            : Loc.Languages.FirstOrDefault(l => l.Language == setting).NativeName ?? "";

        ImGui.SetNextItemWidth(InputWidth());
        if (ImGui.BeginCombo("Language / 语言 / 言語###languageCombo", preview))
        {
            MainWindow.DrawLanguageMenuItems(Plugin);
            ImGui.EndCombo();
        }
        Description(Loc.T("settings.language.desc"));

        Section(Loc.T("settings.interface"));

        bool compact = Configuration.CompactToolbar;
        if (ImGui.Checkbox($"{Loc.T("settings.compactToolbar")}###compactToolbar", ref compact))
        {
            Configuration.CompactToolbar = compact;
            Configuration.Save();
        }
        Description(Loc.T("settings.compactToolbar.desc"));

        bool autoScroll = Configuration.AutoScroll;
        if (ImGui.Checkbox($"{Loc.T("status.autoScroll")}###settingsAutoScroll", ref autoScroll))
        {
            Configuration.AutoScroll = autoScroll;
            Configuration.Save();
        }
        Description(Loc.T("status.autoScroll.tip"));

        ImGuiHelpers.ScaledDummy(new Vector2(0, 4));
        if (ImGui.Button($"{Loc.T("settings.resetLayout")}###resetLayout"))
        {
            Configuration.ListPanelRatio = 0.5f;
            Configuration.Save();
        }
        Description(Loc.T("settings.resetLayout.desc"));
    }

    // ---------------------------------------------------------------- 抓包

    private void DrawCaptureTab()
    {
        Section(Loc.T("settings.capture"));

        bool capture = Configuration.CaptureEnabled;
        if (ImGui.Checkbox($"{Loc.T("settings.captureEnabled")}###captureEnabled", ref capture))
        {
            Configuration.CaptureEnabled = capture;
            if (Plugin.MyNetRe != null)
                Plugin.MyNetRe.CaptureEnabled = capture;
            Configuration.Save();
        }
        Description(Loc.T("settings.captureEnabled.desc"));

        ImGuiHelpers.ScaledDummy(new Vector2(0, 4));
        int maxPackets = Configuration.MaxPacketsPerSession;
        ImGui.SetNextItemWidth(InputWidth());
        if (ImGui.SliderInt($"{Loc.T("settings.maxPackets")}###maxPackets", ref maxPackets, 500, 50000))
            Configuration.MaxPacketsPerSession = Math.Clamp(maxPackets, 100, 200000);
        if (ImGui.IsItemDeactivatedAfterEdit())
            Configuration.Save();
        Tooltip(Loc.T("settings.maxPackets.tip"));
        Description(Loc.T("settings.maxPackets.desc"));

        Section(Loc.T("adv.trace.section"));

        bool logStack = Configuration.LogSendPacketNativeCallstack;
        if (ImGui.Checkbox($"{Loc.T("adv.trace")}###settingsLogNativeStack", ref logStack))
        {
            Configuration.LogSendPacketNativeCallstack = logStack;
            Configuration.Save();
        }
        Description(Loc.T("adv.trace.tip"));

        ImGui.BeginDisabled(!logStack);
        var traceFilter = Configuration.LogSendPacketOpcodeFilter;
        ImGui.SetNextItemWidth(InputWidth());
        if (ImGui.InputTextWithHint($"{Loc.T("adv.trace.filterLabel")}###settingsTraceFilter", Loc.T("adv.trace.hint"), ref traceFilter, 32))
        {
            Configuration.LogSendPacketOpcodeFilter = traceFilter.Trim();
            Configuration.Save();
        }
        ImGui.EndDisabled();
        Description(Loc.T("adv.trace.hint.tip"));
    }

    // ---------------------------------------------------------------- Opcode

    private void DrawOpcodeTab()
    {
        Section(Loc.T("settings.opcode.status"));

        var gameVersion = string.IsNullOrWhiteSpace(Configuration.GameVersion) ? "-" : Configuration.GameVersion;
        ImGui.TextUnformatted(Loc.F("settings.opcode.gameVersion", gameVersion));
        ImGui.TextUnformatted(Loc.F("settings.opcode.counts",
            Configuration.UpOpcodes?.Count ?? 0, Configuration.DownOpcodes?.Count ?? 0));

        Section(Loc.T("settings.opcode.source"));

        Description(Loc.T("settings.opcode.source.desc"));
        ImGuiHelpers.ScaledDummy(new Vector2(0, 2));
        LinkButton("opcodeRepo", FontAwesomeIcon.Globe, "Yarukon/FFXIVNetworkOpcodes", OpcodeRepoUrl);

        ImGuiHelpers.ScaledDummy(new Vector2(0, 4));
        ImGui.PushTextWrapPos(0f);
        ImGui.TextColored(WarnColor, Loc.T("settings.opcode.cnOnly"));
        ImGui.PopTextWrapPos();
        Description(Loc.T("settings.opcode.cnOnly.desc"));
    }

    // ---------------------------------------------------------------- 帮助

    private static void ShortcutRow(string keys, string description)
    {
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.TextUnformatted(keys);
        ImGui.TableNextColumn();
        ImGui.PushTextWrapPos(0f);
        ImGui.TextUnformatted(description);
        ImGui.PopTextWrapPos();
    }

    private static void DrawHelpTab()
    {
        Section(Loc.T("help.shortcuts"));

        if (ImGui.BeginTable("ShortcutTable", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH | ImGuiTableFlags.SizingFixedFit))
        {
            ImGui.TableSetupColumn("###shortcutKeys", ImGuiTableColumnFlags.WidthFixed);
            ImGui.TableSetupColumn("###shortcutDesc", ImGuiTableColumnFlags.WidthStretch);

            ShortcutRow("Ctrl + F", Loc.T("help.key.filter"));
            ShortcutRow("↑ / ↓", Loc.T("help.key.move"));
            ShortcutRow(Loc.T("help.key.ctrlClick.keys"), Loc.T("help.key.ctrlClick"));
            ShortcutRow(Loc.T("help.key.shiftClick.keys"), Loc.T("help.key.shiftClick"));
            ShortcutRow("Ctrl + A", Loc.T("help.key.selectAll"));
            ShortcutRow("Ctrl + C", Loc.T("help.key.copy"));
            ShortcutRow("Delete", Loc.T("help.key.delete"));
            ShortcutRow(Loc.T("help.key.rightClick.keys"), Loc.T("help.key.rightClick"));
            ShortcutRow(Loc.T("help.key.header.keys"), Loc.T("help.key.header"));
            ShortcutRow(Loc.T("help.key.splitter.keys"), Loc.T("help.key.splitter"));

            ImGui.EndTable();
        }
        Description(Loc.T("help.shortcuts.note"));

        Section(Loc.T("help.filter"));
        ImGui.PushTextWrapPos(0f);
        ImGui.TextUnformatted(Loc.T("filter.help"));
        ImGui.PopTextWrapPos();

        Section(Loc.T("help.command"));
        ImGui.TextUnformatted("/FFNPAT");
        ImGui.SameLine();
        ImGui.TextDisabled(Loc.T("command.help"));
    }

    // ---------------------------------------------------------------- 关于

    private static void DrawAboutTab()
    {
        ImGui.TextUnformatted("FFXIV Network Packet Analysis Tool");
        ImGui.SameLine();
        ImGui.TextDisabled($"v{VersionText}");

        Description(Loc.T("about.description"));

        Section(Loc.T("about.authors"));
        ImGui.TextUnformatted("Siren");
        ImGui.TextUnformatted("Yarukon");
        ImGui.SameLine();
        ImGui.TextDisabled(Loc.T("about.yarukon"));

        Section(Loc.T("about.links"));
        LinkButton("repo", FontAwesomeIcon.Globe, "GitHub", RepoUrl);
        ImGui.SameLine();
        LinkButton("yarukon", FontAwesomeIcon.Globe, "Yarukon", YarukonUrl);
        ImGui.SameLine();
        LinkButton("discord", FontAwesomeIcon.Globe, "Discord", DiscordUrl);
    }
}
