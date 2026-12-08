using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace FFXIVNetworkPacketAnalysisTool.Utils;

internal static unsafe class ChannelPacketCapture
{
    // CN 7.56h1/7.57/7.58 and global 7.51h2: dequeue returns AL, send queue is void.
    internal delegate byte ReceiveDelegate(nint channel, nint descriptor);
    internal delegate void SendDelegate(nint queue, nint node, byte priority);

    internal readonly record struct Addresses(nint Receive, nint Send, nint Decoder);
    internal readonly record struct IpcPacket(nint Data, int Length, ushort Opcode, uint SourceId, uint TargetId);

    private const string ChatReceive = "48 89 5C 24 10 57 48 83 EC 20 48 83 B9 88 00 00 00 00 48 8B FA 48 8B D9";
    private const string LobbyReceive = "40 53 48 83 EC 20 48 83 B9 88 00 00 00 00 48 8B DA 4C 8B C9 76";
    // Resolve these calls to the shared per-channel queue, including internal login sends.
    private const string ChatSend = "E8 ?? ?? ?? ?? 48 8D 4C 24 ?? C7 83 10 01 00 00 02 00 00 00 E8";
    private const string LobbySend = "E8 ?? ?? ?? ?? C7 06 0D 00 00 00 B3 01 EB 02 32 DB";

    internal static uint GetMaxIpcLength(PacketChannel channel) => channel switch
    {
        PacketChannel.Zone => 0x3BD8,
        PacketChannel.Chat => 0x458,
        PacketChannel.Lobby => 0xA98,
        _ => throw new ArgumentOutOfRangeException(nameof(channel))
    };

    /// <param name="textBase">游戏进程里 .text 的真实地址（Hook 要装在这里）。</param>
    /// <param name="textSize">.text 的大小。</param>
    /// <param name="channel">要解析的通道。</param>
    /// <param name="scanBase">
    /// 用来做特征匹配的 .text 副本地址（Dalamud 启动时保存的原始字节），0 表示直接扫描进程内存。
    /// ChatReceive / LobbyReceive 匹配的是函数入口，而入口一旦被 Hook 就会被改写成 jmp，
    /// 并且 Hook 释放后这个 jmp 仍然保留；所以不重启游戏重新加载插件时，直接扫描进程内存会找不到特征。
    /// </param>
    internal static Addresses Resolve(nint textBase, int textSize, PacketChannel channel, nint scanBase = 0)
    {
        if (textBase == 0 || textSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(textBase));
        var (receivePattern, sendPattern) = channel switch
        {
            PacketChannel.Chat => (ChatReceive, ChatSend),
            PacketChannel.Lobby => (LobbyReceive, LobbySend),
            _ => throw new ArgumentOutOfRangeException(nameof(channel))
        };
        var text = new ReadOnlySpan<byte>((void*)(scanBase != 0 ? scanBase : textBase), textSize);
        var receive = textBase + FindUnique(text, receivePattern);
        var call = FindUnique(text, sendPattern);
        var send = checked(textBase + call + 5 + BinaryPrimitives.ReadInt32LittleEndian(text.Slice(call + 1, 4)));
        ValidateEntry(receive, textBase, textSize);
        ValidateEntry(send, textBase, textSize);
        return new Addresses(receive, send, ZoneBundleDecoder.ResolveTarget(textBase, textSize, channel));
    }

    private static int FindUnique(ReadOnlySpan<byte> text, string signature)
    {
        var tokens = signature.Split(' ');
        var pattern = new byte?[tokens.Length];
        var prefixLength = 0;
        for (var i = 0; i < tokens.Length; i++)
        {
            pattern[i] = tokens[i].Contains('?') ? null : Convert.ToByte(tokens[i], 16);
            if (i == prefixLength && pattern[i].HasValue)
                prefixLength++;
        }
        var prefix = new byte[prefixLength];
        for (var i = 0; i < prefix.Length; i++)
            prefix[i] = pattern[i]!.Value;

        var match = -1;
        for (var offset = 0; offset <= text.Length - pattern.Length; offset++)
        {
            var next = text[offset..].IndexOf(prefix);
            if (next < 0)
                break;
            offset += next;
            if (offset > text.Length - pattern.Length)
                break;
            var matches = true;
            for (var i = prefixLength; i < pattern.Length; i++)
            {
                if (pattern[i] is byte value && text[offset + i] != value)
                {
                    matches = false;
                    break;
                }
            }
            if (!matches)
                continue;
            if (match >= 0)
                throw new InvalidOperationException($"Ambiguous channel capture signature: {signature}");
            match = offset;
        }
        return match >= 0 ? match : throw new InvalidOperationException($"Missing channel capture signature: {signature}");
    }

    private static void ValidateEntry(nint target, nint textBase, int textSize)
    {
        if (target < textBase || target >= checked(textBase + textSize))
            throw new InvalidOperationException("Channel hook target is outside .text.");
        var entry = RtlLookupFunctionEntry((ulong)target, out var imageBase, 0);
        if (entry == 0 || imageBase + (uint)Marshal.ReadInt32(entry) != (ulong)target)
            throw new InvalidOperationException("Channel hook target is not a function entry.");
    }

    // Nodes contain a complete 16-byte IPC header, in both directions. Lobby data is
    // read after receive decryption, or before send encryption inside bundle assembly.
    internal static bool TryReadNode(nint node, PacketChannel channel, out IpcPacket packet)
    {
        packet = default;
        if (node == 0)
            return false;
        var length = unchecked((ulong)Marshal.ReadInt64(node, 0x30));
        var data = Marshal.ReadIntPtr(node, 0x38);
        if (data == 0 || length < 0x10 || length > GetMaxIpcLength(channel))
            return false;
        packet = new IpcPacket(data, (int)length, (ushort)Marshal.ReadInt16(data, 2),
            (uint)Marshal.ReadInt32(node, 0x20), (uint)Marshal.ReadInt32(node, 0x24));
        return true;
    }

    [DllImport("ntdll.dll")]
    private static extern nint RtlLookupFunctionEntry(ulong controlPc, out ulong imageBase, nint historyTable);
}
