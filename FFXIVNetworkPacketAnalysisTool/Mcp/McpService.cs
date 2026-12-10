using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin.Ipc;
using FFXIVNetworkPacketAnalysisTool.Utils;

namespace FFXIVNetworkPacketAnalysisTool.Mcp;

/// <summary>
/// 把插件的抓包数据接到 MCP：
/// - 本机 HTTP 服务（<see cref="McpHttpServer"/>），供 AI 客户端直接连接；
/// - 一个 Dalamud IPC 端点 <see cref="IpcName"/>，供 DalamudMCP 等其他插件转调同一套工具。
/// 默认关闭，在设置窗口的 MCP 标签页里开启。
/// </summary>
internal sealed class McpService : INpaMcpBackend, IDisposable
{
    /// <summary>Func&lt;string, string&gt;：传入 {"tool":"npa_status","arguments":{...}}，返回 JSON 字符串。</summary>
    public const string IpcName = "FFXIVNetworkPacketAnalysisTool.McpCall";

    private static readonly TimeSpan FrameworkTimeout = TimeSpan.FromSeconds(5);

    private readonly Plugin plugin;
    private readonly NpaMcpTools tools;
    private readonly McpHttpServer server;
    private readonly ConcurrentDictionary<string, NpaStructView?> structLayouts = new(StringComparer.OrdinalIgnoreCase);
    private ICallGateProvider<string, string>? ipcProvider;

    public McpService(Plugin plugin)
    {
        this.plugin = plugin;
        tools = new NpaMcpTools(this);
        server = new McpHttpServer(tools, message => Plugin.Log.Information($"[MCP] {message}"));
        Apply();
    }

    public bool IsRunning => server.IsRunning;
    public string Url => server.Url;
    public string LastError => server.LastError;
    public long RequestCount => server.RequestCount;
    public int ToolCount => tools.ListTools().Count;

    /// <summary>按当前配置启动 / 重启 / 停止服务。</summary>
    public void Apply()
    {
        var cfg = plugin.Configuration;
        server.Stop();
        UnregisterIpc();

        if (!cfg.McpEnabled)
            return;

        server.Start(cfg.McpPort, cfg.McpToken);
        RegisterIpc();
    }

    public void Dispose()
    {
        UnregisterIpc();
        server.Dispose();
    }

    // ------------------------------------------------------------------ IPC（给 DalamudMCP 等插件转调）

    private void RegisterIpc()
    {
        try
        {
            ipcProvider = Plugin.PluginInterface.GetIpcProvider<string, string>(IpcName);
            ipcProvider.RegisterFunc(HandleIpcCall);
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning($"[MCP] IPC endpoint registration failed: {ex.Message}");
            ipcProvider = null;
        }
    }

    private void UnregisterIpc()
    {
        try
        {
            ipcProvider?.UnregisterFunc();
        }
        catch
        {
            // 卸载时序问题，忽略。
        }

        ipcProvider = null;
    }

    private string HandleIpcCall(string request)
    {
        static string Fail(string message) =>
            new JsonObject { ["ok"] = false, ["error"] = message }.ToJsonString(McpHttpServer.JsonOptions);

        try
        {
            if (JsonNode.Parse(request) is not JsonObject obj)
                return Fail("Request must be a JSON object: {\"tool\":\"npa_status\",\"arguments\":{}}");

            var name = obj["tool"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(name))
                return Fail("Missing 'tool'. Call with tool 'npa_list_tools' to see what is available.");

            if (name == "npa_list_tools")
                return new JsonObject { ["ok"] = true, ["result"] = tools.ListTools() }.ToJsonString(McpHttpServer.JsonOptions);

            // IPC 调用通常发生在游戏主线程上，不能在这里长时间等待。
            if (tools.IsBlockingTool(name))
                return Fail($"'{name}' waits for packets and is only available over the HTTP MCP endpoint. Poll npa_list_packets with afterId instead.");

            var arguments = obj["arguments"] as JsonObject ?? new JsonObject();
            var result = tools.CallToolAsync(name, arguments, CancellationToken.None).GetAwaiter().GetResult();
            return result == null
                ? Fail($"Unknown tool: {name}")
                : new JsonObject { ["ok"] = true, ["result"] = result }.ToJsonString(McpHttpServer.JsonOptions);
        }
        catch (McpToolException ex)
        {
            return Fail(ex.Message);
        }
        catch (Exception ex)
        {
            return Fail($"Internal error: {ex.Message}");
        }
    }

    // ------------------------------------------------------------------ INpaMcpBackend

    public string PluginVersion { get; } =
        Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "0.0.0.0";

    public string GameVersion => plugin.Configuration.GameVersion ?? "";

    public IReadOnlyDictionary<int, string> UpOpcodes => plugin.Configuration.UpOpcodes;

    public IReadOnlyDictionary<int, string> DownOpcodes => plugin.Configuration.DownOpcodes;

    private async Task<T> OnFrameworkAsync<T>(Func<T> action, CancellationToken ct)
    {
        try
        {
            return await Plugin.Framework.RunOnFrameworkThread(action).WaitAsync(FrameworkTimeout, ct).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            throw new McpToolException("The game thread did not respond within 5 seconds (loading screen or the game is frozen). Try again.");
        }
    }

    public Task<NpaSnapshot> SnapshotAsync(CancellationToken ct) =>
        OnFrameworkAsync(() => plugin.MainWindow.McpSnapshot(), ct);

    /// <summary>同步切到游戏主线程执行（已在主线程上时直接执行）。结构体解析与界面共用缓存，不能并发。</summary>
    private static T OnFramework<T>(Func<T> action)
    {
        try
        {
            return Plugin.Framework.RunOnFrameworkThread(action).WaitAsync(FrameworkTimeout).GetAwaiter().GetResult();
        }
        catch (TimeoutException)
        {
            throw new McpToolException("The game thread did not respond within 5 seconds (loading screen or the game is frozen). Try again.");
        }
    }

    public NpaStructView? ParseStruct(PacketInfo packet) =>
        OnFramework(() => plugin.MainWindow.McpParseStruct(packet));

    public NpaStructView? DescribeStruct(string name) =>
        structLayouts.GetOrAdd(name, key => OnFramework(() => plugin.MainWindow.McpDescribeStruct(key)));

    public Task SetCaptureAsync(bool enabled, CancellationToken ct) =>
        OnFrameworkAsync(() =>
        {
            plugin.MainWindow.McpSetCapture(enabled);
            return true;
        }, ct);

    public Task<long> NewSessionAsync(string? name, CancellationToken ct) =>
        OnFrameworkAsync(() => plugin.MainWindow.McpNewSession(name), ct);

    public Task<bool> ShowPacketAsync(long packetId, CancellationToken ct) =>
        OnFrameworkAsync(() => plugin.MainWindow.McpShowPacket(packetId), ct);

    public Task<PacketFilterSpec> SetUiFilterAsync(PacketFilterSpec spec, CancellationToken ct) =>
        OnFrameworkAsync(() => plugin.MainWindow.McpSetFilter(spec), ct);

    public Task<string?> SaveFilterPresetAsync(string name, PacketFilterSpec spec, bool overwrite, CancellationToken ct) =>
        OnFrameworkAsync(() => plugin.MainWindow.McpSaveFilterPreset(name, spec, overwrite), ct);
}
