using Dalamud.Configuration;
using System;

namespace FFXIVLatencyProbe;

public sealed class Configuration : IPluginConfiguration
{
    public int Version { get; set; } = 2;
    public bool AutoTest { get; set; }
    public int IntervalMilliseconds { get; set; } = 1000;
    // Retained only so version 1 configurations can be migrated without losing their interval.
    public int IntervalSeconds { get; set; } = 10;
    public int HistorySize { get; set; } = 120;
    public bool ZeroPayload { get; set; }

    public bool Migrate()
    {
        var changed = false;
        if (Version < 2)
        {
            IntervalMilliseconds = (int)Math.Clamp(Math.Max(1L, IntervalSeconds) * 1000L, 10L, 3_600_000L);
            Version = 2;
            changed = true;
        }

        var clampedInterval = Math.Clamp(IntervalMilliseconds, 10, 3_600_000);
        if (clampedInterval != IntervalMilliseconds)
        {
            IntervalMilliseconds = clampedInterval;
            changed = true;
        }

        return changed;
    }

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
