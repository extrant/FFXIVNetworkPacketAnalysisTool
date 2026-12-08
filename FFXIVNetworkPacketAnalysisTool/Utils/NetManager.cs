using Dalamud;
using Dalamud.Game.Network;
using Dalamud.Hooking;
using Dalamud.Interface;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Application.Network;
using FFXIVClientStructs.FFXIV.Client.Network;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using Serilog;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace FFXIVNetworkPacketAnalysisTool.Utils
{

    public unsafe class NetRe : IDisposable
    {
        private readonly Configuration? config;
        private static NetRe? ActiveInstance;
        private static PacketDispatcher* LastPacketDispatcher;

        /// <summary>
        /// Last observed PacketDispatcher, exposed for the unscrambler to read live key material.
        /// </summary>
        internal static IntPtr CurrentPacketDispatcher => (IntPtr)LastPacketDispatcher;
        private static readonly Lazy<ProcessModule[]> CachedProcessModules = new(() =>
        {
            using var process = Process.GetCurrentProcess();
            return [.. process.Modules.Cast<ProcessModule>()];
        });

        public ConcurrentQueue<PacketInfo> PacketQueue { get; } = new ConcurrentQueue<PacketInfo>();

        public bool CaptureEnabled { get; set; } = true;

        private const int MaxQueueSize = 10000;
        private const int NativeStackTraceMaxFrames = 24;

        private readonly ConcurrentDictionary<string, int> packetLengthCache = [];
        private readonly ConcurrentDictionary<ushort, int> downOpcodePacketIdCache = new();
        private readonly LocalDownOpcodeParser localDownOpcodeParser = new();

        private static readonly CompSig SendPacketInternalSig =
            new("e8 ?? ?? ?? ?? 84 ?? 74 ?? 48 ?? ?? c7 87 ?? ?? ?? ?? ?? ?? ?? ??");
        private delegate bool SendPacketInternalDelegate(ZoneClient* module, IntPtr packet, uint a3, uint a4, bool priority);
        private static AsmHook? SendPacketInternalAsmHook;
        private static IntPtr SendPacketCallerSlot = IntPtr.Zero;
        private static IntPtr SendPacketContextSlot = IntPtr.Zero;
        private static readonly System.Threading.Lock SendPacketHookSync = new();
        private static readonly System.Threading.Lock NativeStackWalkSync = new();

        // 注释保留：原本直接用 managed detour 的做法无法稳定拿到函数入口时的原始返回地址。
        // private static Hook<SendPacketInternalDelegate>? SendPacketInternalHook;

        private delegate ulong ReceivePacketInternalDelegate(PacketDispatcher* dispatcher, uint sourceId, byte* rawPacket);
        private static Hook<ReceivePacketInternalDelegate>? OnReceivePacketHook;

        // Zone queue-layer dequeue: char __fastcall sub_141D66A30(a1 = ZoneClient channel, a2 = desc).
        // Runs on the receive chain before OnReceivePacket unscrambles; the node buffer it fills is
        // still obfuscated and carries the exact length + source + target. See ZoneQueueDetour.
        private delegate byte ZoneQueueDelegate(nint a1, nint a2);
        private static Hook<ZoneQueueDelegate>? ZoneQueueHook;

        // 21-byte prologue signature, verified unique across the image (find_bytes -> 1 match).
        // The Chat twin sub_141D16090 shares this prologue except byte 4 (mov [rsp+0x10] vs [rsp+0x18]),
        // so this pattern already excludes it. No wildcards needed.
        private static readonly CompSig ZoneQueueSig = new(IDAToDalamud("48 89 5C 24 ? 57 48 83 EC ? 48 83 B9 ? ? ? ? ? 48 8B FA 48 8B D9 76 ? 48 8B 81 ? ? ? ? 4C 8B 00 49 8B 40 ? 48 89 42 ? BA ? ? ? ? 48 8B 81 ? ? ? ? 48 8B 08 4C 8B 01 48 FF 8B ? ? ? ? 48 8B 41 ? 4C 89 00 48 8B 41 ? 49 89 40 ? E8 ? ? ? ? EB ? 48 8B 49 ? 48 85 C9 74 ? E8 ? ? ? ? 84 C0 74 ? 48 8D 4C 24 ? 48 89 74 24"));

        private static Hook<ZoneBundleDecoder.DecompressDelegate>? DecompressZoneBundleHook;
        private readonly List<IDisposable> additionalChannelHooks = [];

        private delegate bool SendPacketDelegate(NetworkModuleProxy* module, byte* packet, uint a3, uint a4);
        private static readonly SendPacketDelegate? SendPacket = new CompSig("E8 ?? ?? ?? ?? 48 8B D6 48 8B CF E8 ?? ?? ?? ?? 48 8B 8C 24").GetDelegate<SendPacketDelegate>();

        public delegate void PreSendPacketDelegate(ref bool isPrevented, int opcode, ref byte* packet, ref ushort priority);
        public delegate void PostSendPacketDelegate(int opcode, byte* packet, ushort priority);

        public delegate void PreReceivePacketDelegate(ref bool isPrevented, int opcode, ref byte* packet);
        public delegate void PostReceivePacketDelegate(int opcode, byte* packet);

        public static string IDAToDalamud(string str) => str.Replace("?", "??");
        // PacketDispatcher.OnReceivePacket, verified against Zone vtable slot 1 in
        // CN 7.56h1/7.57/7.58 and global 7.51h2.
        // arg1 = PacketDispatcher (holds Key0/1/2), arg2 = source entity id, arg3 = raw IPC packet.
        // The opcode load [r8+2] uses r13d in older builds and r15d in 7.57/7.58.
        private static readonly CompSig PacketDispatcherSig = new(IDAToDalamud("48 89 5C 24 ? 55 56 57 41 54 41 55 41 56 41 57 48 8D AC 24 ? ? ? ? B8 ? ? ? ? E8 ? ? ? ? 48 2B E0 48 8B 05 ? ? ? ? 48 33 C4 48 89 85 ? ? ? ? 45 0F B7 ? 02"));

        public uint UpdatePositionInstance = 0;
        public uint UpdatePositionHandler = 0;

        public unsafe nint GetVFuncByName<T>(T* vtablePtr, string fieldName) where T : unmanaged
        {
            var vtType = typeof(T);
            var fi = vtType.GetField(fieldName, BindingFlags.Public | BindingFlags.Instance);
            if (fi == null)
                throw new MissingFieldException(vtType.FullName, fieldName);

            var offAttr = fi.GetCustomAttribute<FieldOffsetAttribute>();
            if (offAttr == null)
                throw new InvalidOperationException($"Field {fieldName} has no FieldOffset");

            var offset = offAttr.Value;

            return *(nint*)((byte*)vtablePtr + offset);
        }

        public NetRe(Configuration configuration)
        {
            config = configuration;
            config?.EnsureInitialized();
            CaptureEnabled = configuration.CaptureEnabled;
            var textBase = Plugin.SigScanner.Module.BaseAddress + checked((nint)Plugin.SigScanner.TextSectionOffset);
            var textSize = Plugin.SigScanner.TextSectionSize;
            var decoderAddress = ZoneBundleDecoder.ResolveTarget(
                textBase, textSize);
            // 特征匹配用 Dalamud 保存的原始 .text 副本：函数入口被 Hook 改写后（例如本插件上一次加载
            // 留下的 Hook），直接扫描进程内存会找不到入口特征，导致不重启游戏就无法重新加载插件。
            var scanBase = Plugin.SigScanner.IsCopy ? Plugin.SigScanner.TextSectionBase : textBase;
            var chatAddresses = ChannelPacketCapture.Resolve(textBase, textSize, PacketChannel.Chat, scanBase);
            var lobbyAddresses = ChannelPacketCapture.Resolve(textBase, textSize, PacketChannel.Lobby, scanBase);
            try
            {
                ActiveInstance = this;
                EnsureSendPacketInternalHook();

                OnReceivePacketHook ??= PacketDispatcherSig.GetHook<ReceivePacketInternalDelegate>(OnReceivePacketDetour);
                OnReceivePacketHook.Enable();

                ZoneQueueHook ??= ZoneQueueSig.GetHook<ZoneQueueDelegate>(ZoneQueueDetour);
                ZoneQueueHook.Enable();

                DecompressZoneBundleHook ??= Plugin.Hook.HookFromAddress<ZoneBundleDecoder.DecompressDelegate>(
                    decoderAddress, DecompressZoneBundleDetour);
                DecompressZoneBundleHook.Enable();
                Plugin.Log.Debug($"Zone bundle decoder hook at module+0x{decoderAddress - Plugin.SigScanner.Module.BaseAddress:X}.");

                InstallChannelHooks(PacketChannel.Chat, chatAddresses);
                InstallChannelHooks(PacketChannel.Lobby, lobbyAddresses);
                Plugin.Log.Debug("FFXIVNetworkPacketAnalysisTool Successfully Loaded.");
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            for (var i = additionalChannelHooks.Count - 1; i >= 0; i--)
                additionalChannelHooks[i].Dispose();
            additionalChannelHooks.Clear();

            SendPacketInternalAsmHook?.Disable();
            SendPacketInternalAsmHook?.Dispose();
            SendPacketInternalAsmHook = null;

            if (SendPacketCallerSlot != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(SendPacketCallerSlot);
                SendPacketCallerSlot = IntPtr.Zero;
            }

            if (SendPacketContextSlot != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(SendPacketContextSlot);
                SendPacketContextSlot = IntPtr.Zero;
            }

            OnReceivePacketHook?.Dispose();
            OnReceivePacketHook = null;

            ZoneQueueHook?.Dispose();
            ZoneQueueHook = null;

            DecompressZoneBundleHook?.Dispose();
            DecompressZoneBundleHook = null;

            if (ReferenceEquals(ActiveInstance, this))
            {
                ActiveInstance = null;
                LastPacketDispatcher = null;
            }

            Plugin.Log.Debug("FFXIVNetworkPacketAnalysisTool Successfully Uninstalled.");
        }

        public interface IGamePacket
        {
            public string Log();
            public void Send();
        }

        private void EnsureSendPacketInternalHook()
        {
            lock (SendPacketHookSync)
            {
                if (SendPacketInternalAsmHook != null)
                {
                    SendPacketInternalAsmHook.Enable();
                    return;
                }

                SendPacketCallerSlot = Marshal.AllocHGlobal(IntPtr.Size);
                Marshal.WriteIntPtr(SendPacketCallerSlot, IntPtr.Zero);
                if (SendPacketContextSlot == IntPtr.Zero)
                {
                    SendPacketContextSlot = Marshal.AllocHGlobal(Marshal.SizeOf<CONTEXT64>());
                }
                Marshal.StructureToPtr(default(CONTEXT64), SendPacketContextSlot, false);

                var target = SendPacketInternalSig.ScanText();
                var callback = (nint)(delegate* unmanaged<ZoneClient*, IntPtr, uint, uint, byte, void>)&SendPacketInternalAsmCallback;
                var asm = BuildSendPacketInternalAsmStub(target, SendPacketCallerSlot, SendPacketContextSlot, callback);

                SendPacketInternalAsmHook = new AsmHook(
                    target,
                    asm,
                    "FFXIV NPATool SendPacketInternal Caller Hook",
                    AsmHookBehaviour.ExecuteFirst);
                SendPacketInternalAsmHook.Enable();
            }
        }

        private static byte[] BuildSendPacketInternalAsmStub(nint target, IntPtr callerSlot, IntPtr contextSlot, nint callback)
        {
            using var stream = new System.IO.MemoryStream();
            using var writer = new System.IO.BinaryWriter(stream);

            // save original context for StackWalk64 seeding
            // mov r10, contextSlot
            writer.Write(new byte[] { 0x49, 0xBA });
            writer.Write(contextSlot.ToInt64());
            // mov dword ptr [r10+0x30], 0x0010000B
            writer.Write(new byte[] { 0x41, 0xC7, 0x42, 0x30, 0x0B, 0x00, 0x10, 0x00 });
            // mov [r10+0x90], rbx
            writer.Write(new byte[] { 0x49, 0x89, 0x9A, 0x90, 0x00, 0x00, 0x00 });
            // mov [r10+0x98], rsp
            writer.Write(new byte[] { 0x49, 0x89, 0xA2, 0x98, 0x00, 0x00, 0x00 });
            // mov [r10+0xA0], rbp
            writer.Write(new byte[] { 0x49, 0x89, 0xAA, 0xA0, 0x00, 0x00, 0x00 });
            // mov [r10+0xA8], rsi
            writer.Write(new byte[] { 0x49, 0x89, 0xB2, 0xA8, 0x00, 0x00, 0x00 });
            // mov [r10+0xB0], rdi
            writer.Write(new byte[] { 0x49, 0x89, 0xBA, 0xB0, 0x00, 0x00, 0x00 });
            // mov [r10+0xD8], r12
            writer.Write(new byte[] { 0x4D, 0x89, 0xA2, 0xD8, 0x00, 0x00, 0x00 });
            // mov [r10+0xE0], r13
            writer.Write(new byte[] { 0x4D, 0x89, 0xAA, 0xE0, 0x00, 0x00, 0x00 });
            // mov [r10+0xE8], r14
            writer.Write(new byte[] { 0x4D, 0x89, 0xB2, 0xE8, 0x00, 0x00, 0x00 });
            // mov [r10+0xF0], r15
            writer.Write(new byte[] { 0x4D, 0x89, 0xBA, 0xF0, 0x00, 0x00, 0x00 });
            // mov r11, target
            writer.Write(new byte[] { 0x49, 0xBB });
            writer.Write(target.ToInt64());
            // mov [r10+0xF8], r11
            writer.Write(new byte[] { 0x4D, 0x89, 0x9A, 0xF8, 0x00, 0x00, 0x00 });

            // sub rsp, 0x58
            writer.Write(new byte[] { 0x48, 0x83, 0xEC, 0x58 });
            // mov [rsp+0x28], rcx
            writer.Write(new byte[] { 0x48, 0x89, 0x4C, 0x24, 0x28 });
            // mov [rsp+0x30], rdx
            writer.Write(new byte[] { 0x48, 0x89, 0x54, 0x24, 0x30 });
            // mov [rsp+0x38], r8
            writer.Write(new byte[] { 0x4C, 0x89, 0x44, 0x24, 0x38 });
            // mov [rsp+0x40], r9
            writer.Write(new byte[] { 0x4C, 0x89, 0x4C, 0x24, 0x40 });
            // mov rax, [rsp+0x58]
            writer.Write(new byte[] { 0x48, 0x8B, 0x44, 0x24, 0x58 });
            // mov [callerSlot], rax
            writer.Write((byte)0x48);
            writer.Write((byte)0xA3);
            writer.Write(callerSlot.ToInt64());
            // mov rax, [rsp+0x80]
            writer.Write(new byte[] { 0x48, 0x8B, 0x84, 0x24, 0x80, 0x00, 0x00, 0x00 });
            // mov [rsp+0x20], rax
            writer.Write(new byte[] { 0x48, 0x89, 0x44, 0x24, 0x20 });
            // mov rax, callback
            writer.Write((byte)0x48);
            writer.Write((byte)0xB8);
            writer.Write(callback.ToInt64());
            // call rax
            writer.Write(new byte[] { 0xFF, 0xD0 });
            // mov rcx, [rsp+0x28]
            writer.Write(new byte[] { 0x48, 0x8B, 0x4C, 0x24, 0x28 });
            // mov rdx, [rsp+0x30]
            writer.Write(new byte[] { 0x48, 0x8B, 0x54, 0x24, 0x30 });
            // mov r8, [rsp+0x38]
            writer.Write(new byte[] { 0x4C, 0x8B, 0x44, 0x24, 0x38 });
            // mov r9, [rsp+0x40]
            writer.Write(new byte[] { 0x4C, 0x8B, 0x4C, 0x24, 0x40 });
            // add rsp, 0x58
            writer.Write(new byte[] { 0x48, 0x83, 0xC4, 0x58 });

            return stream.ToArray();
        }

        [UnmanagedCallersOnly]
        private static void SendPacketInternalAsmCallback(ZoneClient* module, IntPtr packet, uint a3, uint a4, byte priority)
        {
            try
            {
                ActiveInstance?.HandleSendPacketInternal(packet, priority != 0);
            }
            catch (Exception ex)
            {
                try
                {
                    Plugin.Log.Error(ex, "SendPacketInternalAsmCallback failed.");
                }
                catch
                {
                }
            }
        }

        private void HandleSendPacketInternal(IntPtr packet, bool priority)
        {
            var opcode = *(ushort*)packet;

            if (ShouldLogSendPacketCaller(opcode))
            {
                var caller = SendPacketCallerSlot != IntPtr.Zero
                    ? Marshal.ReadIntPtr(SendPacketCallerSlot)
                    : IntPtr.Zero;
                LogSendPacketCaller(opcode, priority, caller);
            }

            if (!CaptureEnabled)
                return;

            var payloadLen = *(uint*)(packet + 8);            // 纯 payload 长
            var totalLen = payloadLen + 0x10;                 // +16 游戏头

            CapturePacket(opcode, packet, (int)totalLen, (ushort)(priority ? 1 : 0), PacketDirection.Send, SegmentType.Ipc);
        }

        private void LogSendPacketCaller(ushort opcode, bool priority, IntPtr caller)
        {
            List<string> stackLines;
            try
            {
                stackLines = CaptureSavedSendNativeStackTrace(NativeStackTraceMaxFrames);
            }
            catch (Exception ex)
            {
                Plugin.Log.Warning(ex, "CaptureSavedSendNativeStackTrace failed.");
                return;
            }

            var stackText = stackLines.Count == 0
                ? "<empty>"
                : string.Join(Environment.NewLine, stackLines.Select((frame, index) => $"#{index:D2} {frame}"));

            Plugin.Log.Information(
                "SendPacketInternal stack | opcode=0x{Opcode:X4} | name={OpcodeName} | priority={Priority} | caller={Caller}{NewLine}{Stack}",
                opcode,
                GetUpOpcodeName(opcode),
                priority ? 1 : 0,
                FormatNativeFrame(caller),
                Environment.NewLine,
                stackText);
        }

        private bool ShouldLogSendPacketCaller(ushort opcode)
        {
            var cfg = config;
            if (cfg == null || !cfg.LogSendPacketNativeCallstack)
            {
                return false;
            }

            return TryParseOpcodeFilter(cfg.LogSendPacketOpcodeFilter, out var filterOpcode)
                && filterOpcode == opcode;
        }

        private static bool TryParseOpcodeFilter(string? text, out ushort opcode)
        {
            opcode = 0;

            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }

            var normalized = text.Trim();

            if (normalized.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                normalized = normalized[2..];
                return ushort.TryParse(normalized, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out opcode);
            }

            if (normalized.EndsWith("h", StringComparison.OrdinalIgnoreCase))
            {
                normalized = normalized[..^1];
                return ushort.TryParse(normalized, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out opcode);
            }

            if (ushort.TryParse(normalized, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out opcode))
            {
                return true;
            }

            return ushort.TryParse(normalized, NumberStyles.Integer, CultureInfo.InvariantCulture, out opcode);
        }

        private static string FormatNativeFrame(IntPtr address)
        {
            if (address == IntPtr.Zero)
            {
                return "<empty>";
            }

            var absoluteAddress = address.ToInt64();

            foreach (var module in CachedProcessModules.Value)
            {
                var moduleBase = module.BaseAddress.ToInt64();
                var moduleEnd = moduleBase + module.ModuleMemorySize;
                if (absoluteAddress >= moduleBase && absoluteAddress < moduleEnd)
                {
                    return $"{module.ModuleName}+0x{absoluteAddress - moduleBase:X}";
                }
            }

            return $"0x{absoluteAddress:X}";
        }

        [DllImport("ntdll.dll")]
        private static extern IntPtr RtlLookupFunctionEntry(
            ulong controlPc,
            out ulong imageBase,
            IntPtr historyTable);

        [DllImport("ntdll.dll")]
        private static extern IntPtr RtlVirtualUnwind(
            uint handlerType,
            ulong imageBase,
            ulong controlPc,
            IntPtr functionEntry,
            ref CONTEXT64 contextRecord,
            ref IntPtr handlerData,
            ref ulong establisherFrame,
            ref KNONVOLATILE_CONTEXT_POINTERS contextPointers);

        [DllImport("kernel32.dll")]
        private static extern void RtlCaptureContext(ref CONTEXT64 contextRecord);

        private static ulong ReadPointer(ulong address)
        {
            return (ulong)Marshal.ReadInt64(new IntPtr((long)address));
        }

        private const uint UNW_FLAG_NHANDLER = 0;

        private static List<string> CaptureSavedSendNativeStackTrace(int maxFrames)
        {
            lock (NativeStackWalkSync)
            {
                if (SendPacketContextSlot == IntPtr.Zero)
                {
                    return [];
                }

                var context = Marshal.PtrToStructure<CONTEXT64>(SendPacketContextSlot);
                return CaptureNativeStackTrace(context, maxFrames);
            }
        }

        private static List<string> CaptureCurrentNativeStackTrace(int maxFrames)
        {
            lock (NativeStackWalkSync)
            {
                var context = default(CONTEXT64);
                RtlCaptureContext(ref context);
                return CaptureNativeStackTrace(context, maxFrames);
            }
        }

        private static List<string> CaptureNativeStackTrace(CONTEXT64 context, int maxFrames)
        {
            var frames = new List<string>(maxFrames);

            for (int i = 0; i < maxFrames; i++)
            {
                if (context.Rip == 0)
                {
                    break;
                }

                frames.Add(FormatNativeFrame(new IntPtr((long)context.Rip)));

                var imageBase = 0UL;
                var handlerData = IntPtr.Zero;
                var establisherFrame = 0UL;
                var runtimeFunction = RtlLookupFunctionEntry(context.Rip, out imageBase, IntPtr.Zero);

                if (runtimeFunction == IntPtr.Zero)
                {
                    if (context.Rsp == 0)
                    {
                        break;
                    }

                    ulong returnAddress;
                    try
                    {
                        returnAddress = ReadPointer(context.Rsp);
                    }
                    catch
                    {
                        break;
                    }

                    if (returnAddress == 0)
                    {
                        break;
                    }

                    context.Rip = returnAddress;
                    context.Rsp += 8;
                    continue;
                }

                var nvContext = new KNONVOLATILE_CONTEXT_POINTERS();
                RtlVirtualUnwind(
                    UNW_FLAG_NHANDLER,
                    imageBase,
                    context.Rip,
                    runtimeFunction,
                    ref context,
                    ref handlerData,
                    ref establisherFrame,
                    ref nvContext);

                if (context.Rip == 0)
                {
                    break;
                }
            }

            return frames;
        }

        [StructLayout(LayoutKind.Explicit, Size = 0x4D0)]
        private struct CONTEXT64
        {
            [FieldOffset(0x30)] public uint ContextFlags;
            [FieldOffset(0x34)] public uint MxCsr;
            [FieldOffset(0x78)] public ulong Rax;
            [FieldOffset(0x80)] public ulong Rcx;
            [FieldOffset(0x88)] public ulong Rdx;
            [FieldOffset(0x90)] public ulong Rbx;
            [FieldOffset(0x98)] public ulong Rsp;
            [FieldOffset(0xA0)] public ulong Rbp;
            [FieldOffset(0xA8)] public ulong Rsi;
            [FieldOffset(0xB0)] public ulong Rdi;
            [FieldOffset(0xB8)] public ulong R8;
            [FieldOffset(0xC0)] public ulong R9;
            [FieldOffset(0xC8)] public ulong R10;
            [FieldOffset(0xD0)] public ulong R11;
            [FieldOffset(0xD8)] public ulong R12;
            [FieldOffset(0xE0)] public ulong R13;
            [FieldOffset(0xE8)] public ulong R14;
            [FieldOffset(0xF0)] public ulong R15;
            [FieldOffset(0xF8)] public ulong Rip;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KNONVOLATILE_CONTEXT_POINTERS
        {
            public IntPtr FloatingContext;
            public IntPtr IntegerContext;
        }

        #region Receive Hook

        private void InstallChannelHooks(PacketChannel channel, ChannelPacketCapture.Addresses addresses)
        {
            Hook<ChannelPacketCapture.ReceiveDelegate>? receive = null;
            receive = Plugin.Hook.HookFromAddress<ChannelPacketCapture.ReceiveDelegate>(addresses.Receive, (client, descriptor) =>
            {
                var result = receive!.Original(client, descriptor);
                try
                {
                    if (CaptureEnabled && result != 0 && descriptor != 0)
                        CaptureChannelNode(channel, PacketDirection.Receive, Marshal.ReadIntPtr(descriptor, 0x10), 0);
                }
                catch (Exception ex)
                {
                    Plugin.Log.Error(ex, $"{channel} receive capture failed.");
                }
                return result;
            });
            additionalChannelHooks.Add(receive);

            Hook<ChannelPacketCapture.SendDelegate>? send = null;
            send = Plugin.Hook.HookFromAddress<ChannelPacketCapture.SendDelegate>(addresses.Send, (queue, node, priority) =>
            {
                try
                {
                    if (CaptureEnabled)
                        CaptureChannelNode(channel, PacketDirection.Send, node, priority);
                }
                catch (Exception ex)
                {
                    Plugin.Log.Error(ex, $"{channel} send capture failed.");
                }
                // The queue owns the node and can free it before returning.
                send!.Original(queue, node, priority);
            });
            additionalChannelHooks.Add(send);

            Hook<ZoneBundleDecoder.DecompressDelegate>? decoder = null;
            decoder = Plugin.Hook.HookFromAddress<ZoneBundleDecoder.DecompressDelegate>(addresses.Decoder,
                (state, scratch, scratchSize, context, contextId) =>
                {
                    var result = decoder!.Original(state, scratch, scratchSize, context, contextId);
                    CaptureControlSegment(state, channel);
                    return result;
                });
            additionalChannelHooks.Add(decoder);

            receive.Enable();
            send.Enable();
            decoder.Enable();
            var module = Plugin.SigScanner.Module.BaseAddress;
            Plugin.Log.Debug($"{channel} hooks: receive +0x{addresses.Receive - module:X}, send +0x{addresses.Send - module:X}, decoder +0x{addresses.Decoder - module:X}.");
        }

        private void CaptureChannelNode(PacketChannel channel, PacketDirection direction, nint node, ushort priority)
        {
            if (ChannelPacketCapture.TryReadNode(node, channel, out var packet))
                CapturePacket(packet.Opcode, packet.Data, packet.Length, priority, direction,
                    SegmentType.Ipc, packet.SourceId, packet.TargetId, channel);
        }

        private nint DecompressZoneBundleDetour(nint state, nint scratch, uint scratchSize, nint context, ulong decoderContextId)
        {
            var result = DecompressZoneBundleHook!.Original(state, scratch, scratchSize, context, decoderContextId);
            CaptureControlSegment(state, PacketChannel.Zone);
            return result;
        }

        private void CaptureControlSegment(nint state, PacketChannel channel)
        {
            try
            {
                if (CaptureEnabled && ZoneBundleDecoder.TryReadControlSegment(state, out var segment))
                {
                    CapturePacket(0, segment.Payload, segment.Length, 0,
                        PacketDirection.Receive, segment.Type, segment.SourceId, segment.TargetId, channel);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, $"{channel} control segment capture failed.");
            }
        }

        // Hook 1 — PacketDispatcher::OnReceivePacket. This is where the packet is finally
        // unscrambled (into a private stack copy; the source buffer stays obfuscated). We no
        // longer capture here — capture happens at the queue layer where the exact length,
        // source and target are available. This detour only caches the dispatcher so the
        // unscrambler can read live key material (Key0/1/2).
        //
        // The key is persistent state on the dispatcher (not rebuilt per packet), and the
        // obfuscation-negotiation packet (opcode 0xD7) also flows through here before any
        // business packet needs unscrambling, so a cached dispatcher pointer stays valid
        // across packets.
        //
        // Only the Zone dispatcher and Zone IPC packets participate in this unscrambler.
        private ulong OnReceivePacketDetour(PacketDispatcher* dispatcher, uint sourceId, byte* rawPacket)
        {
            try
            {
                if (dispatcher != null)
                {
                    LastPacketDispatcher = dispatcher;
                }
            }
            catch
            {
            }

            return OnReceivePacketHook!.Original(dispatcher, sourceId, rawPacket);
        }

        // Hook 2 — Zone queue-layer dequeue (sub_141D66A30). The transport layer has already
        // copied the segment body verbatim (obfuscated) into a node and back-filled
        // source/target/len. This detour runs Original first so the node is populated/dequeued,
        // then reads the node to capture the exact length + source + target + obfuscated dataBuf.
        // The captured ciphertext is then unscrambled in CapturePacket using the key cached by
        // Hook 1.
        //
        // Node layout (from IDA sub_141D66A30 / sub_1420E5110): desc a2 -> node = *(a2 + 0x10);
        //   node+0x20 source, node+0x24 target, node+0x30 len (16-byte IPC data header + body),
        //   node+0x38 dataBuf (obfuscated; opcode at +0x02, body at +0x10).
        // The +0x30 length matches PacketUnscrambler's assumption that RawData starts at the IPC
        // header, so dataBuf + len can be passed straight through without adjusting offsets.
        //
        // Chat and Lobby use their own dequeue hooks in InstallChannelHooks.
        private byte ZoneQueueDetour(nint a1, nint a2)
        {
            var result = ZoneQueueHook!.Original(a1, a2);
            try
            {
                if (CaptureEnabled && result != 0 && a2 != 0)
                {
                    var node = Marshal.ReadIntPtr(a2, 0x10);
                    if (node != 0)
                    {
                        var source = (uint)Marshal.ReadInt32(node, 0x20);
                        var target = (uint)Marshal.ReadInt32(node, 0x24);
                        var len = Marshal.ReadInt32(node, 0x30);        // exact dataBuf length (incl. 16-byte IPC data header)
                        var dataBuf = Marshal.ReadIntPtr(node, 0x38);   // obfuscated; opcode@+2, body@+0x10
                        if (dataBuf != 0 && len >= 0x10 && len < 0x100000)
                        {
                            var opcode = (ushort)Marshal.ReadInt16(dataBuf, 2);
                            CapturePacket(opcode, dataBuf, len, 0, PacketDirection.Receive, SegmentType.Ipc, source, target);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.Error(ex, "ZoneQueueDetour failed.");
            }

            return result;
        }

        #endregion



        private string GetUpOpcodeName(ushort opcode)
        {
            var cfg = config;
            if (cfg == null)
            {
                return "Unknown";
            }

            var upOpcodes = cfg.UpOpcodes ??= new Dictionary<int, string>();
            if (upOpcodes.TryGetValue(opcode, out var name) && !string.IsNullOrWhiteSpace(name))
            {
                return name;
            }
            return "Unknown";
        }

        private string GetDownOpcodeName(ushort opcode)
        {
            var cfg = config;
            if (cfg == null)
            {
                return "Unknown";
            }

            var downOpcodes = cfg.DownOpcodes ??= new Dictionary<int, string>();
            if (downOpcodes.TryGetValue(opcode, out var name) && !string.IsNullOrWhiteSpace(name))
            {
                return name;
            }
            return "Unknown";
        }

        private bool TryGetReceivePacketId(ushort opcode, out int packetId)
        {
            if (downOpcodePacketIdCache.TryGetValue(opcode, out packetId))
            {
                return packetId >= 0;
            }

            if (localDownOpcodeParser.TryGetPacketId(opcode, out packetId, out _))
            {
                downOpcodePacketIdCache[opcode] = packetId;
                return true;
            }

            downOpcodePacketIdCache[opcode] = -1;
            return false;
        }

        private static bool TryGetReceiveHandlerAddress(nint dispatcher, int packetId, out IntPtr handlerAddress)
        {
            handlerAddress = IntPtr.Zero;
            if (dispatcher == 0 || packetId < 0)
            {
                return false;
            }

            try
            {
                var vtable = *(nint**)dispatcher;
                if (vtable == null)
                {
                    return false;
                }

                handlerAddress = new IntPtr(vtable[packetId + 2]);
                return handlerAddress != IntPtr.Zero;
            }
            catch
            {
                handlerAddress = IntPtr.Zero;
                return false;
            }
        }

        private void CapturePacket(ushort opcode, IntPtr packet, int length, ushort priority, PacketDirection direction, SegmentType segType = SegmentType.None, uint sourceID = 0, uint targetID = 0, PacketChannel channel = PacketChannel.Zone)
        {
            try
            {
                if (PacketQueue.Count >= MaxQueueSize)
                {
                    return;
                }

                var packetInfo = new PacketInfo
                {
                    Channel = channel,
                    Segment = segType,
                    SessionId = DateTime.Now.Ticks,
                    Timestamp = DateTime.Now,
                    Direction = direction,
                    Opcode = opcode,
                    OpcodeName = segType != SegmentType.Ipc ? segType.ToString()
                        : channel != PacketChannel.Zone ? ChannelOpcodeMap.Resolve(channel, direction, opcode)
                        : direction == PacketDirection.Send ? GetUpOpcodeName(opcode) : GetDownOpcodeName(opcode),
                    RawData = PacketInfo.CloneData((byte*)packet, length),
                    PacketLength = (uint)length,
                    Priority = priority,
                    SourceID = sourceID,
                    TargetID = targetID
                };

                // Down IPC packets arrive obfuscated; unscramble the captured copy in place.
                if (channel == PacketChannel.Zone && direction == PacketDirection.Receive && segType == SegmentType.Ipc)
                {
                    PacketUnscrambler.TryUnscramble(packetInfo);
                }

                PacketQueue.Enqueue(packetInfo);
            }
            catch
            {
            }
        }
    }
}
