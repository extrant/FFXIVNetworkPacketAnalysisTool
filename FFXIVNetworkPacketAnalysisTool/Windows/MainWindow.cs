using Dalamud.Game.ClientState.Keys;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Internal;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using Dalamud.Bindings.ImGui;
using Lumina.Excel;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using System.Threading;
using System.ComponentModel;
using FFXIVNetworkPacketAnalysisTool.Mcp;
using FFXIVNetworkPacketAnalysisTool.Utils;
using FFXIVNetworkPacketAnalysisTool.PacketStructures;
using System.Reflection;
using System.Runtime.InteropServices;

namespace FFXIVNetworkPacketAnalysisTool.Windows
{
    public static class CoordinateConverter
    {
        private const double CoordScale = 3.0518043 * 0.0099999998;
        private const double HeadingScale = 0.009587526 * 0.0099999998;
        private const double TwoPi = Math.PI * 2.0;

        /// <summary>
        public static float DecodeUShortCoord(ushort value)
        {
            return (float)(value * CoordScale - 1000.0);
        }

        /// <summary>
        public static ushort EncodeUShortCoord(float coord)
        {
            var raw = (int)Math.Round((coord + 1000.0) / CoordScale);

            if (raw < 0)
                raw = 0;
            else if (raw > ushort.MaxValue)
                raw = ushort.MaxValue;

            return (ushort)raw;
        }

        /// <summary>
        public static float DecodeUShortHeading(ushort heading)
        {
            return (float)(heading * HeadingScale - Math.PI);
        }

        /// <summary>
        public static ushort EncodeUShortHeading(float heading)
        {
            var normalized = (heading + Math.PI) % TwoPi;
            if (normalized < 0)
                normalized += TwoPi;

            var raw = (int)Math.Round(normalized / HeadingScale);
            return (ushort)(raw & 0xFFFF);
        }

        public static float DirWebToRaw(ushort webDir) => DecodeUShortHeading(webDir);

        public static ushort RawToPosWeb(float coord) => EncodeUShortCoord(coord);
        public static ushort RawToDirWeb(float heading) => EncodeUShortHeading(heading);

        public static ushort[] CreateWebCoordsFromPos(Vector3 pos)
        {
            return
            [
                EncodeUShortCoord(pos.X),
                EncodeUShortCoord(pos.Y),
                EncodeUShortCoord(pos.Z)
            ];
        }

        /// <summary>
        /// </summary>
        public static Vector3 CreatePosFromWebCoords(ushort[] webCoords)
        {
            if (webCoords == null || webCoords.Length < 3)
                return Vector3.Zero;

            return new Vector3(
                DecodeUShortCoord(webCoords[0]),
                DecodeUShortCoord(webCoords[1]),
                DecodeUShortCoord(webCoords[2])
            );
        }
    }

    public class MainWindow : Window, IDisposable
    {
        private const string WindowId = "###FFXIVNetworkPacketAnalysisTool";

        // 方向配色用 蓝 / 橙（避开红绿，色盲友好），并且始终带箭头和文字，不只靠颜色区分。
        private static readonly Vector4 SendColor = new(0.45f, 0.72f, 1.00f, 1f);
        private static readonly Vector4 RecvColor = new(1.00f, 0.70f, 0.32f, 1f);
        private static readonly Vector4 SendRowTint = new(0.25f, 0.50f, 0.95f, 0.10f);
        private static readonly Vector4 RecvRowTint = new(0.95f, 0.60f, 0.15f, 0.10f);
        private static readonly Vector4 OkColor = new(0.45f, 0.85f, 0.45f, 1f);
        private static readonly Vector4 WarnColor = new(1.00f, 0.76f, 0.30f, 1f);
        private static readonly Vector4 ErrorColor = new(1.00f, 0.45f, 0.45f, 1f);
        private static readonly Vector4 HighlightColor = new(1.00f, 0.80f, 0.20f, 0.35f);

        private static readonly TimeSpan StatusDuration = TimeSpan.FromSeconds(6);
        private static readonly TimeSpan UndoDuration = TimeSpan.FromSeconds(15);

        private readonly Plugin Plugin;

        // 会话：_currentSession 是正在查看的，_activeSession 是正在接收新包的（始终是最新的那个）。
        private readonly List<PacketSession> _sessions = new();
        private PacketSession _currentSession;
        private PacketSession _activeSession;
        private int _sessionCounter = 1;
        private long _pendingSessionSwitch;

        // 选择（支持多选）
        private PacketInfo? _selectedPacket;
        private readonly HashSet<PacketInfo> _selectedPackets = new();
        private PacketInfo? _lastClickedPacket; // Shift 多选的起点

        // 过滤
        private string _filterText = "";
        private string _actorControlIdFilterText = "";
        private bool _focusFilter;
        private List<PacketInfo> _filtered = new();
        private FilterKey _filterKey;
        private bool _filterValid;

        // 过滤方案
        private const int MaxFilterPresets = 50;
        private const int MaxPresetNameLength = 40;
        private string _presetNameInput = "";
        private FilterPreset? _deletedPreset;
        private int _deletedPresetIndex;
        private int _packetsVersion;

        // 列表
        private ImGuiListClipperPtr _clipper;
        private bool _clipperCreated;
        private bool _listAtBottom = true;
        private bool _scrollToBottom;
        private int _scrollToIndex = -1;
        private bool _openContextMenu;
        private PacketInfo? _contextPacket;

        // 详情
        private bool _showHexHeader;
        private PacketInfo? _hexCachePacket;
        private bool _hexCacheHeader;
        private string[] _hexCacheLines = [];
        private readonly Dictionary<Type, List<PacketFieldEntry>> _fieldCache = new();
        private PacketInfo? _fieldValuesPacket;
        private Type? _fieldValuesType;
        private (string Value, bool IsError)[] _fieldValues = [];
        private int _highlightStart = -1;
        private int _highlightLength;
        private int _lastScrolledHighlight = -1;

        // 状态栏
        private string _statusText = "";
        private bool _statusIsError;
        private DateTime _statusUntil;

        // 撤销（清空 / 删除）
        private PacketSession? _undoSession;
        private List<PacketInfo>? _undoPackets;
        private DateTime _undoUntil;

        // 工具栏布局
        private bool _toolbarCompact;
        private bool _toolbarFirst;

        private bool _settingsLoaded;
        private long _nextPacketId;
        private PacketInfo? _pendingShowPacket;
        private long _listFocusTick;

        private int MaxPacketsInSession => Plugin.Configuration.MaxPacketsPerSession;

        private bool IsCapturing => Plugin.MyNetRe?.CaptureEnabled ?? false;

        private readonly record struct FilterKey(
            long SessionId, int Version, string Filter, string ActorFilter,
            bool Send, bool Receive, bool Zone, bool Chat, bool Lobby, bool KnownOnly);

        public MainWindow(Plugin plugin, string goatImagePath)
            : base(BuildWindowTitle())
        {
            Size = new Vector2(1100, 680);
            SizeCondition = ImGuiCond.FirstUseEver;
            SizeConstraints = new WindowSizeConstraints
            {
                MinimumSize = new Vector2(520, 360),
                MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
            };

            Plugin = plugin;

            // 过滤条件在重启后保留；首次运行时放一个示例方案，方便发现这个功能。
            var cfg = plugin.Configuration;
            _filterText = cfg.FilterText ?? "";
            _actorControlIdFilterText = cfg.ActorControlFilterText ?? "";
            if (!cfg.FilterPresetsSeeded)
            {
                cfg.FilterPresetsSeeded = true;
                cfg.FilterPresets.Add(new FilterPreset
                {
                    Name = Loc.T("preset.default.heartbeat"),
                    Filter = "!=UP_PingSync, !=DOWN_Init, !KeepAlive",
                });
                cfg.Save();
            }

            _activeSession = new PacketSession(DateTime.Now.Ticks, $"Session {_sessionCounter}");
            _currentSession = _activeSession;
            _sessions.Add(_activeSession);

            Loc.Changed += OnLanguageChanged;
            Plugin.Framework.Update += OnFrameworkUpdate;
        }

        /// <summary>
        /// 包列表有键盘焦点时，↑ / ↓ 用来移动选择，不再传给游戏（否则会同时转动镜头）。
        /// 点一下游戏画面，列表失去焦点后方向键就恢复正常。
        /// </summary>
        private void OnFrameworkUpdate(IFramework framework)
        {
            // 每帧入库：窗口关着也继续记录（MCP 需要随时能读到最新的包）。
            LoadSettingsFromConfig();
            ProcessIncomingPackets();

            if (!IsOpen || Environment.TickCount64 - _listFocusTick > 150)
                return;

            try
            {
                if (Plugin.KeyState[VirtualKey.UP])
                    Plugin.KeyState[VirtualKey.UP] = false;
                if (Plugin.KeyState[VirtualKey.DOWN])
                    Plugin.KeyState[VirtualKey.DOWN] = false;
            }
            catch
            {
                // 取不到按键状态时不处理。
            }
        }

        private static string BuildWindowTitle() => $"{Loc.T("window.title")}{WindowId}";

        private void OnLanguageChanged()
        {
            WindowName = BuildWindowTitle();
            _statusText = "";
        }

        public void Dispose()
        {
            Loc.Changed -= OnLanguageChanged;
            Plugin.Framework.Update -= OnFrameworkUpdate;
            SaveSettingsToConfig();

            if (_clipperCreated)
            {
                _clipper.Destroy();
                _clipperCreated = false;
            }

            foreach (var session in _sessions)
            {
                session.Dispose();
            }
            _sessions.Clear();
        }

        private void LoadSettingsFromConfig()
        {
            if (_settingsLoaded || Plugin.MyNetRe == null)
                return;

            Plugin.MyNetRe.CaptureEnabled = Plugin.Configuration.CaptureEnabled;
            _settingsLoaded = true;
        }

        private void SaveSettingsToConfig()
        {
            if (Plugin.MyNetRe == null)
                return;

            Plugin.Configuration.CaptureEnabled = Plugin.MyNetRe.CaptureEnabled;
            Plugin.Configuration.Save();
        }

        public override void Draw()
        {
            LoadSettingsFromConfig();

            DrawToolbar();
            DrawFilterBar();
            DrawAdvancedPanel();
            PersistFilterText();
            DrawSessionTabs();

            var avail = ImGui.GetContentRegionAvail();
            var statusBarHeight = ImGui.GetFrameHeightWithSpacing();
            var splitHeight = Math.Max(avail.Y - statusBarHeight, ImGui.GetFrameHeight() * 4f);
            DrawSplitView(new Vector2(avail.X, splitHeight));

            DrawStatusBar();
        }

        // ---------------------------------------------------------------- 数据

        private void ProcessIncomingPackets()
        {
            if (Plugin.MyNetRe == null)
                return;

            // 新包始终进入最新会话，即使正在查看旧会话也不会丢包。
            int processedCount = 0;
            while (processedCount < 200 && Plugin.MyNetRe.PacketQueue.TryDequeue(out var packet))
            {
                packet.Id = ++_nextPacketId;
                packet.SessionId = _activeSession.SessionId;
                _activeSession.Packets.Add(packet);
                processedCount++;
            }

            if (processedCount == 0)
                return;

            // 超出上限时丢弃最旧的包。
            int excess = _activeSession.Packets.Count - Math.Max(MaxPacketsInSession, 1);
            if (excess > 0)
            {
                for (int i = 0; i < excess; i++)
                    ForgetPacket(_activeSession.Packets[i]);
                _activeSession.Packets.RemoveRange(0, excess);
            }

            _packetsVersion++;
        }

