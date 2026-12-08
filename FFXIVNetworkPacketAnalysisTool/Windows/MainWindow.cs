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
        private Plugin Plugin;
        private NetRe NetRe => Plugin.MyNetRe;

        private List<PacketSession> _sessions = new List<PacketSession>();
        private PacketSession _currentSession;
        private int _sessionCounter = 1;
        private long _pendingSessionSwitch = 0;

        private bool _isPaused = false;

        private PacketInfo? _selectedPacket = null;
        private readonly HashSet<PacketInfo> _selectedPackets = new();
        private PacketInfo? _lastClickedPacket = null; // Shift 多选的起点

        private float _leftPanelWidth = 600f;
        private float _splitterWidth = 8f;
        private bool _isDraggingSplitter = false;

        private string _filterText = "";
        private string _actorControlIdFilterText = "";
        private string _saveLogStatusMessage = "";
        private bool _saveLogStatusIsError = false;
        private bool _showHexHeader = false;

        private int MaxPacketsInSession => Plugin.Configuration.MaxPacketsPerSession;

        public MainWindow(Plugin plugin, string goatImagePath)
            : base("FFXIV NPATool###FFXIVNetworkPacketAnalysisTool")
        {
            SizeConstraints = new WindowSizeConstraints
            {
                MinimumSize = new Vector2(900, 500),
                MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
            };

            Plugin = plugin;

            _currentSession = new PacketSession(DateTime.Now.Ticks, $"Session {_sessionCounter}");
            _sessions.Add(_currentSession);

        }

        public void Dispose()
        {
            SaveSettingsToConfig();

            foreach (var session in _sessions)
            {
                session.Dispose();
            }
            _sessions.Clear();
        }

        private bool _settingsLoaded = false;

        private void LoadSettingsFromConfig()
        {
            if (_settingsLoaded || Plugin.MyNetRe == null)
                return;

            var config = Plugin.Configuration;
            Plugin.MyNetRe.CaptureEnabled = config.CaptureEnabled;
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

            if (!_isPaused && _currentSession.IsActive)
            {
                ProcessIncomingPackets();
            }

            DrawSessionTabs();
            ImGui.Separator();

            DrawControlPanel();
            ImGui.Separator();

            DrawSplitView();
        }

        private void ProcessIncomingPackets()
        {
            if (Plugin.MyNetRe == null)
                return;

            int processedCount = 0;
            while (processedCount < 100 && Plugin.MyNetRe.PacketQueue.TryDequeue(out var packet))
            {
                packet.SessionId = _currentSession.SessionId;
                _currentSession.Packets.Add(packet);
                processedCount++;

                if (_currentSession.Packets.Count > MaxPacketsInSession)
                {
                    var removedPacket = _currentSession.Packets[0];
                    _currentSession.Packets.RemoveAt(0);
                    _selectedPackets.Remove(removedPacket);
                    if (_selectedPacket == removedPacket)
                        _selectedPacket = _selectedPackets.OrderByDescending(p => p.Timestamp).FirstOrDefault();
                    if (_lastClickedPacket == removedPacket)
                        _lastClickedPacket = null;
                }
            }
        }

        private void DrawSessionTabs()
        {
            ImGui.Text("Sessions:");
            ImGui.SameLine();

            if (ImGui.BeginTabBar("SessionTabs", ImGuiTabBarFlags.Reorderable | ImGuiTabBarFlags.FittingPolicyScroll | ImGuiTabBarFlags.AutoSelectNewTabs))
            {
                for (int i = 0; i < _sessions.Count; i++)
                {
                    var session = _sessions[i];

                    bool isOpen = !session.IsActive;

                    var tabFlags = ImGuiTabItemFlags.None;
                    if (session.IsActive)
                        tabFlags |= ImGuiTabItemFlags.UnsavedDocument;

                    if (_pendingSessionSwitch == session.SessionId)
                    {
                        tabFlags |= ImGuiTabItemFlags.SetSelected;
                        _pendingSessionSwitch = 0;
                    }

                    if (session.IsActive)
                        tabFlags |= ImGuiTabItemFlags.NoCloseWithMiddleMouseButton;

                    bool hasCloseButton = !session.IsActive;

                    if (hasCloseButton)
                    {
                        if (ImGui.BeginTabItem($"{session.GetDisplayName()}###Session{session.SessionId}", ref isOpen, tabFlags))
                        {
                            if (_currentSession != session)
                            {
                                _currentSession = session;
                                _selectedPacket = null;
                                _selectedPackets.Clear();
                                _lastClickedPacket = null;
                            }

                            ImGui.EndTabItem();
                        }
                    }
                    else
                    {
                        if (ImGui.BeginTabItem($"{session.GetDisplayName()}###Session{session.SessionId}", tabFlags))
                        {
                            if (_currentSession != session)
                            {
                                _currentSession = session;
                                _selectedPacket = null;
                                _selectedPackets.Clear();
                                _lastClickedPacket = null;
                            }

                            ImGui.EndTabItem();
                        }
                    }

                    if (!isOpen && !session.IsActive)
                    {
                        if (_sessions.Count > 1)
                        {
                            if (_currentSession == session)
                            {
                                int nextIndex = i > 0 ? i - 1 : 1;
                                _currentSession = _sessions[nextIndex];
                                _selectedPacket = null;
                                _selectedPackets.Clear();
                                _lastClickedPacket = null;
                            }

                            session.Dispose();
                            _sessions.RemoveAt(i);
                            break;
                        }
                    }
                }

                ImGui.EndTabBar();
            }
        }

        private void DrawControlPanel()
        {
            int maxPackets = Plugin.Configuration.MaxPacketsPerSession;
            ImGui.Text("Max packets per session");
            ImGui.SameLine();
            if (ImGui.SliderInt("##max_pkt_per_sess", ref maxPackets, 100, 10000))
            {
                Plugin.Configuration.MaxPacketsPerSession = maxPackets;
                Plugin.Configuration.Save();
            }

            ImGui.Text("Controls");
            ImGui.SameLine();

            if (ImGui.Button(_isPaused ? "Resume" : "Pause"))
            {
                _isPaused = !_isPaused;
            }

            ImGui.SameLine();

            if (ImGui.Button("Clear Current"))
            {
                _currentSession.Packets.Clear();
                _selectedPacket = null;
                _selectedPackets.Clear();
                _lastClickedPacket = null;
            }

            ImGui.SameLine();

            if (ImGui.Button("New Session"))
            {
                _currentSession.IsActive = false;

                _sessionCounter++;
                var newSession = new PacketSession(DateTime.Now.Ticks, $"Session {_sessionCounter}");
                _sessions.Add(newSession);
                _currentSession = newSession;

                _pendingSessionSwitch = newSession.SessionId;

                _selectedPacket = null;
                _selectedPackets.Clear();
                _lastClickedPacket = null;
            }

            ImGui.SameLine();

            if (ImGui.Button("Delete Selected"))
            {
                DeleteSelectedPackets();
            }

            ImGui.SameLine();

            if (ImGui.Button("复制选中完整包 (JSON)"))
            {
                CopySelectedPacketsAsJson();
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("按时间顺序复制完整包：时间、方向、Opcode、名称、包体大小和原始内容");
            }

            ImGui.SameLine();

            if (ImGui.Button("Save Log"))
            {
                SaveCurrentSessionLog();
            }

            ImGui.SameLine();

            if (ImGui.Button("Open Log Dir"))
            {
                OpenLogDirectory();
            }

            ImGui.SameLine();

            bool autoScroll = Plugin.Configuration.AutoScroll;
            if (ImGui.Checkbox("Auto Scroll", ref autoScroll))
            {
                Plugin.Configuration.AutoScroll = autoScroll;
                Plugin.Configuration.Save();
            }

            ImGui.SameLine();

            bool captureEnabled = Plugin.Configuration.CaptureEnabled;
            if (ImGui.Checkbox("Capture Enabled", ref captureEnabled))
            {
                Plugin.Configuration.CaptureEnabled = captureEnabled;
                if (Plugin.MyNetRe != null)
                {
                    Plugin.MyNetRe.CaptureEnabled = captureEnabled;
                }
                Plugin.Configuration.Save();
            }

            ImGui.SameLine();
            ImGui.Text($"| Packets: {_currentSession.Packets.Count}");
            if (_selectedPackets.Count > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(new Vector4(1f, 0.5f, 0.2f, 1f), $"| Selected: {_selectedPackets.Count}");
            }

            ImGui.InputTextWithHint("##filter", "Filter Channel / Opcode / TargetID...", ref _filterText, 128);

            ImGui.SameLine();

            bool showSendPackets = Plugin.Configuration.ShowSendPackets;
            if (ImGui.Checkbox("Show Send", ref showSendPackets))
            {
                Plugin.Configuration.ShowSendPackets = showSendPackets;
                Plugin.Configuration.Save();
            }

            ImGui.SameLine();

            bool showReceivePackets = Plugin.Configuration.ShowReceivePackets;
            if (ImGui.Checkbox("Show Receive", ref showReceivePackets))
            {
                Plugin.Configuration.ShowReceivePackets = showReceivePackets;
                Plugin.Configuration.Save();
            }

            ImGui.SameLine();

            bool showOnlyKnownOpcodes = Plugin.Configuration.ShowOnlyKnownOpcodes;
            if (ImGui.Checkbox("Show Only Known Opcodes", ref showOnlyKnownOpcodes))
            {
                Plugin.Configuration.ShowOnlyKnownOpcodes = showOnlyKnownOpcodes;
                Plugin.Configuration.Save();
            }

            var showZone = Plugin.Configuration.ShowZonePackets;
            var showChat = Plugin.Configuration.ShowChatPackets;
            var showLobby = Plugin.Configuration.ShowLobbyPackets;
            var channelFilterChanged = ImGui.Checkbox("Zone", ref showZone);
            ImGui.SameLine();
            channelFilterChanged |= ImGui.Checkbox("Chat", ref showChat);
            ImGui.SameLine();
            channelFilterChanged |= ImGui.Checkbox("Lobby", ref showLobby);
            if (channelFilterChanged)
            {
                Plugin.Configuration.ShowZonePackets = showZone;
                Plugin.Configuration.ShowChatPackets = showChat;
                Plugin.Configuration.ShowLobbyPackets = showLobby;
                Plugin.Configuration.Save();
                _selectedPackets.Clear();
                _lastClickedPacket = null;
            }

            ImGui.InputTextWithHint("##actorControlIdFilter", "Filter ActorControl Id...", ref _actorControlIdFilterText, 128);

            var logSendPacketOpcodeFilter = Plugin.Configuration.LogSendPacketOpcodeFilter;
            if (ImGui.InputTextWithHint("##sendStackOpcodeFilter", "Trace Zone Client Opcode callees...", ref logSendPacketOpcodeFilter, 32))
            {
                Plugin.Configuration.LogSendPacketOpcodeFilter = logSendPacketOpcodeFilter.Trim();
                Plugin.Configuration.Save();
            }
            ImGui.SameLine();
            bool logSendPacketNativeCallstack = Plugin.Configuration.LogSendPacketNativeCallstack;
            if (ImGui.Checkbox("Log Zone Send Native Stack", ref logSendPacketNativeCallstack))
            {
                Plugin.Configuration.LogSendPacketNativeCallstack = logSendPacketNativeCallstack;
                Plugin.Configuration.Save();
            }

            if (!string.IsNullOrWhiteSpace(_saveLogStatusMessage))
            {
                ImGui.TextColored(
                    _saveLogStatusIsError ? new Vector4(1f, 0.4f, 0.4f, 1f) : new Vector4(0.4f, 0.9f, 0.4f, 1f),
                    _saveLogStatusMessage);
            }
        }

        private void DeleteSelectedPackets()
        {
            if (_selectedPackets.Count == 0)
                return;

            // 从当前会话中删除
            foreach (var packet in _selectedPackets)
            {
                _currentSession.Packets.Remove(packet);
            }

            _selectedPacket = null;
            _selectedPackets.Clear();
            _lastClickedPacket = null;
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
        }

        private void DrawSplitView()
        {
            var availableRegion = ImGui.GetContentRegionAvail();

            ImGui.BeginChild("PacketListPanel", new Vector2(_leftPanelWidth, availableRegion.Y), true);
            DrawPacketList();
            ImGui.EndChild();

            ImGui.SameLine();

            DrawSplitter(availableRegion.Y);

            ImGui.SameLine();

            var rightPanelWidth = availableRegion.X - _leftPanelWidth - _splitterWidth;
            ImGui.BeginChild("PacketDetailPanel", new Vector2(rightPanelWidth, availableRegion.Y), true);
            DrawPacketDetail();
            ImGui.EndChild();
        }

        private void DrawSplitter(float height)
        {
            var splitterPos = ImGui.GetCursorScreenPos();
            var splitterSize = new Vector2(_splitterWidth, height);

            ImGui.InvisibleButton("Splitter", splitterSize);

            if (ImGui.IsItemHovered())
            {
                ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeEw);
            }

            if (ImGui.IsItemActive())
            {
                if (ImGui.IsMouseDragging(ImGuiMouseButton.Left))
                {
                    _leftPanelWidth += ImGui.GetIO().MouseDelta.X;
                    _leftPanelWidth = Math.Clamp(_leftPanelWidth, 300f, ImGui.GetContentRegionAvail().X - 300f);
                }
            }

            var drawList = ImGui.GetWindowDrawList();
            drawList.AddRectFilled(
                splitterPos,
                splitterPos + splitterSize,
                ImGui.GetColorU32(ImGui.IsItemHovered() ? ImGuiCol.ButtonHovered : ImGuiCol.Border)
            );
        }

        private void DrawPacketList()
        {
            ImGui.Text("Packet List (Time Order)");
            ImGui.SameLine();
            if (ImGui.Button($"复制选中完整包 JSON ({_selectedPackets.Count})"))
            {
                CopySelectedPacketsAsJson();
            }
            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip("复制完整包：时间、方向、Opcode、名称、包体大小和原始内容");
            }
            ImGui.Separator();

            if (ImGui.BeginTable("PacketTable", 7, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable))
            {
                ImGui.TableSetupColumn("SegType", ImGuiTableColumnFlags.WidthFixed, 50f);
                ImGui.TableSetupColumn("Channel", ImGuiTableColumnFlags.WidthFixed, 55f);
                ImGui.TableSetupColumn("Time", ImGuiTableColumnFlags.WidthFixed, 100f);
                ImGui.TableSetupColumn("Dir", ImGuiTableColumnFlags.WidthFixed, 60f);
                ImGui.TableSetupColumn("Opcode", ImGuiTableColumnFlags.WidthFixed, 70f);
                ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Length", ImGuiTableColumnFlags.WidthFixed, 60f);
                ImGui.TableSetupScrollFreeze(0, 1);
                ImGui.TableHeadersRow();

                var filteredPackets = GetFilteredPackets();

                for (int i = 0; i < filteredPackets.Count; i++)
                {
                    var packet = filteredPackets[i];

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();

                    // 可选择的行 - 支持多选
                    bool isSelected = _selectedPackets.Contains(packet);
                    var rowColor = packet.Direction == PacketDirection.Send
                        ? new Vector4(0.2f, 0.3f, 0.5f, 0.3f)
                        : new Vector4(0.3f, 0.5f, 0.2f, 0.3f);

                    if (isSelected)
                    {
                        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(new Vector4(0.85f, 0.1f, 0.1f, 1.0f)));
                        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg1, ImGui.GetColorU32(new Vector4(0.85f, 0.1f, 0.1f, 1.0f)));

                        ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0.9f, 0.1f, 0.1f, 1.0f));
                        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(1.0f, 0.2f, 0.2f, 1.0f));
                        ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(0.95f, 0.15f, 0.15f, 1.0f));
                    }
                    else
                    {
                        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(rowColor));
                    }

                    if (ImGui.Selectable($"##{i}", isSelected, ImGuiSelectableFlags.SpanAllColumns))
                    {
                        var io = ImGui.GetIO();

                        int anchorIndex = _lastClickedPacket == null ? -1 : filteredPackets.IndexOf(_lastClickedPacket);
                        if (io.KeyShift && anchorIndex >= 0)
                        {
                            // Shift多选：选择范围
                            int start = Math.Min(anchorIndex, i);
                            int end = Math.Max(anchorIndex, i);

                            if (!io.KeyCtrl)
                                _selectedPackets.Clear();

                            for (int j = start; j <= end; j++)
                            {
                                _selectedPackets.Add(filteredPackets[j]);
                            }
                        }
                        else if (io.KeyCtrl)
                        {
                            // Ctrl多选：切换选择状态
                            if (_selectedPackets.Contains(packet))
                                _selectedPackets.Remove(packet);
                            else
                                _selectedPackets.Add(packet);
                        }
                        else
                        {
                            // 单选：清空其他选择
                            _selectedPackets.Clear();
                            _selectedPackets.Add(packet);
                        }

                        _lastClickedPacket = packet;
                        _selectedPacket = _selectedPackets.Contains(packet)
                            ? packet
                            : _selectedPackets.OrderByDescending(p => p.Timestamp).FirstOrDefault();
                    }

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
                        ImGui.OpenPopup($"PacketContextMenu{i}");
                    }

                    if (ImGui.BeginPopup($"PacketContextMenu{i}"))
                    {
                        if (ImGui.MenuItem("重发此包"))
                        {
                            OpenResendWindow(packet);
                        }

                        if (ImGui.MenuItem($"复制选中完整包为 JSON ({_selectedPackets.Count})"))
                        {
                            CopySelectedPacketsAsJson();
                        }

                        if (ImGui.MenuItem("删除此包"))
                        {
                            _currentSession.Packets.Remove(packet);
                            _selectedPackets.Remove(packet);
                            if (_selectedPacket == packet)
                            {
                                _selectedPacket = _selectedPackets.OrderByDescending(p => p.Timestamp).FirstOrDefault();
                            }
                            if (_lastClickedPacket == packet)
                                _lastClickedPacket = null;
                        }

                        ImGui.EndPopup();
                    }

                    ImGui.SameLine();
                    ImGui.Text(packet.Segment.ToString());

                    ImGui.TableNextColumn();
                    ImGui.Text(packet.Channel.ToString());

                    ImGui.TableNextColumn();
                    ImGui.Text(packet.TimeString);

                    ImGui.TableNextColumn();
                    ImGui.Text(packet.DirectionString);

                    ImGui.TableNextColumn();
                    ImGui.Text($"0x{packet.Opcode:X4}");

                    ImGui.TableNextColumn();
                    ImGui.Text(packet.OpcodeName);

                    ImGui.TableNextColumn();
                    ImGui.Text($"{packet.PayloadLength}");

                    if (isSelected)
                    {
                        ImGui.PopStyleColor(3);
                    }
                }

                if (Plugin.Configuration.AutoScroll && filteredPackets.Count > 0)
                {
                    ImGui.SetScrollHereY(1.0f);
                }

                if (_selectedPackets.Count > 0 && ImGui.IsWindowFocused(ImGuiFocusedFlags.ChildWindows) &&
                    ImGui.GetIO().KeyCtrl && ImGui.IsKeyPressed(ImGuiKey.C) && !ImGui.IsAnyItemActive())
                {
                    CopySelectedPacketsAsJson();
                }

                ImGui.EndTable();
            }
        }

        private List<PacketInfo> GetFilteredPackets()
        {
            return _currentSession.Packets.Where(p =>
            {
                if (p.Channel == PacketChannel.Zone && !Plugin.Configuration.ShowZonePackets ||
                    p.Channel == PacketChannel.Chat && !Plugin.Configuration.ShowChatPackets ||
                    p.Channel == PacketChannel.Lobby && !Plugin.Configuration.ShowLobbyPackets)
                    return false;

                if (p.Direction == PacketDirection.Send && !Plugin.Configuration.ShowSendPackets)
                    return false;
                if (p.Direction == PacketDirection.Receive && !Plugin.Configuration.ShowReceivePackets)
                    return false;

                if (Plugin.Configuration.ShowOnlyKnownOpcodes && p.OpcodeName == "Unknown")
                    return false;

                if (!string.IsNullOrWhiteSpace(_actorControlIdFilterText) &&
                    !MatchesActorControlIdFilter(p, _actorControlIdFilterText))
                {
                    return false;
                }

                if (!string.IsNullOrWhiteSpace(_filterText))
                {
                    return MatchesPacketFilter(p, _filterText);
                }

                return true;
            }).ToList();
        }

        private static bool MatchesPacketFilter(PacketInfo packet, string filterText)
        {
            var tokens = filterText
                .Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (tokens.Length == 0)
                return true;

            bool hasIncludeToken = false;
            bool matchedIncludeToken = false;

            foreach (var token in tokens)
            {
                var isExclude = token.StartsWith('!');
                var term = isExclude ? token[1..].Trim() : token;
                if (term.Length == 0)
                    continue;

                var matches = MatchesPacketFilterToken(packet, term);
                if (isExclude)
                {
                    if (matches)
                        return false;

                    continue;
                }

                hasIncludeToken = true;
                if (matches)
                    matchedIncludeToken = true;
            }

            return !hasIncludeToken || matchedIncludeToken;
        }

        private static bool MatchesPacketFilterToken(PacketInfo packet, string keyword)
        {
            var keywordNoPrefix = keyword.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? keyword[2..]
                : keyword;

            if (packet.Channel.ToString().Equals(keyword, StringComparison.OrdinalIgnoreCase) ||
                packet.OpcodeName.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                packet.Opcode.ToString("X4").Contains(keywordNoPrefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (packet.TargetID.ToString("X8").Contains(keywordNoPrefix, StringComparison.OrdinalIgnoreCase) ||
                packet.TargetID.ToString().Contains(keyword, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return TryParseUnsignedIntKeyword(keyword, out var targetId) && packet.TargetID == targetId;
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

                _saveLogStatusIsError = false;
                _saveLogStatusMessage = $"Saved {_currentSession.Packets.Count} packets to {filePath}";
            }
            catch (Exception ex)
            {
                _saveLogStatusIsError = true;
                _saveLogStatusMessage = $"Save failed: {ex.Message}";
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

                _saveLogStatusIsError = false;
                _saveLogStatusMessage = $"Opened log directory: {logDirectory}";
            }
            catch (Win32Exception ex)
            {
                _saveLogStatusIsError = true;
                _saveLogStatusMessage = $"Open log dir failed: {ex.Message}";
            }
            catch (Exception ex)
            {
                _saveLogStatusIsError = true;
                _saveLogStatusMessage = $"Open log dir failed: {ex.Message}";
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

        private static bool MatchesActorControlIdFilter(PacketInfo packet, string filterText)
        {
            if (!IsActorControlOpcode(packet.OpcodeName))
                return false;

            if (!TryGetActorControlId(packet, out var actorControlId))
                return false;

            var keyword = filterText.Trim();
            if (keyword.Length == 0)
                return true;

            var enumName = Enum.GetName(typeof(ActorControlId), (ActorControlId)actorControlId);

            foreach (var token in keyword.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (TryParseUnsignedShortKeyword(token, out var parsedId))
                {
                    if (parsedId == actorControlId)
                        return true;

                    continue;
                }

                if (!string.IsNullOrEmpty(enumName) &&
                    enumName.Contains(token, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryParseUnsignedIntKeyword(string keyword, out uint value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(keyword))
                return false;

            keyword = keyword.Trim();
            if (keyword.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                return uint.TryParse(keyword[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
            }

            if (uint.TryParse(keyword, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return true;
            }

            return uint.TryParse(keyword, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryParseUnsignedShortKeyword(string keyword, out ushort value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(keyword))
                return false;

            keyword = keyword.Trim();
            if (keyword.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                return ushort.TryParse(keyword[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
            }

            if (ushort.TryParse(keyword, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return true;
            }

            return ushort.TryParse(keyword, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        }

        private static bool IsActorControlOpcode(string opcodeName)
        {
            return opcodeName == "ActorControl" ||
                   opcodeName == "ActorControlSelf" ||
                   opcodeName == "ActorControlTarget" ||
                   opcodeName == "DOWN_ActorControl" ||
                   opcodeName == "DOWN_ActorControlSelf" ||
                   opcodeName == "DOWN_ActorControlTarget";
        }

        private static bool TryGetActorControlId(PacketInfo packet, out ushort actorControlId)
        {
            actorControlId = 0;

            const int packetHeaderSize = 0x20;
            if (packet.RawData == null || packet.RawData.Length < packetHeaderSize + sizeof(ushort))
                return false;

            actorControlId = BitConverter.ToUInt16(packet.RawData, packetHeaderSize);
            return true;
        }

        private void DrawPacketDetail()
        {
            if (_selectedPacket == null)
            {
                ImGui.TextColored(new Vector4(0.5f, 0.5f, 0.5f, 1f), "Select a packet from the left list to view details.");
                return;
            }

            var packet = _selectedPacket;

            ImGui.Text($"Packet Detail - {packet.OpcodeName}");
            ImGui.Separator();

            ImGui.Text($"Time: {packet.Timestamp:yyyy-MM-dd HH:mm:ss.fff}");
            ImGui.Text($"Direction: {packet.DirectionString}");
            ImGui.Text($"Channel: {packet.Channel}");
            ImGui.Text($"Opcode: 0x{packet.Opcode:X4} ({packet.Opcode})");
            ImGui.Text($"OpcodeName: {packet.OpcodeName}");
            ImGui.Text($"Length: {packet.PayloadLength} bytes (0x{packet.PayloadLength:X} bytes)");
            ImGui.Text($"Length (with IPC): {packet.PacketLength} bytes (0x{packet.PacketLength:X} bytes)");

            if (packet.Direction == PacketDirection.Send)
            {
                ImGui.Text($"Priority: {packet.Priority}");
            }
            else
            {
                ImGui.Text($"TargetID: 0x{packet.TargetID:X8}");
            }

            ImGui.Separator();

            if (ImGui.BeginTabBar("PacketDetailTabs"))
            {
                if (ImGui.BeginTabItem("Hex"))
                {
                    DrawHexView(packet);
                    ImGui.EndTabItem();
                }

                if (ImGui.BeginTabItem("Struct"))
                {
                    DrawStructView(packet);
                    ImGui.EndTabItem();
                }

                ImGui.EndTabBar();
            }
        }

        private void DrawHexView(PacketInfo packet)
        {
            ImGui.Checkbox("Show Header", ref _showHexHeader);

            var hexDump = packet.GetHexDump(_showHexHeader);
            var rawBytes = _showHexHeader
                ? packet.RawData
                : packet.GetPayloadData().ToArray();

            ImGui.BeginChild("HexDumpChild", new Vector2(0, -30), true, ImGuiWindowFlags.HorizontalScrollbar);
            ImGui.PushFont(ImGui.GetIO().Fonts.Fonts[0]);
            ImGui.TextUnformatted(hexDump);
            ImGui.PopFont();
            ImGui.EndChild();

            if (ImGui.Button("Copy Hex Dump"))
            {
                ImGui.SetClipboardText(hexDump);
            }

            ImGui.SameLine();

            if (ImGui.Button("Copy as C# byte[]"))
            {
                var byteArrayStr = "byte[] data = new byte[] { " +
                    string.Join(", ", rawBytes.Select(b => $"0x{b:X2}")) + " };";
                ImGui.SetClipboardText(byteArrayStr);
            }
        }

        private void DrawStructView(PacketInfo packet)
        {
            var structType = FindStructType(packet.OpcodeName);

            if (structType == null)
            {
                ImGui.TextColored(new Vector4(1f, 0.7f, 0.3f, 1f), $"No struct type found: {packet.OpcodeName}");
                ImGui.Text("No struct mapping found for this opcode.");
                ImGui.TextWrapped($"[StructLayout(LayoutKind.Explicit, Size = 0x...)]\npublic unsafe struct {packet.OpcodeName}\n{{\n    [FieldOffset(0x00)] public ushort Field1;\n    // ...\n}}");
                return;
            }

            int headerOffset = packet.PacketHeaderSize;

            ImGui.TextColored(new Vector4(0.4f, 0.8f, 0.4f, 1f), $"Struct Found: {structType.Name}");
            ImGui.SameLine();
            ImGui.TextColored(new Vector4(1f, 0.7f, 0.3f, 1f), "Struct display may be inaccurate for receive packets; adjust manually if needed.");
            ImGui.Text($"Struct size: {Marshal.SizeOf(structType)} bytes");
            if (headerOffset > 0)
            {
                string directionStr = packet.Direction == PacketDirection.Receive ? "Recv" : "Send";
                ImGui.TextColored(new Vector4(0.7f, 0.7f, 1f, 1f), $"{directionStr} header offset: +0x{headerOffset:X2} ({headerOffset}) bytes");
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            var fields = PacketFieldFlattener.Flatten(structType);

            if (fields.Count == 0)
            {
                ImGui.TextColored(new Vector4(1f, 0.7f, 0.3f, 1f), "No fields defined in struct.");
                return;
            }

            ImGui.Text($"Field Count: {fields.Count}");
            ImGui.Spacing();

            ImGui.BeginChild("StructFieldsChild", new Vector2(0, 0), true);

            ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(8f, 6f));
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 4f));

            if (ImGui.BeginTable("StructFields", 4, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable))
            {
                ImGui.TableSetupColumn("Offset", ImGuiTableColumnFlags.WidthFixed, 80f);
                ImGui.TableSetupColumn("Field", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("Type", ImGuiTableColumnFlags.WidthFixed, 120f);
                ImGui.TableSetupColumn("Value", ImGuiTableColumnFlags.WidthFixed, 180f);
                ImGui.TableHeadersRow();

                foreach (var entry in fields)
                {
                    var field = entry.Field;
                    var offset = entry.Offset;

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.Text($"0x{offset:X2}");

                    ImGui.TableNextColumn();
                    ImGui.Text(entry.Path);

                    ImGui.TableNextColumn();
                    ImGui.Text(field.FieldType.Name);

                    ImGui.TableNextColumn();

                    try
                    {
                        var lowerFieldName = field.Name.ToLowerInvariant();
                        var fieldOffset = offset + headerOffset;

                        if (PacketFieldFlattener.IsFixedArrayLike(field.FieldType))
                        {
                            var displayValue = ReadFieldValue(packet.RawData, fieldOffset, field.FieldType, field.Name, structType);
                            ImGui.Text(displayValue);
                            continue;
                        }

                        var k = ReadFieldValue(field.FieldType, packet.RawData, offset + headerOffset);

                        if (field.FieldType == typeof(ushort) && lowerFieldName.Contains("facing"))
                        {
                            var rawFacing = (ushort)k;
                            var decodedFacing = CoordinateConverter.DecodeUShortHeading(rawFacing);
                            ImGui.Text($"0x{rawFacing:X4} ({decodedFacing:F6} rad)");
                            continue;
                        }

                        if (field.FieldType.IsEnum)
                        {
                            var name = Enum.GetName(field.FieldType, k) ?? k.ToString();
                            var underlying = Enum.GetUnderlyingType(field.FieldType);
                            var numeric = Convert.ChangeType(k, underlying);
                            ImGui.Text($"{name} ({numeric})");
                        }
                        else if (TryFormatWrapperDisplayValue(k, field.FieldType, out var wrapperDisplay))
                        {
                            ImGui.Text(wrapperDisplay);
                        }
                        else
                        {
                            ImGui.Text(k.ToString());
                        }


                    }
                    catch (Exception e)
                    {
                        ImGui.TextColored(new Vector4(1f, 0f, 0f, 1f), $"{e.Message}");
                    }
                }

                ImGui.EndTable();
            }

            ImGui.PopStyleVar(2);

            ImGui.EndChild();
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
