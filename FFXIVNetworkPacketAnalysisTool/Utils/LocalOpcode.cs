using System;
using System.Collections.Generic;
using System.Reflection;
using Dalamud.Memory;
using Serilog;

namespace FFXIVNetworkPacketAnalysisTool.Utils;


/// <summary>
/// 在线opcode没有记录的 扫描sig加进入吧
/// </summary>
public static class LocalOpcode
{
    private const int SendDutyRequestOpcode = 0x036D;
    private const string SendDutyRequestOpcodeName = "UP_SendDutyRequest";

    // 潜水艇TP的
    [Opcode(name:"UP_DiveStart",offset:0x4)]
    private static readonly CompSig DiveStartOpcodeBaseSig =
        new("C7 44 24 ?? ?? ?? ?? ?? 48 C7 44 24 ?? ?? ?? ?? ?? E8 ?? ?? ?? ?? B0");

    /// <summary>
    /// Adds locally discovered mappings to the direction-specific opcode tables.
    /// </summary>
    public static void SetLocalOpcodes(Dictionary<int, string> upOpcodes, Dictionary<int, string> downOpcodes)
    {
        upOpcodes.TryAdd(985, "UP_SendPlaceCardPack");
        downOpcodes.TryAdd(0x024D, "DOWN_PingRsp");

        var type = typeof(LocalOpcode);
        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
        {
            if (field.FieldType != typeof(CompSig)) continue;

            var attr = field.GetCustomAttribute<OpcodeAttribute>();
            if (attr == null) continue;

            if (field.GetValue(null) is not CompSig sig) continue;

            var sanSig = SanSig(sig, attr.Offset);
            if (sanSig == 0) continue;

            var target = attr.Name.StartsWith("DOWN_", StringComparison.Ordinal)
                ? downOpcodes
                : upOpcodes;
            if (!target.ContainsKey(sanSig))
            {
                Log.Debug($"添加本地Opcode: {sanSig}, {attr.Name}");
                target.TryAdd(sanSig, attr.Name);
            }
        }

        // Manual override requested by user.
        upOpcodes[SendDutyRequestOpcode] = SendDutyRequestOpcodeName;
    }

    private static int SanSig(CompSig sig ,int offset)
    {
        var data = sig.ScanText();
        return data == nint.Zero ? 0 : MemoryHelper.Read<int>(data + offset);
    }
}
[AttributeUsage(AttributeTargets.Field)]
public class OpcodeAttribute: Attribute
{
    public string Name { get; }
    public int Offset { get; }

    public OpcodeAttribute(string name, int offset)
    {
        Name = name;
        Offset = offset;
    }
}
