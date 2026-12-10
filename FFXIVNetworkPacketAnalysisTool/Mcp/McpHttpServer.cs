using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace FFXIVNetworkPacketAnalysisTool.Mcp;

/// <summary>工具执行失败（参数错误、找不到包等）。消息会原样返回给 MCP 客户端。</summary>
public sealed class McpToolException(string message) : Exception(message);

/// <summary>MCP 服务对外提供的工具集合。本文件不依赖 Dalamud，方便离线测试协议。</summary>
public interface IMcpToolHost
{
    string ServerName { get; }
    string ServerVersion { get; }

    /// <summary>initialize 时返回给客户端的使用说明。</summary>
    string Instructions { get; }

    /// <summary>tools/list 的内容：每项含 name / description / inputSchema / annotations。</summary>
    JsonArray ListTools();

    /// <summary>执行工具。找不到工具返回 null；执行失败抛 <see cref="McpToolException"/>。</summary>
    Task<JsonNode?> CallToolAsync(string name, JsonObject arguments, CancellationToken ct);
}

/// <summary>
/// 一个只监听本机回环地址的最小 MCP 服务（Streamable HTTP，无状态，只返回 JSON）。
///
/// - 直接用 TcpListener，不走 HTTP.SYS，不需要管理员权限或 URL 保留。
/// - 只绑定 127.0.0.1；校验 Host / Origin 头，防止网页通过 DNS 重绑定或跨域请求读取抓包数据。
/// - 可选 Bearer 令牌。
/// - 端点：POST /mcp（JSON-RPC），GET /health。
/// </summary>
public sealed class McpHttpServer : IDisposable
{
    public static readonly string[] SupportedProtocolVersions = ["2025-06-18", "2025-03-26", "2024-11-05"];

