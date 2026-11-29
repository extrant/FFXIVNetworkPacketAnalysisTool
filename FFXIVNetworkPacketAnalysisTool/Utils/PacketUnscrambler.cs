using FFXIVClientStructs.FFXIV.Client.System.Framework;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace FFXIVNetworkPacketAnalysisTool.Utils
{
    /// <summary>
    /// In-place unscrambler for obfuscated Receive (DOWN) IPC packets.
    ///
    /// Rules ported from Perchbird's Unscrambler (Unscrambler73.cs). The scrambler
    /// mangles a handful of fields in specific opcodes; here we reverse it so the
    /// captured hex dump shows plaintext.
    ///
    /// Key material is read live from the game's PacketDispatcher (offsets supplied by
    /// FFXIVClientStructs layout). The opcode-based key comes from opcodekeytable.bin,
    /// embedded as a resource and shared with the Kawari server implementation.
    ///
    /// IMPORTANT: The Unscrambler `data` pointer starts at the 16-byte IPC header.
    /// PacketInfo.RawData for Receive packets also starts at the IPC header, so the
    /// byte offsets below are used verbatim (no -16 adjustment).
    /// </summary>
    public static unsafe class PacketUnscrambler
    {
        // PacketDispatcher field offsets (FFXIVClientStructs).
        private const int OffsetGameSessionRandom = 0x18;
        private const int OffsetLastPacketRandom = 0x1C;
        private const int OffsetKey0 = 0x20;
        private const int OffsetKey1 = 0x24;
        private const int OffsetKey2 = 0x28;

        private static int[]? opcodeKeyTable;
        private static bool tableLoadAttempted;
        private static readonly object LoadLock = new();

        /// <summary>
        /// Attempts to unscramble the given Receive/IPC packet in place (on its RawData copy).
        /// No-op when obfuscation is disabled, the dispatcher is unavailable, the opcode is
        /// unnamed ("Unknown"), or the key table failed to load.
        /// </summary>
        public static void TryUnscramble(PacketInfo packet)
        {
            try
            {
                if (packet == null || packet.Channel != PacketChannel.Zone ||
                    packet.Direction != PacketDirection.Receive || packet.Segment != SegmentType.Ipc)
                    return;

                var data = packet.RawData;
                if (data == null || data.Length < 4)
                    return;

                // No name -> we don't know the layout, leave the packet untouched.
                var name = NormalizeName(packet.OpcodeName);
                if (name == null)
                    return;

                var dispatcher = (byte*)NetRe.CurrentPacketDispatcher;
                if (dispatcher == null)
                    return;

                var table = GetOpcodeKeyTable();
                if (table == null || table.Length == 0)
                    return;

                uint gameSessionRandom = *(uint*)(dispatcher + OffsetGameSessionRandom);
                uint lastPacketRandom = *(uint*)(dispatcher + OffsetLastPacketRandom);
                uint key0 = *(uint*)(dispatcher + OffsetKey0);
                uint key1 = *(uint*)(dispatcher + OffsetKey1);
                uint key2 = *(uint*)(dispatcher + OffsetKey2);

                // Obfuscation is only active once the server has negotiated keys.
                bool obfuscationEnabled = key0 >= gameSessionRandom + lastPacketRandom;
                if (!obfuscationEnabled)
                    return;

                if (key0 == 0 && key1 == 0 && key2 == 0)
                    return;

                ushort opcode = packet.Opcode;

                uint* rawKeys = stackalloc uint[3];
                rawKeys[0] = key0;
                rawKeys[1] = key1;
                rawKeys[2] = key2;

                byte baseKey = (byte)(rawKeys[opcode % 3] - gameSessionRandom - lastPacketRandom);
                int opcodeBasedKey = table[(opcode + baseKey) % table.Length];

                fixed (byte* p = data)
                {
                    ApplyRule(name, p, data.Length, baseKey, opcodeBasedKey);
                }
            }
            catch
            {
                // Never let an unscramble failure disrupt capture.
            }
        }

        /// <summary>
        /// Routes an opcode name to its unscramble rule. Rules mirror Unscrambler73.cs.
        /// </summary>
        private static void ApplyRule(string name, byte* data, int length, byte baseKey, int opcodeBasedKey)
        {
            switch (name)
            {
                // PlayerSpawn
                case "PlayerSpawn":
                case "SpawnPlayer":
                    if (length < 610 + 32)
                        return;
                    SubU64(data, 24, baseKey);   // Content ID
                    SubU16(data, 36, baseKey);   // Current world
                    SubU16(data, 38, baseKey);   // Home world
                    for (int i = 0; i < 32; i++) // Name
                        data[610 + i] -= baseKey;
                    {
                        int intKey = baseKey + opcodeBasedKey;
                        for (int i = 0; i < 10; i++) // Equipment
                            XorI32(data, 556 + i * 4, intKey);
                    }
                    break;

                // NpcSpawn / NpcSpawn2
                case "NpcSpawn":
                case "NpcSpawn2":
                case "SpawnNpc":
                case "SpawnNpc2":
                    if (length < 168 + 30 * 12)
                        return;
                    SubU32(data, 80, baseKey);   // BNPC Base
                    SubU32(data, 84, baseKey);   // BNPC Name
                    SubU32(data, 88, baseKey);   // Unknown
                    SubU32(data, 96, baseKey);   // Companion Owner
                    SubU32(data, 100, baseKey);  // Event
                    XorU32(data, 108, (uint)opcodeBasedKey); // Tether
                    for (int i = 0; i < 30; i++) // Status effects
                        SubU16(data, 168 + i * 12, baseKey);
                    break;

                // Examine
                case "ExamineCharacterInformation":
                case "Examine":
                    if (length < 688 + 32)
                        return;
                    data[18] -= baseKey;         // class_job_id
                    data[19] -= baseKey;         // level
                    SubU16(data, 66, baseKey);   // world_id
                    SubU64(data, 72, baseKey);   // unknown u64
                    for (int i = 0; i < 32; i++) // Name
                        data[656 + i] -= baseKey;
                    for (int i = 0; i < 32; i++) // Appearance block
                        data[688 + i] -= baseKey;
                    break;

                // UpdateGearset
                case "Equip":
                case "UpdateGearset":
                    if (length < 36 + 10 * 4)
                        return;
                    {
                        int intKey = baseKey + opcodeBasedKey;
                        for (int i = 0; i < 10; i++)
                            XorI32(data, 36 + i * 4, intKey);
                    }
                    break;

                // StatusEffectList
                case "StatusEffectList":
                    UnscrambleStatusEffectList(data, length, baseKey, 36);
                    break;

                // StatusEffectList3
                case "StatusEffectList3":
                    UnscrambleStatusEffectList(data, length, baseKey, 16);
                    break;

                // ActionResult (single target)
                case "Effect":
                case "ActionResult":
                    UnscrambleActionEffect(data, length, 1, baseKey, opcodeBasedKey);
                    break;

                case "AoeEffect8":
                    UnscrambleActionEffect(data, length, 8, baseKey, opcodeBasedKey);
                    break;
                case "AoeEffect16":
                    UnscrambleActionEffect(data, length, 16, baseKey, opcodeBasedKey);
                    break;
                case "AoeEffect24":
                    UnscrambleActionEffect(data, length, 24, baseKey, opcodeBasedKey);
                    break;
                case "AoeEffect32":
                    UnscrambleActionEffect(data, length, 32, baseKey, opcodeBasedKey);
                    break;
            }
        }

        private static void UnscrambleStatusEffectList(byte* data, int length, byte baseKey, int opOffset)
        {
            if (length < opOffset + 30 * 12)
                return;
            for (int i = 0; i < 30; i++)
                SubU16(data, opOffset + i * 12, baseKey);
        }

        private static void UnscrambleActionEffect(byte* data, int length, int targetCount, byte baseKey, int opcodeBasedKey)
        {
            const int damageValueOffset = 64;
            int required = Math.Max(24 + 4, damageValueOffset + 8 * targetCount * 8);
            if (length < required)
                return;

            SubU32(data, 24, baseKey); // Action ID

            short shortKey = (short)(baseKey + opcodeBasedKey);
            for (int i = 0; i < 8 * targetCount; i++)
                XorI16(data, damageValueOffset + i * 8, shortKey);
        }

        /// <summary>
        /// Strips the "DOWN_" prefix used by the tool's opcode map and returns null for
        /// unnamed opcodes so the caller can skip them.
        /// </summary>
        private static string? NormalizeName(string? opcodeName)
        {
            if (string.IsNullOrWhiteSpace(opcodeName) || opcodeName == "Unknown")
                return null;

            const string prefix = "DOWN_";
            if (opcodeName.StartsWith(prefix, StringComparison.Ordinal))
                return opcodeName.Substring(prefix.Length);

            return opcodeName;
        }

        private static int[]? GetOpcodeKeyTable()
        {
            if (tableLoadAttempted)
                return opcodeKeyTable;

            lock (LoadLock)
            {
                if (tableLoadAttempted)
                    return opcodeKeyTable;

                tableLoadAttempted = true;
                opcodeKeyTable = LoadOpcodeKeyTable();
                return opcodeKeyTable;
            }
        }

        private static int[]? LoadOpcodeKeyTable()
        {
            try
            {
                var assembly = Assembly.GetExecutingAssembly();
                var resourceName = assembly
                    .GetManifestResourceNames()
                    .FirstOrDefault(n => n.EndsWith("opcodekeytable.bin", StringComparison.OrdinalIgnoreCase));

                if (resourceName == null)
                {
                    Plugin.Log.Warning("[PacketUnscrambler] opcodekeytable.bin resource not found.");
                    return null;
                }

                using var stream = assembly.GetManifestResourceStream(resourceName);
                if (stream == null)
                {
                    Plugin.Log.Warning("[PacketUnscrambler] Failed to open opcodekeytable.bin resource stream.");
                    return null;
                }

                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                var bytes = ms.ToArray();

                if (bytes.Length == 0 || bytes.Length % 4 != 0)
                {
                    Plugin.Log.Warning($"[PacketUnscrambler] opcodekeytable.bin has unexpected length {bytes.Length}.");
                    return null;
                }

                var table = new int[bytes.Length / 4];
                Buffer.BlockCopy(bytes, 0, table, 0, bytes.Length);
                Plugin.Log.Debug($"[PacketUnscrambler] Loaded opcode key table with {table.Length} entries.");
                return table;
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "[PacketUnscrambler] Failed to load opcode key table.");
                return null;
            }
        }

        // --- Field helpers (all wrap on overflow, matching the native scrambler) ---

        private static void SubU16(byte* data, int offset, byte key) => *(ushort*)(data + offset) -= key;

        private static void SubU32(byte* data, int offset, byte key) => *(uint*)(data + offset) -= key;

        private static void SubU64(byte* data, int offset, byte key) => *(ulong*)(data + offset) -= key;

        private static void XorI32(byte* data, int offset, int key) => *(int*)(data + offset) ^= key;

        private static void XorU32(byte* data, int offset, uint key) => *(uint*)(data + offset) ^= key;

        private static void XorI16(byte* data, int offset, short key) => *(short*)(data + offset) ^= key;
    }
}
