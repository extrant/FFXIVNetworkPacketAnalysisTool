using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Windowing;
using FFXIVLatencyProbe.Utils;
using System;
using System.Linq;
using System.Numerics;

namespace FFXIVLatencyProbe.Windows;

public sealed class LatencyWindow : Window
{
    private static readonly Vector4 Good = new(0.20f, 0.88f, 0.55f, 1f);
    private static readonly Vector4 Fair = new(1f, 0.72f, 0.20f, 1f);
    private static readonly Vector4 Poor = new(1f, 0.35f, 0.32f, 1f);
    private static readonly Vector4 Muted = new(0.58f, 0.64f, 0.72f, 1f);

    private readonly Plugin plugin;
    private int intervalMilliseconds;

    public LatencyWindow(Plugin plugin) : base("网络延迟###FFXIVLatencyProbe")
    {
        this.plugin = plugin;
        Size = new Vector2(680, 470);
        SizeCondition = ImGuiCond.FirstUseEver;
        Flags |= ImGuiWindowFlags.NoCollapse;
        intervalMilliseconds = plugin.Configuration.IntervalMilliseconds;
    }

    public override void Draw()
    {
        var monitor = plugin.Monitor;
        var samples = monitor.Samples.ToArray();
        var hasSamples = samples.Length > 0;

        DrawCurrentLatency(monitor.CurrentMs, hasSamples);
        DrawStatistics(monitor, hasSamples, samples.Length);

        ImGui.Dummy(new Vector2(0, 4));
        DrawChart(samples);
        ImGui.Dummy(new Vector2(0, 6));

        DrawControls(monitor);
    }

    private static void DrawCurrentLatency(double currentMs, bool hasSamples)
    {
        var color = hasSamples ? GetLatencyColor(currentMs) : Muted;
        var value = hasSamples ? $"{currentMs:0.0} ms" : "-- ms";
        var state = !hasSamples ? "等待数据" : currentMs <= 80 ? "良好" : currentMs <= 150 ? "一般" : "较高";

        ImGui.TextColored(color, value);
        ImGui.SameLine();
        ImGui.TextColored(color, state);
    }

    private static void DrawStatistics(LatencyMonitor monitor, bool hasSamples, int sampleCount)
    {
        var flags = ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.BordersInnerV;
        if (!ImGui.BeginTable("##latency_stats", 6, flags)) return;

        DrawStat("平均", hasSamples ? $"{monitor.AverageMs:0.0} ms" : "--");
        DrawStat("最低", hasSamples ? $"{monitor.MinMs:0.0} ms" : "--");
        DrawStat("最高", hasSamples ? $"{monitor.MaxMs:0.0} ms" : "--");
        DrawStat("丢包", $"{monitor.LossPercent:0.#}%");
        DrawStat("待响应", monitor.PendingCount.ToString());
        DrawStat("样本", sampleCount.ToString());

        ImGui.EndTable();
    }

    private static void DrawStat(string label, string value)
    {
        ImGui.TableNextColumn();
        ImGui.TextColored(Muted, label);
        ImGui.Text(value);
    }

