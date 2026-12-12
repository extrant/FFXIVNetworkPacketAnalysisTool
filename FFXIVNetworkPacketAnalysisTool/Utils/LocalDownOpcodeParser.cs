using System;
using System.Collections.Generic;

namespace FFXIVNetworkPacketAnalysisTool.Utils;

public sealed unsafe class LocalDownOpcodeParser
{
    private static readonly CompSig DispatchSwitchSignature = new("49 8B 40 10 4C 8B 50 38 41 0F B7 42 02 83 C0 ?? 3D ?? ?? ?? ?? 0F 87 ?? ?? ?? ?? 4C 8D 1D ?? ?? ?? ?? 48 98 45 8B 8C 83 ?? ?? ?? ??");

    // Prefix of each switch-case body: mov rax,[rcx]; lea r9,[r10+10h]; jmp [rax+vfoff]
    private static readonly byte[] CaseBodyPrefix = [0x48, 0x8B, 0x01, 0x4D, 0x8D, 0x4A, 0x10, 0x48, 0xFF];

    private readonly List<int> _opcodeToId = [];
    private readonly List<int> _idToOpcode = [];

    private static readonly Dictionary<string, string> PacketNameAliases = new(StringComparer.Ordinal)
    {
        ["ActionEffect1"] = "DOWN_Effect",
        ["ActionEffect8"] = "DOWN_AoeEffect8",
        ["ActionEffect16"] = "DOWN_AoeEffect16",
        ["ActionEffect24"] = "DOWN_AoeEffect24",
        ["ActionEffect32"] = "DOWN_AoeEffect32",
        ["UpdateHpMpTp"] = "DOWN_UpdateHpMpGp",
        ["SpawnPlayer"] = "DOWN_PlayerSpawn",
        ["SpawnNPC"] = "DOWN_NpcSpawn",
        ["SpawnBoss"] = "DOWN_NpcSpawn2",
        ["DespawnCharacter"] = "DOWN_ActorDelete",
        ["SpawnObject"] = "DOWN_ObjectSpawn",
        ["UpdateParty"] = "DOWN_PartyUpdate",
        ["MapEffect1"] = "DOWN_MapEffect",
        ["EventStart"] = "DOWN_EventStart",
        ["EventFinish"] = "DOWN_EventFinish",
        ["NpcYell"] = "DOWN_NpcYell",
        ["ActorGauge"] = "DOWN_ActorGauge"
    };

    public bool TryPopulate(Dictionary<int, string> destination, out int mappedCount, out string message)
    {
        mappedCount = 0;
        message = string.Empty;

        try
        {
            var functionAddress = (byte*)DispatchSwitchSignature.ScanText();
            if (functionAddress == null || functionAddress == (byte*)nint.Zero)
            {
                message = "Could not find down opcode dispatch signature.";
                return false;
            }

            BuildMappings(functionAddress);
            if (_idToOpcode.Count == 0)
            {
                message = "Local parser produced no down opcode mappings.";
                return false;
            }

            for (var packetId = 0; packetId < _idToOpcode.Count; ++packetId)
            {
                var opcode = _idToOpcode[packetId];
                if (opcode < 0)
                {
                    continue;
                }

                destination[opcode] = ResolvePacketName(packetId, opcode);
                mappedCount++;
            }

            message = $"Local parsing succeeded. Mapped {mappedCount} down opcodes.";
            return mappedCount > 0;
        }
        catch (Exception ex)
        {
            message = $"Local parsing failed: {ex.Message}";
            return false;
        }
    }

