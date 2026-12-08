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

internal enum LocalServerPacketID
{
    Ping = 2,
    Init = 3,
    Logout = 8,
    CFCancel = 11,
    CFDutyInfo = 13,
    CFNotify = 14,
    CFPreferredRole = 18,
    CrossWorldLinkshellList = 81,
    FellowshipList = 89,
    Playtime = 111,
    CFRegistered = 112,
    Chat = 115,
    RSVData = 128,
    RSFData = 129,
    SocialMessage = 130,
    SocialMessage2 = 131,
    SocialList = 133,
    SocialRequestResponse = 134,
    ExamineSearchInfo = 135,
    UpdateSearchInfo = 136,
    InitSearchInfo = 137,
    ExamineSearchComment = 138,
    ServerNoticeShort = 141,
    ServerNotice = 142,
    SetOnlineStatus = 143,
    LogMessage = 144,
    Countdown = 148,
    CountdownCancel = 149,
    PartyMessage = 154,
    PlayerAddedToBlacklist = 156,
    PlayerRemovedFromBlacklist = 157,
    BlackList = 158,
    LinkshellList = 164,
    MailDeleteRequest = 165,
    MarketBoardItemListingCount = 170,
    MarketBoardItemListing = 171,
    PlayerRetainerInfo = 174,
    MarketBoardPurchase = 175,
    MarketBoardSale = 176,
    MarketBoardItemListingHistory = 177,
    RetainerSaleHistory = 178,
    RetainerState = 179,
    MarketBoardSearchResult = 180,
    FreeCompanyInfo = 182,
    ExamineFreeCompanyInfo = 184,
    FreeCompanyDialog = 185,
    StatusEffectList = 211,
    StatusEffectListEureka = 212,
    StatusEffectListBozja = 213,
    StatusEffectListForay3 = 214,
    StatusEffectListDouble = 215,
    EffectResult1 = 217,
    EffectResult4 = 218,
    EffectResult8 = 219,
    EffectResult16 = 220,
    EffectResultBasic1 = 222,
    EffectResultBasic4 = 223,
    EffectResultBasic8 = 224,
    EffectResultBasic16 = 225,
    EffectResultBasic32 = 226,
    EffectResultBasic64 = 227,
    ActorControl = 228,
    ActorControlSelf = 229,
    ActorControlTarget = 230,
    UpdateHpMpTp = 231,
    ActionEffect1 = 232,
    ActionEffect8 = 235,
    ActionEffect16 = 236,
    ActionEffect24 = 237,
    ActionEffect32 = 238,
    StatusEffectListPlayer = 241,
    StatusEffectListPlayerDouble = 242,
    UpdateRecastTimes = 244,
    UpdateDutyRecastTimes = 245,
    UpdateDutyRecastTimes5 = 246,
    UpdateAllianceNormal = 247,
    UpdateAllianceSmall = 248,
    UpdatePartyMemberPositions = 249,
    UpdateAllianceNormalMemberPositions = 250,
    UpdateAllianceSmallMemberPositions = 251,
    GCAffiliation = 254,
    SpawnPlayer = 272,
    SpawnNPC = 273,
    SpawnBoss = 274,
    DespawnCharacter = 275,
    ActorMove = 276,
    Transfer = 278,
    ActorSetPos = 279,
    ActorCast = 282,
    PlayerUpdateLook = 283,
    UpdateParty = 284,
    InitZone = 285,
    ApplyIDScramble = 286,
    UpdateHate = 287,
    UpdateHater = 288,
    SpawnObject = 289,
    DespawnObject = 290,
    UpdateClassInfo = 291,
    UpdateClassInfoEureka = 292,
    UpdateClassInfoBozja = 293,
    UpdateClassInfoForay3 = 294,
    PlayerSetup = 295,
    PlayerStats = 296,
    FirstAttack = 297,
    PlayerStateFlags = 298,
    PlayerClassInfo = 299,
    PlayerBlueMageActions = 300,
    ModelEquip = 301,
    Examine = 302,
    CharaNameReq = 305,
    RetainerSummary = 309,
    RetainerInformation = 310,
    ItemMarketBoardSummary = 311,
    ItemMarketBoardInfo = 312,
    ItemInfo = 314,
    ContainerInfo = 315,
    InventoryTransactionFinish = 316,
    InventoryTransaction = 317,
    CurrencyCrystalInfo = 318,
    InventoryActionAck = 320,
    UpdateInventorySlot = 321,
    OpenTreasure = 323,
    LootMessage = 326,
    CreateTreasure = 330,
    TreasureFadeOut = 331,
    HuntingLogEntry = 332,
    EventPlay = 334,
    EventPlay4 = 335,
    EventPlay8 = 336,
    EventPlay16 = 337,
    EventPlay32 = 338,
    EventPlay64 = 339,
    EventPlay128 = 340,
    EventPlay255 = 341,
    EventStart = 343,
    EventFinish = 344,
    EventContinue = 355,
    ResultDialog = 357,
    DesynthResult = 358,
    QuestActiveList = 363,
    QuestUpdate = 364,
    QuestCompleteList = 365,
    QuestFinish = 366,
    MSQTrackerComplete = 369,
    QuestTracker = 371,
    Mount = 372,
    DirectorVars = 374,
    ContentDirectorSync = 375,
    ServerRequestCallbackResponse1 = 383,
    ServerRequestCallbackResponse2 = 384,
    ServerRequestCallbackResponse3 = 385,
    MapEffect1 = 407,
    MapEffect2 = 408,
    MapEffect3 = 409,
    MapEffect4 = 410,
    MapEffect5 = 411,
    MapEffect6 = 412,
    SystemLogMessage1 = 415,
    SystemLogMessage2 = 416,
    SystemLogMessage4 = 417,
    SystemLogMessage8 = 418,
    SystemLogMessage16 = 419,
    BattleTalk2 = 421,
    BattleTalk4 = 422,
    BattleTalk8 = 423,
    MapUpdate = 425,
    MapUpdate4 = 426,
    MapUpdate8 = 427,
    MapUpdate16 = 428,
    MapUpdate32 = 429,
    MapUpdate64 = 430,
    MapUpdate128 = 431,
    BalloonTalk2 = 433,
    BalloonTalk4 = 434,
    BalloonTalk8 = 435,
    WeatherChange = 437,
    PlayerTitleList = 438,
    Discovery = 439,
    EorzeaTimeOffset = 441,
    EquipDisplayFlags = 454,
    NpcYell = 455,
    FateInfo = 460,
    CompletedAchievements = 465,
    LandSetInitialize = 474,
    LandUpdate = 475,
    YardObjectSpawn = 476,
    HousingIndoorInitialize = 477,
    LandAvailability = 478,
    LandPriceUpdate = 480,
    LandInfoSign = 481,
    LandRename = 482,
    HousingEstateGreeting = 483,
    HousingUpdateLandFlagsSlot = 484,
    HousingLandFlags = 485,
    HousingShowEstateGuestAccess = 486,
    HousingObjectInitialize = 488,
    HousingInternalObjectSpawn = 489,
    HousingWardInfo = 491,
    HousingObjectMove = 492,
    HousingObjectDye = 493,
    SharedEstateSettingsResponse = 505,
    DailyQuests = 517,
    DailyQuestRepeatFlags = 519,
    LandUpdateHouseName = 521,
    AirshipTimers = 532,
    PlaceMarker = 540,
    WaymarkPreset = 541,
    Waymark = 542,
    UnMount = 545,
    CeremonySetActorAppearance = 548,
    AirshipStatusList = 554,
    AirshipStatus = 555,
    AirshipExplorationResult = 556,
    SubmarineStatusList = 557,
    SubmarineProgressionStatus = 558,
    SubmarineExplorationResult = 559,
    SubmarineTimers = 561,
    DeepDungeonMap = 568,
    DeepDungeonItems = 570,
    DeepDungeonParty = 571,
    DeepDungeonChests = 572,
    PrepareZoning = 591,
    ActorGauge = 592,
    CharaVisualEffect = 593,
    LandSetMap = 594,
    Fall = 595,
    PlayMotionSync = 644,
    PlayActionTimelineSync = 647,
    CEDirector = 653,
    IslandWorkshopDemandResearch = 672,
    IslandWorkshopSupplyDemand = 675,
    IslandWorkshopFavors = 691,
}