        private void ForgetPacket(PacketInfo packet)
        {
            _selectedPackets.Remove(packet);
            if (_selectedPacket == packet)
                _selectedPacket = _selectedPackets.OrderByDescending(p => p.Timestamp).FirstOrDefault();
            if (_lastClickedPacket == packet)
                _lastClickedPacket = null;
            if (_contextPacket == packet)
                _contextPacket = null;
        }

        private void ClearSelection()
        {
            _selectedPacket = null;
            _selectedPackets.Clear();
            _lastClickedPacket = null;
            _contextPacket = null;
        }

        private void SwitchSession(PacketSession session)
        {
            if (_currentSession == session)
                return;

            _currentSession = session;
            ClearSelection();
            _packetsVersion++;
            _scrollToBottom = true;
        }

        private void SetCapture(bool enabled)
        {
            Plugin.Configuration.CaptureEnabled = enabled;
            if (Plugin.MyNetRe != null)
                Plugin.MyNetRe.CaptureEnabled = enabled;
            Plugin.Configuration.Save();
            SetStatus(Loc.T(enabled ? "status.captureOn" : "status.captureOff"));
        }

        private void StartNewSession()
        {
            _activeSession.IsActive = false;

            _sessionCounter++;
            var newSession = new PacketSession(DateTime.Now.Ticks, $"Session {_sessionCounter}");
            _sessions.Add(newSession);
            _activeSession = newSession;
            _pendingSessionSwitch = newSession.SessionId;
            SwitchSession(newSession);
        }

        private void SetStatus(string text, bool isError = false)
        {
            _statusText = text;
            _statusIsError = isError;
            _statusUntil = DateTime.Now + StatusDuration;
        }

        private void RememberForUndo(PacketSession session, List<PacketInfo> packets)
        {
            _undoSession = session;
            _undoPackets = packets;
            _undoUntil = DateTime.Now + UndoDuration;
        }

        private bool CanUndo =>
            _undoPackets != null && _undoSession != null && DateTime.Now < _undoUntil && _sessions.Contains(_undoSession);

        private void Undo()
        {
            if (!CanUndo)
                return;

            var session = _undoSession!;
            var packets = _undoPackets!;
            session.Packets.AddRange(packets);
            session.Packets.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
            _undoPackets = null;
            _undoSession = null;
            _packetsVersion++;
            SetStatus(Loc.F("status.restored", packets.Count));
        }

        private void ClearCurrentSession()
        {
            var count = _currentSession.Packets.Count;
            if (count == 0)
                return;

            RememberForUndo(_currentSession, new List<PacketInfo>(_currentSession.Packets));
            _currentSession.Packets.Clear();
            ClearSelection();
            _packetsVersion++;
            SetStatus(Loc.F("status.cleared", count));
        }

        private void DeleteSelectedPackets()
        {
            if (_selectedPackets.Count == 0)
                return;

            var removed = _currentSession.Packets.Where(_selectedPackets.Contains).ToList();
            _currentSession.Packets.RemoveAll(_selectedPackets.Contains);
            RememberForUndo(_currentSession, removed);

            ClearSelection();
            _packetsVersion++;
            SetStatus(Loc.F("status.deleted", removed.Count));
        }

        private void CopySelectedPacketsAsJson()
        {
            if (_selectedPackets.Count == 0)
                return;

            var packets = _selectedPackets
                .OrderBy(packet => packet.Timestamp)
                .Select(packet =>
                {
                    var entry = new Dictionary<string, object>
                    {
                        ["timestamp"] = packet.Timestamp.ToString("yyyy-MM-dd'T'HH:mm:ss.fff", CultureInfo.InvariantCulture),
                        ["direction"] = packet.Direction == PacketDirection.Send ? "send" : "receive",
                        ["opcode"] = $"0x{packet.Opcode:X4}"
                    };

                    if (!string.IsNullOrWhiteSpace(packet.OpcodeName) && packet.OpcodeName != "Unknown")
                        entry["name"] = packet.OpcodeName;

                    entry["size"] = packet.PacketLength;
                    // 保留捕获到的完整原始包内容（十六进制，无分隔符）。
                    entry["data"] = Convert.ToHexString(packet.RawData ?? Array.Empty<byte>());

                    return entry;
                });

            var json = JsonSerializer.Serialize(packets, new JsonSerializerOptions { WriteIndented = true });
            ImGui.SetClipboardText(json);
            SetStatus(Loc.F("status.copiedJson", _selectedPackets.Count));
        }

        private void CopyText(string text, string what)
        {
            ImGui.SetClipboardText(text);
            SetStatus(Loc.F("status.copied", what));
        }

        // ---------------------------------------------------------------- MCP 接口（全部在游戏主线程调用）

        internal NpaSnapshot McpSnapshot()
        {
            ProcessIncomingPackets();

            var sessions = new NpaSessionSnapshot[_sessions.Count];
            for (int i = 0; i < _sessions.Count; i++)
            {
                var session = _sessions[i];
                sessions[i] = new NpaSessionSnapshot(
                    session.SessionId, session.SessionName, session == _activeSession, session == _currentSession,
                    session.Packets.ToArray());
            }

            var presetList = Plugin.Configuration.FilterPresets;
            var presets = new NpaFilterPreset[presetList.Count];
            for (int i = 0; i < presetList.Count; i++)
                presets[i] = new NpaFilterPreset(presetList[i].Name, presetList[i].ToSpec());

            return new NpaSnapshot(
                IsCapturing, _nextPacketId, Plugin.MyNetRe?.PacketQueue.Count ?? 0, MaxPacketsInSession, sessions,
                CurrentFilterSpec(), presets);
        }

        internal PacketFilterSpec McpSetFilter(PacketFilterSpec spec)
        {
            ApplyFilterSpec(spec);
            return CurrentFilterSpec();
        }

        /// <summary>保存过滤方案。成功返回 null，否则返回给 MCP 客户端看的原因。</summary>
        internal string? McpSaveFilterPreset(string name, PacketFilterSpec spec, bool overwrite) =>
            SaveFilterPreset(name, spec, overwrite) switch
            {
                PresetSaveResult.Exists => $"A filter preset named '{name.Trim()}' already exists. Pass overwrite=true to replace it.",
                PresetSaveResult.Full => $"The preset limit ({MaxFilterPresets}) is reached. Ask the user to delete one in the plugin window.",
                _ => null,
            };

        internal void McpSetCapture(bool enabled) => SetCapture(enabled);

        internal long McpNewSession(string? name)
        {
            StartNewSession();
            if (!string.IsNullOrWhiteSpace(name))
                _activeSession.SessionName = name.Trim();
            return _activeSession.SessionId;
        }

        internal bool McpShowPacket(long packetId)
        {
            foreach (var session in _sessions)
            {
                var packet = session.Packets.Find(p => p.Id == packetId);
                if (packet == null)
                    continue;

                IsOpen = true;
                if (_currentSession != session)
                {
                    _pendingSessionSwitch = session.SessionId;
                    SwitchSession(session);
                }

                _pendingShowPacket = packet;
                return true;
            }

            return false;
        }

        private NpaStructView BuildStructView(Type structType, PacketInfo? packet)
        {
            // 不使用界面那边按「当前选中包」建立的缓存，直接重新展开字段。
            var fields = PacketFieldFlattener.Flatten(structType);
            int headerOffset = packet?.PacketHeaderSize ?? 0;
            var views = new NpaStructField[fields.Count];

            for (int i = 0; i < fields.Count; i++)
            {
                string? value = null;
                bool isError = false;
                if (packet != null)
                    value = FormatFieldValue(packet, structType, fields[i], headerOffset, out isError);

                views[i] = new NpaStructField(
                    fields[i].Offset, fields[i].Path, fields[i].FieldType.Name,
                    GetFieldByteSize(fields[i].FieldType), value, isError);
            }

            return new NpaStructView(structType.Name, GetTypeSizeSafe(structType, 0), views);
        }

        internal NpaStructView? McpParseStruct(PacketInfo packet)
        {
            if (packet.RawData == null)
                return null;

            var structType = FindStructType(packet.OpcodeName);
            return structType == null ? null : BuildStructView(structType, packet);
        }

        internal NpaStructView? McpDescribeStruct(string name)
        {
            var structType = FindStructType(name);
            return structType == null ? null : BuildStructView(structType, null);
        }


        // ---------------------------------------------------------------- 小工具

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

        /// <summary>同一行放得下就接在后面，放不下就自动换行（窗口变窄时工具栏不会被裁掉）。</summary>
        private void FlowNext(float nextItemWidth)
        {
            if (_toolbarFirst)
            {
                _toolbarFirst = false;
                return;
            }

            ImGui.SameLine();
            if (ImGui.GetContentRegionAvail().X < nextItemWidth)
                ImGui.NewLine();
        }

        private static float CheckboxWidth(string label)
        {
            var style = ImGui.GetStyle();
            return ImGui.GetFrameHeight() + style.ItemInnerSpacing.X + ImGui.CalcTextSize(label).X;
        }

        private bool ToolButton(string id, FontAwesomeIcon icon, string label, string tooltip,
            bool enabled = true, Vector4? color = null, bool alwaysLabel = false)
        {
            var style = ImGui.GetStyle();
            bool showLabel = alwaysLabel || !_toolbarCompact;
            float width = ImGui.GetFrameHeight() + style.FramePadding.X * 2f;
            if (showLabel)
                width += ImGui.CalcTextSize(label).X + style.ItemInnerSpacing.X;

            FlowNext(width);

            bool clicked;
            ImGui.BeginDisabled(!enabled);
            if (showLabel)
                clicked = ImGuiComponents.IconButtonWithText(icon, $"{label}###{id}", color);
            else
                clicked = ImGuiComponents.IconButton(id, icon, color);
            ImGui.EndDisabled();

            // 只显示图标时，提示里要带上名称。
            Tooltip(showLabel ? tooltip : (string.IsNullOrEmpty(tooltip) ? label : $"{label}\n{tooltip}"));
            return clicked && enabled;
        }

        private void FlowSeparator()
        {
            var width = ImGui.CalcTextSize("|").X;
            FlowNext(width);
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled("|");
        }

        private bool FlowCheckbox(string label, ref bool value, string tooltip = "")
        {
            FlowNext(CheckboxWidth(label));
            var changed = ImGui.Checkbox(label, ref value);
            Tooltip(tooltip);
            return changed;
        }

        private static string DirectionLabel(PacketDirection direction) =>
            Loc.T(direction == PacketDirection.Send ? "dir.send" : "dir.recv");

        // ---------------------------------------------------------------- 工具栏

