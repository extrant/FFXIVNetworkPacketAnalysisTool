using System;
using System.Collections.Generic;

namespace FFXIVNetworkPacketAnalysisTool.Utils;

internal enum ClientZoneIpcType : ushort
{
    StandardControlsPivot = 0x0394,
    EnterTerritoryEvent = 0x024A,
    DeleteLetter = 0x0371,
    PartyMemberKick = 0x025D,
    CreateLocalLinkshellRequest = 0x03B2,
    SetCWLSMemberRank = 0x01BE,
    RequestPlaytime = 0x009B,
    SocialListRequest = 0x0094,
    ApplyFieldMarkerPreset = 0x02E3,
    RequestCrossworldLinkshells = 0x0232,
    UnkCall2 = 0x036E,
    TakeLetterAttachments = 0x01F0,
    SearchFellowships = 0x0383,
    RemoveFriend = 0x0202,
    CrossworldLinkshellMemberListRequest = 0x01AB,
    LeaveCrossworldLinkshell = 0x00FC,
    WorldInteraction = 0x01D3,
    InviteCharacter = 0x0101,
    Dive = 0x03A6,
    CheckCWLinkshellNameAvailability = 0x02C2,
    StrategyBoardUpdate = 0x0284,
    RewardDeliveryRequest = 0x00D9,
    ViewLetter = 0x0162,
    InviteReply2 = 0x018C,
    Disconnected = 0x02CA,
    PartyLeave = 0x0150,
    LogOut = 0x0104,
    RequestMarketBoardItems = 0x0387,
    GMCommandName = 0x01BC,
    PartyDisband = 0x0264,
    RequestCharaInfoFromContentIds = 0x02C4,
    RequestMailbox = 0x015F,
    ShareStrategyBoard = 0x0120,
    EquipGearset = 0x03CC,
    QueueRoulette = 0x0215,
    InviteCharacterToCWLS = 0x0267,
    CrossRealmListingsRequest1 = 0x007B,
    FallFromArena = 0x0226,
    Trade = 0x0178,
    SetFriendGroupIcon = 0x01EB,
    RequestAdventurerPlate = 0x00B9,
    PlaceFurniture = 0x01C4,
    CreateNewCrossworldLinkshell = 0x01EF,
    InviteReply = 0x0184,
    SearchPlayers = 0x0074,
    ReadyCheckResponse = 0x02D7,
    GMCommandName2 = 0x020C,
    RenameCrossworldLinkshell = 0x0352,
    GMCommand = 0x029B,
    WalkOutsideEvent = 0x0386,
    RealtimeStrategyBoardFinished = 0x0182,
    InitiateReadyCheck = 0x0242,
    LinkshellInviteReply = 0x03D8,
    StrategyBoardReceived = 0x0342,
    DyeInformation = 0x03DA,
    InitRequest = 0x03B8,
    PartyChangeLeader = 0x0346,
    QueueDuties = 0x00C8,
    ContentFinderAction = 0x01D8,
    RequestSearchInfo = 0x00DC,
    NewDiscovery = 0x0286,
    DisbandCrossworldLinkshell = 0x0255,
    RemoveCWLSMember = 0x0115,
    Config = 0x038D,
    RequestFellowships = 0x006A,
    ViewCrossRealmListing = 0x0219,
    SetClientLanguage = 0x0092,
    ZoneJump = 0x03AD,
    SendLetter = 0x0156,
    RequestBlacklist = 0x01D7,
    RequestOwnSearchInfo = 0x02BB,
    TranslateFurniture = 0x034A,
    FinishLoading = 0x01A9,
    StartWalkInEvent = 0x037B,
    StartTalkEvent = 0x0355,
    CrossRealmListingsRequest2 = 0x0175,
    OpenTreasure = 0x0320,
    SetFreeCompanyGreeting = 0x025C,
    EquipGearset2 = 0x02F3,
    RequestFreeCompanyShortMessage = 0x0391,
    ActionRequest = 0x0372,
    ActionRequestGroundTargeted = 0x026F,
    SendChatMessage = 0x01BB,
    ClientTrigger = 0x0235,
    ItemOperation = 0x013E,
    MarketBoardPurchaseHandler = 0x0276,
    MarketBoardRequestItemListingInfo = 0x03C7,
    EditSearchInfo = 0x0285,
    UpdatePositionHandler = 0x022B,
    UpdatePositionHandlerInstance = 0x03AA,
    PingSync = 0x0368,
    WorldTravel = 0x0068,
    StartCountdown = 0x02E5,
    SaveGlamourPlate = 0x00AB,
    SubmitAdventurerPlate = 0x01C0,
    SubmitPortraitData = 0x022D,
    SendBardPerformanceBuffer = 0x0160,
    ExamineRequestComments = 0x02E8,
    RequestFreeCompanyShortInfo = 0x0288,
    MeldMateriaRequest = 0x0289,
    RequestRecruitingPartyCount = 0x032A,
    EventAction1 = 0x0119,
    EventAction4 = 0x039C,
    EventAction8 = 0x00DD,
    EventAction16 = 0x0351,
    EventAction32 = 0x0385,
    EventAction64 = 0x035D,
    EventAction128 = 0x02F8,
    EventAction255 = 0x0277,
    EventFinish1 = 0x01A6,
    EventFinish4 = 0x02DF,
    EventFinish8 = 0x00A9,
    EventFinish16 = 0x0100,
    EventFinish32 = 0x03AC,
    EventFinish64 = 0x0190,
    EventFinish128 = 0x0326,
    EventFinish255 = 0x0222,
}

internal static class ClientZoneOpcodeMap
{
    private static readonly Dictionary<ClientZoneIpcType, string> NameOverrides = new()
    {
        [ClientZoneIpcType.UpdatePositionHandler] = "UP_UpdatePositionHandler",
        [ClientZoneIpcType.ActionRequest] = "UP_ActionSend",
        [ClientZoneIpcType.StartTalkEvent] = "UP_EventStart",
        [ClientZoneIpcType.Dive] = "UP_DiveStart",
    };

    public static void ApplyTo(Dictionary<int, string> destination)
    {
        foreach (var ipcType in Enum.GetValues<ClientZoneIpcType>())
        {
            var opcode = (ushort)ipcType;
            destination[opcode] = ResolveName(ipcType);
        }
    }

    private static string ResolveName(ClientZoneIpcType ipcType)
    {
        if (NameOverrides.TryGetValue(ipcType, out var mappedName))
        {
            return mappedName;
        }

        return $"UP_{ipcType}";
    }
}
