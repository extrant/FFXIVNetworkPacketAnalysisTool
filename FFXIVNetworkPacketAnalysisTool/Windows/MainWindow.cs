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
using FFXIVNetworkPacketAnalysisTool.Utils;
using FFXIVNetworkPacketAnalysisTool.PacketStructures;
using System.Reflection;
using System.Runtime.InteropServices;

namespace FFXIVNetworkPacketAnalysisTool.Windows
{
    public static class CoordinateConverter
    {
        /// <summary>
        /// 将 Web 坐标系（ushort）转换为游戏内原始坐标（float）
        /// 参考自 Python 代码中的 pos_web_to_raw 函数
        /// </summary>
        /// <param name="webCoord">Web 坐标值 (ushort)</param>
        /// <returns>游戏内原始坐标 (float)</returns>
        public static float PosWebToRaw(ushort webCoord)
        {
            // 将 ushort 坐标转换为实际的游戏坐标
            // FFXIV 中坐标通常是缩放后的值，需要除以适当的缩放因子
            return webCoord / 1000f;
        }

        /// <summary>
        /// 将方向值（ushort）转换为弧度
        /// 参考自 Python 代码中的 dir_web_to_raw 函数
        /// </summary>
        /// <param name="webDir">Web 方向值 (ushort)</param>
        /// <returns>弧度值 (float)</returns>
        public static float DirWebToRaw(ushort webDir)
        {
            // FFXIV 中的方向通常是 0-65535 的无符号整数，表示 0-2π 的弧度
            return (webDir * 2f * (float)Math.PI) / 65536f;
        }

        /// <summary>
        /// 从三个 ushort Web 坐标创建 Vector3
        /// </summary>
        /// <param name="webCoords">ushort 坐标数组 (长度必须为3)</param>
        /// <returns>Vector3 游戏坐标</returns>
        public static Vector3 CreatePosFromWebCoords(ushort[] webCoords)
        {
            if (webCoords == null || webCoords.Length < 3)
                return Vector3.Zero;

            return new Vector3(
                PosWebToRaw(webCoords[0]),
                PosWebToRaw(webCoords[1]),
                PosWebToRaw(webCoords[2])
            );
        }
    }

    public class MainWindow : Window, IDisposable
    {
        private Plugin Plugin;
        private NetRe NetRe => Plugin.MyNetRe;

        // 会话管理
        private List<PacketSession> _sessions = new List<PacketSession>();
        private PacketSession _currentSession;
        private int _sessionCounter = 1;
        private long _pendingSessionSwitch = 0; // 待切换的会话ID

        // 控制状态
        private bool _isPaused = false;

        // 选中的包 - 支持多选
        private PacketInfo? _selectedPacket = null;
        private readonly HashSet<PacketInfo> _selectedPackets = new();
        private PacketInfo? _lastClickedPacket = null; // Shift 多选的起点

        // UI 布局
        private float _leftPanelWidth = 600f;
        private float _splitterWidth = 8f;
        private bool _isDraggingSplitter = false;

        // 过滤器
        private string _filterText = "";

        // 缓存限制（从配置读取）
        private int MaxPacketsInSession => Plugin.Configuration.MaxPacketsPerSession;

        // 包体结构体解析缓存
        private Dictionary<string, Type?> _structTypeCache = new Dictionary<string, Type?>();

        public MainWindow(Plugin plugin, string goatImagePath)
            : base("FFXIV NPATool###FFXIVNetworkPacketAnalysisTool")
        {
            SizeConstraints = new WindowSizeConstraints
            {
                MinimumSize = new Vector2(900, 500),
                MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
            };

            Plugin = plugin;

            // 创建第一个会话
            _currentSession = new PacketSession(DateTime.Now.Ticks, $"会话 {_sessionCounter}");
            _sessions.Add(_currentSession);

            // 注意：不在构造函数中加载配置，因为 NetRe 可能还未初始化
            // 配置会在第一次 Draw() 时加载
        }

        public void Dispose()
        {
            // 保存设置到配置
            SaveSettingsToConfig();

            // 清理所有会话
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

            // 配置已经在使用时实时保存，这里只需要确保最终保存
            Plugin.Configuration.CaptureEnabled = Plugin.MyNetRe.CaptureEnabled;
            Plugin.Configuration.Save();
        }

