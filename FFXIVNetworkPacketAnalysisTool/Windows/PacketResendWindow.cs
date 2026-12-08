using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.Windowing;
using FFXIVNetworkPacketAnalysisTool.Utils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using Dalamud.Bindings.ImGui;

namespace FFXIVNetworkPacketAnalysisTool.Windows;

public class PacketResendWindow : Window, IDisposable
{
    private Plugin Plugin;
    private PacketInfo OriginalPacket;
    private Type? StructType;
    private byte[] EditableData;
    private Dictionary<string, object> FieldValues = new Dictionary<string, object>();
    private Dictionary<string, string> FieldInputs = new Dictionary<string, string>();
    private const int PACKET_HEADER_SIZE = 0x20;

    private static readonly Vector4 SendColor = new(0.45f, 0.72f, 1.00f, 1f);
    private static readonly Vector4 RecvColor = new(1.00f, 0.70f, 0.32f, 1f);
    private static readonly Vector4 OkColor = new(0.45f, 0.85f, 0.45f, 1f);
    private static readonly Vector4 WarnColor = new(1.00f, 0.76f, 0.30f, 1f);
    private static readonly Vector4 ErrorColor = new(1.00f, 0.45f, 0.45f, 1f);

    // 出错信息直接显示在窗口里（以前只写日志，看起来像是点了没反应）。
    private string _error = "";

    // 只有 Zone 通道的发包（客户端 -> 服务器）可以重发。
    private bool CanResend =>
        OriginalPacket.Direction == PacketDirection.Send &&
        OriginalPacket.Channel == PacketChannel.Zone &&
        OriginalPacket.Segment == SegmentType.Ipc;

    private static string BuildWindowTitle(PacketInfo packet) =>
        $"{Loc.F("resend.title", packet.OpcodeName)}###ResendPacket{packet.Timestamp.Ticks}";

    private void OnLanguageChanged() => WindowName = BuildWindowTitle(OriginalPacket);