    public bool TryGetPacketId(ushort opcode, out int packetId, out string message)
    {
        packetId = -1;
        message = string.Empty;

        try
        {
            var functionAddress = (byte*)DispatchSwitchSignature.ScanText();
            if (functionAddress == null || functionAddress == (byte*)nint.Zero)
            {
                message = "Could not find down opcode dispatch signature.";
                return false;
            }

            BuildMappings(functionAddress);
            if (opcode < 0 || opcode >= _opcodeToId.Count)
            {
                message = $"Opcode 0x{opcode:X4} is outside parsed down opcode range.";
                return false;
            }

            packetId = _opcodeToId[opcode];
            if (packetId < 0)
            {
                message = $"No packetId mapping found for opcode 0x{opcode:X4}.";
                return false;
            }

            message = $"Mapped opcode 0x{opcode:X4} to packetId {packetId}.";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Local packetId lookup failed: {ex.Message}";
            return false;
        }
    }

    private void BuildMappings(byte* functionAddress)
    {
        _opcodeToId.Clear();
        _idToOpcode.Clear();

        var minCase = -*(sbyte*)(functionAddress + 15);
        var jumpTableSize = *(int*)(functionAddress + 17) + 1;
        var defaultAddress = ReadRelativeAddress(functionAddress + 23);
        var imageBase = ReadRelativeAddress(functionAddress + 30);
        var jumpTable = (int*)(imageBase + *(int*)(functionAddress + 40));

        for (var i = 0; i < jumpTableSize; ++i)
        {
            var bodyAddress = imageBase + jumpTable[i];
            if (bodyAddress == defaultAddress)
            {
                continue;
            }

            var opcode = minCase + i;
            var packetId = ReadPacketIdFromCaseBody(bodyAddress);
            if (packetId < 0)
            {
                continue;
            }

            AddMapping(opcode, packetId);
        }
    }

    private static byte* ReadRelativeAddress(byte* address)
    {
        return address + 4 + *(int*)address;
    }

    private static int ReadPacketIdFromCaseBody(byte* bodyAddress)
    {
        var prefixLength = CaseBodyPrefix.Length;
        for (var i = 0; i < prefixLength; ++i)
        {
            if (bodyAddress[i] != CaseBodyPrefix[i])
            {
                return -1;
            }
        }

        var vtableOffset = bodyAddress[prefixLength] switch
        {
            0x60 => *(bodyAddress + prefixLength + 1),
            0xA0 => *(int*)(bodyAddress + prefixLength + 1),
            _ => -1
        };

        if (vtableOffset < 0x10 || (vtableOffset & 0x7) != 0)
        {
            return -1;
        }

        return (vtableOffset >> 3) - 2;
    }

    private void AddMapping(int opcode, int packetId)
    {
        if (!TryAddEntry(_opcodeToId, opcode, packetId))
        {
            Plugin.Log.Warning($"[LocalOpcode] Duplicate opcode mapping: opcode={opcode}, old={_opcodeToId[opcode]}, new={packetId}");
        }

        if (!TryAddEntry(_idToOpcode, packetId, opcode))
        {
            Plugin.Log.Warning($"[LocalOpcode] Duplicate packetId mapping: id={packetId}, old={_idToOpcode[packetId]}, new={opcode}");
        }
    }

    private static bool TryAddEntry(List<int> list, int index, int value)
    {
        if (index < 0)
        {
            return false;
        }

        while (list.Count <= index)
        {
            list.Add(-1);
        }

        if (list[index] != -1)
        {
            return false;
        }

        list[index] = value;
        return true;
    }

    private static string ResolvePacketName(int packetId, int opcode)
    {
        if (!Enum.IsDefined(typeof(LocalServerPacketID), packetId))
        {
            return $"DOWN_ID_{packetId}_OP_{opcode}";
        }

        var enumName = Enum.GetName(typeof(LocalServerPacketID), packetId);
        if (string.IsNullOrEmpty(enumName))
        {
            return $"DOWN_ID_{packetId}_OP_{opcode}";
        }

        if (PacketNameAliases.TryGetValue(enumName, out var alias))
        {
            return alias;
        }

        return $"DOWN_{enumName}";
    }
}