        public override void Draw()
        {
            // 首次运行时加载配置
            LoadSettingsFromConfig();

            // 从队列中获取新包
            if (!_isPaused && _currentSession.IsActive)
            {
                ProcessIncomingPackets();
            }

            // 绘制会话标签页
            DrawSessionTabs();
            ImGui.Separator();

            DrawControlPanel();
            ImGui.Separator();

            // 分栏布局：左侧包列表 + 右侧详细信息
            DrawSplitView();
        }

        private void ProcessIncomingPackets()
        {
            if (Plugin.MyNetRe == null)
                return;

            int processedCount = 0;
            while (Plugin.MyNetRe.PacketQueue.TryDequeue(out var packet) && processedCount < 100) // 每帧最多处理100个包
            {
                packet.SessionId = _currentSession.SessionId;
                _currentSession.Packets.Add(packet);
                processedCount++;

                // 限制缓存大小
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
            ImGui.Text("会话标签:");
            ImGui.SameLine();

            // 使用 AutoSelectTabToFitWidth 让标签页自动调整宽度
            if (ImGui.BeginTabBar("SessionTabs", ImGuiTabBarFlags.Reorderable | ImGuiTabBarFlags.FittingPolicyScroll | ImGuiTabBarFlags.AutoSelectNewTabs))
            {
                for (int i = 0; i < _sessions.Count; i++)
                {
                    var session = _sessions[i];

                    // 活跃会话不显示关闭按钮
                    bool isOpen = !session.IsActive;

                    var tabFlags = ImGuiTabItemFlags.None;
                    if (session.IsActive)
                        tabFlags |= ImGuiTabItemFlags.UnsavedDocument; // 活跃会话显示小点

                    // 如果需要切换到这个会话，设置 SetSelected 标志
                    if (_pendingSessionSwitch == session.SessionId)
                    {
                        tabFlags |= ImGuiTabItemFlags.SetSelected;
                        _pendingSessionSwitch = 0; // 清除待切换标志
                    }

                    // 活跃会话使用 NoCloseWithMiddleMouseButton 防止中键关闭
                    if (session.IsActive)
                        tabFlags |= ImGuiTabItemFlags.NoCloseWithMiddleMouseButton;

                    bool hasCloseButton = !session.IsActive;

                    if (hasCloseButton)
                    {
                        if (ImGui.BeginTabItem($"{session.GetDisplayName()}###Session{session.SessionId}", ref isOpen, tabFlags))
                        {
                            // 切换到这个会话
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
                        // 活跃会话不带关闭按钮
                        if (ImGui.BeginTabItem($"{session.GetDisplayName()}###Session{session.SessionId}", tabFlags))
                        {
                            // 切换到这个会话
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

                    // 用户点击关闭按钮（只有非活跃会话才会触发）
                    if (!isOpen && !session.IsActive)
                    {
                        // 如果只剩一个会话，不允许关闭
                        if (_sessions.Count > 1)
                        {
                            // 如果关闭的是当前会话，切换到其他会话
                            if (_currentSession == session)
                            {
                                int nextIndex = i > 0 ? i - 1 : 1;
                                _currentSession = _sessions[nextIndex];
                                _selectedPacket = null;
                                _selectedPackets.Clear();
                                _lastClickedPacket = null;
                            }

                            // 清理并删除会话
                            session.Dispose();
                            _sessions.RemoveAt(i);
                            break; // 退出循环，因为列表已被修改
                        }
                    }
                }

                ImGui.EndTabBar();
            }
        }

        private void DrawControlPanel()
        {
            ImGui.Text("控制面板");
            ImGui.SameLine();

            // 暂停/继续按钮
            if (ImGui.Button(_isPaused ? "继续" : "暂停"))
            {
                _isPaused = !_isPaused;
            }

            ImGui.SameLine();

            // 清空当前会话日志
            if (ImGui.Button("清空日志"))
            {
                _currentSession.Packets.Clear();
                _selectedPacket = null;
                _selectedPackets.Clear();
                _lastClickedPacket = null;
            }

            ImGui.SameLine();

            // 新建会话
            if (ImGui.Button("新建会话"))
            {
                // 将当前会话设为非活跃
                _currentSession.IsActive = false;

                // 创建新会话
                _sessionCounter++;
                var newSession = new PacketSession(DateTime.Now.Ticks, $"会话 {_sessionCounter}");
                _sessions.Add(newSession);
                _currentSession = newSession;

                // 标记需要切换到新会话
                _pendingSessionSwitch = newSession.SessionId;

                _selectedPacket = null;
                _selectedPackets.Clear();
                _lastClickedPacket = null;
            }

            ImGui.SameLine();

            // 删除选中的包
            if (ImGui.Button("删除选中"))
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

            // 自动滚动 - 使用配置（使用局部变量）
            bool autoScroll = Plugin.Configuration.AutoScroll;
            if (ImGui.Checkbox("自动滚动", ref autoScroll))
            {
                Plugin.Configuration.AutoScroll = autoScroll;
                Plugin.Configuration.Save();
            }

            ImGui.SameLine();

            // 启用捕获 - 使用配置（使用局部变量）
            bool captureEnabled = Plugin.Configuration.CaptureEnabled;
            if (ImGui.Checkbox("启用捕获", ref captureEnabled))
            {
                Plugin.Configuration.CaptureEnabled = captureEnabled;
                if (Plugin.MyNetRe != null)
                {
                    Plugin.MyNetRe.CaptureEnabled = captureEnabled;
                }
                Plugin.Configuration.Save();
            }

            ImGui.SameLine();
            ImGui.Text($"| 总计: {_currentSession.Packets.Count} 包");
            if (_selectedPackets.Count > 0)
            {
                ImGui.SameLine();
                ImGui.TextColored(new Vector4(1f, 0.5f, 0.2f, 1f), $"| 已选: {_selectedPackets.Count}");
            }

            // 过滤器
            ImGui.SetNextItemWidth(200);
            ImGui.InputTextWithHint("##filter", "搜索 Opcode...", ref _filterText, 128);

            ImGui.SameLine();

            // 发包过滤 - 使用配置（使用局部变量）
            bool showSendPackets = Plugin.Configuration.ShowSendPackets;
            if (ImGui.Checkbox("发包", ref showSendPackets))
            {
                Plugin.Configuration.ShowSendPackets = showSendPackets;
                Plugin.Configuration.Save();
            }

            ImGui.SameLine();

            // 收包过滤 - 使用配置（使用局部变量）
            bool showReceivePackets = Plugin.Configuration.ShowReceivePackets;
            if (ImGui.Checkbox("收包", ref showReceivePackets))
            {
                Plugin.Configuration.ShowReceivePackets = showReceivePackets;
                Plugin.Configuration.Save();
            }

            ImGui.SameLine();

            // 仅已知Opcode - 使用配置（使用局部变量）
            bool showOnlyKnownOpcodes = Plugin.Configuration.ShowOnlyKnownOpcodes;
            if (ImGui.Checkbox("仅已知Opcode", ref showOnlyKnownOpcodes))
            {
                Plugin.Configuration.ShowOnlyKnownOpcodes = showOnlyKnownOpcodes;
                Plugin.Configuration.Save();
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

            // 清空选择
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

            // 左侧包列表
            ImGui.BeginChild("PacketListPanel", new Vector2(_leftPanelWidth, availableRegion.Y), true);
            DrawPacketList();
            ImGui.EndChild();

            ImGui.SameLine();

            // 分隔条
            DrawSplitter(availableRegion.Y);

            ImGui.SameLine();

            // 右侧详细信息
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

            // 绘制分隔线
            var drawList = ImGui.GetWindowDrawList();
            drawList.AddRectFilled(
                splitterPos,
                splitterPos + splitterSize,
                ImGui.GetColorU32(ImGui.IsItemHovered() ? ImGuiCol.ButtonHovered : ImGuiCol.Border)
            );
        }

        private void DrawPacketList()
        {
            ImGui.Text("包列表 (时间轴)");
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

            // 表头
            if (ImGui.BeginTable("PacketTable", 5, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable))
            {
                ImGui.TableSetupColumn("时间", ImGuiTableColumnFlags.WidthFixed, 100f);
                ImGui.TableSetupColumn("方向", ImGuiTableColumnFlags.WidthFixed, 60f);
                ImGui.TableSetupColumn("Opcode", ImGuiTableColumnFlags.WidthFixed, 70f);
                ImGui.TableSetupColumn("名称", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("长度(以结构体大小为准)", ImGuiTableColumnFlags.WidthFixed, 60f);
                ImGui.TableSetupScrollFreeze(0, 1);
                ImGui.TableHeadersRow();

                // 过滤后的包列表
                var filteredPackets = GetFilteredPackets();

                for (int i = 0; i < filteredPackets.Count; i++)
                {
                    var packet = filteredPackets[i];

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();

                    // 可选择的行 - 支持多选
                    bool isSelected = _selectedPackets.Contains(packet);
                    var rowColor = packet.Direction == PacketDirection.Send
                        ? new Vector4(0.2f, 0.3f, 0.5f, 0.3f)  // 发包：蓝色
                        : new Vector4(0.3f, 0.5f, 0.2f, 0.3f); // 收包：绿色

                    // 设置行背景色
                    if (isSelected)
                    {
                        // 选中项：鲜红色背景
                        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(new Vector4(0.85f, 0.1f, 0.1f, 1.0f)));
                        ImGui.TableSetBgColor(ImGuiTableBgTarget.RowBg1, ImGui.GetColorU32(new Vector4(0.85f, 0.1f, 0.1f, 1.0f)));

                        // 推送选中样式，使用更鲜艳的红色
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
                    ImGui.Text(packet.TimeString);

                    ImGui.TableNextColumn();
                    ImGui.Text(packet.DirectionString);

                    ImGui.TableNextColumn();
                    ImGui.Text($"0x{packet.Opcode:X4}");

                    ImGui.TableNextColumn();
                    ImGui.Text(packet.OpcodeName);

                    ImGui.TableNextColumn();
                    ImGui.Text($"{packet.PacketLength}");

                    // 如果是选中项，弹出之前推送的样式
                    if (isSelected)
                    {
                        ImGui.PopStyleColor(3);
                    }
                }

                // 自动滚动到底部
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
                // 方向过滤 - 使用配置
                if (p.Direction == PacketDirection.Send && !Plugin.Configuration.ShowSendPackets)
                    return false;
                if (p.Direction == PacketDirection.Receive && !Plugin.Configuration.ShowReceivePackets)
                    return false;

                // 仅显示已知Opcode - 使用配置
                if (Plugin.Configuration.ShowOnlyKnownOpcodes && p.OpcodeName == "Unknown")
                    return false;

                // 文本过滤
                if (!string.IsNullOrWhiteSpace(_filterText))
                {
                    return p.OpcodeName.Contains(_filterText, StringComparison.OrdinalIgnoreCase) ||
                           p.Opcode.ToString("X4").Contains(_filterText, StringComparison.OrdinalIgnoreCase);
                }

                return true;
            }).ToList();
        }

        private void DrawPacketDetail()
        {
            if (_selectedPacket == null)
            {
                ImGui.TextColored(new Vector4(0.5f, 0.5f, 0.5f, 1f), "请从左侧列表选择一个包以查看详细信息");
                return;
            }

            var packet = _selectedPacket;

            ImGui.Text($"包详细信息 - {packet.OpcodeName}");
            ImGui.Separator();

            // 基本信息
            ImGui.Text($"时间: {packet.Timestamp:yyyy-MM-dd HH:mm:ss.fff}");
            ImGui.Text($"方向: {packet.DirectionString}");
            ImGui.Text($"Opcode: 0x{packet.Opcode:X4} ({packet.Opcode})");
            ImGui.Text($"名称: {packet.OpcodeName}");
            ImGui.Text($"长度: {packet.PacketLength} 字节");

            if (packet.Direction == PacketDirection.Send)
            {
                ImGui.Text($"优先级: {packet.Priority}");
            }
            else
            {
                ImGui.Text($"目标ID: 0x{packet.TargetID:X8}");
            }

            ImGui.Separator();

            // Tab 面板
            if (ImGui.BeginTabBar("PacketDetailTabs"))
            {
                // 十六进制视图
                if (ImGui.BeginTabItem("十六进制数据"))
                {
                    DrawHexView(packet);
                    ImGui.EndTabItem();
                }

                // 结构体解析视图
                if (ImGui.BeginTabItem("结构体解析"))
                {
                    DrawStructView(packet);
                    ImGui.EndTabItem();
                }

                ImGui.EndTabBar();
            }
        }

        private void DrawHexView(PacketInfo packet)
        {
            var hexDump = packet.GetHexDump();

            ImGui.BeginChild("HexDumpChild", new Vector2(0, -30), true, ImGuiWindowFlags.HorizontalScrollbar);
            ImGui.PushFont(ImGui.GetIO().Fonts.Fonts[0]); // 使用等宽字体
            ImGui.TextUnformatted(hexDump);
            ImGui.PopFont();
            ImGui.EndChild();

            // 复制按钮
            if (ImGui.Button("复制十六进制数据"))
            {
                ImGui.SetClipboardText(hexDump);
            }

            ImGui.SameLine();

            if (ImGui.Button("复制原始字节 (C# byte[])"))
            {
                var byteArrayStr = "byte[] data = new byte[] { " +
                    string.Join(", ", packet.RawData.Select(b => $"0x{b:X2}")) + " };";
                ImGui.SetClipboardText(byteArrayStr);
            }
        }

        private void DrawStructView(PacketInfo packet)
        {
            // 动态查找结构体
            var structType = FindStructType(packet.OpcodeName);

            if (structType == null)
            {
                ImGui.TextColored(new Vector4(1f, 0.7f, 0.3f, 1f), $"未找到对应的结构体定义: {packet.OpcodeName}");
                ImGui.Text("请确保已经定义了对应的结构体，例如：");
                ImGui.TextWrapped($"[StructLayout(LayoutKind.Explicit, Size = 0x...)]\npublic unsafe struct {packet.OpcodeName}\n{{\n    [FieldOffset(0x00)] public ushort Field1;\n    // ...\n}}");
                return;
            }

            // 收包数据前有 0x20 (32) 字节的包头，发包前有 0x10 (16) 字节的包头，需要跳过
            const int RECEIVE_PACKET_HEADER_SIZE = 0x20;
            const int SEND_PACKET_HEADER_SIZE = 0x20;
            int headerOffset = packet.Direction == PacketDirection.Receive ? RECEIVE_PACKET_HEADER_SIZE : SEND_PACKET_HEADER_SIZE;

            // 显示结构体信息（带颜色）
            ImGui.TextColored(new Vector4(0.4f, 0.8f, 0.4f, 1f), $"✓ 找到结构体: {structType.Name}");
            ImGui.SameLine();
            ImGui.TextColored(new Vector4(1f, 0.7f, 0.3f, 1f), $"收包结构体不能保证正确性，如有差异请手动调整结构体。");
            ImGui.Text($"结构体大小: {Marshal.SizeOf(structType)} 字节");
            if (headerOffset > 0)
            {
                string directionStr = packet.Direction == PacketDirection.Receive ? "收包" : "发包";
                ImGui.TextColored(new Vector4(0.7f, 0.7f, 1f, 1f), $"{directionStr}包头偏移: +0x{headerOffset:X2} ({headerOffset}) 字节");
            }

            ImGui.Spacing();
            ImGui.Separator();
            ImGui.Spacing();

            // 解析字段
            var fields = structType.GetFields(BindingFlags.Public | BindingFlags.Instance)
                .Where(f => f.GetCustomAttribute<FieldOffsetAttribute>() != null)
                .OrderBy(f => f.GetCustomAttribute<FieldOffsetAttribute>()!.Value)
                .ToList();

            if (fields.Count == 0)
            {
                ImGui.TextColored(new Vector4(1f, 0.7f, 0.3f, 1f), "结构体中没有定义字段");
                return;
            }

            ImGui.Text($"字段总数: {fields.Count}");
            ImGui.Spacing();

            ImGui.BeginChild("StructFieldsChild", new Vector2(0, 0), true);

            // 推送表格样式，增加行间距和内边距
            ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(8f, 6f));
            ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8f, 4f));

            if (ImGui.BeginTable("StructFields", 4, ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable))
            {
                ImGui.TableSetupColumn("偏移", ImGuiTableColumnFlags.WidthFixed, 80f);
                ImGui.TableSetupColumn("字段名", ImGuiTableColumnFlags.WidthStretch);
                ImGui.TableSetupColumn("类型", ImGuiTableColumnFlags.WidthFixed, 120f);
                ImGui.TableSetupColumn("值", ImGuiTableColumnFlags.WidthFixed, 180f);
                ImGui.TableHeadersRow();

                foreach (var field in fields)
                {
                    var offsetAttr = field.GetCustomAttribute<FieldOffsetAttribute>()!;
                    var offset = offsetAttr.Value;

                    ImGui.TableNextRow();
                    ImGui.TableNextColumn();
                    ImGui.Text($"0x{offset:X2}");

                    ImGui.TableNextColumn();
                    ImGui.Text(field.Name);

                    ImGui.TableNextColumn();
                    ImGui.Text(field.FieldType.Name);

                    ImGui.TableNextColumn();

                    // 尝试读取值（收包需要加上包头偏移）
                    try
                    {
                        var k = ReadFieldValue(field.FieldType, packet.RawData, offset + headerOffset);
                        // 一般来说只有枚举需要原始数据
                        if (field.FieldType.IsEnum)
                        {
                            var name = Enum.GetName(field.FieldType, k) ?? k.ToString();
                            var underlying = Enum.GetUnderlyingType(field.FieldType);
                            var numeric = Convert.ChangeType(k, underlying);
                            ImGui.Text($"{name} ({numeric})");
                        }
                        else
                        {
                            ImGui.Text(k.ToString());
                        }

                        // 这里去掉读取类型了
                        // var value = ReadFieldValue(packet.RawData, offset + headerOffset, field.FieldType, field.Name, structType, fields);

                    }
                    catch (Exception e)
                    {
                        ImGui.TextColored(new Vector4(1f, 0f, 0f, 1f), $"{e.Message}");
                    }
                }

                ImGui.EndTable();
            }

            // 恢复表格样式
            ImGui.PopStyleVar(2);

            ImGui.EndChild();
        }


        public static object ReadFieldValue(Type type, byte[] data, int offset)
        {
            if (offset >= data.Length) return "超出范围";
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
            // 检查缓存
            if (_structTypeCache.TryGetValue(opcodeName, out var cachedType))
                return cachedType;

            try
            {
                // 在当前程序集中查找
                var assembly = Assembly.GetExecutingAssembly();
                var types = assembly.GetTypes();

                Plugin.Log.Debug($"[结构体查找] 开始查找: {opcodeName}, 程序集中共有 {types.Length} 个类型");

                foreach (var type in types)
                {
                    // 详细记录匹配过程
                    if (type.Name == opcodeName)
                    {
                        Plugin.Log.Debug($"[结构体查找] 找到名称匹配: {type.FullName}");
                        Plugin.Log.Debug($"[结构体查找]   IsValueType: {type.IsValueType}");

                        // 尝试多种方式获取 StructLayout 特性
                        var structLayoutAttr = type.GetCustomAttribute<StructLayoutAttribute>(inherit: false);

                        // 如果第一种方式失败，尝试直接从 CustomAttributes 查找
                        if (structLayoutAttr == null)
                        {
                            var attrs = type.GetCustomAttributesData();
                            foreach (var attr in attrs)
                            {
                                if (attr.AttributeType == typeof(StructLayoutAttribute))
                                {
                                    structLayoutAttr = (StructLayoutAttribute)Attribute.GetCustomAttribute(type, typeof(StructLayoutAttribute));
                                    break;
                                }
                            }
                        }

                        Plugin.Log.Debug($"[结构体查找]   StructLayout: {structLayoutAttr != null}");

                        // 对于 unsafe struct，只要是 ValueType 就认为是有效的
                        if (type.IsValueType)
                        {
                            _structTypeCache[opcodeName] = type;
                            Plugin.Log.Info($"[结构体查找] ✓ 成功找到结构体: {type.FullName} (Size: {Marshal.SizeOf(type)} 字节)");
                            return type;
                        }
                    }
                }

                Plugin.Log.Warning($"[结构体查找] ✗ 未找到结构体: {opcodeName}");
            }
            catch (Exception ex)
            {
                Plugin.Log.Error($"[结构体查找] 查找时出错: {ex.Message}");
            }

            _structTypeCache[opcodeName] = null;
            return null;
        }

        private unsafe string ReadFieldValue(byte[] data, int offset, Type fieldType, string fieldName, Type? structType = null, List<FieldInfo>? allFields = null)
        {
            if (offset >= data.Length)
                return "超出范围";

            fixed (byte* ptr = data)
            {
                if (fieldType == typeof(byte))
                    return offset < data.Length ? $"0x{data[offset]:X2}" : "N/A";

                if (fieldType == typeof(ushort))
                {
                    if (offset + 1 < data.Length)
                    {
                        ushort value = *(ushort*)(ptr + offset);

                        // 特殊处理：如果是 ActorControl 相关结构体的 Id 字段，显示枚举名称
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

                // 处理 Vector3 类型
                if (fieldType == typeof(Vector3))
                {
                    if (offset + 11 < data.Length) // Vector3 是 12 字节 (3 * 4)
                    {
                        float x = *(float*)(ptr + offset);
                        float y = *(float*)(ptr + offset + 4);
                        float z = *(float*)(ptr + offset + 8);
                        return $"({x:F2}, {y:F2}, {z:F2})";
                    }
                    return "N/A";
                }

                // 处理 fixed 数组（编译器会生成特殊的嵌套类型）
                if (fieldType.Name.Contains("<") || fieldType.IsNestedPublic || fieldType.Name.Contains("e__FixedBuffer"))
                {
                    string lowerFieldName = fieldName.ToLower();

                    // 处理需要坐标转换的 Pos 字段（从 ushort 转换为 Vector3）
                    if (lowerFieldName.Contains("pos") && structType != null)
                    {
                        // 根据结构体类型判断是否需要坐标转换
                        string structName = structType.Name;

                        // 需要使用 pos_web_to_raw 转换的结构体
                        bool needsWebToRawConversion = structName == "DOWN_ActorMove" ||
                                                     structName == "DOWN_ActorCast" ||
                                                     structName.Contains("DOWN_AoeEffect");

                        if (needsWebToRawConversion && fieldType.Name.Contains("UInt16"))
                        {
                            // 读取 3 个 ushort 坐标值并转换为 Vector3
                            if (offset + 5 < data.Length) // 3 * sizeof(ushort) = 6 bytes
                            {
                                ushort x = *(ushort*)(ptr + offset);
                                ushort y = *(ushort*)(ptr + offset + 2);
                                ushort z = *(ushort*)(ptr + offset + 4);

                                var webCoords = new[] { x, y, z };
                                var pos = CoordinateConverter.CreatePosFromWebCoords(webCoords);
                                return $"({pos.X:F3}, {pos.Y:F3}, {pos.Z:F3})";
                            }
                            return "[Pos] 数据不足";
                        }
                    }

                    // 处理名称字节数组
                    if (lowerFieldName.Contains("name"))
                    {
                        int maxBytes = Math.Min(32, data.Length - offset);
                        if (maxBytes > 0)
                        {
                            var nameBytes = new byte[maxBytes];
                            Array.Copy(data, offset, nameBytes, 0, maxBytes);
                            var name = System.Text.Encoding.UTF8.GetString(nameBytes).TrimEnd('\0');
                            return string.IsNullOrEmpty(name) ? "[空名称]" : name;
                        }
                        return "[名称] 数据不足";
                    }

                    // 处理其他字节数组
                    if (fieldType.Name.Contains("Byte"))
                    {
                        int remainingBytes = Math.Min(16, data.Length - offset);
                        if (remainingBytes > 0)
                        {
                            var bytes = new byte[remainingBytes];
                            Array.Copy(data, offset, bytes, 0, remainingBytes);
                            return BitConverter.ToString(bytes).Replace("-", " ");
                        }
                        return "N/A";
                    }

                    // 其他固定数组显示基本信息
                    return $"[固定数组]";
                }

                return $"未知类型 ({fieldType.Name})";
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