    private const int MaxHeaderBytes = 32 * 1024;
    private const int MaxBodyBytes = 4 * 1024 * 1024;
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(15);

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // 中文不转成 \uXXXX
        WriteIndented = false,
    };

    private readonly IMcpToolHost host;
    private readonly Action<string> log;
    private readonly object sync = new();

    private TcpListener? listener;
    private CancellationTokenSource? cts;
    private string token = "";
    private long requestCount;

    public McpHttpServer(IMcpToolHost host, Action<string>? log = null)
    {
        this.host = host;
        this.log = log ?? (_ => { });
    }

    public bool IsRunning { get; private set; }
    public int Port { get; private set; }
    public string LastError { get; private set; } = "";
    public long RequestCount => Interlocked.Read(ref requestCount);
    public bool AuthRequired => token.Length > 0;
    public string Url => $"http://127.0.0.1:{Port}/mcp";

    public bool Start(int port, string? authToken)
    {
        lock (sync)
        {
            StopCore();
            token = authToken?.Trim() ?? "";
            try
            {
                var l = new TcpListener(IPAddress.Loopback, port);
                l.Start(16);
                listener = l;
                cts = new CancellationTokenSource();
                Port = ((IPEndPoint)l.LocalEndpoint).Port;
                IsRunning = true;
                LastError = "";
                _ = Task.Run(() => AcceptLoopAsync(l, cts.Token));
                log($"MCP server listening on {Url}");
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                IsRunning = false;
                log($"MCP server failed to start on port {port}: {ex.Message}");
                return false;
            }
        }
    }

    public void Stop()
    {
        lock (sync)
            StopCore();
    }

    private void StopCore()
    {
        if (cts != null)
        {
            try { cts.Cancel(); } catch { /* ignore */ }
            cts.Dispose();
            cts = null;
        }

        if (listener != null)
        {
            try { listener.Stop(); } catch { /* ignore */ }
            listener = null;
        }

        IsRunning = false;
    }

    public void Dispose() => Stop();

    // ------------------------------------------------------------------ HTTP

    private sealed class HttpRequest
    {
        public string Method = "";
        public string Path = "";
        public readonly Dictionary<string, string> Headers = new(StringComparer.OrdinalIgnoreCase);
        public byte[] Body = [];
    }

    private readonly record struct HttpResponse(int Status, string Reason, string? Json, string? ExtraHeader = null);

    private async Task AcceptLoopAsync(TcpListener owner, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await owner.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch
            {
                break; // 监听器已关闭
            }

            _ = Task.Run(() => HandleClientAsync(client, ct), CancellationToken.None);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        try
        {
            using (client)
            {
                client.NoDelay = true;
                var stream = client.GetStream();

                HttpRequest? request;
                using (var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    readCts.CancelAfter(ReadTimeout);
                    request = await ReadRequestAsync(stream, readCts.Token).ConfigureAwait(false);
                }

                if (request == null)
                    return;

                Interlocked.Increment(ref requestCount);
                var response = await RouteAsync(request, ct).ConfigureAwait(false);
                await WriteResponseAsync(stream, response, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // 客户端断开或服务停止
        }
        catch (Exception ex)
        {
            log($"MCP connection error: {ex.Message}");
        }
    }

    private static async Task<HttpRequest?> ReadRequestAsync(NetworkStream stream, CancellationToken ct)
    {
        var buffer = new byte[8192];
        using var received = new MemoryStream();
        int headerEnd = -1;

        while (headerEnd < 0)
        {
            int read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read <= 0)
                return null;

            received.Write(buffer, 0, read);
            headerEnd = IndexOfHeaderEnd(received.GetBuffer(), (int)received.Length);
            if (headerEnd < 0 && received.Length > MaxHeaderBytes)
                return null;
        }

        var all = received.GetBuffer();
        int total = (int)received.Length;
        var headerText = Encoding.ASCII.GetString(all, 0, headerEnd);
        var lines = headerText.Split("\r\n");
        var requestLine = lines[0].Split(' ');
        if (requestLine.Length < 2)
            return null;

        var request = new HttpRequest { Method = requestLine[0].ToUpperInvariant(), Path = requestLine[1] };
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon > 0)
                request.Headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
        }

        int bodyStart = headerEnd + 4;
        using var body = new MemoryStream();
        body.Write(all, bodyStart, total - bodyStart);

        if (request.Headers.TryGetValue("Expect", out var expect) && expect.Contains("100-continue", StringComparison.OrdinalIgnoreCase))
            await stream.WriteAsync("HTTP/1.1 100 Continue\r\n\r\n"u8.ToArray(), ct).ConfigureAwait(false);

        if (request.Headers.TryGetValue("Transfer-Encoding", out var te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
        {
            // 分块传输：一直读到结束块，再整体解码。
            byte[]? decoded;
            while ((decoded = TryDecodeChunked(body.GetBuffer(), (int)body.Length)) == null)
            {
                if (body.Length > MaxBodyBytes + 65536)
                    return null;
                int read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (read <= 0)
                    return null;
                body.Write(buffer, 0, read);
            }

            request.Body = decoded;
        }
        else if (request.Headers.TryGetValue("Content-Length", out var lengthText) &&
                 int.TryParse(lengthText, NumberStyles.None, CultureInfo.InvariantCulture, out var length) && length > 0)
        {
            if (length > MaxBodyBytes)
                return null;

            while (body.Length < length)
            {
                int read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
                if (read <= 0)
                    return null;
                body.Write(buffer, 0, read);
            }

            request.Body = body.GetBuffer().AsSpan(0, length).ToArray();
        }

        return request;
    }

    private static int IndexOfHeaderEnd(byte[] data, int length)
    {
        for (int i = 0; i + 3 < length; i++)
        {
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                return i;
        }

        return -1;
    }

    /// <summary>解码 chunked 正文；数据还不完整时返回 null。</summary>
    private static byte[]? TryDecodeChunked(byte[] data, int length)
    {
        using var output = new MemoryStream();
        int pos = 0;
        while (true)
        {
            int lineEnd = -1;
            for (int i = pos; i + 1 < length; i++)
            {
                if (data[i] == '\r' && data[i + 1] == '\n')
                {
                    lineEnd = i;
                    break;
                }
            }

            if (lineEnd < 0)
                return null;

            var sizeText = Encoding.ASCII.GetString(data, pos, lineEnd - pos);
            int semicolon = sizeText.IndexOf(';');
            if (semicolon >= 0)
                sizeText = sizeText[..semicolon];
            if (!int.TryParse(sizeText.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var size) || size < 0)
                return [];

            pos = lineEnd + 2;
            if (size == 0)
                return output.ToArray();

            if (pos + size + 2 > length)
                return null;

            output.Write(data, pos, size);
            pos += size + 2;
            if (output.Length > MaxBodyBytes)
                return [];
        }
    }

    private static async Task WriteResponseAsync(NetworkStream stream, HttpResponse response, CancellationToken ct)
    {
        var body = response.Json == null ? [] : Encoding.UTF8.GetBytes(response.Json);
        var head = new StringBuilder();
        head.Append("HTTP/1.1 ").Append(response.Status).Append(' ').Append(response.Reason).Append("\r\n");
        if (response.Json != null)
            head.Append("Content-Type: application/json; charset=utf-8\r\n");
        if (response.ExtraHeader != null)
            head.Append(response.ExtraHeader).Append("\r\n");
        head.Append("Content-Length: ").Append(body.Length).Append("\r\n");
        head.Append("Cache-Control: no-store\r\n");
        head.Append("Connection: close\r\n\r\n");

        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), ct).ConfigureAwait(false);
        if (body.Length > 0)
            await stream.WriteAsync(body, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static HttpResponse Error(int status, string reason, string message) =>
        new(status, reason, new JsonObject { ["error"] = message }.ToJsonString(JsonOptions));

    private static bool IsLoopbackHost(string hostHeader)
    {
        var hostName = hostHeader.Trim();
        if (hostName.StartsWith('['))
        {
            int end = hostName.IndexOf(']');
            hostName = end > 0 ? hostName[..(end + 1)] : hostName;
        }
        else
        {
            int colon = hostName.LastIndexOf(':');
            if (colon > 0)
                hostName = hostName[..colon];
        }

        return hostName.Equals("127.0.0.1", StringComparison.Ordinal) ||
               hostName.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
               hostName.Equals("[::1]", StringComparison.Ordinal);
    }

    private bool IsAuthorized(HttpRequest request)
    {
        if (token.Length == 0)
            return true;

        if (!request.Headers.TryGetValue("Authorization", out var header) ||
            !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return false;

        var given = Encoding.UTF8.GetBytes(header["Bearer ".Length..].Trim());
        var expected = Encoding.UTF8.GetBytes(token);
        return CryptographicOperations.FixedTimeEquals(given, expected);
    }

    private async Task<HttpResponse> RouteAsync(HttpRequest request, CancellationToken ct)
    {
        // 只接受发给本机回环地址的请求；带 Origin 的（浏览器发起的）必须来自本机页面。
        if (!request.Headers.TryGetValue("Host", out var hostHeader) || !IsLoopbackHost(hostHeader))
            return Error(403, "Forbidden", "Host must be a loopback address.");

        if (request.Headers.TryGetValue("Origin", out var origin) && origin.Length > 0 && origin != "null")
        {
            if (!Uri.TryCreate(origin, UriKind.Absolute, out var originUri) || !IsLoopbackHost(originUri.Host))
                return Error(403, "Forbidden", "Cross-origin requests are not allowed.");
        }

        if (!IsAuthorized(request))
            return new HttpResponse(401, "Unauthorized",
                new JsonObject { ["error"] = "Missing or invalid bearer token." }.ToJsonString(JsonOptions),
                "WWW-Authenticate: Bearer");

        var path = request.Path;
        int query = path.IndexOf('?');
        if (query >= 0)
            path = path[..query];
        path = path.TrimEnd('/');

        if (path == "/health" && request.Method == "GET")
        {
            var health = new JsonObject
            {
                ["status"] = "ok",
                ["name"] = host.ServerName,
                ["version"] = host.ServerVersion,
                ["endpoint"] = Url,
                ["protocolVersions"] = new JsonArray(Array.ConvertAll(SupportedProtocolVersions, v => (JsonNode?)JsonValue.Create(v))),
                ["toolCount"] = host.ListTools().Count,
                ["authRequired"] = AuthRequired,
            };
            return new HttpResponse(200, "OK", health.ToJsonString(JsonOptions));
        }

        if (path == "/mcp" || path == "")
        {
            if (request.Method != "POST")
                return new HttpResponse(405, "Method Not Allowed",
                    new JsonObject { ["error"] = "This server only supports POST (JSON responses, no SSE stream)." }.ToJsonString(JsonOptions),
                    "Allow: POST");

            return await HandleRpcAsync(request.Body, ct).ConfigureAwait(false);
        }

        return Error(404, "Not Found", "Unknown endpoint. Use POST /mcp or GET /health.");
    }

    // ------------------------------------------------------------------ JSON-RPC

    private static JsonObject RpcError(JsonNode? id, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
    };

    private static JsonObject RpcResult(JsonNode? id, JsonNode result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id?.DeepClone(),
        ["result"] = result,
    };

    private async Task<HttpResponse> HandleRpcAsync(byte[] body, CancellationToken ct)
    {
        JsonNode? message;
        try
        {
            message = JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return new HttpResponse(400, "Bad Request", RpcError(null, -32700, "Parse error").ToJsonString(JsonOptions));
        }

        if (message is JsonArray batch)
        {
            var responses = new JsonArray();
            foreach (var item in batch)
            {
                var response = await HandleMessageAsync(item, ct).ConfigureAwait(false);
                if (response != null)
                    responses.Add(response);
            }

            return responses.Count == 0
                ? new HttpResponse(202, "Accepted", null)
                : new HttpResponse(200, "OK", responses.ToJsonString(JsonOptions));
        }

        var single = await HandleMessageAsync(message, ct).ConfigureAwait(false);
        return single == null
            ? new HttpResponse(202, "Accepted", null)
            : new HttpResponse(200, "OK", single.ToJsonString(JsonOptions));
    }

    /// <summary>处理一条 JSON-RPC 消息；通知和客户端的响应不需要回复，返回 null。</summary>
    private async Task<JsonObject?> HandleMessageAsync(JsonNode? message, CancellationToken ct)
    {
        if (message is not JsonObject obj)
            return RpcError(null, -32600, "Invalid Request");

        var id = obj["id"];
        if (obj["method"] is not JsonValue methodValue || !methodValue.TryGetValue<string>(out var method))
            return id != null && (obj.ContainsKey("result") || obj.ContainsKey("error"))
                ? null
                : RpcError(id, -32600, "Invalid Request");

        if (id == null)
            return null; // 通知（如 notifications/initialized）

        var parameters = obj["params"] as JsonObject ?? new JsonObject();

        try
        {
            switch (method)
            {
                case "initialize":
                    return RpcResult(id, Initialize(parameters));

                case "ping":
                    return RpcResult(id, new JsonObject());

                case "tools/list":
                    return RpcResult(id, new JsonObject { ["tools"] = host.ListTools() });

                case "tools/call":
                    return await CallToolAsync(id, parameters, ct).ConfigureAwait(false);

                // 没有资源和提示词；有些客户端仍会询问，返回空列表而不是报错。
                case "resources/list":
                    return RpcResult(id, new JsonObject { ["resources"] = new JsonArray() });
                case "resources/templates/list":
                    return RpcResult(id, new JsonObject { ["resourceTemplates"] = new JsonArray() });
                case "prompts/list":
                    return RpcResult(id, new JsonObject { ["prompts"] = new JsonArray() });

                default:
                    return RpcError(id, -32601, $"Method not found: {method}");
            }
        }
        catch (OperationCanceledException)
        {
            return RpcError(id, -32603, "Server is shutting down.");
        }
        catch (Exception ex)
        {
            log($"MCP {method} failed: {ex}");
            return RpcError(id, -32603, $"Internal error: {ex.Message}");
        }
    }

    private JsonObject Initialize(JsonObject parameters)
    {
        var requested = parameters["protocolVersion"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
        var version = Array.IndexOf(SupportedProtocolVersions, requested) >= 0 ? requested : SupportedProtocolVersions[0];

        return new JsonObject
        {
            ["protocolVersion"] = version,
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
            ["serverInfo"] = new JsonObject { ["name"] = host.ServerName, ["version"] = host.ServerVersion },
            ["instructions"] = host.Instructions,
        };
    }

    private async Task<JsonObject> CallToolAsync(JsonNode id, JsonObject parameters, CancellationToken ct)
    {
        if (parameters["name"] is not JsonValue nameValue || !nameValue.TryGetValue<string>(out var name))
            return RpcError(id, -32602, "Missing tool name.");

        var arguments = parameters["arguments"] as JsonObject ?? new JsonObject();

        try
        {
            var result = await host.CallToolAsync(name, arguments, ct).ConfigureAwait(false);
            if (result == null)
                return RpcError(id, -32602, $"Unknown tool: {name}");

            return RpcResult(id, ToolResult(result.ToJsonString(JsonOptions), false));
        }
        catch (McpToolException ex)
        {
            // 工具自身的错误按 MCP 约定放在结果里（isError），让模型能看到原因并自行纠正。
            return RpcResult(id, ToolResult(ex.Message, true));
        }
    }

    private static JsonObject ToolResult(string text, bool isError) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text }),
        ["isError"] = isError,
    };
}
