using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Linq;
using System.Collections.Concurrent;
using System.Threading;
using FFXIVClientStructs.FFXIV.Client.Network;
using FFXIVClientStructs.FFXIV.Client.System.Framework;
using FFXIVClientStructs.FFXIV.Application.Network;
using Dalamud.Hooking;
using FFXIVLatencyProbe.PacketStructures;

namespace FFXIVLatencyProbe.Utils;

/// <summary>Minimal hooks: call original first, then record only PingReq/PingRsp timestamps.</summary>
public unsafe sealed class LatencyMonitor : IDisposable
{
    private const ushort RequestOpcode = 0x00A5;
    private const ushort ResponseOpcode = 0x024D;
    private readonly object gate = new();
    private readonly Dictionary<uint, Queue<long>> pending = new();
    private readonly ConcurrentQueue<double> completedSamples = new();
    private readonly Queue<LatencySample> samples = new();
    private readonly Configuration config;
    private Hook<SendPacketInternalDelegate>? sendHook;
    private Hook<ReceivePacketInternalDelegate>? receiveHook;
    private long lastTest;
    private int dropped;
    private int completed;
    private int sent;
    private long lastTimeoutSweep;

    private delegate bool SendPacketInternalDelegate(ZoneClient* zoneClient, IntPtr packet, uint a1, uint a2, bool a3);
    private delegate void ReceivePacketInternalDelegate(PacketDispatcher* dispatcher, uint targetId, byte* packet);

    public IReadOnlyList<LatencySample> Samples { get { lock (gate) return samples.ToArray(); } }
    public double CurrentMs { get; private set; }
    public double AverageMs { get; private set; }
    public double MinMs { get; private set; }
    public double MaxMs { get; private set; }
    public int Lost => Volatile.Read(ref dropped);
    public int PendingCount { get { lock (gate) { var count = 0; foreach (var q in pending.Values) count += q.Count; return count; } } }
    public double LossPercent
    {
        get
        {
            var finished = Volatile.Read(ref completed) + Volatile.Read(ref dropped);
            return finished == 0 ? 0 : Volatile.Read(ref dropped) * 100.0 / finished;
        }
    }

    public LatencyMonitor(Configuration config)
    {
        this.config = config;
        var sig = new CompSig("48 83 EC ?? 48 8B 89 ?? ?? ?? ?? 48 85 C9 74 ?? 44 89 44 24 ?? 4C 8D 44 24 ?? 44 89 4C 24 ?? 44 0F B6 4C 24");
        sendHook = sig.GetHook<SendPacketInternalDelegate>(OnSend);
        sendHook.Enable();
        receiveHook = Plugin.Hook.HookFromAddress<ReceivePacketInternalDelegate>(GetReceiveAddress(), OnReceive);
        receiveHook.Enable();
    }

    private static nint GetReceiveAddress() => GetVFuncByName(PacketDispatcher.StaticVirtualTablePointer, "OnReceivePacket");
    private static nint GetVFuncByName<T>(T* ptr, string name) where T : unmanaged
    {
        var field = typeof(T).GetField(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)!;
        var offset = field.GetCustomAttribute<System.Runtime.InteropServices.FieldOffsetAttribute>()!.Value;
        return *(nint*)((byte*)ptr + offset);
    }

    private bool OnSend(ZoneClient* client, IntPtr packet, uint a1, uint a2, bool a3)
    {
        var result = sendHook!.Original(client, packet, a1, a2, a3);
        if (packet == IntPtr.Zero || *(ushort*)packet != RequestOpcode) return result;
        var now = Stopwatch.GetTimestamp();
        var token = *(uint*)((byte*)packet + 0x20);
        Interlocked.Increment(ref sent);
        lock (gate)
        {
            if (!pending.TryGetValue(token, out var requests)) pending[token] = requests = new Queue<long>();
            requests.Enqueue(now);
        }
        return result;
    }

    private void OnReceive(PacketDispatcher* dispatcher, uint targetId, byte* packet)
    {
        receiveHook!.Original(dispatcher, targetId, packet);
        var basePtr = packet - 16;
        if (Marshal.ReadInt16((nint)basePtr, 18) != ResponseOpcode) return;
        var now = Stopwatch.GetTimestamp();
        var token = *(uint*)(basePtr + 0x20);
        long start;
        lock (gate)
        {
            if (!pending.TryGetValue(token, out var requests) || requests.Count == 0) return;
            start = requests.Dequeue();
            if (requests.Count == 0) pending.Remove(token);
        }
        completedSamples.Enqueue((now - start) * 1000.0 / Stopwatch.Frequency);
    }