    public PacketResendWindow(Plugin plugin, PacketInfo packet, Type? structType)
        : base(BuildWindowTitle(packet))
    {
        Size = new Vector2(640, 460);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(420, 280),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue)
        };

        Plugin = plugin;
        OriginalPacket = packet;
        StructType = structType;

        // 复制原始数据
        EditableData = new byte[packet.RawData.Length];
        Array.Copy(packet.RawData, EditableData, packet.RawData.Length);

        // 初始化字段值
        if (StructType != null)
        {
            InitializeFieldValues();
        }

        Loc.Changed += OnLanguageChanged;
        IsOpen = true;
    }

    public void Dispose()
    {
        Loc.Changed -= OnLanguageChanged;
        // 从窗口系统中移除
        Plugin.WindowSystem.RemoveWindow(this);
    }

    public override void OnClose()
    {
        base.OnClose();
        // 窗口关闭时自动清理
        Dispose();
    }

    private void InitializeFieldValues()
    {
        if (StructType == null) return;

        var fields = StructType.GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Where(f => f.GetCustomAttribute<FieldOffsetAttribute>() != null)
            .ToList();

        int headerOffset = OriginalPacket.Direction == PacketDirection.Send ? PACKET_HEADER_SIZE : PACKET_HEADER_SIZE;

        foreach (var field in fields)
        {
            var offsetAttr = field.GetCustomAttribute<FieldOffsetAttribute>();
            if (offsetAttr == null) continue;

            int offset = offsetAttr.Value + headerOffset;

            try
            {
                var value = ReadFieldValue(field.FieldType, EditableData, offset);
                FieldValues[field.Name] = value;
                FieldInputs[field.Name] = FormatValueForInput(value, field.FieldType);
            }
            catch
            {
                FieldValues[field.Name] = GetDefaultValue(field.FieldType);
                FieldInputs[field.Name] = "";
            }
        }
    }

    private string FormatValueForInput(object value, Type type)
    {
        if (type.IsEnum)
        {
            // 枚举类型：存储数值，而不是名称
            var underlyingType = Enum.GetUnderlyingType(type);
            var numericValue = Convert.ChangeType(value, underlyingType);
            return $"0x{numericValue:X}";
        }
        else if (IsComplexType(type))
        {
            // Vector3 等复杂类型不需要字符串表示（使用拖拽条直接编辑）
            return "";
        }
        else if (type == typeof(byte) || type == typeof(ushort) || type == typeof(uint) || type == typeof(ulong))
        {
            return $"0x{value:X}";
        }
        else
        {
            return value.ToString() ?? "";
        }
    }

    private object GetDefaultValue(Type type)
    {
        if (type.IsValueType)
        {
            return Activator.CreateInstance(type)!;
        }
        return 0;
    }

    public override void Draw()
    {
        bool isSend = OriginalPacket.Direction == PacketDirection.Send;

        ImGui.TextColored(isSend ? SendColor : RecvColor, Loc.T(isSend ? "dir.send" : "dir.recv"));
        ImGui.SameLine();
        ImGui.TextUnformatted(OriginalPacket.OpcodeName);
        ImGui.SameLine();
        ImGui.TextDisabled($"0x{OriginalPacket.Opcode:X4}  {OriginalPacket.Timestamp:HH:mm:ss.fff}");

        ImGui.PushTextWrapPos(0f);
        // 重发会真的向服务器发送数据，始终提示。
        ImGui.TextColored(WarnColor, Loc.T("resend.warning"));
        if (!CanResend)
            ImGui.TextColored(ErrorColor, Loc.T("menu.resend.disabled"));
        if (!string.IsNullOrEmpty(_error))
            ImGui.TextColored(ErrorColor, _error);
        ImGui.PopTextWrapPos();
        ImGui.Separator();

        // 底部留一行给按钮，其余空间给字段表。
        float footerHeight = ImGui.GetFrameHeightWithSpacing() + ImGui.GetStyle().ItemSpacing.Y;

        if (StructType == null)
        {
            ImGui.BeginChild("NoStructChild", new Vector2(0, -footerHeight), false);
            ImGui.PushTextWrapPos(0f);
            ImGui.TextColored(WarnColor, Loc.T("resend.noStruct"));
            ImGui.TextDisabled(Loc.T("resend.noStruct.hint"));
            ImGui.PopTextWrapPos();
            ImGui.EndChild();
        }
        else
        {
            DrawFieldEditor(footerHeight);
        }

        ImGui.Separator();

        ImGui.BeginDisabled(!CanResend);
        if (StructType == null)
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.PaperPlane, $"{Loc.T("resend.sendRaw")}###resendRaw"))
                ResendPacket();
        }
        else
        {
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.PaperPlane, $"{Loc.T("resend.applyAndSend")}###resendApply"))
            {
                _error = "";
                if (ApplyFieldChanges())
                    ResendPacket();
            }
        }
        ImGui.EndDisabled();

        if (StructType != null)
        {
            ImGui.SameLine();
            if (ImGuiComponents.IconButtonWithText(FontAwesomeIcon.Undo, $"{Loc.T("resend.reset")}###resendReset"))
            {
                Array.Copy(OriginalPacket.RawData, EditableData, OriginalPacket.RawData.Length);
                InitializeFieldValues();
                _error = "";
            }
        }

        ImGui.SameLine();
        if (ImGui.Button($"{Loc.T("common.close")}###resendClose"))
            IsOpen = false;
    }

    private void DrawFieldEditor(float footerHeight)
    {
        if (StructType == null) return;

        ImGui.TextColored(OkColor, StructType.Name);
        ImGui.SameLine();
        ImGui.TextDisabled(Loc.T("resend.editHint"));

        var fields = StructType.GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Where(f => f.GetCustomAttribute<FieldOffsetAttribute>() != null)
            .OrderBy(f => f.GetCustomAttribute<FieldOffsetAttribute>()!.Value)
            .ToList();

        var style = ImGui.GetStyle();
        float pad = style.CellPadding.X * 2f + ImGui.GetFontSize() * 0.5f;
        var flags = ImGuiTableFlags.BordersInnerV | ImGuiTableFlags.BordersOuterH | ImGuiTableFlags.RowBg |
                    ImGuiTableFlags.ScrollY | ImGuiTableFlags.Resizable | ImGuiTableFlags.SizingFixedFit;

        if (ImGui.BeginTable("FieldEditorV2", 4, flags, new Vector2(0, -footerHeight)))
        {
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableSetupColumn($"{Loc.T("struct.col.offset")}###colOffset", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("0x0000").X + pad);
            ImGui.TableSetupColumn($"{Loc.T("struct.col.field")}###colField", ImGuiTableColumnFlags.WidthFixed, ImGui.GetFontSize() * 9f);
            ImGui.TableSetupColumn($"{Loc.T("struct.col.type")}###colType", ImGuiTableColumnFlags.WidthFixed, ImGui.CalcTextSize("UInt16Array").X + pad);
            ImGui.TableSetupColumn($"{Loc.T("struct.col.value")}###colValue", ImGuiTableColumnFlags.WidthStretch);
            ImGui.TableHeadersRow();

            foreach (var field in fields)
            {
                var offsetAttr = field.GetCustomAttribute<FieldOffsetAttribute>();
                if (offsetAttr == null) continue;

                int offset = offsetAttr.Value;

                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted($"0x{offset:X2}");

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(field.Name);

                ImGui.TableNextColumn();
                ImGui.AlignTextToFramePadding();
                ImGui.TextDisabled(field.FieldType.Name);

                ImGui.TableNextColumn();
                DrawFieldInput(field);
            }

            ImGui.EndTable();
        }
    }

    private void DrawFieldInput(FieldInfo field)
    {
        if (!FieldInputs.ContainsKey(field.Name))
            return;

        ImGui.PushID(field.Name);

        if (field.FieldType.IsEnum)
        {
            // 枚举类型：使用下拉框
            var currentValue = FieldValues[field.Name];
            var enumValues = Enum.GetValues(field.FieldType);
            var enumNames = Enum.GetNames(field.FieldType);

            int currentIndex = Array.IndexOf(enumValues, currentValue);
            if (currentIndex < 0) currentIndex = 0;

            var previewValue = $"{enumNames[currentIndex]} ({currentValue})";

            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##enum", previewValue))
            {
                for (int i = 0; i < enumNames.Length; i++)
                {
                    bool isSelected = i == currentIndex;
                    var enumValue = enumValues.GetValue(i);
                    var displayText = $"{enumNames[i]} ({enumValue})";

                    if (ImGui.Selectable(displayText, isSelected))
                    {
                        FieldValues[field.Name] = enumValue!;
                        FieldInputs[field.Name] = FormatValueForInput(enumValue!, field.FieldType);
                    }

                    if (isSelected)
                        ImGui.SetItemDefaultFocus();
                }
                ImGui.EndCombo();
            }

        }
        else if (field.FieldType == typeof(Vector3))
        {
            // Vector3 类型：使用三个浮点数输入框
            var vec3 = (Vector3)FieldValues[field.Name];
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 6.5f);
            if (ImGui.DragFloat("##x", ref vec3.X, 0.1f, float.MinValue, float.MaxValue, "X: %.3f"))
            {
                FieldValues[field.Name] = vec3;
            }
            ImGui.SameLine();
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 6.5f);
            if (ImGui.DragFloat("##y", ref vec3.Y, 0.1f, float.MinValue, float.MaxValue, "Y: %.3f"))
            {
                FieldValues[field.Name] = vec3;
            }
            ImGui.SameLine();
            ImGui.SetNextItemWidth(ImGui.GetFontSize() * 6.5f);
            if (ImGui.DragFloat("##z", ref vec3.Z, 0.1f, float.MinValue, float.MaxValue, "Z: %.3f"))
            {
                FieldValues[field.Name] = vec3;
            }
        }
        else if (IsFixedArray(field.FieldType))
        {
            string lowerFieldName = field.Name.ToLower();

            // 处理需要坐标转换的 Pos 字段（从 ushort 转换为 Vector3）
            if (lowerFieldName.Contains("pos") && StructType != null)
            {
                // 根据结构体类型判断是否需要坐标转换
                string structName = StructType.Name;
                bool needsWebToRawConversion = structName == "DOWN_ActorMove" ||
                                             structName == "DOWN_ActorCast" ||
                                             structName.Contains("DOWN_AoeEffect");

                if (needsWebToRawConversion)
                {
                    // 尝试从 FieldValues 获取存储的 Vector3，如果没有则从原始数据计算
                    Vector3 currentPos;
                    if (FieldValues.TryGetValue(field.Name, out var posValue) && posValue is Vector3)
                    {
                        currentPos = (Vector3)posValue;
                    }
                    else
                    {
                        // 从原始数据读取并转换坐标
                        try
                        {
                            var offsetAttr = field.GetCustomAttribute<FieldOffsetAttribute>();
                            if (offsetAttr != null)
                            {
                                int offset = offsetAttr.Value + PACKET_HEADER_SIZE;
                                currentPos = ReadWebPosFromData(EditableData, offset);
                                FieldValues[field.Name] = currentPos;
                            }
                            else
                            {
                                currentPos = Vector3.Zero;
                            }
                        }
                        catch
                        {
                            currentPos = Vector3.Zero;
                        }
                    }

                    // 使用三个浮点数拖拽条编辑
                    ImGui.SetNextItemWidth(ImGui.GetFontSize() * 6.5f);
                    if (ImGui.DragFloat("##x", ref currentPos.X, 0.1f, float.MinValue, float.MaxValue, "X: %.3f"))
                    {
                        FieldValues[field.Name] = currentPos;
                    }
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(ImGui.GetFontSize() * 6.5f);
                    if (ImGui.DragFloat("##y", ref currentPos.Y, 0.1f, float.MinValue, float.MaxValue, "Y: %.3f"))
                    {
                        FieldValues[field.Name] = currentPos;
                    }
                    ImGui.SameLine();
                    ImGui.SetNextItemWidth(ImGui.GetFontSize() * 6.5f);
                    if (ImGui.DragFloat("##z", ref currentPos.Z, 0.1f, float.MinValue, float.MaxValue, "Z: %.3f"))
                    {
                        FieldValues[field.Name] = currentPos;
                    }
                }
                else
                {
                    ImGui.TextDisabled(Loc.T("resend.fixedArray"));
                }
            }
            else
            {
                // 其他固定数组：显示但不允许编辑
                ImGui.TextDisabled(Loc.T("resend.fixedArray"));
            }
        }
        else
        {
            // 基本类型：使用输入框
            ImGui.SetNextItemWidth(-1);
            var input = FieldInputs[field.Name];
            if (ImGui.InputText("##input", ref input, 64))
            {
                FieldInputs[field.Name] = input;
            }
        }

        ImGui.PopID();
    }

    private bool IsFixedArray(Type type)
    {
        return type.Name.Contains("<") || type.IsNestedPublic;
    }

    private bool IsComplexType(Type type)
    {
        // Vector3 等复杂类型
        return type == typeof(Vector3) || type == typeof(Vector2) || type == typeof(Vector4);
    }

    private bool ApplyFieldChanges()
    {
        if (StructType == null) return false;

        var fields = StructType.GetFields(BindingFlags.Public | BindingFlags.Instance)
            .Where(f => f.GetCustomAttribute<FieldOffsetAttribute>() != null)
            .ToList();

        int headerOffset = OriginalPacket.Direction == PacketDirection.Send ? PACKET_HEADER_SIZE : PACKET_HEADER_SIZE;

        foreach (var field in fields)
        {
            var offsetAttr = field.GetCustomAttribute<FieldOffsetAttribute>();
            if (offsetAttr == null) continue;

            int offset = offsetAttr.Value + headerOffset;

            try
            {
                object value;

                if (IsFixedArray(field.FieldType))
                {
                    string lowerFieldName = field.Name.ToLower();

                    // 处理需要坐标转换的 Pos 字段（从 ushort 转换为 Vector3）
                    if (lowerFieldName.Contains("pos") && StructType != null)
                    {
                        string structName = StructType.Name;
                        bool needsWebToRawConversion = structName == "DOWN_ActorMove" ||
                                                     structName == "DOWN_ActorCast" ||
                                                     structName.Contains("DOWN_AoeEffect");

                        if (needsWebToRawConversion && FieldValues.TryGetValue(field.Name, out var posValue) && posValue is Vector3)
                        {
                            // 将 Vector3 写回为 fixed ushort Pos[3]
                            WriteWebPosToData(EditableData, offset, (Vector3)posValue);
                            value = posValue;
                        }
                        else
                        {
                            continue; // 跳过不支持的固定数组
                        }
                    }
                    else
                    {
                        continue; // 跳过其他固定数组
                    }
                }
                else if (field.FieldType.IsEnum)
                {
                    // 尝试从手动输入解析，如果失败则使用当前选中值
                    var input = FieldInputs[field.Name];
                    if (!string.IsNullOrWhiteSpace(input))
                    {
                        var underlyingType = Enum.GetUnderlyingType(field.FieldType);
                        var numericValue = ParseNumericValue(input, underlyingType);
                        value = Enum.ToObject(field.FieldType, numericValue);
                    }
                    else
                    {
                        value = FieldValues[field.Name];
                    }

                    WriteFieldValue(field.FieldType, EditableData, offset, value);
                }
                else if (IsComplexType(field.FieldType))
                {
                    // Vector3 等复杂类型直接从 FieldValues 获取（已在 UI 中更新）
                    value = FieldValues[field.Name];
                    WriteFieldValue(field.FieldType, EditableData, offset, value);
                }
                else
                {
                    var input = FieldInputs[field.Name];
                    value = ParseNumericValue(input, field.FieldType);
                    WriteFieldValue(field.FieldType, EditableData, offset, value);
                }

                FieldValues[field.Name] = value;
            }
            catch (Exception ex)
            {
                Plugin.Log.Error($"Apply field {field.Name} failed: {ex.Message}");
                _error = Loc.F("resend.error.field", field.Name, ex.Message);
                return false;
            }
        }

        return true;
    }

    private object ParseNumericValue(string input, Type targetType)
    {
        input = input.Trim();

        // 支持十六进制
        bool isHex = input.StartsWith("0x", StringComparison.OrdinalIgnoreCase);
        if (isHex)
            input = input.Substring(2);

        var numberStyle = isHex ? System.Globalization.NumberStyles.HexNumber : System.Globalization.NumberStyles.Integer;

        if (targetType == typeof(byte))
            return byte.Parse(input, numberStyle);
        else if (targetType == typeof(ushort))
            return ushort.Parse(input, numberStyle);
        else if (targetType == typeof(uint))
            return uint.Parse(input, numberStyle);
        else if (targetType == typeof(ulong))
            return ulong.Parse(input, numberStyle);
        else if (targetType == typeof(short))
            return short.Parse(input, isHex ? System.Globalization.NumberStyles.HexNumber : System.Globalization.NumberStyles.Integer);
        else if (targetType == typeof(int))
            return int.Parse(input, isHex ? System.Globalization.NumberStyles.HexNumber : System.Globalization.NumberStyles.Integer);
        else if (targetType == typeof(long))
            return long.Parse(input, isHex ? System.Globalization.NumberStyles.HexNumber : System.Globalization.NumberStyles.Integer);
        else if (targetType == typeof(float))
            return float.Parse(input);
        else if (targetType == typeof(double))
            return double.Parse(input);

        throw new NotSupportedException(Loc.F("resend.error.type", targetType.Name));
    }

    private unsafe void ResendPacket()
    {
        try
        {
            // 注意：只支持发包（客户端->服务器）
            if (!CanResend)
            {
                _error = Loc.T("menu.resend.disabled");
                return;
            }

            // 直接使用反射调用底层 SendPacket 委托
            // SendPacket 的签名: bool SendPacket(NetworkModuleProxy* module, byte* packet, uint a3, uint a4)
            var sendPacketField = typeof(NetRe).GetField("SendPacket", BindingFlags.NonPublic | BindingFlags.Static);
            if (sendPacketField == null)
            {
                Plugin.Log.Error("SendPacket delegate not found.");
                _error = Loc.F("resend.error.send", "SendPacket delegate not found");
                return;
            }

            var sendPacketDelegate = sendPacketField.GetValue(null);
            if (sendPacketDelegate == null)
            {
                Plugin.Log.Error("SendPacket delegate not initialized.");
                _error = Loc.F("resend.error.send", "SendPacket delegate not initialized");
                return;
            }

            // 获取 NetworkModuleProxy
            var frameworkInstance = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework.Instance();
            if (frameworkInstance == null || frameworkInstance->NetworkModuleProxy == null)
            {
                Plugin.Log.Error("NetworkModuleProxy not initialized.");
                _error = Loc.F("resend.error.send", "NetworkModuleProxy not initialized");
                return;
            }

            var networkModule = frameworkInstance->NetworkModuleProxy;

            // 准备要发送的数据
            // EditableData 包含完整的包（包括包头0x20字节），直接使用
            fixed (byte* packetPtr = EditableData)
            {
                // 调用 SendPacket
                var invokeMethod = sendPacketDelegate.GetType().GetMethod("Invoke");
                if (invokeMethod != null)
                {
                    var parameters = new object[] { (IntPtr)networkModule, (IntPtr)packetPtr, (uint)0, (uint)0x114514 };
                    var result = invokeMethod.Invoke(sendPacketDelegate, parameters);

                    Plugin.Log.Info($"Resent packet: {OriginalPacket.OpcodeName} (0x{OriginalPacket.Opcode:X4})");

                    // 关闭窗口
                    IsOpen = false;
                }
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Error($"Resend failed: {ex.Message}\n{ex.StackTrace}");
            _error = Loc.F("resend.error.send", ex.InnerException?.Message ?? ex.Message);
        }
    }

    private object ReadFieldValue(Type type, byte[] data, int offset)
    {
        if (offset >= data.Length)
            throw new IndexOutOfRangeException(Loc.T("resend.error.range"));

        var method = typeof(MainWindow.StructConverter)
            .GetMethod(nameof(MainWindow.StructConverter.FromBytesGeneric), BindingFlags.Static | BindingFlags.Public)
            ?.MakeGenericMethod(type);

        return method?.Invoke(null, new object[] { data, offset }) ?? throw new InvalidOperationException(Loc.T("resend.error.read"));
    }

    private unsafe Vector3 ReadWebPosFromData(byte[] data, int offset)
    {
        if (offset + 5 >= data.Length)
            return Vector3.Zero;

        fixed (byte* ptr = data)
        {
            ushort x = *(ushort*)(ptr + offset);
            ushort y = *(ushort*)(ptr + offset + 2);
            ushort z = *(ushort*)(ptr + offset + 4);

            var webCoords = new[] { x, y, z };
            return CoordinateConverter.CreatePosFromWebCoords(webCoords);
        }
    }

    private unsafe void WriteWebPosToData(byte[] data, int offset, Vector3 pos)
    {
        if (offset + 5 >= data.Length)
            throw new IndexOutOfRangeException(Loc.T("resend.error.range"));

        fixed (byte* ptr = &data[offset])
        {
            // 将 Vector3 坐标转换为 Web 坐标系的 ushort 值
            ushort x = (ushort)Math.Round(pos.X * 1000f);
            ushort y = (ushort)Math.Round(pos.Y * 1000f);
            ushort z = (ushort)Math.Round(pos.Z * 1000f);

            *(ushort*)ptr = x;
            *(ushort*)(ptr + 2) = y;
            *(ushort*)(ptr + 4) = z;
        }
    }

    private unsafe void WriteFieldValue(Type type, byte[] data, int offset, object value)
    {
        if (offset >= data.Length)
            throw new IndexOutOfRangeException(Loc.T("resend.error.range"));

        fixed (byte* ptr = &data[offset])
        {
            if (type == typeof(byte))
                *ptr = (byte)value;
            else if (type == typeof(ushort))
                *(ushort*)ptr = (ushort)value;
            else if (type == typeof(uint))
                *(uint*)ptr = (uint)value;
            else if (type == typeof(ulong))
                *(ulong*)ptr = (ulong)value;
            else if (type == typeof(short))
                *(short*)ptr = (short)value;
            else if (type == typeof(int))
                *(int*)ptr = (int)value;
            else if (type == typeof(long))
                *(long*)ptr = (long)value;
            else if (type == typeof(float))
                *(float*)ptr = (float)value;
            else if (type == typeof(double))
                *(double*)ptr = (double)value;
            else if (type == typeof(Vector3))
            {
                var vec3 = (Vector3)value;
                *(float*)ptr = vec3.X;
                *(float*)(ptr + 4) = vec3.Y;
                *(float*)(ptr + 8) = vec3.Z;
            }
            else if (type == typeof(Vector2))
            {
                var vec2 = (Vector2)value;
                *(float*)ptr = vec2.X;
                *(float*)(ptr + 4) = vec2.Y;
            }
            else if (type == typeof(Vector4))
            {
                var vec4 = (Vector4)value;
                *(float*)ptr = vec4.X;
                *(float*)(ptr + 4) = vec4.Y;
                *(float*)(ptr + 8) = vec4.Z;
                *(float*)(ptr + 12) = vec4.W;
            }
            else if (type.IsEnum)
            {
                var underlyingType = Enum.GetUnderlyingType(type);
                var converted = Convert.ChangeType(value, underlyingType);
                WriteFieldValue(underlyingType, data, offset, converted);
            }
            else
                throw new NotSupportedException(Loc.F("resend.error.type", type.Name));
        }
    }
}