        private void DrawToolbar()
        {
            _toolbarCompact = Plugin.Configuration.CompactToolbar ||
                              ImGui.GetContentRegionAvail().X < ImGui.GetFontSize() * 52f;
            _toolbarFirst = true;

            // 抓包开关：主操作，始终带文字；状态同时用图标 + 文字 + 颜色表示。
            bool capturing = IsCapturing;
            if (capturing)
            {
                if (ToolButton("capture", FontAwesomeIcon.Pause, Loc.T("toolbar.pause"), Loc.T("toolbar.pause.tip"), alwaysLabel: true))
                    SetCapture(false);
            }
            else
            {
                if (ToolButton("capture", FontAwesomeIcon.Play, Loc.T("toolbar.resume"), Loc.T("toolbar.resume.tip"),
                        color: new Vector4(0.20f, 0.50f, 0.25f, 1f), alwaysLabel: true))
                    SetCapture(true);
            }

            var stateText = Loc.T(capturing ? "state.capturing" : "state.paused");
            FlowNext(ImGui.CalcTextSize(stateText).X);
            ImGui.AlignTextToFramePadding();
            ImGui.TextColored(capturing ? OkColor : WarnColor, stateText);

            FlowSeparator();

            if (ToolButton("newSession", FontAwesomeIcon.Plus, Loc.T("toolbar.newSession"), Loc.T("toolbar.newSession.tip")))
                StartNewSession();

            if (ToolButton("saveLog", FontAwesomeIcon.Save, Loc.T("toolbar.saveLog"), Loc.T("toolbar.saveLog.tip"),
                    enabled: _currentSession.Packets.Count > 0))
                SaveCurrentSessionLog();

            if (ToolButton("openLogDir", FontAwesomeIcon.FolderOpen, Loc.T("toolbar.openLogDir"), Loc.T("toolbar.openLogDir.tip")))
                OpenLogDirectory();

            FlowSeparator();

            int selected = _selectedPackets.Count;
            if (ToolButton("copyJson", FontAwesomeIcon.Copy, Loc.F("toolbar.copyJson", selected),
                    Loc.T(selected > 0 ? "toolbar.copyJson.tip" : "toolbar.needSelection.tip"), enabled: selected > 0))
                CopySelectedPacketsAsJson();

            // 破坏性操作放在最后一组，和常用操作隔开；都可以在状态栏撤销。
            FlowSeparator();

            if (ToolButton("deleteSelected", FontAwesomeIcon.TrashAlt, Loc.F("toolbar.deleteSelected", selected),
                    Loc.T(selected > 0 ? "toolbar.deleteSelected.tip" : "toolbar.needSelection.tip"), enabled: selected > 0))
                DeleteSelectedPackets();

            if (ToolButton("clear", FontAwesomeIcon.Eraser, Loc.T("toolbar.clear"), Loc.T("toolbar.clear.tip"),
                    enabled: _currentSession.Packets.Count > 0))
                ClearCurrentSession();

            FlowSeparator();

            // 语言 / 设置：图标是通用的，看不懂当前语言也能找到。
            bool compactBackup = _toolbarCompact;
            _toolbarCompact = true;
            if (ToolButton("language", FontAwesomeIcon.Globe, "Language / 语言 / 言語", ""))
                ImGui.OpenPopup("LanguagePopup");
            if (ToolButton("settings", FontAwesomeIcon.Cog, Loc.T("toolbar.settings"), ""))
                Plugin.ToggleConfigUI();
            _toolbarCompact = compactBackup;

            if (ImGui.BeginPopup("LanguagePopup"))
            {
                DrawLanguageMenuItems(Plugin);
                ImGui.EndPopup();
            }

        }

        /// <summary>语言列表：每种语言用它自己的文字显示，选择后立即生效。</summary>
        public static void DrawLanguageMenuItems(Plugin plugin)
        {
            var setting = plugin.Configuration.Language;

            if (ImGui.Selectable($"{Loc.T("lang.auto")}###langAuto", setting == UiLanguage.Auto))
                SetLanguage(plugin, UiLanguage.Auto);

            foreach (var (language, nativeName) in Loc.Languages)
            {
                if (ImGui.Selectable($"{nativeName}###lang{(int)language}", setting == language))
                    SetLanguage(plugin, language);
            }
        }

        public static void SetLanguage(Plugin plugin, UiLanguage language)
        {
            plugin.Configuration.Language = language;
            plugin.Configuration.Save();
            Loc.Apply(language);
        }

        // ---------------------------------------------------------------- 过滤栏

        private bool HasActiveFilters()
        {
            var cfg = Plugin.Configuration;
            return !string.IsNullOrWhiteSpace(_filterText) ||
                   !string.IsNullOrWhiteSpace(_actorControlIdFilterText) ||
                   !cfg.ShowSendPackets || !cfg.ShowReceivePackets ||
                   !cfg.ShowZonePackets || !cfg.ShowChatPackets || !cfg.ShowLobbyPackets ||
                   cfg.ShowOnlyKnownOpcodes;
        }

        private void ResetFilters()
        {
            var cfg = Plugin.Configuration;
            _filterText = "";
            _actorControlIdFilterText = "";
            cfg.ShowSendPackets = true;
            cfg.ShowReceivePackets = true;
            cfg.ShowZonePackets = true;
            cfg.ShowChatPackets = true;
            cfg.ShowLobbyPackets = true;
            cfg.ShowOnlyKnownOpcodes = false;
            cfg.Save();
        }

        private void DrawFilterBar()
        {
            var cfg = Plugin.Configuration;
            var style = ImGui.GetStyle();
            _toolbarFirst = true;

            // Ctrl+F 聚焦过滤框
            if (ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows) &&
                ImGui.GetIO().KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.F, false))
            {
                _focusFilter = true;
            }

            float inputWidth = Math.Clamp(ImGui.GetContentRegionAvail().X * 0.34f,
                ImGui.GetFontSize() * 10f, ImGui.GetFontSize() * 26f);

            FlowNext(inputWidth);
            ImGui.SetNextItemWidth(inputWidth);
            if (_focusFilter)
            {
                ImGui.SetKeyboardFocusHere();
                _focusFilter = false;
            }
            ImGui.InputTextWithHint("###filter", Loc.T("filter.hint"), ref _filterText, 256);
            Tooltip(Loc.T("filter.help"));

            ImGui.SameLine(0, style.ItemInnerSpacing.X);
            ImGui.BeginDisabled(string.IsNullOrEmpty(_filterText));
            if (ImGuiComponents.IconButton("clearFilter", FontAwesomeIcon.Times))
                _filterText = "";
            ImGui.EndDisabled();
            Tooltip(Loc.T("filter.clear"));

            ImGui.SameLine(0, style.ItemInnerSpacing.X);
            ImGuiComponents.HelpMarker(Loc.T("filter.help"));

            DrawFilterPresetButton();

            FlowSeparator();

            bool send = cfg.ShowSendPackets;
            if (FlowCheckbox($"{Loc.T("dir.send")}###showSend", ref send, Loc.T("filter.send.tip")))
            {
                cfg.ShowSendPackets = send;
                cfg.Save();
            }

            bool receive = cfg.ShowReceivePackets;
            if (FlowCheckbox($"{Loc.T("dir.recv")}###showRecv", ref receive, Loc.T("filter.recv.tip")))
            {
                cfg.ShowReceivePackets = receive;
                cfg.Save();
            }

            FlowSeparator();

            // 通道名是技术标识，不翻译。
            bool zone = cfg.ShowZonePackets;
            if (FlowCheckbox("Zone###showZone", ref zone, Loc.T("filter.zone.tip")))
            {
                cfg.ShowZonePackets = zone;
                cfg.Save();
            }

            bool chat = cfg.ShowChatPackets;
            if (FlowCheckbox("Chat###showChat", ref chat, Loc.T("filter.chat.tip")))
            {
                cfg.ShowChatPackets = chat;
                cfg.Save();
            }

            bool lobby = cfg.ShowLobbyPackets;
            if (FlowCheckbox("Lobby###showLobby", ref lobby, Loc.T("filter.lobby.tip")))
            {
                cfg.ShowLobbyPackets = lobby;
                cfg.Save();
            }

            FlowSeparator();

            bool knownOnly = cfg.ShowOnlyKnownOpcodes;
            if (FlowCheckbox($"{Loc.T("filter.knownOnly")}###knownOnly", ref knownOnly, Loc.T("filter.knownOnly.tip")))
            {
                cfg.ShowOnlyKnownOpcodes = knownOnly;
                cfg.Save();
            }

