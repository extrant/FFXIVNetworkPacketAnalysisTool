using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace FFXIVNetworkPacketAnalysisTool.Utils;

internal static unsafe class ZoneBundleDecoder
{
    // The fifth argument is read at entry RSP+0x28 by the Oodle path (compression=2)
    // and selects the per-connection decoder context. It must survive both interop calls.
    internal delegate nint DecompressDelegate(
        nint state, nint scratch, uint scratchSize, nint context, ulong decoderContextId);

    // IPC pool allocation distinguishes Zone (0x3BD8), Chat (0x458), and Lobby (0xA98).
    // Each is unique in CN 7.56h1/7.57/7.58 and global 7.51h2.

    // E8 ?? ?? ?? ?? 4C 8B ?? 10 8B ?? 1C 45 8B 41 18 44 89 ?? 18
    private static readonly byte?[] DecoderCallPattern =
        [0xE8, null, null, null, null, 0x4C, 0x8B, null, 0x10, 0x8B,
         null, 0x1C, 0x45, 0x8B, 0x41, 0x18, 0x44, 0x89, null, 0x18];

    internal static nint ResolveTarget(nint textBase, int textSize, PacketChannel channel = PacketChannel.Zone)
    {
        if (textBase == 0 || textSize <= 0)
            throw new InvalidOperationException("Invalid executable .text range.");

        var text = new ReadOnlySpan<byte>((void*)textBase, textSize);
        Span<byte> anchorPattern = stackalloc byte[]
            { 0xBA, 0, 0, 0, 0, 0x48, 0x8B, 0x08, 0x4C, 0x8B, 0x49, 0x18, 0x48, 0x8B, 0xC8, 0x41, 0xFF, 0xD1 };
        BinaryPrimitives.WriteUInt32LittleEndian(anchorPattern[1..], ChannelPacketCapture.GetMaxIpcLength(channel));
        var anchorOffset = text.IndexOf(anchorPattern);
        if (anchorOffset < 0 || text[(anchorOffset + 1)..].IndexOf(anchorPattern) >= 0)
            throw new InvalidOperationException($"Expected exactly one {channel} packet pool anchor.");

        var anchor = textBase + anchorOffset;
        var entry = RtlLookupFunctionEntry((ulong)anchor, out var imageBase, 0);
        if (entry == 0)
            throw new InvalidOperationException("Zone packet pool anchor has no unwind entry.");

        var start = checked((nint)(imageBase + (uint)Marshal.ReadInt32(entry)));
        var end = checked((nint)(imageBase + (uint)Marshal.ReadInt32(entry, 4)));
        var textEnd = checked(textBase + textSize);
        if (start < textBase || end > textEnd || start > anchor || end < anchor + anchorPattern.Length)
            throw new InvalidOperationException("Zone packet parser has an invalid unwind range.");

        var body = new ReadOnlySpan<byte>((void*)start, checked((int)(end - start)));
        var target = ResolveCallTarget(body, start);
        if (target < textBase || target >= textEnd)
            throw new InvalidOperationException("Zone bundle decoder is outside executable .text.");

        var targetEntry = RtlLookupFunctionEntry((ulong)target, out var targetImageBase, 0);
        if (targetEntry == 0 || targetImageBase != imageBase ||
            targetImageBase + (uint)Marshal.ReadInt32(targetEntry) != (ulong)target)
            throw new InvalidOperationException("Zone bundle decoder target is not a function entry.");

        return target;
    }

    internal static nint ResolveCallTarget(ReadOnlySpan<byte> body, nint start)
    {
        var match = -1;
        for (var offset = 0; offset <= body.Length - DecoderCallPattern.Length; offset++)
        {
            var matches = true;
            for (var i = 0; i < DecoderCallPattern.Length; i++)
            {
                if (DecoderCallPattern[i] is byte expected && body[offset + i] != expected)
                {
                    matches = false;
                    break;
                }
            }

            if (!matches)
                continue;
            if (match >= 0)
                throw new InvalidOperationException("Ambiguous Zone bundle decoder call.");
            match = offset;
        }

        if (match < 0)
            throw new InvalidOperationException("Zone bundle decoder call was not found in the parser.");

        var displacement = BinaryPrimitives.ReadInt32LittleEndian(body.Slice(match + 1, 4));
        return checked(start + match + 5 + displacement);
    }

    internal readonly record struct ControlSegment(
        nint Payload, int Length, SegmentType Type, uint SourceId, uint TargetId);

    // Called after the decoder, before either the outlined or inlined parser advances
    // state+0x1C. Read only the current segment; walking the whole bundle would duplicate it.
    internal static bool TryReadControlSegment(nint state, out ControlSegment segment)
    {
        segment = default;
        if (state == 0)
            return false;

        var capacity = (uint)Marshal.ReadInt32(state);
        var bundle = Marshal.ReadIntPtr(state, 0x10);
        if (bundle == 0 || capacity < 0x28 || capacity > int.MaxValue)
            return false;

        // A failed decompression leaves the compression flag set. The native return
        // value is not a success flag (it can be a pointer, a size, or a zlib status).
        if (Marshal.ReadByte(bundle, 0x21) != 0)
            return false;

        var bundleLength = (uint)Marshal.ReadInt32(bundle, 0x18);
        if (bundleLength < 0x38 || bundleLength > capacity)
            return false;

        var offset = (uint)Marshal.ReadInt32(state, 0x1C);
        if (offset == 0)
            offset = 0x28;
        if (offset < 0x28 || offset > bundleLength - 0x10)
            return false;

        var header = bundle + (int)offset;
        var length = (uint)Marshal.ReadInt32(header);
        if (length <= 0x10 || length > bundleLength - offset)
            return false;

        var type = (SegmentType)(ushort)Marshal.ReadInt16(header, 0x0C);
        if (type is SegmentType.None or SegmentType.Ipc)
            return false;

        segment = new ControlSegment(
            header + 0x10, (int)length - 0x10, type,
            (uint)Marshal.ReadInt32(header, 4), (uint)Marshal.ReadInt32(header, 8));
        return true;
    }

    [DllImport("ntdll.dll")]
    private static extern nint RtlLookupFunctionEntry(ulong controlPc, out ulong imageBase, nint historyTable);
}
