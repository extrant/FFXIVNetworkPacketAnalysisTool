using System.Collections.Generic;

namespace FFXIVNetworkPacketAnalysisTool.Utils;

internal static class ChannelOpcodeMap
{
    // Kawari/resources/data/opcodes.yml (2026.11.03).
    private static readonly Dictionary<(PacketChannel Channel, PacketDirection Direction, ushort Opcode), string> Names = new()
    {
        [(PacketChannel.Lobby, PacketDirection.Receive, 0x0002)] = "DOWN_Lobby_NackReply",
        [(PacketChannel.Lobby, PacketDirection.Receive, 0x000C)] = "DOWN_Lobby_LoginReply",
        [(PacketChannel.Lobby, PacketDirection.Receive, 0x000D)] = "DOWN_Lobby_ServiceLoginReply",
        [(PacketChannel.Lobby, PacketDirection.Receive, 0x000E)] = "DOWN_Lobby_CharaMakeReply",
        [(PacketChannel.Lobby, PacketDirection.Receive, 0x000F)] = "DOWN_Lobby_GameLoginReply",
        [(PacketChannel.Lobby, PacketDirection.Receive, 0x0015)] = "DOWN_Lobby_DistWorldInfo",
        [(PacketChannel.Lobby, PacketDirection.Receive, 0x0017)] = "DOWN_Lobby_DistRetainerInfo",
        [(PacketChannel.Lobby, PacketDirection.Receive, 0x0016)] = "DOWN_Lobby_XiCharacterInfo",
        [(PacketChannel.Lobby, PacketDirection.Send, 0x0003)] = "UP_Lobby_ServiceLogin",
        [(PacketChannel.Lobby, PacketDirection.Send, 0x0004)] = "UP_Lobby_GameLogin",
        [(PacketChannel.Lobby, PacketDirection.Send, 0x0005)] = "UP_Lobby_LoginEx",
        [(PacketChannel.Lobby, PacketDirection.Send, 0x0006)] = "UP_Lobby_ShandaLogin",
        [(PacketChannel.Lobby, PacketDirection.Send, 0x000B)] = "UP_Lobby_CharaMake",
        [(PacketChannel.Chat, PacketDirection.Receive, 0x0002)] = "DOWN_Chat_LoginReply",
        [(PacketChannel.Chat, PacketDirection.Receive, 0x0064)] = "DOWN_Chat_TellMessage",
        [(PacketChannel.Chat, PacketDirection.Receive, 0x0065)] = "DOWN_Chat_PartyMessage",
        [(PacketChannel.Chat, PacketDirection.Receive, 0x0070)] = "DOWN_Chat_TellNotFoundError",
        [(PacketChannel.Chat, PacketDirection.Receive, 0x00C8)] = "DOWN_Chat_JoinChannelResult",
        [(PacketChannel.Chat, PacketDirection.Receive, 0x012C)] = "DOWN_Chat_FreeCompanyEvent",
        [(PacketChannel.Chat, PacketDirection.Receive, 0x0069)] = "DOWN_Chat_GetChannelListResponse",
        [(PacketChannel.Chat, PacketDirection.Receive, 0x006C)] = "DOWN_Chat_AllianceMessage",
        [(PacketChannel.Chat, PacketDirection.Receive, 0x006D)] = "DOWN_Chat_AllianceMessageEcho",
        [(PacketChannel.Chat, PacketDirection.Receive, 0x0071)] = "DOWN_Chat_CWLinkshellMessageEcho",
        [(PacketChannel.Chat, PacketDirection.Receive, 0x0072)] = "DOWN_Chat_CWLinkshellMessage",
        [(PacketChannel.Chat, PacketDirection.Send, 0x0064)] = "UP_Chat_SendTellMessage",
        [(PacketChannel.Chat, PacketDirection.Send, 0x0065)] = "UP_Chat_SendPartyMessage",
        [(PacketChannel.Chat, PacketDirection.Send, 0x0068)] = "UP_Chat_GetChannelList",
        [(PacketChannel.Chat, PacketDirection.Send, 0x006B)] = "UP_Chat_SendAllianceMessage",
        [(PacketChannel.Chat, PacketDirection.Send, 0x006D)] = "UP_Chat_SendCWLinkshellMessage",
    };

    internal static string Resolve(PacketChannel channel, PacketDirection direction, ushort opcode)
        => Names.TryGetValue((channel, direction, opcode), out var name) ? name : "Unknown";
}