            if (HasActiveFilters())
            {
                var resetLabel = $"{Loc.T("filter.reset")}###resetFilters";
                FlowNext(ImGui.CalcTextSize(Loc.T("filter.reset")).X + style.FramePadding.X * 2f);
                if (ImGui.Button(resetLabel))
                    ResetFilters();
                Tooltip(Loc.T("filter.reset.tip"));
            }
        }

        // ---------------------------------------------------------------- 过滤方案

        private PacketFilterSpec CurrentFilterSpec()
        {
            var cfg = Plugin.Configuration;
            return new PacketFilterSpec(
                _filterText, _actorControlIdFilterText,
                cfg.ShowSendPackets, cfg.ShowReceivePackets,
                cfg.ShowZonePackets, cfg.ShowChatPackets, cfg.ShowLobbyPackets, cfg.ShowOnlyKnownOpcodes).Normalized();
        }

        private void ApplyFilterSpec(PacketFilterSpec spec)
        {
            spec = spec.Normalized();
            var cfg = Plugin.Configuration;
            _filterText = spec.Text;
            _actorControlIdFilterText = spec.ActorControl;
            cfg.FilterText = spec.Text;
            cfg.ActorControlFilterText = spec.ActorControl;
            cfg.ShowSendPackets = spec.Send;
            cfg.ShowReceivePackets = spec.Receive;
            cfg.ShowZonePackets = spec.Zone;
            cfg.ShowChatPackets = spec.Chat;
            cfg.ShowLobbyPackets = spec.Lobby;
            cfg.ShowOnlyKnownOpcodes = spec.KnownOnly;
            cfg.Save();
        }

        /// <summary>过滤框内容变了就写进配置；正在输入时先不写，等输入完成。</summary>
        private void PersistFilterText()
        {
            var cfg = Plugin.Configuration;
            if (cfg.FilterText == _filterText && cfg.ActorControlFilterText == _actorControlIdFilterText)
                return;
            if (ImGui.IsAnyItemActive())
                return;

            cfg.FilterText = _filterText;
            cfg.ActorControlFilterText = _actorControlIdFilterText;
            cfg.Save();
        }

        private enum PresetSaveResult
        {
            Saved,
            Exists,
            Full,
        }

        private PresetSaveResult SaveFilterPreset(string name, PacketFilterSpec spec, bool overwrite)
        {
            var cfg = Plugin.Configuration;
            name = name.Trim();
            if (name.Length > MaxPresetNameLength)
                name = name[..MaxPresetNameLength];

            var preset = FilterPreset.FromSpec(name, spec.Normalized());
            int index = cfg.FilterPresets.FindIndex(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                if (!overwrite)
                    return PresetSaveResult.Exists;
                cfg.FilterPresets[index] = preset;
            }
            else
            {
                if (cfg.FilterPresets.Count >= MaxFilterPresets)
                    return PresetSaveResult.Full;
                cfg.FilterPresets.Add(preset);
            }

            cfg.Save();
            return PresetSaveResult.Saved;
        }

        /// <summary>把一组过滤条件写成人能读的几行字，用在方案的悬停提示和保存前的预览里。</summary>
        private static string DescribeFilter(PacketFilterSpec spec)
        {
            var parts = new List<string>();
            if (spec.Text.Length > 0)
                parts.Add(spec.Text);
            if (spec.ActorControl.Length > 0)
                parts.Add($"ActorControl ID: {spec.ActorControl}");

            if (!spec.Send && !spec.Receive)
                parts.Add(Loc.T("preset.desc.nothing"));
            else if (!spec.Receive)
                parts.Add(Loc.T("preset.desc.sendOnly"));
            else if (!spec.Send)
                parts.Add(Loc.T("preset.desc.recvOnly"));

            if (!(spec.Zone && spec.Chat && spec.Lobby))
            {
                var channels = new List<string>();
                if (spec.Zone) channels.Add("Zone");
                if (spec.Chat) channels.Add("Chat");
                if (spec.Lobby) channels.Add("Lobby");
                parts.Add(channels.Count == 0
                    ? Loc.T("preset.desc.nothing")
                    : Loc.F("preset.desc.channels", string.Join(" / ", channels)));
            }

            if (spec.KnownOnly)
                parts.Add(Loc.T("filter.knownOnly"));

            return parts.Count == 0 ? Loc.T("preset.desc.none") : string.Join("\n", parts.Distinct());
        }

        private void DrawFilterPresetButton()
        {
            var style = ImGui.GetStyle();
            float em = ImGui.GetFontSize();

            ImGui.SameLine(0, style.ItemInnerSpacing.X);
            if (ImGuiComponents.IconButton("filterPresets", FontAwesomeIcon.Bookmark))
            {
                _deletedPreset = null;
                ImGui.OpenPopup("FilterPresetsPopup");
            }
            Tooltip(Loc.T("preset.button.tip"));

            ImGui.SetNextWindowSizeConstraints(new Vector2(em * 20f, 0f), new Vector2(em * 32f, em * 40f));
            if (!ImGui.BeginPopup("FilterPresetsPopup"))
                return;

            DrawFilterPresetsPopup();
            ImGui.EndPopup();
        }

        private void DrawFilterPresetsPopup()
        {
            var cfg = Plugin.Configuration;
            var style = ImGui.GetStyle();
            float em = ImGui.GetFontSize();
            var current = CurrentFilterSpec();
            float iconButtonWidth = ImGui.GetFrameHeight() + style.FramePadding.X * 2f;

            ImGui.TextDisabled(Loc.T("preset.title"));
            ImGui.Separator();

            if (cfg.FilterPresets.Count == 0 && _deletedPreset == null)
            {
                ImGui.PushTextWrapPos(0f);
                ImGui.TextDisabled(Loc.T("preset.empty"));
                ImGui.PopTextWrapPos();
            }

            // 点方案名称 = 应用（当前正在生效的方案会高亮）；右侧垃圾桶 = 删除，可撤销。
            int deleteIndex = -1;
            for (int i = 0; i < cfg.FilterPresets.Count; i++)
            {
                var preset = cfg.FilterPresets[i];
                var spec = preset.ToSpec();
                float width = Math.Max(ImGui.GetContentRegionAvail().X - iconButtonWidth - style.ItemSpacing.X, em * 8f);

                ImGui.AlignTextToFramePadding();
                if (ImGui.Selectable($"{preset.Name}###filterPreset{i}", spec == current, ImGuiSelectableFlags.None, new Vector2(width, 0f)))
                {
                    ApplyFilterSpec(spec);
                    SetStatus(Loc.F("preset.applied", preset.Name));
                }
                Tooltip(DescribeFilter(spec));

                ImGui.SameLine();
                if (ImGuiComponents.IconButton($"deleteFilterPreset{i}", FontAwesomeIcon.Trash))
                    deleteIndex = i;
                Tooltip(Loc.T("preset.delete.tip"));
            }

            if (deleteIndex >= 0)
            {
                _deletedPreset = cfg.FilterPresets[deleteIndex];
                _deletedPresetIndex = deleteIndex;
                cfg.FilterPresets.RemoveAt(deleteIndex);
                cfg.Save();
            }

            if (_deletedPreset != null)
            {
                ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled(Loc.F("preset.deleted", _deletedPreset.Name));
                ImGui.SameLine();
                if (ImGui.Button($"{Loc.T("preset.undo")}###undoDeleteFilterPreset"))
                {
                    cfg.FilterPresets.Insert(Math.Min(_deletedPresetIndex, cfg.FilterPresets.Count), _deletedPreset);
                    _deletedPreset = null;
                    cfg.Save();
                }
            }

            ImGuiHelpers.ScaledDummy(new Vector2(0, 2));
            ImGui.Separator();

            // 保存：先让人看到将要保存的是什么，再起名字。
            ImGui.TextDisabled(Loc.T("preset.save.title"));
            ImGui.PushTextWrapPos(0f);
            ImGui.TextUnformatted(DescribeFilter(current));
            ImGui.PopTextWrapPos();

            var name = _presetNameInput.Trim();
            bool exists = cfg.FilterPresets.Exists(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            var saveLabel = Loc.T(exists ? "preset.overwrite" : "preset.save");
            float saveWidth = ImGui.CalcTextSize(saveLabel).X + style.FramePadding.X * 2f;

            ImGui.SetNextItemWidth(Math.Max(ImGui.GetContentRegionAvail().X - saveWidth - style.ItemSpacing.X, em * 8f));
            bool submitted = ImGui.InputTextWithHint("###filterPresetName", Loc.T("preset.name.hint"), ref _presetNameInput,
                MaxPresetNameLength, ImGuiInputTextFlags.EnterReturnsTrue);

            ImGui.SameLine();
            ImGui.BeginDisabled(name.Length == 0);
            submitted |= ImGui.Button($"{saveLabel}###saveFilterPreset");
            ImGui.EndDisabled();

            if (submitted && name.Length > 0)
            {
                if (SaveFilterPreset(name, current, true) == PresetSaveResult.Full)
                {
                    SetStatus(Loc.F("preset.full", MaxFilterPresets), true);
                }
                else
                {
                    SetStatus(Loc.F("preset.saved", name));
                    _presetNameInput = "";
                    _deletedPreset = null;
                }

                ImGui.CloseCurrentPopup();
            }
        }

        // ---------------------------------------------------------------- 高级选项（默认折叠）

        private void DrawAdvancedPanel()
        {
            var cfg = Plugin.Configuration;
            bool active = !string.IsNullOrWhiteSpace(_actorControlIdFilterText) || cfg.LogSendPacketNativeCallstack;

            // 折叠时也要让人知道里面有正在生效的选项。
            var title = active ? Loc.T("adv.title.active") : Loc.T("adv.title");
            if (!ImGui.CollapsingHeader($"{title}###advancedPanel"))
                return;

            var style = ImGui.GetStyle();
            float inputWidth = Math.Clamp(ImGui.GetContentRegionAvail().X * 0.34f,
                ImGui.GetFontSize() * 10f, ImGui.GetFontSize() * 26f);

            ImGui.AlignTextToFramePadding();
            ImGui.TextUnformatted(Loc.T("adv.actorControl"));
            ImGui.SameLine();
            ImGui.SetNextItemWidth(inputWidth);
            ImGui.InputTextWithHint("###actorControlIdFilter", Loc.T("adv.actorControl.hint"), ref _actorControlIdFilterText, 128);
            Tooltip(Loc.T("adv.actorControl.tip"));
            ImGui.SameLine(0, style.ItemInnerSpacing.X);
            ImGui.BeginDisabled(string.IsNullOrEmpty(_actorControlIdFilterText));
            if (ImGuiComponents.IconButton("clearActorFilter", FontAwesomeIcon.Times))
                _actorControlIdFilterText = "";
            ImGui.EndDisabled();
            Tooltip(Loc.T("filter.clear"));

            bool logStack = cfg.LogSendPacketNativeCallstack;
            if (ImGui.Checkbox($"{Loc.T("adv.trace")}###logNativeStack", ref logStack))
            {
                cfg.LogSendPacketNativeCallstack = logStack;
                cfg.Save();
            }
            Tooltip(Loc.T("adv.trace.tip"));

            ImGui.SameLine();
            ImGui.BeginDisabled(!logStack);
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 12f);
            var traceFilter = cfg.LogSendPacketOpcodeFilter;
            if (ImGui.InputTextWithHint("###sendStackOpcodeFilter", Loc.T("adv.trace.hint"), ref traceFilter, 32))
            {
                cfg.LogSendPacketOpcodeFilter = traceFilter.Trim();
                cfg.Save();
            }
            ImGui.EndDisabled();
            Tooltip(Loc.T("adv.trace.hint.tip"));

            ImGui.Separator();
        }

        // ---------------------------------------------------------------- 会话标签

        private void DrawSessionTabs()
        {
            if (!ImGui.BeginTabBar("SessionTabs", ImGuiTabBarFlags.Reorderable | ImGuiTabBarFlags.FittingPolicyScroll | ImGuiTabBarFlags.AutoSelectNewTabs))
                return;

            for (int i = 0; i < _sessions.Count; i++)
            {
                var session = _sessions[i];
                bool isLive = session == _activeSession;

                var tabFlags = ImGuiTabItemFlags.None;
                if (_pendingSessionSwitch == session.SessionId)
                {
                    tabFlags |= ImGuiTabItemFlags.SetSelected;
                    _pendingSessionSwitch = 0;
                }

                // 正在接收新包的会话带一个小圆点标记，且不能关闭。
                if (isLive)
                    tabFlags |= ImGuiTabItemFlags.UnsavedDocument;

                var label = $"{Loc.F("session.tab", session.SessionName, session.Packets.Count)}###Session{session.SessionId}";

                bool isOpen = true;
                bool tabVisible = isLive
                    ? ImGui.BeginTabItem(label, tabFlags)
                    : ImGui.BeginTabItem(label, ref isOpen, tabFlags);

                if (tabVisible)
                {
                    SwitchSession(session);
                    ImGui.EndTabItem();
                }

                if (!isOpen && !isLive && _sessions.Count > 1)
                {
                    if (_currentSession == session)
                        SwitchSession(_activeSession);

                    if (_undoSession == session)
                    {
                        _undoSession = null;
                        _undoPackets = null;
                    }

                    session.Dispose();
                    _sessions.RemoveAt(i);
                    _packetsVersion++;
                    break;
                }
            }

            ImGui.EndTabBar();
        }

        // ---------------------------------------------------------------- 列表 / 详情分栏

        private void DrawSplitView(Vector2 size)
        {
            var cfg = Plugin.Configuration;
            var style = ImGui.GetStyle();
            float fontSize = ImGui.GetFontSize();

            // 窗口较窄时改为上下排列，小窗口也能用。
            bool stacked = size.X < fontSize * 46f;
            float splitter = Math.Max(4f, fontSize * 0.35f);

            float total = stacked
                ? size.Y - splitter - style.ItemSpacing.Y * 2f
                : size.X - splitter;
            float minPane = stacked ? fontSize * 5f : fontSize * 14f;
            float ratio = Math.Clamp(cfg.ListPanelRatio, 0.15f, 0.85f);
            float first = total * ratio;
            if (total > minPane * 2f)
                first = Math.Clamp(first, minPane, total - minPane);
            else
                first = total * 0.5f;
            first = MathF.Floor(Math.Max(first, 1f));
            float second = MathF.Floor(Math.Max(total - first, 1f));

            if (stacked)
            {
                ImGui.BeginChild("PacketListPanel", new Vector2(size.X, first), true);
                DrawPacketList();
                ImGui.EndChild();

                DrawSplitter(new Vector2(size.X, splitter), true, total);

                ImGui.BeginChild("PacketDetailPanel", new Vector2(size.X, second), true);
                DrawPacketDetail();
                ImGui.EndChild();
            }
            else
            {
                ImGui.BeginChild("PacketListPanel", new Vector2(first, size.Y), true);
                DrawPacketList();
                ImGui.EndChild();

                ImGui.SameLine(0, 0);
                DrawSplitter(new Vector2(splitter, size.Y), false, total);
                ImGui.SameLine(0, 0);

                ImGui.BeginChild("PacketDetailPanel", new Vector2(second, size.Y), true);
                DrawPacketDetail();
                ImGui.EndChild();
            }
        }

        private void DrawSplitter(Vector2 size, bool stacked, float total)
        {
            var cfg = Plugin.Configuration;
            var pos = ImGui.GetCursorScreenPos();

            ImGui.InvisibleButton("###Splitter", size);
            bool hovered = ImGui.IsItemHovered();
            bool active = ImGui.IsItemActive();

            if (hovered || active)
                ImGui.SetMouseCursor(stacked ? ImGuiMouseCursor.ResizeNs : ImGuiMouseCursor.ResizeEw);

            if (active && total > 1f)
            {
                var delta = ImGui.GetIO().MouseDelta;
                cfg.ListPanelRatio = Math.Clamp(cfg.ListPanelRatio + (stacked ? delta.Y : delta.X) / total, 0.15f, 0.85f);
            }

            if (ImGui.IsItemDeactivated())
                cfg.Save();

            // 双击恢复默认比例
            if (hovered && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
            {
                cfg.ListPanelRatio = 0.5f;
                cfg.Save();
            }

            ImGui.GetWindowDrawList().AddRectFilled(pos, pos + size,
                ImGui.GetColorU32(active ? ImGuiCol.SeparatorActive : hovered ? ImGuiCol.SeparatorHovered : ImGuiCol.Separator));
        }

        // ---------------------------------------------------------------- 包列表

        private void DrawPacketList()
        {
            var filtered = GetFilteredPackets();
            int total = _currentSession.Packets.Count;

            // MCP 请求定位某个包：等会话切换完成后再选中并滚动过去。
            if (_pendingShowPacket != null && _pendingSessionSwitch == 0)
            {
                var target = _pendingShowPacket;
                _pendingShowPacket = null;
                if (_currentSession.Packets.Contains(target))
                {
                    _selectedPackets.Clear();
                    _selectedPackets.Add(target);
                    _selectedPacket = target;
                    _lastClickedPacket = target;
                    _scrollToBottom = false;
                    int index = filtered.IndexOf(target);
                    if (index >= 0)
                        _scrollToIndex = index;
                }
            }

            if (filtered.Count == 0)
            {
                DrawListEmptyState(total);
                _listAtBottom = true;
                return;
            }

            var style = ImGui.GetStyle();
            float rowHeight = ImGui.GetTextLineHeight() + style.CellPadding.Y * 2f;
            float pad = style.CellPadding.X * 2f + ImGui.GetFontSize() * 0.5f;

            var flags = ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.BordersOuterH | ImGuiTableFlags.RowBg |
                        ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable | ImGuiTableFlags.Reorderable |
                        ImGuiTableFlags.Hideable | ImGuiTableFlags.SizingFixedFit;

            if (ImGui.BeginTable("PacketTableV2", 7, flags))
            {
                // 列宽按字体大小计算，不写死像素；表头右键可以隐藏 / 显示列，拖动可以调整顺序。
                ImGui.TableSetupScrollFreeze(0, 1);
                ImGui.TableSetupColumn($"{Loc.T("col.time")}###colTime", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("00:00:00.000").X + pad);
                ImGui.TableSetupColumn($"{Loc.T("col.dir")}###colDir", ImGuiTableColumnFlags.WidthFixed,
                    Math.Max(ImGui.CalcTextSize(Loc.T("dir.send")).X, ImGui.CalcTextSize(Loc.T("dir.recv")).X) + pad);
                ImGui.TableSetupColumn("Opcode###colOpcode", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("0x0000").X + pad);
                ImGui.TableSetupColumn($"{Loc.T("col.name")}###colName", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn($"{Loc.T("col.length")}###colLength", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("000000").X + pad);
                ImGui.TableSetupColumn($"{Loc.T("col.channel")}###colChannel", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("Lobby").X + pad);
                ImGui.TableSetupColumn($"{Loc.T("col.segment")}###colSegment",
                    ImGuiTableColumnFlags.WidthFixed | ImGuiTableColumnFlags.DefaultHide, ImGui.CalcTextSize("KeepAliveResponse").X + pad);
                ImGui.TableHeadersRow();

                // 键盘移动选择时，把选中的行滚进可视范围。
                bool scrolledToIndex = false;
                if (_scrollToIndex >= 0 && _scrollToIndex < filtered.Count)
                {
                    float rowTop = _scrollToIndex * rowHeight;
                    float scrollY = ImGui.GetScrollY();
                    float minScroll = rowHeight * 2f + (_scrollToIndex + 1) * rowHeight - ImGui.GetWindowHeight();
                    if (scrollY > rowTop)
                        ImGui.SetScrollY(rowTop);
                    else if (scrollY < minScroll)
                        ImGui.SetScrollY(minScroll);
                    scrolledToIndex = true;
                }
                _scrollToIndex = -1;

                // 只绘制可见的行，几千个包也不会卡。
                EnsureClipper();
                _clipper.Begin(filtered.Count);
                while (_clipper.Step())
                {
                    for (int i = _clipper.DisplayStart; i < _clipper.DisplayEnd; i++)
                    {
                        if (i >= 0 && i < filtered.Count)
                            DrawPacketRow(filtered, i);
                    }
                }
                _clipper.End();

                // 自动滚动：只有停在底部时才跟随最新的包；向上滚动查看时不会被拉回去。
                bool atBottom = ImGui.GetScrollY() >= ImGui.GetScrollMaxY() - 1f;
                if (_scrollToBottom)
                {
                    ImGui.SetScrollHereY(1.0f);
                    _scrollToBottom = false;
                    atBottom = true;
                }
                else if (Plugin.Configuration.AutoScroll && atBottom && !scrolledToIndex)
                {
                    ImGui.SetScrollHereY(1.0f);
                }
                _listAtBottom = atBottom;

                ImGui.EndTable();
            }

            if (_openContextMenu)
            {
                ImGui.OpenPopup("PacketContextMenu");
                _openContextMenu = false;
            }

            if (ImGui.BeginPopup("PacketContextMenu"))
            {
                DrawPacketContextMenu();
                ImGui.EndPopup();
            }

            HandleListShortcuts(filtered);
        }

        private void DrawListEmptyState(int total)
        {
            ImGuiHelpers.ScaledDummy(new Vector2(0, 12));
            ImGui.PushTextWrapPos(0f);

            if (total > 0)
            {
                // 有包但全被过滤掉了：说明原因并给出一键恢复。
                ImGui.TextColored(WarnColor, Loc.F("list.empty.filtered", total));
                ImGui.PopTextWrapPos();
                if (ImGui.Button($"{Loc.T("filter.reset")}###emptyResetFilters"))
                    ResetFilters();
                return;
            }

            if (_currentSession != _activeSession)
                ImGui.TextDisabled(Loc.T("list.empty.oldSession"));
            else if (IsCapturing)
                ImGui.TextDisabled(Loc.T("list.empty.waiting"));
            else
                ImGui.TextColored(WarnColor, Loc.T("list.empty.paused"));

            ImGui.PopTextWrapPos();
        }

        private void DrawPacketRow(List<PacketInfo> filtered, int i)
        {
            var packet = filtered[i];
            bool isSend = packet.Direction == PacketDirection.Send;
            bool isSelected = _selectedPackets.Contains(packet);

            ImGui.TableNextRow();
            // 方向只做很淡的底色，选中行用主题自带的高亮色（不再用整行大红）。
            ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg1, ImGui.GetColorU32(isSend ? SendRowTint : RecvRowTint));

            ImGui.TableNextColumn();
            if (ImGui.Selectable($"###pkt{i}", isSelected, ImGuiSelectableFlags.SpanAllColumns))
                HandleRowClick(filtered, i, packet);

            // 右键未选中的包时，先把它设为唯一选中项。
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
            {
                if (!_selectedPackets.Contains(packet))
                {
                    _selectedPackets.Clear();
                    _selectedPackets.Add(packet);
                    _selectedPacket = packet;
                    _lastClickedPacket = packet;
                }
                _contextPacket = packet;
                _openContextMenu = true;
            }

            ImGui.SameLine(0, 0);
            ImGui.TextUnformatted(packet.TimeString);

            ImGui.TableNextColumn();
            ImGui.TextColored(isSend ? SendColor : RecvColor, DirectionLabel(packet.Direction));

            ImGui.TableNextColumn();
            ImGui.TextUnformatted($"0x{packet.Opcode:X4}");

            ImGui.TableNextColumn();
            if (packet.OpcodeName == "Unknown")
                ImGui.TextDisabled(packet.OpcodeName); // "Unknown" 不翻译：过滤时可以直接按它匹配
            else
                ImGui.TextUnformatted(packet.OpcodeName);

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(packet.PayloadLength.ToString(CultureInfo.InvariantCulture));

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(packet.Channel.ToString());

            ImGui.TableNextColumn();
            ImGui.TextUnformatted(packet.Segment.ToString());
        }

        private void HandleRowClick(List<PacketInfo> filtered, int i, PacketInfo packet)
        {
            var io = ImGui.GetIO();

            int anchorIndex = _lastClickedPacket == null ? -1 : filtered.IndexOf(_lastClickedPacket);
            if (io.KeyShift && anchorIndex >= 0)
            {
                // Shift：选择范围
                int start = Math.Min(anchorIndex, i);
                int end = Math.Max(anchorIndex, i);

                if (!io.KeyCtrl)
                    _selectedPackets.Clear();

                for (int j = start; j <= end; j++)
                    _selectedPackets.Add(filtered[j]);
            }
            else if (io.KeyCtrl)
            {
                // Ctrl：切换单个
                if (!_selectedPackets.Remove(packet))
                    _selectedPackets.Add(packet);
                _lastClickedPacket = packet;
            }
            else
            {
                _selectedPackets.Clear();
                _selectedPackets.Add(packet);
                _lastClickedPacket = packet;
            }

            _selectedPacket = _selectedPackets.Contains(packet)
                ? packet
                : _selectedPackets.OrderByDescending(p => p.Timestamp).FirstOrDefault();
        }

        private void SelectSingle(List<PacketInfo> filtered, int index)
        {
            if (index < 0 || index >= filtered.Count)
                return;

            var packet = filtered[index];
            _selectedPackets.Clear();
            _selectedPackets.Add(packet);
            _selectedPacket = packet;
            _lastClickedPacket = packet;
            _scrollToIndex = index;
        }

        private void HandleListShortcuts(List<PacketInfo> filtered)
        {
            if (!ImGui.IsWindowFocused(ImGuiFocusedFlags.ChildWindows) || ImGui.IsAnyItemActive())
                return;

            // 记下「列表正拥有键盘焦点」，OnFrameworkUpdate 据此拦截 ↑ / ↓。
            _listFocusTick = Environment.TickCount64;

            var io = ImGui.GetIO();

            if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.C, false) && _selectedPackets.Count > 0)
                CopySelectedPacketsAsJson();

            if (io.KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.A, false))
            {
                _selectedPackets.Clear();
                foreach (var packet in filtered)
                    _selectedPackets.Add(packet);
                _selectedPacket ??= filtered.Count > 0 ? filtered[^1] : null;
            }

            if (ImGui.IsKeyPressed(ImGuiKey.Delete, false) && _selectedPackets.Count > 0)
                DeleteSelectedPackets();

            if (filtered.Count > 0 && !io.KeyCtrl)
            {
                int current = _selectedPacket == null ? -1 : filtered.IndexOf(_selectedPacket);
                if (ImGui.IsKeyPressed(ImGuiKey.DownArrow, true))
                    SelectSingle(filtered, current < 0 ? 0 : Math.Min(current + 1, filtered.Count - 1));
                else if (ImGui.IsKeyPressed(ImGuiKey.UpArrow, true))
                    SelectSingle(filtered, current < 0 ? filtered.Count - 1 : Math.Max(current - 1, 0));
            }
        }

        private void DrawPacketContextMenu()
        {
            var packet = _contextPacket;
            if (packet == null || !_currentSession.Packets.Contains(packet))
            {
                ImGui.CloseCurrentPopup();
                return;
            }

            int selected = _selectedPackets.Count;
            bool known = packet.OpcodeName != "Unknown" && !string.IsNullOrWhiteSpace(packet.OpcodeName);
            var opcodeHex = $"0x{packet.Opcode:X4}";
            var filterTerm = known ? packet.OpcodeName : opcodeHex;
            // 精确匹配：隐藏 DOWN_Init 时不会连带隐藏 DOWN_InitZone。
            var filterExpr = PacketFilter.ExactTerm(filterTerm);

            ImGui.TextDisabled(known ? $"{packet.OpcodeName}  {opcodeHex}" : opcodeHex);
            ImGui.Separator();

            if (ImGui.MenuItem($"{Loc.F("menu.copyJson", selected)}###ctxCopyJson", "Ctrl+C"))
                CopySelectedPacketsAsJson();

            if (ImGui.MenuItem($"{Loc.T("menu.copyHex")}###ctxCopyHex"))
                CopyText(Convert.ToHexString(packet.GetPayloadData()), Loc.T("what.hex"));

            if (ImGui.MenuItem($"{Loc.F("menu.copyOpcode", opcodeHex)}###ctxCopyOpcode"))
                CopyText(opcodeHex, opcodeHex);

            if (known && ImGui.MenuItem($"{Loc.F("menu.copyName", packet.OpcodeName)}###ctxCopyName"))
                CopyText(packet.OpcodeName, packet.OpcodeName);

            ImGui.Separator();

            // 直接从包生成过滤条件，不用手打 Opcode。
            if (ImGui.MenuItem($"{Loc.F("menu.filterOnly", filterTerm)}###ctxFilterOnly"))
                _filterText = filterExpr;

            if (ImGui.MenuItem($"{Loc.F("menu.filterExclude", filterTerm)}###ctxFilterExclude"))
            {
                _filterText = string.IsNullOrWhiteSpace(_filterText)
                    ? $"!{filterExpr}"
                    : $"{_filterText.TrimEnd().TrimEnd(',', '，')}, !{filterExpr}";
            }

            ImGui.Separator();

            // 只有 Zone 通道的发包可以重发；不可用时置灰并说明原因，而不是点了没反应。
            bool canResend = packet.Direction == PacketDirection.Send &&
                             packet.Channel == PacketChannel.Zone &&
                             packet.Segment == SegmentType.Ipc;
            ImGui.BeginDisabled(!canResend);
            if (ImGui.MenuItem($"{Loc.T("menu.resend")}###ctxResend"))
                OpenResendWindow(packet);
            ImGui.EndDisabled();
            if (!canResend)
                Tooltip(Loc.T("menu.resend.disabled"));

            ImGui.Separator();

            if (ImGui.MenuItem($"{Loc.F("menu.delete", selected)}###ctxDelete", "Del"))
                DeleteSelectedPackets();
        }

        // ---------------------------------------------------------------- 状态栏

        private void DrawStatusBar()
        {
            var cfg = Plugin.Configuration;
            int total = _currentSession.Packets.Count;
            int shown = _filtered.Count;
            int selected = _selectedPackets.Count;

            bool autoScroll = cfg.AutoScroll;
            if (ImGui.Checkbox($"{Loc.T("status.autoScroll")}###autoScroll", ref autoScroll))
            {
                cfg.AutoScroll = autoScroll;
                cfg.Save();
                if (autoScroll)
                    _scrollToBottom = true;
            }
            Tooltip(Loc.T("status.autoScroll.tip"));

            if (!_listAtBottom && shown > 0)
            {
                ImGui.SameLine();
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.ArrowDown, $"{Loc.T("status.jumpLatest")}###jumpLatest"))
                    _scrollToBottom = true;
                Tooltip(Loc.T("status.jumpLatest.tip"));
            }

            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            ImGui.TextDisabled("|");
            ImGui.SameLine();
            ImGui.AlignTextToFramePadding();
            if (shown != total)
                ImGui.TextColored(WarnColor, Loc.F("status.shownOf", shown, total));
            else
                ImGui.TextUnformatted(Loc.F("status.total", total));

            if (selected > 0)
            {
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(Loc.F("status.selected", selected));
            }

            if (CanUndo)
            {
                ImGui.SameLine();
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Undo, $"{Loc.F("status.undo", _undoPackets!.Count)}###undo"))
                    Undo();
            }

            if (!string.IsNullOrEmpty(_statusText) && DateTime.Now < _statusUntil)
            {
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled("|");
                ImGui.SameLine();
                ImGui.AlignTextToFramePadding();
                ImGui.TextColored(_statusIsError ? ErrorColor : OkColor, _statusText);
                Tooltip(_statusText);
            }
        }

        // ---------------------------------------------------------------- 过滤逻辑

        private List<PacketInfo> GetFilteredPackets()
        {
            var cfg = Plugin.Configuration;
            var key = new FilterKey(
                _currentSession.SessionId, _packetsVersion, _filterText, _actorControlIdFilterText,
                cfg.ShowSendPackets, cfg.ShowReceivePackets,
                cfg.ShowZonePackets, cfg.ShowChatPackets, cfg.ShowLobbyPackets, cfg.ShowOnlyKnownOpcodes);

            // 条件和数据都没变时复用上一帧的结果，不必每帧重新过滤。
            if (_filterValid && key == _filterKey)
                return _filtered;

            var filter = new PacketFilter(CurrentFilterSpec());
            var result = new List<PacketInfo>(_currentSession.Packets.Count);

            foreach (var p in _currentSession.Packets)
            {
                if (filter.Matches(p))
                    result.Add(p);
            }

            _filtered = result;
            _filterKey = key;
            _filterValid = true;
            return result;
        }

        private void SaveCurrentSessionLog()
        {
            try
            {
                var safeSessionName = string.Concat(_currentSession.SessionName.Select(ch =>
                    Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
                var fileName = $"{safeSessionName}_{DateTime.Now:yyyyMMdd_HHmmss}.log";
                var filePath = Path.Combine(GetLogDirectoryPath(), fileName);

                File.WriteAllLines(filePath, _currentSession.Packets.Select(FormatPacketLogLine));

                SetStatus(Loc.F("status.savedLog", _currentSession.Packets.Count, fileName));
            }
            catch (Exception ex)
            {
                SetStatus(Loc.F("status.saveFailed", ex.Message), true);
            }
        }

        private void OpenLogDirectory()
        {
            try
            {
                var logDirectory = GetLogDirectoryPath();
                Process.Start(new ProcessStartInfo
                {
                    FileName = logDirectory,
                    UseShellExecute = true
                });

                SetStatus(Loc.T("status.openedLogDir"));
            }
            catch (Exception ex)
            {
                SetStatus(Loc.F("status.openLogDirFailed", ex.Message), true);
            }
        }

        private string GetLogDirectoryPath()
        {
            var configDirectory = Plugin.PluginInterface.ConfigFile.Directory?.FullName;
            if (string.IsNullOrWhiteSpace(configDirectory))
                throw new InvalidOperationException("Config directory unavailable.");

            var logDirectory = Path.Combine(configDirectory, "packet-logs");
            Directory.CreateDirectory(logDirectory);
            return logDirectory;
        }

        private static string FormatPacketLogLine(PacketInfo packet)
        {
            var direction = packet.Direction == PacketDirection.Send ? "SEND" : "RECV";
            var payload = packet.GetPayloadData().ToArray();
            var payloadLength = payload.Length;
            var rawHex = payload.Length == 0
                ? string.Empty
                : Convert.ToHexString(payload);
            var sourceTarget = (packet.SourceID, packet.TargetID);

            var opcodeName = string.IsNullOrWhiteSpace(packet.OpcodeName) || packet.OpcodeName == "Unknown"
                                 ? "unnamed"
                                 : packet.OpcodeName;

            return string.Join("|",
                packet.Timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture),
                packet.Channel,
                packet.Segment,
                direction,
                $"0x{packet.Opcode:X4}",
                opcodeName,
                payloadLength.ToString(CultureInfo.InvariantCulture),
                $"0x{sourceTarget.SourceID:X8}",
                $"0x{sourceTarget.TargetID:X8}",
                rawHex);
        }

        // ---------------------------------------------------------------- 详情面板

        private void DrawPacketDetail()
        {
            var packet = _selectedPacket;
            if (packet == null || packet.RawData == null)
            {
                // 空状态：告诉用户下一步做什么，而不是留一片空白。
                ImGuiHelpers.ScaledDummy(new Vector2(0, 12));
                ImGui.PushTextWrapPos(0f);
                ImGui.TextDisabled(Loc.T("detail.empty"));
                ImGui.Spacing();
                ImGui.TextDisabled(Loc.T("detail.empty.tips"));
                ImGui.PopTextWrapPos();
                return;
            }

            bool isSend = packet.Direction == PacketDirection.Send;
            bool known = packet.OpcodeName != "Unknown" && !string.IsNullOrWhiteSpace(packet.OpcodeName);

            ImGui.TextColored(isSend ? SendColor : RecvColor, DirectionLabel(packet.Direction));
            ImGui.SameLine();
            ImGui.TextUnformatted(known ? packet.OpcodeName : "Unknown");
            ImGui.SameLine();
            ImGui.TextDisabled($"0x{packet.Opcode:X4}");

            if (ImGui.CollapsingHeader($"{Loc.T("detail.summary")}###detailSummary", ImGuiTreeNodeFlags.DefaultOpen))
                DrawPacketSummary(packet);

            if (ImGui.BeginTabBar("PacketDetailTabs"))
            {
                if (ImGui.BeginTabItem($"{Loc.T("detail.tab.struct")}###tabStruct"))
                {
                    DrawStructView(packet);
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem($"{Loc.T("detail.tab.hex")}###tabHex"))
                {
                    DrawHexView(packet);
                    ImGui.EndTabItem();
                }

                ImGui.EndTabBar();
            }
        }

        private void DrawPacketSummary(PacketInfo packet)
        {
            // 宽度够就排两组「名称 / 值」，窄了就只排一组。
            int pairs = ImGui.GetContentRegionAvail().X > ImGui.GetFontSize() * 32f ? 2 : 1;

            if (!ImGui.BeginTable("PacketSummary", pairs * 2, ImGuiTableFlags.SizingFixedFit | ImGuiTableFlags.NoSavedSettings))
                return;

            for (int i = 0; i < pairs; i++)
            {
                ImGui.TableSetupColumn($"###sumLabel{i}", ImGuiTableColumnFlags.WidthFixed);
                ImGui.TableSetupColumn($"###sumValue{i}", ImGuiTableColumnFlags.WidthStretch);
            }

            SummaryItem("time", Loc.T("detail.time"), packet.Timestamp.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture));
            SummaryItem("opcode", "Opcode", $"0x{packet.Opcode:X4} ({packet.Opcode})");
            SummaryItem("channel", Loc.T("detail.channel"), $"{packet.Channel} / {packet.Segment}");
            SummaryItem("length", Loc.T("detail.length"), $"{packet.PayloadLength} (0x{packet.PayloadLength:X})");
            SummaryItem("totalLength", Loc.T("detail.totalLength"), $"{packet.PacketLength} (0x{packet.PacketLength:X})");
            SummaryItem("source", "SourceID", $"0x{packet.SourceID:X8}");
            SummaryItem("target", "TargetID", $"0x{packet.TargetID:X8}");
            if (packet.Direction == PacketDirection.Send)
                SummaryItem("priority", "Priority", packet.Priority.ToString(CultureInfo.InvariantCulture));

            ImGui.EndTable();
        }

        private void SummaryItem(string id, string label, string value)
        {
            ImGui.TableNextColumn();
            ImGui.TextDisabled(label);

            ImGui.TableNextColumn();
            if (ImGui.Selectable($"{value}###sum_{id}"))
                CopyText(value, label);
            Tooltip(Loc.T("common.clickToCopy"));
        }

        // ---------------------------------------------------------------- 十六进制

        private string[] GetHexLines(PacketInfo packet, bool includeHeader)
        {
            if (_hexCachePacket == packet && _hexCacheHeader == includeHeader)
                return _hexCacheLines;

            _hexCachePacket = packet;
            _hexCacheHeader = includeHeader;
            _hexCacheLines = packet.GetHexDump(includeHeader)
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            return _hexCacheLines;
        }

        private static byte[] GetViewBytes(PacketInfo packet, bool includeHeader) =>
            includeHeader ? packet.RawData : packet.GetPayloadData().ToArray();

        private void DrawHexToolbar(PacketInfo packet)
        {
            _toolbarFirst = true;

            bool header = _showHexHeader;
            if (FlowCheckbox($"{Loc.T("hex.showHeader")}###hexShowHeader", ref header, Loc.T("hex.showHeader.tip")))
                _showHexHeader = header;

            bool compactBackup = _toolbarCompact;
            _toolbarCompact = false;

            if (ToolButton("copyHexDump", FontAwesomeIcon.Copy, Loc.T("hex.copyDump"), Loc.T("hex.copyDump.tip")))
                CopyText(string.Join(Environment.NewLine, GetHexLines(packet, _showHexHeader)), Loc.T("hex.copyDump"));

            if (ToolButton("copyCSharp", FontAwesomeIcon.Copy, "C# byte[]", Loc.T("hex.copyCSharp.tip")))
            {
                var bytes = GetViewBytes(packet, _showHexHeader);
                CopyText("byte[] data = new byte[] { " + string.Join(", ", bytes.Select(b => $"0x{b:X2}")) + " };", "C# byte[]");
            }

            if (ToolButton("copyRawHex", FontAwesomeIcon.Copy, Loc.T("hex.copyRaw"), Loc.T("hex.copyRaw.tip")))
                CopyText(Convert.ToHexString(GetViewBytes(packet, _showHexHeader)), Loc.T("hex.copyRaw"));

            _toolbarCompact = compactBackup;
        }

        private void DrawHexView(PacketInfo packet)
        {
            DrawHexToolbar(packet);
            DrawHexPane("HexDumpChild", packet, new Vector2(0, 0), -1, 0);
        }

        /// <summary>
        /// 十六进制视图。highlightStart / highlightLength 是要高亮的字节范围（相对当前显示的数据）。
        /// 每行格式见 PacketInfo.GetHexDump："XXXX: " + 16 个 "XX "（第 8 个后多一个空格）+ " " + ASCII。
        /// </summary>
        private void DrawHexPane(string id, PacketInfo packet, Vector2 size, int highlightStart, int highlightLength)
        {
            var lines = GetHexLines(packet, _showHexHeader);

            ImGui.BeginChild(id, size, true, ImGuiWindowFlags.HorizontalScrollbar);
            ImGui.PushFont(UiBuilder.MonoFont);
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(ImGui.GetStyle().ItemSpacing.X, 0f));

            float lineHeight = ImGui.GetTextLineHeight();
            float charWidth = ImGui.CalcTextSize("0").X;
            var drawList = ImGui.GetWindowDrawList();
            uint highlight = ImGui.GetColorU32(HighlightColor);
            int highlightEnd = highlightStart + highlightLength;

            // 高亮的字段不在可视范围内时，滚动过去。
            if (highlightLength > 0 && highlightStart != _lastScrolledHighlight)
            {
                float y = highlightStart / 16 * lineHeight;
                float scrollY = ImGui.GetScrollY();
                if (y < scrollY || y + lineHeight * 2f > scrollY + ImGui.GetWindowHeight())
                    ImGui.SetScrollY(Math.Max(0f, y - lineHeight));
                _lastScrolledHighlight = highlightStart;
            }
            else if (highlightLength <= 0)
            {
                _lastScrolledHighlight = -1;
            }

            EnsureClipper();
            _clipper.Begin(lines.Length, lineHeight);
            while (_clipper.Step())
            {
                for (int i = _clipper.DisplayStart; i < _clipper.DisplayEnd; i++)
                {
                    if (i < 0 || i >= lines.Length)
                        continue;

                    if (highlightLength > 0)
                    {
                        int lineStart = i * 16;
                        int from = Math.Max(highlightStart, lineStart);
                        int to = Math.Min(highlightEnd, lineStart + 16);
                        if (from < to)
                        {
                            var pos = ImGui.GetCursorScreenPos();
                            for (int j = from - lineStart; j < to - lineStart; j++)
                            {
                                float hexX = pos.X + (6 + j * 3 + (j >= 8 ? 1 : 0)) * charWidth;
                                drawList.AddRectFilled(new Vector2(hexX, pos.Y), new Vector2(hexX + charWidth * 2f, pos.Y + lineHeight), highlight);

                                float asciiX = pos.X + (56 + j) * charWidth;
                                drawList.AddRectFilled(new Vector2(asciiX, pos.Y), new Vector2(asciiX + charWidth, pos.Y + lineHeight), highlight);
                            }
                        }
                    }

                    ImGui.TextUnformatted(lines[i]);
                }
            }
            _clipper.End();

            ImGui.PopStyleVar();
            ImGui.PopFont();
            ImGui.EndChild();
        }

        private void EnsureClipper()
        {
            if (_clipperCreated)
                return;

            _clipper = ImGui.ImGuiListClipper();
            _clipperCreated = true;
        }

        // ---------------------------------------------------------------- 结构体

        private static string BuildStructTemplate(string opcodeName)
        {
            var name = string.IsNullOrWhiteSpace(opcodeName) || opcodeName == "Unknown" ? "YourOpcodeName" : opcodeName;
            return "[StructLayout(LayoutKind.Explicit, Size = 0x...)]\n" +
                   $"public unsafe struct {name}\n" +
                   "{\n" +
                   "    [FieldOffset(0x00)] public ushort Field1;\n" +
                   "    // ...\n" +
                   "}";
        }

        private List<PacketFieldEntry> GetStructFields(Type structType)
        {
            if (!_fieldCache.TryGetValue(structType, out var fields))
            {
                fields = PacketFieldFlattener.Flatten(structType);
                _fieldCache[structType] = fields;
            }

            return fields;
        }

        private static int GetFieldByteSize(Type type)
        {
            try
            {
                if (type.IsEnum)
                    type = Enum.GetUnderlyingType(type);
                if (type == typeof(bool))
                    return 1;
                if (type == typeof(char))
                    return 2;

                var size = Marshal.SizeOf(type);
                return size > 0 ? size : 1;
            }
            catch
            {
                return 1;
            }
        }

        private string FormatFieldValue(PacketInfo packet, Type structType, PacketFieldEntry entry, int headerOffset, out bool isError)
        {
            isError = false;
            var field = entry.Field;

            try
            {
                var fieldOffset = entry.Offset + headerOffset;

                if (PacketFieldFlattener.IsFixedArrayLike(field.FieldType))
                    return ReadFieldValue(packet.RawData, fieldOffset, field.FieldType, field.Name, structType);

                var value = ReadFieldValue(field.FieldType, packet.RawData, fieldOffset);

                if (field.FieldType == typeof(ushort) && field.Name.Contains("facing", StringComparison.OrdinalIgnoreCase))
                {
                    var rawFacing = (ushort)value;
                    var decodedFacing = CoordinateConverter.DecodeUShortHeading(rawFacing);
                    return $"0x{rawFacing:X4} ({decodedFacing:F6} rad)";
                }

                if (field.FieldType.IsEnum)
                {
                    var name = Enum.GetName(field.FieldType, value) ?? value.ToString();
                    var underlying = Enum.GetUnderlyingType(field.FieldType);
                    var numeric = Convert.ChangeType(value, underlying);
                    return $"{name} ({numeric})";
                }

                if (TryFormatWrapperDisplayValue(value, field.FieldType, out var wrapperDisplay))
                    return wrapperDisplay;

                return value?.ToString() ?? string.Empty;
            }
            catch (Exception e)
            {
                isError = true;
                return e.InnerException?.Message ?? e.Message;
            }
        }

        private (string Value, bool IsError)[] GetFieldValues(PacketInfo packet, Type structType, List<PacketFieldEntry> fields, int headerOffset)
        {
            // 字段值只在换了包 / 换了结构体时重新读取，不必每帧反射。
            if (_fieldValuesPacket == packet && _fieldValuesType == structType && _fieldValues.Length == fields.Count)
                return _fieldValues;

            var values = new (string Value, bool IsError)[fields.Count];
            for (int i = 0; i < fields.Count; i++)
            {
                var text = FormatFieldValue(packet, structType, fields[i], headerOffset, out var isError);
                values[i] = (text, isError);
            }

            _fieldValuesPacket = packet;
            _fieldValuesType = structType;
            _fieldValues = values;
            return values;
        }

        private void DrawStructView(PacketInfo packet)
        {
            var structType = FindStructType(packet.OpcodeName);
            var avail = ImGui.GetContentRegionAvail();
            float fontSize = ImGui.GetFontSize();

            if (structType == null)
            {
                // 没有结构体定义：说明原因、给出模板，下面仍然显示十六进制数据。
                ImGui.PushTextWrapPos(0f);
                ImGui.TextColored(WarnColor, Loc.F("struct.notFound", packet.OpcodeName));
                ImGui.TextDisabled(Loc.T("struct.notFound.hint"));
                ImGui.PopTextWrapPos();

                var template = BuildStructTemplate(packet.OpcodeName);
                if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Copy, $"{Loc.T("struct.copyTemplate")}###copyStructTemplate"))
                    CopyText(template, Loc.T("struct.copyTemplate"));
                Tooltip(template);

                DrawHexToolbar(packet);
                DrawHexPane("StructHexChild", packet, new Vector2(0, 0), -1, 0);
                return;
            }

            int headerOffset = packet.PacketHeaderSize;
            var fields = GetStructFields(structType);

            ImGui.TextColored(OkColor, structType.Name);
            ImGui.SameLine();
            ImGui.TextDisabled(headerOffset > 0
                ? Loc.F("struct.info.header", GetTypeSizeSafe(structType, 0), fields.Count, headerOffset)
                : Loc.F("struct.info", GetTypeSizeSafe(structType, 0), fields.Count));
            ImGui.SameLine();
            ImGuiComponents.HelpMarker(Loc.T("struct.help"));

            if (fields.Count == 0)
            {
                ImGui.TextColored(WarnColor, Loc.T("struct.noFields"));
                DrawHexPane("StructHexChild", packet, new Vector2(0, 0), -1, 0);
                return;
            }

            var values = GetFieldValues(packet, structType, fields, headerOffset);

            // 上面是字段表，下面是十六进制；高度不够时只显示字段表。
            avail = ImGui.GetContentRegionAvail();
            bool showHex = avail.Y > fontSize * 14f;
            float tableHeight = showHex ? MathF.Floor(avail.Y * 0.6f) : avail.Y;

            _highlightStart = -1;
            _highlightLength = 0;

            var style = ImGui.GetStyle();
            float pad = style.CellPadding.X * 2f + fontSize * 0.5f;
            var flags = ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.BordersOuterH | ImGuiTableFlags.RowBg |
                        ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingFixedFit;

            if (ImGui.BeginTable("StructFieldsV2", 4, flags, new Vector2(0, tableHeight)))
            {
                ImGui.TableSetupScrollFreeze(0, 1);
                ImGui.TableSetupColumn($"{Loc.T("struct.col.offset")}###colOffset", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("0x0000").X + pad);
                ImGui.TableSetupColumn($"{Loc.T("struct.col.field")}###colField", ImGuiTableColumnFlags.WidthStretch, 1.0f);
                ImGui.TableSetupColumn($"{Loc.T("struct.col.type")}###colType", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("UInt16Array").X + pad);
                ImGui.TableSetupColumn($"{Loc.T("struct.col.value")}###colValue", ImGuiTableColumnFlags.WidthStretch, 1.2f);
                ImGui.TableHeadersRow();

                for (int i = 0; i < fields.Count; i++)
                {
                    var entry = fields[i];
                    var (value, isError) = values[i];

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();

                    // 整行可点：点击复制值，悬停时在下方十六进制里高亮这个字段占用的字节。
                    if (ImGui.Selectable($"###fld{i}", false, ImGuiSelectableFlags.SpanAllColumns))
                        CopyText(value, entry.Path);

                    if (ImGui.IsItemHovered())
                    {
                        _highlightStart = entry.Offset + (_showHexHeader ? headerOffset : 0);
                        _highlightLength = GetFieldByteSize(entry.FieldType);

                        ImGui.BeginTooltip();
                        ImGui.TextUnformatted($"{entry.Path}  ({entry.FieldType.Name})");
                        ImGui.TextUnformatted(value);
                        ImGui.TextDisabled(Loc.T("common.clickToCopy"));
                        ImGui.EndTooltip();
                    }

                    ImGui.SameLine(0, 0);
                    ImGui.TextUnformatted($"0x{entry.Offset:X2}");

                    ImGui.TableNextColumn();
                    ImGui.TextUnformatted(entry.Path);

                    ImGui.TableNextColumn();
                    ImGui.TextDisabled(entry.FieldType.Name);

                    ImGui.TableNextColumn();
                    if (isError)
                        ImGui.TextColored(ErrorColor, value);
                    else
                        ImGui.TextUnformatted(value);
                }

                ImGui.EndTable();
            }

            if (showHex)
                DrawHexPane("StructHexChild", packet, new Vector2(0, 0), _highlightStart, _highlightLength);
        }

        public static object ReadFieldValue(Type type, byte[] data, int offset)
        {
            if (offset >= data.Length) return "Out of range";
            var method = typeof(StructConverter)
                         .GetMethod(nameof(StructConverter.FromBytesGeneric), BindingFlags.Static | BindingFlags.Public)
                         ?.MakeGenericMethod(type);

            return method.Invoke(null, [data, offset]);
        }

        public static class StructConverter
        {
            public static T FromBytesGeneric<T>(byte[] data, int offset) where T : struct
            {
                return MemoryMarshal.Cast<byte, T>(data.AsSpan(offset))[0];
            }
        }


        private Type? FindStructType(string opcodeName)
        {
            var result = PacketStructResolver.Resolve(opcodeName);
            if (result.Type != null)
            {
                return result.Type;
            }

            return null;
        }

        private static bool TryFormatWrapperDisplayValue(object value, Type wrapperType, out string display)
        {
            display = string.Empty;
            if (value == null || !wrapperType.IsValueType || wrapperType.IsPrimitive || wrapperType.IsEnum)
                return false;

            if (!TryExtractWrapperNumericValue(value, wrapperType, out var numericValue, out var numericType))
                return false;

            display = numericType switch
            {
                _ when numericType == typeof(byte) => $"0x{(byte)numericValue:X2}",
                _ when numericType == typeof(ushort) => $"0x{(ushort)numericValue:X4}",
                _ when numericType == typeof(uint) => $"0x{(uint)numericValue:X8}",
                _ when numericType == typeof(ulong) => $"0x{(ulong)numericValue:X16}",
                _ when numericType == typeof(short) => ((short)numericValue).ToString(CultureInfo.InvariantCulture),
                _ when numericType == typeof(int) => ((int)numericValue).ToString(CultureInfo.InvariantCulture),
                _ when numericType == typeof(long) => ((long)numericValue).ToString(CultureInfo.InvariantCulture),
                _ when numericType == typeof(float) => ((float)numericValue).ToString("F6", CultureInfo.InvariantCulture),
                _ when numericType == typeof(double) => ((double)numericValue).ToString("F6", CultureInfo.InvariantCulture),
                _ when numericType == typeof(nint) => $"0x{(nint)numericValue:X}",
                _ when numericType == typeof(IntPtr) => $"0x{(nint)numericValue:X}",
                _ => numericValue.ToString() ?? string.Empty
            };
            return true;
        }

        private static bool TryExtractWrapperNumericValue(object value, Type wrapperType, out object numericValue, out Type numericType)
        {
            numericValue = default!;
            numericType = typeof(void);

            var fields = wrapperType
                .GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(f => !f.IsStatic && IsSupportedNumericType(f.FieldType))
                .ToList();

            if (fields.Count == 1)
            {
                var fieldValue = fields[0].GetValue(value);
                if (fieldValue != null)
                {
                    numericType = fields[0].FieldType;
                    numericValue = fieldValue;
                    return true;
                }
            }

            var props = wrapperType
                .GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0 && IsSupportedNumericType(p.PropertyType))
                .ToList();

            if (props.Count == 1)
            {
                try
                {
                    var propValue = props[0].GetValue(value);
                    if (propValue != null)
                    {
                        numericType = props[0].PropertyType;
                        numericValue = propValue;
                        return true;
                    }
                }
                catch
                {
                    // ignore
                }
            }

            return false;
        }

        private static bool IsSupportedNumericType(Type type)
        {
            return type == typeof(byte) || type == typeof(ushort) || type == typeof(uint) || type == typeof(ulong)
                || type == typeof(short) || type == typeof(int) || type == typeof(long)
                || type == typeof(float) || type == typeof(double) || type == typeof(nint) || type == typeof(IntPtr)/* 鬼知道为什么他妈会自动重映射到这个不认nint */;
        }

        private static int GetTypeSizeSafe(Type type, int fallback)
        {
            try
            {
                var size = Marshal.SizeOf(type);
                return size > 0 ? size : fallback;
            }
            catch
            {
                return fallback;
            }
        }

        private unsafe string ReadFieldValue(byte[] data, int offset, Type fieldType, string fieldName, Type? structType = null, List<FieldInfo>? allFields = null)
        {
            if (offset >= data.Length)
                return "Out of range";

            fixed (byte* ptr = data)
            {
                if (fieldType == typeof(byte))
                    return offset < data.Length ? $"0x{data[offset]:X2}" : "N/A";

                if (fieldType == typeof(ushort))
                {
                    if (offset + 1 < data.Length)
                    {
                        ushort value = *(ushort*)(ptr + offset);

                        if (fieldName.Contains("facing", StringComparison.OrdinalIgnoreCase))
                        {
                            var decodedFacing = CoordinateConverter.DecodeUShortHeading(value);
                            return $"0x{value:X4} ({decodedFacing:F6} rad)";
                        }

                        if (fieldName == "Id" && structType != null &&
                            (structType.Name == "DOWN_ActorControl" ||
                             structType.Name == "DOWN_ActorControlSelf" ||
                             structType.Name == "DOWN_ActorControlTarget"))
                        {
                            if (System.Enum.IsDefined(typeof(ActorControlId), value))
                            {
                                var enumName = ((ActorControlId)value).ToString();
                                return $"0x{value:X4} ({enumName})";
                            }
                            else
                            {
                                return $"0x{value:X4} (Unknown)";
                            }
                        }

                        return $"0x{value:X4}";
                    }
                    return "N/A";
                }

                if (fieldType == typeof(uint))
                    return offset + 3 < data.Length ? $"0x{*(uint*)(ptr + offset):X8}" : "N/A";

                if (fieldType == typeof(ulong))
                    return offset + 7 < data.Length ? $"0x{*(ulong*)(ptr + offset):X16}" : "N/A";

                if (fieldType == typeof(short))
                    return offset + 1 < data.Length ? $"{*(short*)(ptr + offset)}" : "N/A";

                if (fieldType == typeof(int))
                    return offset + 3 < data.Length ? $"{*(int*)(ptr + offset)}" : "N/A";

                if (fieldType == typeof(long))
                    return offset + 7 < data.Length ? $"{*(long*)(ptr + offset)}" : "N/A";

                if (fieldType == typeof(float))
                    return offset + 3 < data.Length ? $"{*(float*)(ptr + offset):F2}" : "N/A";

                if (fieldType == typeof(double))
                    return offset + 7 < data.Length ? $"{*(double*)(ptr + offset):F2}" : "N/A";

                if (fieldType == typeof(Vector3))
                {
                    if (offset + 11 < data.Length)
                    {
                        float x = *(float*)(ptr + offset);
                        float y = *(float*)(ptr + offset + 4);
                        float z = *(float*)(ptr + offset + 8);
                        return $"({x:F2}, {y:F2}, {z:F2})";
                    }
                    return "N/A";
                }

                if (PacketFieldFlattener.IsFixedArrayLike(fieldType))
                {
                    string lowerFieldName = fieldName.ToLower();

                    if (lowerFieldName.Contains("pos") && structType != null)
                    {
                        string structName = structType.Name;

                        bool needsWebToRawConversion = structName == "DOWN_ActorMove" ||
                                                     structName == "DOWN_ActorCast" ||
                                                     structName.Contains("DOWN_AoeEffect");

                        if (needsWebToRawConversion && fieldType.Name.Contains("UInt16"))
                        {
                            if (offset + 5 < data.Length) // 3 * sizeof(ushort) = 6 bytes
                            {
                                ushort x = *(ushort*)(ptr + offset);
                                ushort y = *(ushort*)(ptr + offset + 2);
                                ushort z = *(ushort*)(ptr + offset + 4);

                                var webCoords = new[] { x, y, z };
                                var pos = CoordinateConverter.CreatePosFromWebCoords(webCoords);
                                return $"({pos.X:F3}, {pos.Y:F3}, {pos.Z:F3})";
                            }
                            return "[Pos] Insufficient Data";
                        }
                    }

                    if (lowerFieldName.Contains("name"))
                    {
                        int maxBytes = Math.Min(32, data.Length - offset);
                        if (maxBytes > 0)
                        {
                            var nameBytes = new byte[maxBytes];
                            Array.Copy(data, offset, nameBytes, 0, maxBytes);
                            var name = System.Text.Encoding.UTF8.GetString(nameBytes).TrimEnd('\0');
                            return string.IsNullOrEmpty(name) ? "[Empty Name]" : name;
                        }
                        return "[Name] Insufficient Data";
                    }

                    var totalBytes = GetTypeSizeSafe(fieldType, 32);
                    var remaining = data.Length - offset;
                    var previewBytes = Math.Min(Math.Min(totalBytes, 32), remaining);
                    if (previewBytes <= 0)
                        return "N/A";

                    var rawBytes = new byte[previewBytes];
                    Array.Copy(data, offset, rawBytes, 0, previewBytes);
                    var hex = BitConverter.ToString(rawBytes).Replace("-", " ");
                    return totalBytes > previewBytes
                        ? $"{hex} ... ({totalBytes} bytes)"
                        : $"{hex} ({totalBytes} bytes)";
                }

                return $"Unknown Type ({fieldType.Name})";
            }
        }
        private void OpenResendWindow(PacketInfo packet)
        {
            // 查找对应的结构体
            var structType = FindStructType(packet.OpcodeName);

            // 生成唯一的窗口ID
            var windowId = $"ResendPacket{packet.Timestamp.Ticks}";

            // 检查是否已经存在相同的窗口
            var existingWindow = Plugin.WindowSystem.Windows.FirstOrDefault(w => w.WindowName.Contains(windowId));
            if (existingWindow != null)
            {
                // 如果窗口已存在，直接打开它
                existingWindow.IsOpen = true;
                return;
            }

            // 创建重发窗口
            var resendWindow = new PacketResendWindow(Plugin, packet, structType);

            // 添加到窗口系统
            Plugin.WindowSystem.AddWindow(resendWindow);
        }
    }
}
