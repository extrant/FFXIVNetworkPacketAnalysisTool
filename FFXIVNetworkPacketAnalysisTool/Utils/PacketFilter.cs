using System;
using System.Collections.Generic;
using System.Globalization;
using FFXIVNetworkPacketAnalysisTool.PacketStructures;

namespace FFXIVNetworkPacketAnalysisTool.Utils;

/// <summary>
/// 一组完整的过滤条件：过滤框文本、ActorControl ID 过滤、方向 / 通道开关、仅已知。
/// 界面当前的过滤、保存的过滤方案、MCP 传入的过滤都用它表示。
/// </summary>
public sealed record PacketFilterSpec(
    string Text, string ActorControl,
    bool Send, bool Receive, bool Zone, bool Chat, bool Lobby, bool KnownOnly)
{
    public static readonly PacketFilterSpec None = new("", "", true, true, true, true, true, false);

    public const int MaxTextLength = 256;
    public const int MaxActorControlLength = 128;

    /// <summary>没有任何条件（全部显示）。</summary>
    public bool IsEmpty => Normalized() == None;

    public PacketFilterSpec Normalized() => this with
    {
        Text = Clip(Text, MaxTextLength),
        ActorControl = Clip(ActorControl, MaxActorControlLength),
    };

    private static string Clip(string? value, int max)
    {
        value = (value ?? "").Trim();
        return value.Length > max ? value[..max] : value;
    }
}

/// <summary>
/// 过滤规则本身。不依赖 Dalamud 和界面，包列表与 MCP 工具共用同一套规则，保证两边看到的结果一致。
///
/// 过滤框语法：
/// - 逗号分隔多个条件，命中任意一个「包含」条件即显示；
/// - 前缀 ! 表示排除；
/// - 前缀 = 表示精确匹配 Opcode 名称 / Opcode 编号 / 通道（否则是子串匹配）；
/// - 可匹配 Opcode 名称、Opcode 十六进制、通道名、TargetID。
/// </summary>
public sealed class PacketFilter
{
    private readonly record struct Token(bool Exclude, bool Exact, string Term);

    private readonly PacketFilterSpec spec;
    private readonly List<Token> tokens;
    private readonly bool hasInclude;
    private readonly string[] actorTokens;

    public PacketFilter(PacketFilterSpec spec)
    {
        this.spec = spec.Normalized();
        tokens = ParseTokens(this.spec.Text);
        foreach (var token in tokens)
            hasInclude |= !token.Exclude;

        actorTokens = this.spec.ActorControl.Split([',', '，'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    public PacketFilterSpec Spec => spec;

    /// <summary>把名称或编号写成精确匹配的条件，例如 =DOWN_Init。</summary>
    public static string ExactTerm(string nameOrOpcode) => "=" + nameOrOpcode;

    public bool Matches(PacketInfo p)
    {
        switch (p.Channel)
        {
            case PacketChannel.Zone when !spec.Zone:
            case PacketChannel.Chat when !spec.Chat:
            case PacketChannel.Lobby when !spec.Lobby:
                return false;
        }

        if (p.Direction == PacketDirection.Send ? !spec.Send : !spec.Receive)
            return false;

        if (spec.KnownOnly && !IsKnown(p))
            return false;

        if (actorTokens.Length > 0 && !MatchesActorControl(p))
            return false;

        return tokens.Count == 0 || MatchesTokens(p);
    }

    public static bool IsKnown(PacketInfo p) =>
        !string.IsNullOrWhiteSpace(p.OpcodeName) && p.OpcodeName != "Unknown";

    private static List<Token> ParseTokens(string text)
    {
        var result = new List<Token>();
        if (string.IsNullOrWhiteSpace(text))
            return result;

        foreach (var raw in text.Split([',', '，'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var term = raw;
            bool exclude = term.StartsWith('!') || term.StartsWith('！');
            if (exclude)
                term = term[1..].TrimStart();

            bool exact = term.StartsWith('=') || term.StartsWith('＝');
            if (exact)
                term = term[1..].TrimStart();

            if (term.Length > 0)
                result.Add(new Token(exclude, exact, term));
        }

        return result;
    }

    private bool MatchesTokens(PacketInfo packet)
    {
        bool matchedInclude = false;
        foreach (var token in tokens)
        {
            bool matches = token.Exact ? MatchesExact(packet, token.Term) : MatchesKeyword(packet, token.Term);
            if (token.Exclude)
            {
                if (matches)
                    return false;
            }
            else if (matches)
            {
                matchedInclude = true;
            }
        }

        return !hasInclude || matchedInclude;
    }

    private static bool MatchesExact(PacketInfo packet, string term)
    {
        if (packet.OpcodeName.Equals(term, StringComparison.OrdinalIgnoreCase) ||
            packet.Channel.ToString().Equals(term, StringComparison.OrdinalIgnoreCase))
            return true;

        // 精确匹配编号时必须写 0x 前缀，避免把纯数字名称当成编号。
        return term.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
               ushort.TryParse(term[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var opcode) &&
               packet.Opcode == opcode;
    }

    private static bool MatchesKeyword(PacketInfo packet, string keyword)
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

        return TryParseUInt(keyword, out var targetId) && packet.TargetID == targetId;
    }

    private bool MatchesActorControl(PacketInfo packet)
    {
        if (!IsActorControlOpcode(packet.OpcodeName) || !TryGetActorControlId(packet, out var id))
            return false;

        var enumName = Enum.GetName(typeof(ActorControlId), (ActorControlId)id);
        foreach (var token in actorTokens)
        {
            if (TryParseUShort(token, out var parsedId))
            {
                if (parsedId == id)
                    return true;

                continue;
            }

            if (!string.IsNullOrEmpty(enumName) && enumName.Contains(token, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    public static bool IsActorControlOpcode(string opcodeName) =>
        opcodeName is "ActorControl" or "ActorControlSelf" or "ActorControlTarget"
            or "DOWN_ActorControl" or "DOWN_ActorControlSelf" or "DOWN_ActorControlTarget";

    /// <summary>ActorControl 的类别 ID 是包体的头两个字节。</summary>
    public static bool TryGetActorControlId(PacketInfo packet, out ushort actorControlId)
    {
        actorControlId = 0;

        // 包头长度随方向 / 通道不同（Zone 发包 0x20，其余 IPC 包 0x10），不能写死。
        int offset = packet.PacketHeaderSize;
        if (packet.RawData == null || packet.RawData.Length < offset + sizeof(ushort))
            return false;

        actorControlId = BitConverter.ToUInt16(packet.RawData, offset);
        return true;
    }

    public static bool TryParseUInt(string keyword, out uint value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(keyword))
            return false;

        keyword = keyword.Trim();
        if (keyword.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return uint.TryParse(keyword[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);

        if (uint.TryParse(keyword, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            return true;

        return uint.TryParse(keyword, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }

    public static bool TryParseUShort(string keyword, out ushort value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(keyword))
            return false;

        keyword = keyword.Trim();
        if (keyword.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return ushort.TryParse(keyword[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);

        if (ushort.TryParse(keyword, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            return true;

        return ushort.TryParse(keyword, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }
}