/// <summary>
/// Index of a down packet handler in the client's zone dispatch vtable (packet id), keyed by name.
/// 111 members were re-checked against CN client 2026.11.25.0000.0000: the packet id is read from the
/// client's dispatch jump table for the opcode that a table of that exact version gives the name
/// (Yarukon/FFXIVNetworkOpcodes CN_2026.11.25, or Kawari opcodes.yml when that one has no entry).
/// The other members come from an older client and are not verified for this version; members whose
/// old value now belongs to a verified packet, or that the CN 2026.11.25 online table names differently,
/// are commented out.
/// </summary>
internal enum LocalServerPacketID
{
    Ping = 2,
    Init = 3,
    Logout = 8,
    CFCancel = 11,
    // CFDutyInfo = 13, // stale: packet id 13 is QueueInfoState in CN 2026.11.25 (online table)
    CFNotify = 14,
    CFPreferredRole = 18,
    CrossWorldLinkshellList = 81,
    FellowshipList = 89,
    Playtime = 119,
    CFRegistered = 112,
    Chat = 115,
    RSVData = 128,
    RSFData = 129,
    // SocialMessage = 130, // stale: packet id 130 is RSV in CN 2026.11.25 (online table)
    // SocialMessage2 = 131, // stale: packet id 131 is RSF in CN 2026.11.25 (online table)
    SocialList = 136,
    SocialRequestResponse = 134,
    ExamineSearchInfo = 138,
    UpdateSearchInfo = 139,
    InitSearchInfo = 137,
    // ExamineSearchComment = 138, // stale: packet id 138 is ExamineSearchInfo in CN 2026.11.25
    // ServerNoticeShort = 141, // stale: packet id 141 is ExamineCharacterComments in CN 2026.11.25 (online table)
    ServerNotice = 142,
    SetOnlineStatus = 146,
    LogMessage = 144,
    Countdown = 151,
    CountdownCancel = 152,
    PartyMessage = 154,
    PlayerAddedToBlacklist = 156,
    PlayerRemovedFromBlacklist = 157,
    BlackList = 161,
    LinkshellList = 164,
    MailDeleteRequest = 165,
    MarketBoardItemListingCount = 173,
    MarketBoardItemListing = 174,
    // PlayerRetainerInfo = 174, // stale: packet id 174 is MarketBoardItemListing in CN 2026.11.25
    MarketBoardPurchase = 176,
    // MarketBoardSale = 176, // stale: packet id 176 is MarketBoardPurchase in CN 2026.11.25
    MarketBoardItemListingHistory = 178,
    // RetainerSaleHistory = 178, // stale: packet id 178 is MarketBoardItemListingHistory in CN 2026.11.25
    RetainerState = 179,
    MarketBoardSearchResult = 181,
    FreeCompanyInfo = 182,
    ExamineFreeCompanyInfo = 184,
    FreeCompanyDialog = 186,
    StatusEffectList = 212,
    // StatusEffectListEureka = 212, // stale: packet id 212 is StatusEffectList in CN 2026.11.25
    // StatusEffectListBozja = 213, // stale: packet id 213 is EurekaStatusEffectList in CN 2026.11.25 (online table)
    StatusEffectListForay3 = 215,
    // StatusEffectListDouble = 215, // stale: packet id 215 is StatusEffectListForay3 in CN 2026.11.25
    EffectResult1 = 217,
    EffectResult4 = 219,
    EffectResult8 = 220,
    EffectResult16 = 221,
    EffectResultBasic1 = 222,
    EffectResultBasic4 = 224,
    EffectResultBasic8 = 225,
    EffectResultBasic16 = 226,
    EffectResultBasic32 = 227,
    EffectResultBasic64 = 228,
    ActorControl = 229,
    ActorControlSelf = 230,
    ActorControlTarget = 231,
    UpdateHpMpTp = 232,
    ActionEffect1 = 233,
    ActionEffect8 = 236,
    ActionEffect16 = 237,
    ActionEffect24 = 238,
    ActionEffect32 = 239,
    // StatusEffectListPlayer = 241, // stale: packet id 241 is UnknownEffect16 in CN 2026.11.25 (online table)
    StatusEffectListPlayerDouble = 243,
    UpdateRecastTimes = 245,
    // UpdateDutyRecastTimes = 245, // stale: packet id 245 is UpdateRecastTimes in CN 2026.11.25
    UpdateDutyRecastTimes5 = 246,
    UpdateAllianceNormal = 247,
    // UpdateAllianceSmall = 248, // stale: packet id 248 is UpdateAlliance in CN 2026.11.25 (online table)
    // UpdatePartyMemberPositions = 249, // stale: packet id 249 is UpdateSpAlliance in CN 2026.11.25 (online table)
    // UpdateAllianceNormalMemberPositions = 250, // stale: packet id 250 is PartyPos in CN 2026.11.25 (online table)
    // UpdateAllianceSmallMemberPositions = 251, // stale: packet id 251 is AlliancePos in CN 2026.11.25 (online table)
    GCAffiliation = 254,
    SpawnPlayer = 273,
    SpawnNPC = 274,
    SpawnBoss = 275,
    // DespawnCharacter = 275, // stale: packet id 275 is SpawnBoss in CN 2026.11.25
    ActorMove = 277,
    Transfer = 279,
    ActorSetPos = 280,
    ActorCast = 283,
    // PlayerUpdateLook = 283, // stale: packet id 283 is ActorCast in CN 2026.11.25
    UpdateParty = 285,
    InitZone = 286,
    // ApplyIDScramble = 286, // stale: packet id 286 is InitZone in CN 2026.11.25
    UpdateHate = 288,
    UpdateHater = 289,
    SpawnObject = 290,
    // DespawnObject = 290, // stale: packet id 290 is SpawnObject in CN 2026.11.25
    UpdateClassInfo = 292,
    // UpdateClassInfoEureka = 292, // stale: packet id 292 is UpdateClassInfo in CN 2026.11.25
    UpdateClassInfoBozja = 293,
    UpdateClassInfoForay3 = 294,
    PlayerSetup = 296,
    PlayerStats = 297,
    FirstAttack = 298,
    // PlayerStateFlags = 298, // stale: packet id 298 is FirstAttack in CN 2026.11.25
    PlayerClassInfo = 299,
    PlayerBlueMageActions = 300,
    ModelEquip = 302,
    Examine = 303,
    CharaNameReq = 305,
    RetainerSummary = 309,
    RetainerInformation = 310,
    ItemMarketBoardSummary = 311,
    ItemMarketBoardInfo = 312,
    ItemInfo = 314,
    ContainerInfo = 316,
    InventoryTransactionFinish = 317,
    InventoryTransaction = 318,
    CurrencyCrystalInfo = 319,
    InventoryActionAck = 321,
    UpdateInventorySlot = 322,
    OpenTreasure = 324,
    LootMessage = 326,
    CreateTreasure = 331,
    TreasureFadeOut = 332,
    // HuntingLogEntry = 332, // stale: packet id 332 is TreasureFadeOut in CN 2026.11.25
    EventPlay = 335,
    EventPlay4 = 336,
    EventPlay8 = 337,
    EventPlay16 = 338,
    EventPlay32 = 339,
    EventPlay64 = 340,
    EventPlay128 = 341,
    EventPlay255 = 342,
    EventStart = 344,
    EventFinish = 345,
    EventContinue = 355,
    ResultDialog = 357,
    DesynthResult = 358,
    QuestActiveList = 364,
    // QuestUpdate = 364, // stale: packet id 364 is QuestActiveList in CN 2026.11.25
    QuestCompleteList = 366,
    // QuestFinish = 366, // stale: packet id 366 is QuestCompleteList in CN 2026.11.25
    MSQTrackerComplete = 369,
    QuestTracker = 387,
    Mount = 410,
    DirectorVars = 412,
    ContentDirectorSync = 375,
    ServerRequestCallbackResponse1 = 383,
    ServerRequestCallbackResponse2 = 384,
    ServerRequestCallbackResponse3 = 385,
    MapEffect1 = 415,
    MapEffect2 = 408,
    MapEffect3 = 409,
    MapEffect4 = 416,
    MapEffect5 = 411,
    // MapEffect6 = 412, // stale: packet id 412 is DirectorVars in CN 2026.11.25
    // SystemLogMessage1 = 415, // stale: packet id 415 is MapEffect1 in CN 2026.11.25
    // SystemLogMessage2 = 416, // stale: packet id 416 is MapEffect4 in CN 2026.11.25
    // SystemLogMessage4 = 417, // stale: packet id 417 is MapEffect8 in CN 2026.11.25 (online table)
    // SystemLogMessage8 = 418, // stale: packet id 418 is MapEffect12 in CN 2026.11.25 (online table)
    SystemLogMessage16 = 419,
    BattleTalk2 = 427,
    BattleTalk4 = 428,
    BattleTalk8 = 429,
    // MapUpdate = 425, // stale: packet id 425 is SystemLogMessage144 in CN 2026.11.25 (online table)
    MapUpdate4 = 426,
    // MapUpdate8 = 427, // stale: packet id 427 is BattleTalk2 in CN 2026.11.25
    // MapUpdate16 = 428, // stale: packet id 428 is BattleTalk4 in CN 2026.11.25
    // MapUpdate32 = 429, // stale: packet id 429 is BattleTalk8 in CN 2026.11.25
    MapUpdate64 = 430,
    MapUpdate128 = 431,
    BalloonTalk2 = 439,
    BalloonTalk4 = 440,
    BalloonTalk8 = 441,
    WeatherChange = 443,
    PlayerTitleList = 438,
    // Discovery = 439, // stale: packet id 439 is BalloonTalk2 in CN 2026.11.25
    // EorzeaTimeOffset = 441, // stale: packet id 441 is BalloonTalk8 in CN 2026.11.25
    EquipDisplayFlags = 460,
    NpcYell = 461,
    FateInfo = 466,
    CompletedAchievements = 465,
    LandSetInitialize = 474,
    LandUpdate = 475,
    YardObjectSpawn = 476,
    HousingIndoorInitialize = 477,
    LandAvailability = 478,
    LandPriceUpdate = 480,
    LandInfoSign = 481,
    LandRename = 482,
    HousingEstateGreeting = 492,
    HousingUpdateLandFlagsSlot = 484,
    HousingLandFlags = 485,
    HousingShowEstateGuestAccess = 486,
    HousingObjectInitialize = 488,
    HousingInternalObjectSpawn = 489,
    HousingWardInfo = 491,
    // HousingObjectMove = 492, // stale: packet id 492 is HousingEstateGreeting in CN 2026.11.25
    HousingObjectDye = 493,
    SharedEstateSettingsResponse = 505,
    DailyQuests = 530,
    DailyQuestRepeatFlags = 532,
    LandUpdateHouseName = 521,
    // AirshipTimers = 532, // stale: packet id 532 is DailyQuestRepeatFlags in CN 2026.11.25
    PlaceMarker = 548,
    WaymarkPreset = 541,
    Waymark = 542,
    UnMount = 551,
    // CeremonySetActorAppearance = 548, // stale: packet id 548 is PlaceMarker in CN 2026.11.25
    AirshipStatusList = 560,
    AirshipStatus = 561,
    AirshipExplorationResult = 562,
    SubmarineStatusList = 563,
    SubmarineProgressionStatus = 564,
    SubmarineExplorationResult = 565,
    // SubmarineTimers = 561, // stale: packet id 561 is AirshipStatus in CN 2026.11.25
    DeepDungeonMap = 575,
    DeepDungeonItems = 570,
    DeepDungeonParty = 578,
    DeepDungeonChests = 579,
    PrepareZoning = 598,
    ActorGauge = 599,
    CharaVisualEffect = 600,
    LandSetMap = 601,
    Fall = 602,
    PlayMotionSync = 644,
    PlayActionTimelineSync = 647,
    CEDirector = 663,
    IslandWorkshopDemandResearch = 672,
    IslandWorkshopSupplyDemand = 679,
    IslandWorkshopFavors = 691,
}
