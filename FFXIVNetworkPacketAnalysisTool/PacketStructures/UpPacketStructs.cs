using System.Numerics;
using System.Runtime.InteropServices;
using Dalamud.Game.Text;

namespace FFXIVNetworkPacketAnalysisTool.PacketStructures
{
    // UP (发包) 结构体定义
    // 结构体名称必须与 OpcodeName 完全匹配（例如 UP_ClientTrigger, UP_ActionSend 等）

    /// <summary>
    /// 客户端触发器包
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x20)]
    public struct UP_ClientTrigger
    {
        [FieldOffset(0x0)] public ClientTriggerFlag Flag;
        [FieldOffset(0x4)] public uint arg0;
        [FieldOffset(0x8)] public uint arg1;
        [FieldOffset(0xC)] public uint arg2;
        [FieldOffset(0x10)] public uint arg3;
        [FieldOffset(0x14)] public uint arg4;
        [FieldOffset(0x18)] public uint arg5;
        [FieldOffset(0x1C)] public uint arg6;
    }

    [StructLayout(LayoutKind.Explicit, Size = 120)]
    public struct UP_InitRequest
    {
        [FieldOffset(0x28)] public unsafe fixed byte client_type[8];    // "client"
        [FieldOffset(0x30)] public unsafe fixed byte token_action[16];   // "getaddtokenitem"
        [FieldOffset(0x40)] public unsafe fixed byte build_tag[9];       // "fishsave\0"
        [FieldOffset(0x49)] public nint func_ptr;                      // runtime addr
        [FieldOffset(0x51)] public nint integrity_ptr_1;
        [FieldOffset(0x59)] public nint integrity_ptr_2;
        [FieldOffset(0x61)] public nint integrity_ptr_3;
        [FieldOffset(0x69)] public nint integrity_ptr_4;
    }

    [StructLayout(LayoutKind.Explicit, Pack = 1, Size = 56)]
    public unsafe struct UP_GMCommandName
    {
        [FieldOffset(0x00)]
        public uint command;
        [FieldOffset(0x04)]
        public int arg0;
        [FieldOffset(0x08)]
        public int arg1;
        [FieldOffset(0x0C)]
        public int arg2;
        [FieldOffset(0x10)]
        public int arg3;
        [FieldOffset(0x14)]
        public ushort world_id;
        [FieldOffset(0x16)]
        public fixed byte name[34];
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    public struct UP_ZoneJump
    {
        [FieldOffset(0)]
        public uint ExitBox;

        [FieldOffset(4)]
        public Vector3 Position;

        [FieldOffset(16)]
        public uint LandSetIndex;
    }

    /// <summary>
    /// 更新位置实例
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x30)]
    public struct UP_UpdatePositionInstance
    {
        [FieldOffset(0x0)] public float Rotation;

        [FieldOffset(0x4)] public float RotationNew;

        [FieldOffset(0x8)] public MoveType flag;

        [FieldOffset(0xC)] public Vector3 Position;

        [FieldOffset(0x18)] public Vector3 PositionNew;

        public enum MoveType : uint
        {
            NormalMove0 = 0,
            NormalMove1 = 0x10000,
            NormalMove2 = 0x20000,
            NormalMove3 = 0x30000,
            ActionMove0 = 0x200000,
            Fly0 = 1,
            Fly1 = 0x10001,
            Fly2 = 0x20001,
            Fly3 = 0x30001,
            WalkOrSlowSwim0 = 2,
            WalkOrSlowSwim1 = 0x10002,
            WalkOrSlowSwim2 = 0x20002,
            WalkOrSlowSwim3 = 0x30002,
            SlowFly0 = 3,
            SlowFly1 = 0x10003,
            SlowFly2 = 0x20003,
            SlowFly3 = 0x30003,
            ActionMoveEnd0 = 0x1000,
            SmallMove0 = 0x404000,
            SmallMove1 = 0x414000,
            SmallMove2 = 0x424000,
            SmallMove3 = 0x434000,
            SmallFlight0 = 0x404001,
            SmallFlight1 = 0x414001,
            SmallFlight2 = 0x424001,
            SmallFlight3 = 0x434001,
            Falling0 = 0x100000,
            Falling1 = 0x110000,
            Falling2 = 0x120000,
            Falling3 = 0x130000,
            JumpStart0 = 0x400100,
            JumpStart1 = 0x410100,
            JumpStart2 = 0x420100,
            JumpStart3 = 0x430100,
            JumpProcess0 = 0x504000,
            JumpProcess1 = 0x514000,
            JumpProcess2 = 0x524000,
            JumpProcess3 = 0x534000,
            JumpHighestPoint0 = 0x510400,
            JumpEnd0 = 0x400200,
            JumpEnd1 = 0x410200,
            JumpEnd2 = 0x420200,
            JumpEnd3 = 0x430200,
        }
    }

    /// <summary>
    /// 更新位置处理器
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x28)]
    public struct UP_UpdatePositionHandler
    {
        [FieldOffset(0x0)] public float Rotation;
        [FieldOffset(0x4)] public MoveType Flag;

        [FieldOffset(0x8)] public Vector3 Position;
        
        public enum MoveType : uint
        {
            NormalMove0 = 0,
            NormalMove1 = 0x10000,
            NormalMove2 = 0x20000,
            NormalMove3 = 0x30000,
            Fly0 = 1,
            Fly1 = 0x10001,
            Fly2 = 0x20001,
            Fly3 = 0x30001,
            WalkOrSlowSwim0 = 2,
            WalkOrSlowSwim1 = 0x10002,
            WalkOrSlowSwim2 = 0x20002,
            WalkOrSlowSwim3 = 0x30002,
            SlowFly0 = 3,
            SlowFly1 = 0x10003,
            SlowFly2 = 0x20003,
            SlowFly3 = 0x30003,
            JumpStart0 = 0x100,
            JumpStart1 = 0x10100,
            JumpStart2 = 0x20100,
            JumpStart3 = 0x30100,
            JumpStartWalk0 = 0x102,
            JumpStartWalk1 = 0x10102,
            JumpStartWalk2 = 0x20102,
            JumpStartWalk3 = 0x30102,
            JumpEnd0 = 0x200,
            JumpEnd1 = 0x10200,
            JumpEnd2 = 0x20200,
            JumpEnd3 = 0x30200,
            JumpEndWalk0 = 0x202,
            JumpEndWalk1 = 0x10202,
            JumpEndWalk2 = 0x20202,
            JumpEndWalk3 = 0x30202,
            JumpProcess0 = 0x100000,
            JumpProcess1 = 0x110000,
            JumpProcess2 = 0x120000,
            JumpProcess3 = 0x130000,
            JumpProcessWalk0 = 0x100002,
            JumpProcessWalk1 = 0x110002,
            JumpProcessWalk2 = 0x120002,
            JumpProcessWalk3 = 0x130002,
            JumpHighestPoint0 = 0x100400,
            JumpHighestPoint1 = 0x110400,
            JumpHighestPoint2 = 0x120400,
            JumpHighestPoint3 = 0x130400,
            JumpHighestPointWalk0 = 0x100402,
            JumpHighestPointWalk1 = 0x110402,
            JumpHighestPointWalk2 = 0x120402,
            JumpHighestPointWalk3 = 0x130402,
            ActionMove0 = 0x200000,
            ActionMove1 = 0x210000,
            ActionMove2 = 0x220000,
            ActionMove3 = 0x230000,
            ActionMoveEnd0 = 0x1000,
            ActionMoveEnd1 = 0x11000,
            ActionMoveEnd2 = 0x21000,
            ActionMoveEnd3 = 0x31000
        }
    }

    /// <summary>
    /// 事件开始
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x10)]
    public struct UP_EventStart
    {
        [FieldOffset(0x0)] public ulong GameObjectID;

        [FieldOffset(0x8)] public uint EventID;
    }

    /// <summary>
    /// 事件完成
    /// 注意：Python 中 _size_ = 0x10 表示基础结构体大小，args 是动态数组
    /// 实际包大小 = 0x10 + arg_cnt * 4
    /// 这里定义最大容量：0x10 (base) + 255 * 4 (args) = 0x408
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x10)]
    public unsafe struct UP_EventFinish
    {
        [FieldOffset(0x0)] public uint handler_id;
        [FieldOffset(0x4)] public ushort scene_id;
        [FieldOffset(0x6)] public byte error;
        [FieldOffset(0x7)] public byte arg_cnt;
        [FieldOffset(0x8)] public fixed uint args[255];  // 动态参数数组，实际使用前 arg_cnt 个
    }

    /// <summary>
    /// 事件动作
    /// 注意：Python 中 _size_ = 0x10 表示基础结构体大小，args 是动态数组
    /// 实际包大小 = 0x10 + arg_cnt * 4
    /// 这里定义最大容量：0x10 (base) + 255 * 4 (args) = 0x408
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x10)]
    public unsafe struct UP_EventAction
    {
        [FieldOffset(0x0)] public uint handler_id;
        [FieldOffset(0x4)] public ushort scene_id;
        [FieldOffset(0x6)] public byte res;
        [FieldOffset(0x7)] public byte arg_cnt;
        [FieldOffset(0x8)] public fixed uint args[255];  // 动态参数数组，实际使用前 arg_cnt 个
    }

    /// <summary>
    /// Ping 请求 (Opcode: 0xA5)
    /// 
    /// Packet Payload Offset: 0x20
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x1C)]
    public struct UP_PingReq
    {
        /// <summary>
        /// 客户端单调时钟，单位 ms。
        /// 服务端 Ping 响应会原样回显该值，用于 RTT 测量。
        /// </summary>
        [FieldOffset(0x00)]
        public uint TimeMs;

        /// <summary>
        /// 客户端当前记录的网络延迟，单位 ms。
        /// 抓包观察值：72 / 92 / 72。
        /// 很可能是上一轮 Ping 得出的 RTT。
        /// </summary>
        [FieldOffset(0x04)]
        public uint PingMs;

        /// <summary>
        /// 未知字段，目前抓包中为 0。
        /// </summary>
        [FieldOffset(0x08)]
        public uint Unknown08;

        /// <summary>
        /// 玩家位置 X。
        /// </summary>
        [FieldOffset(0x0C)]
        public float X;

        /// <summary>
        /// 玩家位置 Y。
        /// </summary>
        [FieldOffset(0x10)]
        public float Y;

        /// <summary>
        /// 玩家位置 Z。
        /// </summary>
        [FieldOffset(0x14)]
        public float Z;

        /// <summary>
        /// 玩家朝向 / Rotation。
        /// </summary>
        [FieldOffset(0x18)]
        public float Rotation;
    }

    [StructLayout(LayoutKind.Explicit, Size = 0x20)]
    public struct UP_PingSync
    {
        [FieldOffset(0x0)] public uint system_uptime_ms;
        [FieldOffset(0x4)] public uint delta_ms;

        [FieldOffset(0x08)]
        public uint unk_pad8;

        [FieldOffset(0x0C)] public float pos_x;
        [FieldOffset(0x10)] public float pos_y;
        [FieldOffset(0x14)] public float pos_z;
        [FieldOffset(0x18)] public float rotation;
    }

    /// <summary>
    /// 动作发送（目标）。CN 2026.11.25 布局与 Kawari/Alexander 的 ActionRequest 一致，已用抓包核对：
    /// 宝石兽召唤 25798 → 0x00 = C6 64 00 00，0x05 = 1（技能），0x06 为客户端请求序号（连续两次 0x156、0x157，
    /// 与随后 ActionEffect1 的 SourceSequence 相同）。
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x20)]
    public struct UP_ActionSend
    {
        [FieldOffset(0x0)] public uint action_id;
        [FieldOffset(0x4)] public byte unk1;
        [FieldOffset(0x5)] public byte action_kind;
        [FieldOffset(0x6)] public ushort request_id;
        [FieldOffset(0x8)] public ushort facing;
        [FieldOffset(0xA)] public ushort target_facing;
        [FieldOffset(0xC)] public ushort unk3;
        [FieldOffset(0xE)] public ushort unk4;
        [FieldOffset(0x10)] public ulong target_id;
        [FieldOffset(0x18)] public uint arg;
    }

    /// <summary>
    /// 动作发送（坐标）
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x20)]
    public struct UP_ActionSendPos
    {
        [FieldOffset(0x0)] public byte cast_buff;
        [FieldOffset(0x1)] public byte action_kind;
        [FieldOffset(0x4)] public uint action_id;
        [FieldOffset(0x8)] public ushort request_id;
        [FieldOffset(0xA)] public ushort facing;
        [FieldOffset(0xC)] public ushort target_facing;
        [FieldOffset(0x10)] public float pos_x;
        [FieldOffset(0x14)] public float pos_y;
        [FieldOffset(0x18)] public float pos_z;
    }

    /// <summary>
    /// 物品栏修改处理器
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 0x30)]
    public struct UP_InventoryModifyHandler
    {
        [FieldOffset(0x0)] public uint context_id;
        [FieldOffset(0x4)] public uint operation_type;
        [FieldOffset(0x8)] public uint src_entity;
        [FieldOffset(0xC)] public uint src_storage_id;
        [FieldOffset(0x10)] public short src_container_index;
        [FieldOffset(0x14)] public uint src_cnt;
        [FieldOffset(0x18)] public uint src_item_id;
        [FieldOffset(0x1C)] public uint dst_entity;
        [FieldOffset(0x20)] public uint dst_storage_id;
        [FieldOffset(0x24)] public short dst_container_index;
        [FieldOffset(0x28)] public uint dst_cnt;
        [FieldOffset(0x2C)] public uint dst_item_id;
    }

    /// <summary>
    /// 潜水TP包
    /// </summary>
    [StructLayout((LayoutKind.Explicit), Size = 0x30)]
    public unsafe struct UP_DiveStart
    {
        [FieldOffset(0x0)] public float Rotation;
        [FieldOffset(0x4)] public Vector3 Position;
    }

    [StructLayout((LayoutKind.Explicit), Size = 0x18)]
    public unsafe struct UP_SendPlaceCardPack
    {
        [FieldOffset(0x00)] public ushort event_id;
        [FieldOffset(0x02)] public ushort category;
        [FieldOffset(0x04)] public uint unk0;
        [FieldOffset(0x08)] public uint unk1;
        [FieldOffset(0x0C)] public uint round;
        [FieldOffset(0x10)] public uint hand_id;
        [FieldOffset(0x14)] public uint block_id;
    }

    /// <summary>
    /// 公共频道发言 
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 1072)]
    public unsafe struct UP_ChatHandler
    {
        [FieldOffset(0)]
        public int a1; // 默认是0

        [FieldOffset(4)]
        public uint EntityID;   // 自己的Eid

        [FieldOffset(8)]
        public Vector3 position; // 坐标

        [FieldOffset(20)]
        public float rotation; // 方向

        [FieldOffset(24)]
        public XivChatType xivChatType; // 频道

        [FieldOffset(26)]
        public fixed byte Utf8string[1046];

    }
}