    private static void DrawChart(LatencySample[] samples)
    {
        var available = ImGui.GetContentRegionAvail();
        var size = new Vector2(Math.Max(1, available.X), Math.Clamp(available.Y - 88, 190, 285));
        var origin = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##latency_chart", size);

        var draw = ImGui.GetWindowDrawList();
        var bg = ImGui.ColorConvertFloat4ToU32(new Vector4(0.045f, 0.055f, 0.075f, 0.96f));
        var border = ImGui.ColorConvertFloat4ToU32(new Vector4(0.25f, 0.29f, 0.36f, 0.9f));
        var grid = ImGui.ColorConvertFloat4ToU32(new Vector4(0.22f, 0.25f, 0.31f, 0.65f));
        var label = ImGui.ColorConvertFloat4ToU32(Muted);

        draw.AddRectFilled(origin, origin + size, bg, 4f);
        draw.AddRect(origin, origin + size, border, 4f, ImDrawFlags.None, 1f);

        var plotMin = origin + new Vector2(45, 12);
        var plotMax = origin + size - new Vector2(12, 25);
        var plotWidth = Math.Max(1, plotMax.X - plotMin.X);
        var plotHeight = Math.Max(1, plotMax.Y - plotMin.Y);

        var highest = samples.Length == 0 ? 0 : samples.Max(x => x.Milliseconds);
        var yMax = Math.Max(100, Math.Ceiling((highest + 20) / 50) * 50);

        FillLatencyBand(draw, plotMin, plotMax, yMax, 0, 80, new Vector4(0.10f, 0.52f, 0.32f, 0.10f));
        FillLatencyBand(draw, plotMin, plotMax, yMax, 80, 150, new Vector4(0.70f, 0.46f, 0.08f, 0.08f));
        FillLatencyBand(draw, plotMin, plotMax, yMax, 150, yMax, new Vector4(0.65f, 0.16f, 0.15f, 0.08f));

        const int horizontalLines = 4;
        for (var i = 0; i <= horizontalLines; i++)
        {
            var ratio = i / (float)horizontalLines;
            var y = plotMin.Y + plotHeight * ratio;
            var value = yMax * (1 - ratio);
            draw.AddLine(new Vector2(plotMin.X, y), new Vector2(plotMax.X, y), grid);
            draw.AddText(new Vector2(origin.X + 5, y - 7), label, $"{value:0}");
        }

        for (var i = 0; i <= 4; i++)
        {
            var x = plotMin.X + plotWidth * i / 4f;
            draw.AddLine(new Vector2(x, plotMin.Y), new Vector2(x, plotMax.Y), grid);
        }

        if (samples.Length == 0)
        {
            const string emptyText = "等待延迟样本";
            var textSize = ImGui.CalcTextSize(emptyText);
            draw.AddText(origin + (size - textSize) / 2, label, emptyText);
            return;
        }

        if (samples.Length == 1)
        {
            var point = new Vector2(plotMax.X, MapY(samples[0].Milliseconds, plotMin.Y, plotMax.Y, yMax));
            draw.AddCircleFilled(point, 4, ImGui.ColorConvertFloat4ToU32(GetLatencyColor(samples[0].Milliseconds)));
        }
        else
        {
            var step = plotWidth / (samples.Length - 1);
            for (var i = 1; i < samples.Length; i++)
            {
                var previous = samples[i - 1].Milliseconds;
                var current = samples[i].Milliseconds;
                var p0 = new Vector2(plotMin.X + step * (i - 1), MapY(previous, plotMin.Y, plotMax.Y, yMax));
                var p1 = new Vector2(plotMin.X + step * i, MapY(current, plotMin.Y, plotMax.Y, yMax));
                draw.AddLine(p0, p1, ImGui.ColorConvertFloat4ToU32(GetLatencyColor(Math.Max(previous, current))), 2f);
            }

            var latest = samples[^1].Milliseconds;
            var latestPoint = new Vector2(plotMax.X, MapY(latest, plotMin.Y, plotMax.Y, yMax));
            draw.AddCircleFilled(latestPoint, 4, ImGui.ColorConvertFloat4ToU32(GetLatencyColor(latest)));
        }

        var duration = samples[^1].Time - samples[0].Time;
        draw.AddText(new Vector2(plotMin.X, plotMax.Y + 5), label, FormatDuration(duration));
        var latestLabel = "现在";
        var latestLabelSize = ImGui.CalcTextSize(latestLabel);
        draw.AddText(new Vector2(plotMax.X - latestLabelSize.X, plotMax.Y + 5), label, latestLabel);

        if (!ImGui.IsItemHovered()) return;
        var mouse = ImGui.GetMousePos();
        if (mouse.X < plotMin.X || mouse.X > plotMax.X || mouse.Y < plotMin.Y || mouse.Y > plotMax.Y) return;

        var sampleIndex = samples.Length == 1
            ? 0
            : Math.Clamp((int)Math.Round((mouse.X - plotMin.X) / plotWidth * (samples.Length - 1)), 0, samples.Length - 1);
        var hovered = samples[sampleIndex];
        var hoveredX = samples.Length == 1 ? plotMax.X : plotMin.X + plotWidth * sampleIndex / (samples.Length - 1);
        var hoveredY = MapY(hovered.Milliseconds, plotMin.Y, plotMax.Y, yMax);
        draw.AddLine(new Vector2(hoveredX, plotMin.Y), new Vector2(hoveredX, plotMax.Y), border);
        draw.AddCircleFilled(new Vector2(hoveredX, hoveredY), 5, ImGui.ColorConvertFloat4ToU32(GetLatencyColor(hovered.Milliseconds)));

        ImGui.BeginTooltip();
        ImGui.Text($"{hovered.Milliseconds:0.0} ms");
        ImGui.TextColored(Muted, hovered.Time.ToLocalTime().ToString("HH:mm:ss.fff"));
        ImGui.EndTooltip();
    }

    private static void FillLatencyBand(ImDrawListPtr draw, Vector2 plotMin, Vector2 plotMax, double yMax, double low, double high, Vector4 color)
    {
        if (low >= yMax) return;
        var top = MapY(Math.Min(high, yMax), plotMin.Y, plotMax.Y, yMax);
        var bottom = MapY(Math.Max(0, low), plotMin.Y, plotMax.Y, yMax);
        draw.AddRectFilled(new Vector2(plotMin.X, top), new Vector2(plotMax.X, bottom), ImGui.ColorConvertFloat4ToU32(color));
    }

    private static float MapY(double value, float top, float bottom, double yMax)
    {
        var ratio = Math.Clamp(value / yMax, 0, 1);
        return bottom - (float)ratio * (bottom - top);
    }

    private static Vector4 GetLatencyColor(double milliseconds) => milliseconds switch
    {
        <= 80 => Good,
        <= 150 => Fair,
        _ => Poor,
    };

    private static string FormatDuration(TimeSpan duration)
    {
        if (duration.TotalMinutes >= 1) return $"-{duration.TotalMinutes:0.#} min";
        if (duration.TotalSeconds >= 1) return $"-{duration.TotalSeconds:0.#} s";
        return $"-{Math.Max(0, duration.TotalMilliseconds):0} ms";
    }

    private void DrawControls(LatencyMonitor monitor)
    {
        if (ImGui.Button("立即测试", new Vector2(104, 30))) monitor.SendTest();

        var auto = plugin.Configuration.AutoTest;
        if (ImGui.Checkbox("自动测试", ref auto))
        {
            plugin.Configuration.AutoTest = auto;
            plugin.Configuration.Save();
        }

        ImGui.SameLine();
        ImGui.SetNextItemWidth(120);
        if (ImGui.InputInt("间隔 (ms)", ref intervalMilliseconds, 100, 1000))
        {
            intervalMilliseconds = Math.Clamp(intervalMilliseconds, 10, 3_600_000);
            plugin.Configuration.IntervalMilliseconds = intervalMilliseconds;
            plugin.Configuration.Save();
        }

        ImGui.SameLine();
        var zeroPayload = plugin.Configuration.ZeroPayload;
        if (ImGui.Checkbox("全 0 Payload", ref zeroPayload))
        {
            plugin.Configuration.ZeroPayload = zeroPayload;
            plugin.Configuration.Save();
        }
    }
}
