using System.Runtime.InteropServices;

namespace FFXIVLatencyProbe.PacketStructures;

[StructLayout(LayoutKind.Explicit, Size = 0x1C, Pack = 1)]
internal struct UpPingReq
{
    [FieldOffset(0x00)] public uint TimeMs;
    [FieldOffset(0x04)] public uint PingMs;
    [FieldOffset(0x08)] public uint Unknown08;
    [FieldOffset(0x0C)] public float X;
    [FieldOffset(0x10)] public float Y;
    [FieldOffset(0x14)] public float Z;
    [FieldOffset(0x18)] public float Rotation;
}

/// <summary>Internal packet accepted by NetworkModuleProxy.SendPacket.</summary>
[StructLayout(LayoutKind.Explicit, Size = 0x3C, Pack = 1)]
internal struct OutboundPingPacket
{
    [FieldOffset(0x00)] public ushort Opcode;
    [FieldOffset(0x08)] public uint PayloadLength;
    [FieldOffset(0x20)] public UpPingReq Payload;
}
