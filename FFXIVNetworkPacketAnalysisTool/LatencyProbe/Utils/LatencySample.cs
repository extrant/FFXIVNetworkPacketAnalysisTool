using System;

namespace FFXIVLatencyProbe.Utils;

public readonly record struct LatencySample(DateTimeOffset Time, double Milliseconds);