    private void AddSample(double ms)
    {
        CurrentMs = ms;
        samples.Enqueue(new LatencySample(DateTimeOffset.Now, ms));
        while (samples.Count > Math.Max(10, config.HistorySize)) samples.Dequeue();
        var values = samples.ToArray();
        AverageMs = 0; MinMs = double.MaxValue; MaxMs = 0;
        foreach (var x in values) { AverageMs += x.Milliseconds; MinMs = Math.Min(MinMs, x.Milliseconds); MaxMs = Math.Max(MaxMs, x.Milliseconds); }
        if (values.Length > 0) AverageMs /= values.Length;
    }

    public void Tick(long now)
    {
        while (completedSamples.TryDequeue(out var ms))
        {
            AddSample(ms);
            Interlocked.Increment(ref completed);
        }

        if (now - lastTimeoutSweep >= Stopwatch.Frequency)
        {
            lastTimeoutSweep = now;
            lock (gate)
            {
                var timeout = 10L * Stopwatch.Frequency;
                foreach (var key in pending.Keys.ToArray())
                {
                    var requests = pending[key];
                    while (requests.Count > 0 && now - requests.Peek() > timeout)
                    {
                        requests.Dequeue();
                        Interlocked.Increment(ref dropped);
                    }
                    if (requests.Count == 0) pending.Remove(key);
                }
            }
        }
        if (!config.AutoTest) return;
        // Avoid adding traffic while previous probes are outstanding.
        if (PendingCount >= 2) return;
        var intervalTicks = Math.Max(10L, config.IntervalMilliseconds) * Stopwatch.Frequency / 1000L;
        if (now - Interlocked.Read(ref lastTest) < intervalTicks) return;
        Interlocked.Exchange(ref lastTest, now);
        SendTest();
    }

    public void SendTest()
    {
        var fw = Framework.Instance();
        if (fw == null || fw->NetworkModuleProxy == null) return;
        var packet = new OutboundPingPacket
        {
            Opcode = RequestOpcode,
            PayloadLength = 0x1C,
        };
        if (!config.ZeroPayload)
        {
            packet.Payload.TimeMs = unchecked((uint)(Stopwatch.GetTimestamp() * 1000L / Stopwatch.Frequency));
            packet.Payload.PingMs = AverageMs > 0
                ? (uint)Math.Clamp(Math.Round(AverageMs), 0, uint.MaxValue)
                : 80u;

            var localPlayer = Plugin.ObjectTable.LocalPlayer;
            if (localPlayer is not null)
            {
                packet.Payload.X = localPlayer.Position.X;
                packet.Payload.Y = localPlayer.Position.Y;
                packet.Payload.Z = localPlayer.Position.Z;
                packet.Payload.Rotation = localPlayer.Rotation;
            }
        }
        NetManagerBridge.Send(fw->NetworkModuleProxy, (byte*)&packet);
    }

    public void Dispose() { sendHook?.Dispose(); receiveHook?.Dispose(); }
}

internal static unsafe class NetManagerBridge
{
    private const string SendZonePacketCallSig = "E8 ?? ?? ?? ?? 84 ?? 74 ?? 48 ?? ?? C7 87";
    private delegate bool SendZonePacketDelegate(ZoneClient* zoneClient, byte* packet, uint a3, uint a4, bool immediate);
    private static readonly SendZonePacketDelegate SendZonePacket = ResolveSendZonePacket();

    public static bool Send(NetworkModuleProxy* module, byte* packet)
    {
        if (module == null || module->NetworkModule == null) return false;

        var zoneClient = *(ZoneClient**)((byte*)module->NetworkModule + 0xA70);
        return zoneClient != null && SendZonePacket(zoneClient, packet, 0, 0, true);
    }

    private static SendZonePacketDelegate ResolveSendZonePacket()
    {
        var callSite = Plugin.SigScanner.ScanText(SendZonePacketCallSig);
        if (callSite == nint.Zero)
            throw new InvalidOperationException("send_zone_packet signature not found.");

        var ptr = (byte*)callSite;
        var address = *ptr == 0xE8
            ? (nint)(ptr + 5 + *(int*)(ptr + 1))
            : callSite;
        return Marshal.GetDelegateForFunctionPointer<SendZonePacketDelegate>(address);
    }
}

internal sealed record CompSig(string Signature)
{
    public nint ScanText() => Plugin.SigScanner.ScanText(Signature);
    public T GetDelegate<T>() where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(ScanText());
    public Hook<T> GetHook<T>(T detour) where T : Delegate => Plugin.Hook.HookFromSignature(Signature, detour);
}
