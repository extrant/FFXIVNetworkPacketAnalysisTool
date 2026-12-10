using System;
using System.Runtime.InteropServices;

namespace FFXIVNetworkPacketAnalysisTool.Utils
{
    public enum PacketChannel
    {
        Zone = 0,
        Chat = 1,
        Lobby = 2
    }

    public enum PacketDirection
    {
        Send,    // 发包 UP
        Receive  // 收包 DOWN
    }

    public enum SegmentType
    {
        /// An invalid segment.
        None = 0x0,
        /// Used to tell the server to setup a connection.
        Setup = 0x1,
        /// Used to tell the client that the server has setup their connection and it's ready to use.
        Initialize = 0x2,
        /// Used for everything interesting, e.g. game actions. Has it's own completely separate opcodes and structure.
        Ipc = 0x3,
        /// Sent to begin keep alives and needs a KeepAliveResponse.
        KeepAliveRequest = 0x7,
        /// Sent to respond to KeepAliveRequest.
        KeepAliveResponse = 0x8,
        /// Sent to the server which gives it the required phrase and key to communicate with the client.
        SecuritySetup = 0x9,
        /// Sent to the client to initialize and confirm the encryption key.
        SecurityInitialize = 0xA
    }


    public class PacketInfo
    {
        public int PacketHeaderSize => Segment != SegmentType.Ipc ? 0
            : Direction == PacketDirection.Send && Channel == PacketChannel.Zone ? 0x20 : 0x10;

        public PacketChannel Channel { get; set; } = PacketChannel.Zone;

        /// <summary>入库时分配的递增序号（跨会话唯一），MCP 用它做游标和引用。</summary>
        public long Id { get; set; }

        public long SessionId { get; set; }
        public DateTime Timestamp { get; set; }
        public PacketDirection Direction { get; set; }
        public ushort Opcode { get; set; }
        public string OpcodeName { get; set; } = "Unknown";
        public byte[] RawData { get; set; } = [];
        public uint PacketLength { get; set; }
        public ushort Priority { get; set; } // 仅发包时使用
        public uint SourceID { get; set; }
        public uint TargetID { get; set; } // 仅收包时使用
        public SegmentType Segment { get; set; } // 仅收包时使用

        // 用于UI显示的时间字符串
        public string TimeString => Timestamp.ToString("HH:mm:ss.fff");

        // 用于UI显示的方向字符串
        public string DirectionString => Direction == PacketDirection.Send ? "SEND ↑" : "RECV ↓";

        public int PayloadLength => RawData == null ? 0 : Math.Max(0, RawData.Length - PacketHeaderSize);

        public ReadOnlySpan<byte> GetPayloadData()
        {
            if (RawData == null || RawData.Length <= PacketHeaderSize)
                return [];

            return RawData.AsSpan(PacketHeaderSize);
        }

        // 格式化的十六进制数据
        public string GetHexDump(bool includeHeader = true)
        {
            var data = includeHeader
                ? RawData.AsSpan()
                : GetPayloadData();

            if (data.Length == 0)
                return "No data";

            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < data.Length; i += 16)
            {
                // 偏移地址
                sb.AppendFormat("{0:X4}: ", i);

                // 十六进制部分
                for (int j = 0; j < 16; j++)
                {
                    if (i + j < data.Length)
                        sb.AppendFormat("{0:X2} ", data[i + j]);
                    else
                        sb.Append("   ");

                    if (j == 7) sb.Append(" ");
                }

                sb.Append(" ");

                // ASCII部分
                for (int j = 0; j < 16 && i + j < data.Length; j++)
                {
                    byte b = data[i + j];
                    sb.Append(b >= 32 && b < 127 ? (char)b : '.');
                }

                sb.AppendLine();
            }
            return sb.ToString();
        }

        // 复制原始数据的副本
        public unsafe static byte[] CloneData(byte* ptr, int length)
        {
            if (ptr == null || length <= 0)
                return Array.Empty<byte>();

            byte[] data = new byte[length];
            Marshal.Copy((IntPtr)ptr, data, 0, length);
            return data;
        }
    }
}
