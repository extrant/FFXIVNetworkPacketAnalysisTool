using System.Runtime.InteropServices;

namespace FFXIVNetworkPacketAnalysisTool.PacketStructures
{
    // DOWN (收包) 结构体定义
    // 结构体名称必须与 OpcodeName 完全匹配（例如 DOWN_NpcSpawn, DOWN_ActorControl 等）

    /// <summary>
    /// Ping 响应
    /// Opcode: 0x024D
    ///
    /// 注意：这里只定义目前能够确认属于 Ping 响应本身的固定前缀。
    /// 后续数据不要直接视为 PingRsp 的固定成员。
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x10, Pack = 1)]
    public struct DOWN_PingRsp
    {
        /// <summary>
        /// PingReq.time_ms 的回显值。
        /// 用来将请求和响应进行关联。
        /// </summary>
        [FieldOffset(0x00)]
        public uint time_ms;

        /// <summary>
        /// 服务端返回的 deltaMs。
        /// 当前观察值固定为 333ms (0x14D)。
        /// 用于延迟补偿计算，并非实际 RTT。
        /// </summary>
        [FieldOffset(0x04)]
        public uint delta_ms;

        /// <summary>
        /// 当前样本均为 0。
        /// 暂时保留。
        /// </summary>
        [FieldOffset(0x08)]
        public ulong reserved_08;
    }
    /// <summary>
    /// NPC 生成包结构体
    /// 此结构体定义了 DOWN_NpcSpawn 包的数据布局
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x290)]
    public unsafe struct DOWN_NpcSpawn
    {
        [FieldOffset(0x10)] public ulong MainTarget;
        [FieldOffset(0x40)] public uint DataID;
        [FieldOffset(0x44)] public uint OwnerID;
        [FieldOffset(0x54)] public uint FlagOrState;
        [FieldOffset(0x5C)] public uint CurrentHp;
        [FieldOffset(0x60)] public uint MaxHp;
        [FieldOffset(0x72)] public float Rotation;
        [FieldOffset(0x7F)] public byte ModelScale; //不确定
        [FieldOffset(0x81)] public byte ObjectKind;
        [FieldOffset(0x82)] public byte ObjectType;
        [FieldOffset(0x85)] public byte BattalionType;
        [FieldOffset(0x86)] public byte Level;
        [FieldOffset(0x200)] public float PosX;
        [FieldOffset(0x204)] public float PosY;
        [FieldOffset(0x208)] public float PosZ;

        [FieldOffset(0x242)] public fixed byte NameBytes[32];
    }

    [StructLayout(LayoutKind.Explicit, Size = 176)]
    public unsafe struct PartyMemberPortrait
    {
        [FieldOffset(0x00)] public ulong EncryptedAccountId;
        [FieldOffset(0x08)] public ulong ContentId;

        [FieldOffset(0x10)] public byte GearVisFlags;
        [FieldOffset(0x11)] public byte ClassJob;

        [FieldOffset(0x14)] public fixed byte BannerData[52];

        [FieldOffset(0x48)] public fixed uint ItemIds[12];

        [FieldOffset(0x78)] public fixed ushort Glasses[2];

        [FieldOffset(0x7C)] public fixed byte Customize[26];

        [FieldOffset(0x96)] public fixed byte Stain0[12];
        [FieldOffset(0xA2)] public fixed byte Stain1[12];
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    public struct DOWN_CFDutyInfo
    {
        [FieldOffset(0x00)]
        public uint QueueState;

        // ContentFinderCondition index，日随为0，可能用于多重匹配时分别更新
        [FieldOffset(0x04)]
        public ushort CFCId;

        // 我目前的推断：这个是匹配组
        // Bit0 - 似乎除了PvE日随之外都为1
        // Bit1 - PvP日随在设Bit0时会同时设这个Bit，多码方程战匹配为02 00，不设Bit0
        // Bit2/8 - 似乎可以秒匹配时会设这些位（幻卡对局室/竞标赛对局室/解限）
        // 存疑，在解限时为 05 01，正常排副本时为 01 00，排 PVP 时为 03 00，排日随时为全 00 00，金碟匹配是04 00，像是什么Flag
        [FieldOffset(0x06)]
        public ushort UnknownFlags;

        // 排日随的时候显示当前职能排在第几位，非日随为0
        [FieldOffset(0x08)]
        public byte ClassJobQueue;

        // 平均等待时间，若首次为0则显示等待情报，若二次回包还是0则为30分钟或更长(若超过30分钟也会是这个提示，最大为255分钟)
        [FieldOffset(0x09)]
        public byte AvgWaitTime;

        // 2 bytes unknown skipped

        [FieldOffset(0x0C)]
        public byte QueuedTanks;

        [FieldOffset(0x0D)]
        public byte TotalNeededTanks;

        [FieldOffset(0x0E)]
        public byte QueuedHealers;

        [FieldOffset(0x0F)]
        public byte TotalNeededHealers;

        [FieldOffset(0x10)]
        public byte QueuedDPS;

        [FieldOffset(0x11)]
        public byte TotalNeededDPS;

        [FieldOffset(0x12)]
        public byte QueuedPlayers;

        [FieldOffset(0x13)]
        public byte TotalNeededPlayers;

        // 剩下4bytes可能是pad（这goofy ahh game就喜欢塞pad）
    }

    [StructLayout(LayoutKind.Explicit, Size = 184)]
    public unsafe struct DOWN_PartyMemberPortrait1
    {
        [FieldOffset(0x00)] public byte PartySlot;
        [FieldOffset(0x08)] public PartyMemberPortrait Portrait;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1, Size = 176 * 4)]
    public unsafe struct DOWN_PartyMemberPortraits4
    {
        public PartyMemberPortrait Portrait0;
        public PartyMemberPortrait Portrait1;
        public PartyMemberPortrait Portrait2;
        public PartyMemberPortrait Portrait3;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1, Size = 176 * 8)]
    public unsafe struct DOWN_PartyMemberPortraits8
    {
        public PartyMemberPortrait Portrait0;
        public PartyMemberPortrait Portrait1;
        public PartyMemberPortrait Portrait2;
        public PartyMemberPortrait Portrait3;
        public PartyMemberPortrait Portrait4;
        public PartyMemberPortrait Portrait5;
        public PartyMemberPortrait Portrait6;
        public PartyMemberPortrait Portrait7;
    }

    /// <summary>
    /// 服务器Ping回复
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x20)]
    public struct DOWN_PingSyncReply
    {
        [FieldOffset(0x00)] public uint client_system_uptime_ms;
        [FieldOffset(0x04)] public uint server_predict_ms;
        [FieldOffset(0x08)] public ulong server_qpc_tx;
    }

    [StructLayout(LayoutKind.Explicit, Size = 0x150)]
    public unsafe struct DOWN_ExamineCharacterFCInfo
    {
        [FieldOffset(0x00)]
        public ulong ContentID;

        [FieldOffset(0x20)]
        public uint ActorID; // This will not be filled when querying with ContentID

        [FieldOffset(0x24)]
        public uint FCCreateTime; // time_t 32

        [FieldOffset(0x2C)]
        public ushort FCTotalMembers;

        [FieldOffset(0x2E)]
        public ushort FCOnlineMembers;

        [FieldOffset(0x38)]
        public byte FCLevel;

        [FieldOffset(0x3A)]
        public fixed byte FCName[0x16];

        [FieldOffset(0x50)]
        public fixed byte FCShortName[0x07];

        [FieldOffset(0x57)]
        public fixed byte FCOwnerName[0x20];

        [FieldOffset(0x77)]
        public fixed byte FCComments[0xC1];

        [FieldOffset(0x138)]
        public fixed byte FCHousingName[0x18];
    }

    /// <summary>
    /// 技能效果嵌套结构体（单个效果）
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x08)]
    public struct ActionEffectEntry
    {
        [FieldOffset(0x00)] public byte Type;
        [FieldOffset(0x01)] public byte Arg0;
        [FieldOffset(0x02)] public byte Arg1;
        [FieldOffset(0x03)] public byte Arg2;
        [FieldOffset(0x04)] public byte Arg3;
        [FieldOffset(0x05)] public byte Flag;
        [FieldOffset(0x06)] public ushort Value;
    }

    /// <summary>
    /// 单目标技能效果包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x78)]
    public unsafe struct DOWN_Effect
    {
        [FieldOffset(0x00)] public uint MainTargetId;
        [FieldOffset(0x08)] public uint RealActionId;
        [FieldOffset(0x0C)] public uint ResponseId;
        [FieldOffset(0x10)] public float LockTime;
        [FieldOffset(0x14)] public uint BallistaTargetId;
        [FieldOffset(0x18)] public ushort RequestId;
        [FieldOffset(0x1A)] public ushort Facing;
        [FieldOffset(0x1C)] public ushort ActionId;
        [FieldOffset(0x1E)] public byte ActionVariant;
        [FieldOffset(0x1F)] public byte ActionKind;
        [FieldOffset(0x20)] public byte Flag;
        [FieldOffset(0x21)] public byte TargetCount;
        [FieldOffset(0x2A)] public fixed byte Effects[64]; // 8 个 ActionEffectEntry (8 * 8 = 64 bytes)
        [FieldOffset(0x70)] public ulong TargetId;

        /// <summary>
        /// 包修正：调整 RealActionId（加上基准值）
        /// Python: self.real_action_id += v
        /// </summary>
        public void ApplyPacketFix(uint baseValue)
        {
            RealActionId += baseValue;
        }
    }

    /// <summary>
    /// 8目标AOE技能效果包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x278)]
    public unsafe struct DOWN_AoeEffect8
    {
        [FieldOffset(0x00)] public uint MainTargetId;
        [FieldOffset(0x08)] public uint RealActionId;
        [FieldOffset(0x0C)] public uint ResponseId;
        [FieldOffset(0x10)] public float LockTime;
        [FieldOffset(0x14)] public uint BallistaTargetId;
        [FieldOffset(0x18)] public ushort RequestId;
        [FieldOffset(0x1A)] public ushort Facing;
        [FieldOffset(0x1C)] public ushort ActionId;
        [FieldOffset(0x1E)] public byte ActionVariant;
        [FieldOffset(0x1F)] public byte ActionKind;
        [FieldOffset(0x20)] public byte Flag;
        [FieldOffset(0x21)] public byte TargetCount;
        [FieldOffset(0x2A)] public fixed byte Effects[512]; // 8 目标 * 8 效果 * 8 字节
        [FieldOffset(0x230)] public fixed ulong TargetIds[8];
        [FieldOffset(0x270)] public fixed ushort Pos[3];

        /// <summary>
        /// 包修正：调整 RealActionId
        /// </summary>
        public void ApplyPacketFix(uint baseValue) => RealActionId += baseValue;
    }

    /// <summary>
    /// 16目标AOE技能效果包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x4B8)]
    public unsafe struct DOWN_AoeEffect16
    {
        [FieldOffset(0x00)] public uint MainTargetId;
        [FieldOffset(0x08)] public uint RealActionId;
        [FieldOffset(0x0C)] public uint ResponseId;
        [FieldOffset(0x10)] public float LockTime;
        [FieldOffset(0x14)] public uint BallistaTargetId;
        [FieldOffset(0x18)] public ushort RequestId;
        [FieldOffset(0x1A)] public ushort Facing;
        [FieldOffset(0x1C)] public ushort ActionId;
        [FieldOffset(0x1E)] public byte ActionVariant;
        [FieldOffset(0x1F)] public byte ActionKind;
        [FieldOffset(0x20)] public byte Flag;
        [FieldOffset(0x21)] public byte TargetCount;
        [FieldOffset(0x2A)] public fixed byte Effects[1024]; // 16 目标 * 8 效果 * 8 字节
        [FieldOffset(0x430)] public fixed ulong TargetIds[16];
        [FieldOffset(0x4B0)] public fixed ushort Pos[3];

        public void ApplyPacketFix(uint baseValue) => RealActionId += baseValue;
    }

    /// <summary>
    /// 24目标AOE技能效果包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x6F8)]
    public unsafe struct DOWN_AoeEffect24
    {
        [FieldOffset(0x00)] public uint MainTargetId;
        [FieldOffset(0x08)] public uint RealActionId;
        [FieldOffset(0x0C)] public uint ResponseId;
        [FieldOffset(0x10)] public float LockTime;
        [FieldOffset(0x14)] public uint BallistaTargetId;
        [FieldOffset(0x18)] public ushort RequestId;
        [FieldOffset(0x1A)] public ushort Facing;
        [FieldOffset(0x1C)] public ushort ActionId;
        [FieldOffset(0x1E)] public byte ActionVariant;
        [FieldOffset(0x1F)] public byte ActionKind;
        [FieldOffset(0x20)] public byte Flag;
        [FieldOffset(0x21)] public byte TargetCount;
        [FieldOffset(0x2A)] public fixed byte Effects[1536]; // 24 目标 * 8 效果 * 8 字节
        [FieldOffset(0x630)] public fixed ulong TargetIds[24];
        [FieldOffset(0x6F0)] public fixed ushort Pos[3];

        public void ApplyPacketFix(uint baseValue) => RealActionId += baseValue;
    }

    /// <summary>
    /// 32目标AOE技能效果包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x938)]
    public unsafe struct DOWN_AoeEffect32
    {
        [FieldOffset(0x00)] public uint MainTargetId;
        [FieldOffset(0x08)] public uint RealActionId;
        [FieldOffset(0x0C)] public uint ResponseId;
        [FieldOffset(0x10)] public float LockTime;
        [FieldOffset(0x14)] public uint BallistaTargetId;
        [FieldOffset(0x18)] public ushort RequestId;
        [FieldOffset(0x1A)] public ushort Facing;
        [FieldOffset(0x1C)] public ushort ActionId;
        [FieldOffset(0x1E)] public byte ActionVariant;
        [FieldOffset(0x1F)] public byte ActionKind;
        [FieldOffset(0x20)] public byte Flag;
        [FieldOffset(0x21)] public byte TargetCount;
        [FieldOffset(0x2A)] public fixed byte Effects[2048]; // 32 目标 * 8 效果 * 8 字节
        [FieldOffset(0x830)] public fixed ulong TargetIds[32];
        [FieldOffset(0x930)] public fixed ushort Pos[3];

        public void ApplyPacketFix(uint baseValue) => RealActionId += baseValue;
    }

    /// <summary>
    /// Actor施法包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x20)]
    public unsafe struct DOWN_ActorCast
    {
        [FieldOffset(0x00)] public ushort ActionId;
        [FieldOffset(0x02)] public byte ActionKind;
        [FieldOffset(0x03)] public byte DisplayDelay;
        [FieldOffset(0x04)] public uint RealActionId;
        [FieldOffset(0x08)] public float CastTime;
        [FieldOffset(0x0C)] public uint TargetId;
        [FieldOffset(0x10)] public ushort Facing;
        [FieldOffset(0x12)] public byte CanInterrupt;
        [FieldOffset(0x18)] public fixed ushort Pos[3];

        /// <summary>
        /// 包修正：调整 RealActionId
        /// Python: self.real_action_id += v
        /// </summary>
        public void ApplyPacketFix(uint baseValue) => RealActionId += baseValue;
    }

    /// <summary>
    /// Actor控制包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x18)]
    public struct DOWN_ActorControl
    {
        [FieldOffset(0x00)] public ActorControlId Id; // ActorControlId 枚举值
        [FieldOffset(0x04)] public uint Arg0;
        [FieldOffset(0x08)] public uint Arg1;
        [FieldOffset(0x0C)] public uint Arg2;
        [FieldOffset(0x10)] public uint Arg3;
        [FieldOffset(0x14)] public uint Arg4;

        /// <summary>
        /// 包修正：根据控制类型调整参数值
        /// 用于修正相对ID为绝对ID（例如 TargetIcon 时 Arg0 需要加上基准值）
        /// </summary>
        public void ApplyPacketFix(uint baseValue)
        {
            if (Id == ActorControlId.TargetIcon)
            {
                Arg0 += baseValue;
            }
        }
    }

    /// <summary>
    /// Actor自身控制包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x28)]
    public struct DOWN_ActorControlSelf
    {
        [FieldOffset(0x00)] public ActorControlId Id; // ActorControlId 枚举值
        [FieldOffset(0x04)] public uint Arg0;
        [FieldOffset(0x08)] public uint Arg1;
        [FieldOffset(0x0C)] public uint Arg2;
        [FieldOffset(0x10)] public uint Arg3;
        [FieldOffset(0x14)] public uint Arg4;
        [FieldOffset(0x18)] public uint Arg5;
        [FieldOffset(0x1C)] public uint Arg6;
        [FieldOffset(0x20)] public uint Arg7;
        [FieldOffset(0x24)] public uint Arg8;
    }

    /// <summary>
    /// Actor目标控制包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x20)]
    public struct DOWN_ActorControlTarget
    {
        [FieldOffset(0x00)] public ActorControlId Id; // ActorControlId 枚举值
        [FieldOffset(0x04)] public uint Arg0;
        [FieldOffset(0x08)] public uint Arg1;
        [FieldOffset(0x0C)] public uint Arg2;
        [FieldOffset(0x10)] public uint Arg3;
        [FieldOffset(0x18)] public ulong TargetId;
    }

    /// <summary>
    /// Actor删除包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x08)]
    public struct DOWN_ActorDelete
    {
        [FieldOffset(0x00)] public byte Index;
        [FieldOffset(0x04)] public uint ActorId;
    }

    /// <summary>
    /// Actor量表包结构体（职业特殊量表）
    /// </summary>
    /// 布局与 Kawari/Alexander 的 ActorGauge 一致：ClassJobId、1 字节填充、8 字节职业量谱数据（客户端 ActorGauge.Payload）、6 字节填充。
    /// 抓包核对（CN 2026.11.25）：ClassJobId 为当前职业（PLD 19 / WAR 21 / DRK 32 / GNB 37），0x01 恒为 0。
    [StructLayout(LayoutKind.Explicit, Size = 0x10)]
    public unsafe struct DOWN_ActorGauge
    {
        [FieldOffset(0x00)] public fixed byte Buffer[16];
        [FieldOffset(0x00)] public byte ClassJobId;
        [FieldOffset(0x02)] public ulong Payload;
    }

    /// <summary>
    /// 更新HP/MP/GP包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x08)]
    public struct DOWN_UpdateHpMpGp
    {
        [FieldOffset(0x00)] public uint Hp;
        [FieldOffset(0x04)] public ushort Mp;
        [FieldOffset(0x06)] public ushort Gp;
    }

    /// <summary>
    /// 效果结果状态结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x10)]
    public struct EffectResultStatus
    {
        [FieldOffset(0x00)] public byte StatusSlot;
        [FieldOffset(0x02)] public ushort StatusId;
        [FieldOffset(0x04)] public short Param;
        [FieldOffset(0x08)] public float Time;
        [FieldOffset(0x0C)] public uint SourceId;
    }

    /// <summary>
    /// 单个效果结果条目
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x58)]
    public unsafe struct EffectResultEntry
    {
        [FieldOffset(0x00)] public uint ResponseId;
        [FieldOffset(0x04)] public uint TargetId;
        [FieldOffset(0x08)] public uint CurrentHp;
        [FieldOffset(0x0C)] public uint MaxHp;
        [FieldOffset(0x10)] public ushort CurrentMp;
        [FieldOffset(0x12)] public byte TargetIndex;
        [FieldOffset(0x13)] public byte ClassJob;
        [FieldOffset(0x14)] public byte Shield;
        [FieldOffset(0x15)] public byte StatusCount;

        // 状态数组 - 使用结构化数组而非 fixed byte
        [FieldOffset(0x18)] public EffectResultStatus Status0;
        [FieldOffset(0x28)] public EffectResultStatus Status1;
        [FieldOffset(0x38)] public EffectResultStatus Status2;
        [FieldOffset(0x48)] public EffectResultStatus Status3;

        /// <summary>
        /// 获取指定索引的状态（根据 StatusCount 使用）
        /// </summary>
        public EffectResultStatus GetStatus(int index)
        {
            return index switch
            {
                0 => Status0,
                1 => Status1,
                2 => Status2,
                3 => Status3,
                _ => throw new System.IndexOutOfRangeException("Status index must be 0-3")
            };
        }
    }

    /// <summary>
    /// 效果结果包结构体（单目标，CN 2026.11.25 opcode 0x025D，载荷 0x60）。
    /// 布局与 Kawari/Alexander 的 EffectResult 一致：Count + 1 个 0x58 结果条目 + 4 字节填充；
    /// 抓包里 Count 恒为 1，载荷长度恒为 96。多目标版本是 EffectResult4/8/16，另有 opcode。
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x60)]
    public struct DOWN_EffectResult
    {
        [FieldOffset(0x00)] public uint Count;
        [FieldOffset(0x04)] public EffectResultEntry Result;
    }

    /// <summary>
    /// 地图效果包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x10)]
    public struct DOWN_MapEffect
    {
        [FieldOffset(0x00)] public uint DirectorId;
        [FieldOffset(0x04)] public ushort State;
        [FieldOffset(0x06)] public ushort PlayState;
        [FieldOffset(0x08)] public byte Index;
    }

    /// <summary>
    /// 状态（Buff/Debuff）结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x0C)]
    public struct Status
    {
        [FieldOffset(0x00)] public ushort BuffId;
        [FieldOffset(0x02)] public short Param;
        [FieldOffset(0x04)] public float Timer;
        [FieldOffset(0x08)] public uint ActorId;
    }

    /// <summary>
    /// 玩家生成包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x278)]
    public unsafe struct DOWN_PlayerSpawn
    {
        [FieldOffset(0x00)] public ushort TitleId;
        [FieldOffset(0x02)] public ushort PlayingActionTimelineId;
        [FieldOffset(0x04)] public ushort WorldId;
        [FieldOffset(0x06)] public ushort HomeWorldId;
        [FieldOffset(0x08)] public byte GmLevel;
        [FieldOffset(0x09)] public byte GrandCompany;
        [FieldOffset(0x0A)] public byte GrandCompanyLevel;
        [FieldOffset(0x0B)] public byte OnlineStatus;
        [FieldOffset(0x0C)] public byte PoseEmote;
    }

    /// <summary>
    /// NPC生成2包结构体（扩展状态）
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x3F0)]
    public unsafe struct DOWN_NpcSpawn2
    {
        // 继承 NpcSpawn 的所有字段（0x290）
        [FieldOffset(0x10)] public ulong MainTarget;
        [FieldOffset(0x40)] public uint DataID;
        [FieldOffset(0x44)] public uint OwnerID;
        [FieldOffset(0x54)] public uint FlagOrState;
        [FieldOffset(0x5C)] public uint CurrentHp;
        [FieldOffset(0x60)] public uint MaxHp;
        [FieldOffset(0x72)] public float Rotation;
        [FieldOffset(0x7F)] public byte ModelScale;
        [FieldOffset(0x81)] public byte ObjectKind;
        [FieldOffset(0x82)] public byte ObjectType;
        [FieldOffset(0x85)] public byte BattalionType;
        [FieldOffset(0x86)] public byte Level;
        [FieldOffset(0x200)] public float PosX;
        [FieldOffset(0x204)] public float PosY;
        [FieldOffset(0x208)] public float PosZ;
        [FieldOffset(0x242)] public fixed byte NameBytes[32];

        // 扩展状态数组（30 个 Status，从 0x284 开始）
        [FieldOffset(0x284)] public fixed byte ExpandStatus[360]; // 30 * 0x0C
    }

    /// <summary>
    /// 对象生成包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x40)]
    public unsafe struct DOWN_ObjectSpawn
    {
        [FieldOffset(0x00)] public byte Index;
        [FieldOffset(0x01)] public byte Kind;
        [FieldOffset(0x02)] public byte Flag;
        [FieldOffset(0x03)] public byte InvisibilityGroup;
        [FieldOffset(0x04)] public uint BaseId;
        [FieldOffset(0x08)] public uint Id;
        [FieldOffset(0x0C)] public uint LayoutId;
        [FieldOffset(0x10)] public uint ContentId;
        [FieldOffset(0x14)] public uint OwnerId;
        [FieldOffset(0x18)] public uint BindLayoutId;
        [FieldOffset(0x1C)] public float Scale;
        [FieldOffset(0x20)] public ushort SharedGroupTimelineState;
        [FieldOffset(0x22)] public ushort Facing;
        [FieldOffset(0x24)] public ushort Fate;
        [FieldOffset(0x26)] public byte PermissionInvisibility;
        [FieldOffset(0x27)] public byte Arg1;
        [FieldOffset(0x28)] public uint Arg2;
        [FieldOffset(0x2C)] public uint Arg3;
        [FieldOffset(0x30)] public fixed float Pos[3];
    }

    /// <summary>
    /// Actor移动包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x0C)]
    public unsafe struct DOWN_ActorMove
    {
        [FieldOffset(0x00)] public ushort Facing;
        [FieldOffset(0x02)] public ushort Flag;
        [FieldOffset(0x04)] public byte Speed;
        [FieldOffset(0x06)] public fixed ushort Pos[3];
    }

    /// <summary>
    /// Actor设置位置包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x18)]
    public unsafe struct DOWN_ActorSetPos
    {
        [FieldOffset(0x00)] public ushort Facing;
        [FieldOffset(0x02)] public byte Type;
        [FieldOffset(0x03)] public byte TypeArg;
        [FieldOffset(0x04)] public uint LayerId;
        [FieldOffset(0x08)] public fixed float Pos[3];
    }

    /// <summary>
    /// 事件开始包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x18)]
    public struct DOWN_EventStart
    {
        [FieldOffset(0x00)] public ulong TargetCommonId;
        [FieldOffset(0x08)] public uint HandlerId;
        [FieldOffset(0x0C)] public byte Type;
        [FieldOffset(0x0D)] public byte Flags;
        [FieldOffset(0x10)] public uint Arg;
    }

    /// <summary>
    /// 事件结束包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x10)]
    public struct DOWN_EventFinish
    {
        [FieldOffset(0x00)] public uint HandlerId;
        [FieldOffset(0x04)] public byte Type;
        [FieldOffset(0x05)] public byte Res;
        [FieldOffset(0x08)] public uint Arg;
    }

    /// <summary>
    /// NPC对话包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x20)]
    public unsafe struct DOWN_NpcYell
    {
        [FieldOffset(0x00)] public ulong ActorId;
        [FieldOffset(0x08)] public uint NameId;
        [FieldOffset(0x0C)] public ushort NpcYellId;
        [FieldOffset(0x10)] public fixed int Args[4];
    }

    /// <summary>
    /// 队伍成员信息结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x1C0)]
    public unsafe struct PartyMember
    {
        [FieldOffset(0x00)] public fixed byte NameBytes[32];
        [FieldOffset(0x20)] public ulong AccountId;
        [FieldOffset(0x28)] public ulong CharacterId;
        [FieldOffset(0x30)] public uint ActorId;
        [FieldOffset(0x34)] public uint PetId;
        [FieldOffset(0x38)] public uint BuddyId;
        [FieldOffset(0x3C)] public uint CurrentHp;
        [FieldOffset(0x40)] public uint MaxHp;
        [FieldOffset(0x44)] public ushort CurrentMp;
        [FieldOffset(0x46)] public ushort MaxMp;
        [FieldOffset(0x48)] public ushort HomeWorldId;
        [FieldOffset(0x4A)] public ushort TerritoryId;
        [FieldOffset(0x4C)] public byte Flag;
        [FieldOffset(0x4D)] public byte ClassJob;
        [FieldOffset(0x4E)] public byte Sex;
        [FieldOffset(0x4F)] public byte Level;
        [FieldOffset(0x50)] public byte LevelSync;
        [FieldOffset(0x51)] public byte PlatformType;
        [FieldOffset(0x54)] public fixed byte Status[360]; // 30 个 Status
    }

    /// <summary>
    /// 队伍更新包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0xE18)]
    public unsafe struct DOWN_PartyUpdate
    {
        [FieldOffset(0x00)] public fixed byte Members[3584]; // 8 个 PartyMember (8 * 0x1C0)
        [FieldOffset(0xE00)] public ulong PartyId;
        [FieldOffset(0xE08)] public ulong ChatChannel;
        [FieldOffset(0xE10)] public byte LeaderIndex;
        [FieldOffset(0xE11)] public byte PartyCount;
    }

    /// <summary>
    /// 批量开始动作时间线包结构体
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x40)]
    public unsafe struct DOWN_StartActionTimelineMulti
    {
        [FieldOffset(0x00)] public fixed uint Ids[10];
        [FieldOffset(0x28)] public fixed ushort TimelineIds[10];
    }
    [StructLayout(LayoutKind.Explicit, Size = 0x18)]
    public unsafe struct DOWN_RecvPlaceCardPack
    {
        // --- 核心业务字段 ---
        [FieldOffset(0x00)] public ushort EventId;   // c_ushort, 0x0
        [FieldOffset(0x02)] public ushort Category;  // c_ushort, 0x2
        [FieldOffset(0x0C)] public byte BlockId;     // c_ubyte, 0xC
        [FieldOffset(0x0D)] public byte HandId;      // c_ubyte, 0xD
        [FieldOffset(0x0E)] public ushort CardId;    // c_ushort, 0xE
        [FieldOffset(0x10)] public uint Flags;       // c_uint, 0x10

        // 加上这个特性可以方便在调试器的“局部变量”窗口直接看到结果
        public int ForceHandId => GetForceHandId();

        private int GetForceHandId()
        {
            // 这里的逻辑必须和 Python 严格一致
            // Python: (self._flags >> 28) // 2
            int val = (int)((Flags >> 28) / 2);
            return val < 5 ? val : -1; // C# 中 int? 或用 -1 代表 None 更安全
        }
    }
    /// <summary>
    /// 仇恨列表条目（UpdateHater / UpdateHate 共用）。
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x08)]
    public struct HateEntry
    {
        [FieldOffset(0x00)] public uint ActorId;
        [FieldOffset(0x04)] public byte Enmity; // 百分比 0..100
    }

    /// <summary>
    /// 自身状态列表（CN 2026.11.25 opcode 0x0393，载荷 0x180）。布局与 Kawari/Alexander 的 StatusEffectList 一致。
    /// 30 个 Status 的 BuffId 被加扰（按会话 baseKey 相加），由 PacketUnscrambler 按包名 StatusEffectList 还原。
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x180)]
    public struct DOWN_StatusEffectList
    {
        [FieldOffset(0x00)] public byte ClassJobId;
        [FieldOffset(0x01)] public byte Level;
        [FieldOffset(0x04)] public uint Hp;
        [FieldOffset(0x08)] public uint MaxHp;
        [FieldOffset(0x0C)] public ushort Mp;
        [FieldOffset(0x0E)] public ushort MaxMp;
        [FieldOffset(0x10)] public ushort Shield;
        [FieldOffset(0x14)] public Status Status0;
        [FieldOffset(0x20)] public Status Status1;
        [FieldOffset(0x2C)] public Status Status2;
        [FieldOffset(0x38)] public Status Status3;
        [FieldOffset(0x44)] public Status Status4;
        [FieldOffset(0x50)] public Status Status5;
        [FieldOffset(0x5C)] public Status Status6;
        [FieldOffset(0x68)] public Status Status7;
        [FieldOffset(0x74)] public Status Status8;
        [FieldOffset(0x80)] public Status Status9;
        [FieldOffset(0x8C)] public Status Status10;
        [FieldOffset(0x98)] public Status Status11;
        [FieldOffset(0xA4)] public Status Status12;
        [FieldOffset(0xB0)] public Status Status13;
        [FieldOffset(0xBC)] public Status Status14;
        [FieldOffset(0xC8)] public Status Status15;
        [FieldOffset(0xD4)] public Status Status16;
        [FieldOffset(0xE0)] public Status Status17;
        [FieldOffset(0xEC)] public Status Status18;
        [FieldOffset(0xF8)] public Status Status19;
        [FieldOffset(0x104)] public Status Status20;
        [FieldOffset(0x110)] public Status Status21;
        [FieldOffset(0x11C)] public Status Status22;
        [FieldOffset(0x128)] public Status Status23;
        [FieldOffset(0x134)] public Status Status24;
        [FieldOffset(0x140)] public Status Status25;
        [FieldOffset(0x14C)] public Status Status26;
        [FieldOffset(0x158)] public Status Status27;
        [FieldOffset(0x164)] public Status Status28;
        [FieldOffset(0x170)] public Status Status29;
    }

    /// <summary>
    /// 简化效果结果（CN 2026.11.25 opcode 0x0126，载荷 0x18）。布局与 Kawari/Alexander 的 EffectResultBasic 一致，Unk 字段含义未确认。
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x18)]
    public struct DOWN_EffectResultBasic
    {
        [FieldOffset(0x00)] public uint Unk1;
        [FieldOffset(0x04)] public uint Unk2;
        [FieldOffset(0x08)] public uint TargetId;
        [FieldOffset(0x0C)] public uint CurrentHp;
        [FieldOffset(0x10)] public uint Unk3;
        [FieldOffset(0x14)] public uint Unk4;
    }

    /// <summary>
    /// 敌人对自己的仇恨列表（Kawari: HaterList；CN 2026.11.25 opcode 0x0120，载荷 0x108）：Count + 32 个条目 + 4 字节填充。
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x108)]
    public struct DOWN_UpdateHater
    {
        [FieldOffset(0x00)] public byte Count;
        [FieldOffset(0x04)] public HateEntry Entry0;
        [FieldOffset(0x0C)] public HateEntry Entry1;
        [FieldOffset(0x14)] public HateEntry Entry2;
        [FieldOffset(0x1C)] public HateEntry Entry3;
        [FieldOffset(0x24)] public HateEntry Entry4;
        [FieldOffset(0x2C)] public HateEntry Entry5;
        [FieldOffset(0x34)] public HateEntry Entry6;
        [FieldOffset(0x3C)] public HateEntry Entry7;
        [FieldOffset(0x44)] public HateEntry Entry8;
        [FieldOffset(0x4C)] public HateEntry Entry9;
        [FieldOffset(0x54)] public HateEntry Entry10;
        [FieldOffset(0x5C)] public HateEntry Entry11;
        [FieldOffset(0x64)] public HateEntry Entry12;
        [FieldOffset(0x6C)] public HateEntry Entry13;
        [FieldOffset(0x74)] public HateEntry Entry14;
        [FieldOffset(0x7C)] public HateEntry Entry15;
        [FieldOffset(0x84)] public HateEntry Entry16;
        [FieldOffset(0x8C)] public HateEntry Entry17;
        [FieldOffset(0x94)] public HateEntry Entry18;
        [FieldOffset(0x9C)] public HateEntry Entry19;
        [FieldOffset(0xA4)] public HateEntry Entry20;
        [FieldOffset(0xAC)] public HateEntry Entry21;
        [FieldOffset(0xB4)] public HateEntry Entry22;
        [FieldOffset(0xBC)] public HateEntry Entry23;
        [FieldOffset(0xC4)] public HateEntry Entry24;
        [FieldOffset(0xCC)] public HateEntry Entry25;
        [FieldOffset(0xD4)] public HateEntry Entry26;
        [FieldOffset(0xDC)] public HateEntry Entry27;
        [FieldOffset(0xE4)] public HateEntry Entry28;
        [FieldOffset(0xEC)] public HateEntry Entry29;
        [FieldOffset(0xF4)] public HateEntry Entry30;
        [FieldOffset(0xFC)] public HateEntry Entry31;
    }

    /// <summary>
    /// 当前目标的仇恨列表（Kawari: EnmityList；CN 2026.11.25 opcode 0x02FA，载荷 0x48）：Count + 8 个条目 + 4 字节填充。
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x48)]
    public struct DOWN_UpdateHate
    {
        [FieldOffset(0x00)] public byte Count;
        [FieldOffset(0x04)] public HateEntry Entry0;
        [FieldOffset(0x0C)] public HateEntry Entry1;
        [FieldOffset(0x14)] public HateEntry Entry2;
        [FieldOffset(0x1C)] public HateEntry Entry3;
        [FieldOffset(0x24)] public HateEntry Entry4;
        [FieldOffset(0x2C)] public HateEntry Entry5;
        [FieldOffset(0x34)] public HateEntry Entry6;
        [FieldOffset(0x3C)] public HateEntry Entry7;
    }

    // 在这里添加更多 DOWN 包结构体
}
