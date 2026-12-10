using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using FFXIVNetworkPacketAnalysisTool.Utils;

namespace FFXIVNetworkPacketAnalysisTool.Mcp;

public sealed record NpaSessionSnapshot(long SessionId, string Name, bool IsLive, bool IsCurrent, PacketInfo[] Packets);

public sealed record NpaFilterPreset(string Name, PacketFilterSpec Spec);

public sealed record NpaSnapshot(
    bool CaptureEnabled, long LastPacketId, int QueueLength, int MaxPacketsPerSession, NpaSessionSnapshot[] Sessions,
    PacketFilterSpec UiFilter, NpaFilterPreset[] Presets);

public sealed record NpaStructField(int Offset, string Path, string Type, int Size, string? Value, bool IsError);

public sealed record NpaStructView(string Name, int Size, NpaStructField[] Fields);

/// <summary>工具需要的插件侧能力。用接口隔开，工具逻辑可以脱离游戏做离线测试。</summary>
public interface INpaMcpBackend
{
    string PluginVersion { get; }
    string GameVersion { get; }
    IReadOnlyDictionary<int, string> UpOpcodes { get; }
    IReadOnlyDictionary<int, string> DownOpcodes { get; }

    /// <summary>在游戏主线程上取一份会话 / 包的快照（包对象本身不可变）。</summary>
    Task<NpaSnapshot> SnapshotAsync(CancellationToken ct);

    /// <summary>按插件里的结构体定义解析一个包；没有对应结构体时返回 null。</summary>
    NpaStructView? ParseStruct(PacketInfo packet);

    /// <summary>只返回结构体布局（不带值）；找不到时返回 null。</summary>
    NpaStructView? DescribeStruct(string name);

    Task SetCaptureAsync(bool enabled, CancellationToken ct);
    Task<long> NewSessionAsync(string? name, CancellationToken ct);
    Task<bool> ShowPacketAsync(long packetId, CancellationToken ct);

    /// <summary>设置插件窗口里的过滤条件，返回生效后的条件。</summary>
    Task<PacketFilterSpec> SetUiFilterAsync(PacketFilterSpec spec, CancellationToken ct);

    /// <summary>保存过滤方案。成功返回 null，否则返回原因。</summary>
    Task<string?> SaveFilterPresetAsync(string name, PacketFilterSpec spec, bool overwrite, CancellationToken ct);
}

/// <summary>
/// 抓包分析的 MCP 工具。全部以 npa_ 开头，避免与 DalamudMCP 自带的 network_capture_* 混淆。
/// 所有字节偏移默认相对「包体」（即跳过 IPC 包头之后），与结构体字段偏移一致。
/// </summary>
public sealed class NpaMcpTools : IMcpToolHost
{
    private const int MaxListLimit = 200;
    private const int MaxReadBytes = 4096;
    private const int MaxWaitMs = 30000;

    private readonly INpaMcpBackend backend;
    private readonly List<Tool> tools = [];

    private sealed record Tool(
        string Name, string Description, string Schema, bool ReadOnly, bool Blocking,
        Func<JsonObject, CancellationToken, Task<JsonNode>> Handler);

    public NpaMcpTools(INpaMcpBackend backend)
    {
        this.backend = backend;
        RegisterTools();
    }

    public string ServerName => "ffxiv-npatool";
    public string ServerVersion => backend.PluginVersion;

    public string Instructions =>
        "FFXIV NPATool exposes the packets captured inside the running FINAL FANTASY XIV client " +
        "(Zone / Chat / Lobby channels, both directions, with CN opcode names and struct parsing). " +
        "Capture is continuous and passive: these tools only read what the plugin already recorded; " +
        "they never build, modify or send packets.\n\n" +
        "Typical workflow for finding which packets an in-game action produces:\n" +
        "1. npa_status -> remember lastPacketId as a cursor.\n" +
        "2. Perform the action in game (the user does it, or another MCP server such as DalamudMCP does it).\n" +
        "3. npa_wait_packets or npa_list_packets with afterId=<cursor> -> the packets caused by the action.\n" +
        "4. npa_opcode_stats to separate periodic noise (movement, pings) from the interesting opcodes.\n" +
        "5. npa_get_packet for bytes and parsed struct fields; npa_diff_packets to compare two samples of the " +
        "same opcode; npa_find_value to locate a known value (entity id, item id, coordinates) inside payloads; " +
        "npa_decode_fields to test a hypothesised layout on an unknown packet.\n" +
        "6. npa_show_packet to select a packet in the plugin window so the user can look at it.\n\n" +
        "Filtering: every query tool accepts 'filter' (the plugin's filter-box syntax, e.g. " +
        "'!=UP_PingSync, !=DOWN_Init, !KeepAlive' to drop heartbeat noise), 'preset' (a filter preset the user saved) " +
        "and 'useUiFilter' (what the user currently sees). npa_get_filter lists the presets and the syntax; " +
        "npa_set_filter changes what the plugin window shows; npa_save_filter_preset stores a filter for reuse.\n\n" +
        "Byte offsets are relative to the payload (after the IPC header) unless includeHeader is set. " +
        "Opcode names come from a community table for the current game version and struct layouts may lag " +
        "behind the game: treat field meanings as hypotheses and confirm them against observed game state.";

    public JsonArray ListTools()
    {
        var result = new JsonArray();
        foreach (var tool in tools)
        {
            result.Add(new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["inputSchema"] = JsonNode.Parse(tool.Schema),
                ["annotations"] = new JsonObject
                {
                    ["readOnlyHint"] = tool.ReadOnly,
                    ["destructiveHint"] = false,
                    ["openWorldHint"] = false,
                },
            });
        }

        return result;
    }

    public async Task<JsonNode?> CallToolAsync(string name, JsonObject arguments, CancellationToken ct)
    {
        var tool = tools.Find(t => t.Name == name);
        if (tool == null)
            return null;

        return await tool.Handler(arguments, ct).ConfigureAwait(false);
    }

    /// <summary>该工具是否会长时间等待（不能在游戏主线程上同步调用）。</summary>
    public bool IsBlockingTool(string name) => tools.Find(t => t.Name == name)?.Blocking ?? false;

    // ------------------------------------------------------------------ 工具定义

    private const string SelectionProps = """
        "session": {"type": "string", "description": "Which session to read: 'live' (default, the one receiving new packets), 'current' (the tab shown in the plugin window), 'all', or a numeric sessionId from npa_status."},
        "afterId": {"type": "integer", "description": "Only packets with id greater than this (use lastPacketId from npa_status as a cursor)."},
        "beforeId": {"type": "integer", "description": "Only packets with id less than this."},
        "direction": {"type": "string", "enum": ["send", "recv"], "description": "send = client to server, recv = server to client."},
        "channel": {"type": "string", "enum": ["Zone", "Chat", "Lobby"]},
        "opcodes": {"type": "array", "items": {"type": "integer"}, "description": "Only these opcode numbers (0-65535)."},
        "excludeOpcodes": {"type": "array", "items": {"type": "integer"}, "description": "Skip these opcode numbers, e.g. periodic noise found with npa_opcode_stats."},
        "name": {"type": "string", "description": "Case-insensitive substring of the opcode name, e.g. 'ActorControl'."},
        "knownOnly": {"type": "boolean", "description": "Skip packets whose opcode has no name."},
        "filter": {"type": "string", "description": "Filter expression in the plugin's filter-box syntax: comma-separated terms; a packet passes if it matches any include term and no exclude term. Prefix ! to exclude, prefix = for an exact opcode name / 0x opcode / channel match (otherwise substring of name, hex opcode or TargetID). Example: '!=UP_PingSync, !=DOWN_Init, !KeepAlive'."},
        "preset": {"type": "string", "description": "Name of a saved filter preset to apply to this query (list them with npa_get_filter)."},
        "useUiFilter": {"type": "boolean", "description": "Also apply the filter currently set in the plugin window, so the result matches what the user sees."}
        """;

    private const string FilterFieldProps = """
        "text": {"type": "string", "description": "Filter-box expression, e.g. '!=UP_PingSync, !=DOWN_Init, !KeepAlive'. Empty string clears it."},
        "actorControl": {"type": "string", "description": "ActorControl ID filter: comma-separated ids (decimal or 0x hex) or enum name substrings. When set, only ActorControl packets with a matching id pass."},
        "send": {"type": "boolean", "description": "Show client-to-server packets."},
        "receive": {"type": "boolean", "description": "Show server-to-client packets."},
        "zone": {"type": "boolean", "description": "Show Zone channel packets."},
        "chat": {"type": "boolean", "description": "Show Chat channel packets."},
        "lobby": {"type": "boolean", "description": "Show Lobby channel packets."},
        "knownOnly": {"type": "boolean", "description": "Hide packets whose opcode has no name."}
        """;

    private const string FilterSyntax =
        "Comma-separated terms. A packet passes if it matches any include term (or there are none) and no exclude term. " +
        "'!term' excludes. '=term' matches exactly: an opcode name, a 0x opcode number, or a channel (Zone/Chat/Lobby). " +
        "Without '=', a term is a case-insensitive substring of the opcode name, the 4-digit hex opcode, or the TargetID. " +
        "Examples: 'Effect, ActorControl' | '!=UP_PingSync, !=DOWN_Init, !KeepAlive' | '=0x031E' | 'Chat'.";

    private static string Schema(string props, params string[] required) =>
        "{\"type\":\"object\",\"properties\":{" + props + "},\"required\":[" +
        string.Join(",", required.Select(r => $"\"{r}\"")) + "],\"additionalProperties\":false}";

    private void RegisterTools()
    {
        tools.Add(new Tool("npa_status",
            "Capture state of FFXIV NPATool: whether capture is running, game version, opcode table sizes, " +
            "sessions with packet counts, and lastPacketId (use it as the afterId cursor before triggering an action).",
            Schema(""), true, false, StatusAsync));

        tools.Add(new Tool("npa_list_packets",
            "List captured packets (metadata only: id, time, direction, channel, opcode, name, lengths, source/target id). " +
            "Order is ascending when afterId is given (cursor style, continue with nextAfterId), otherwise newest first.",
            Schema(SelectionProps + """
                , "limit": {"type": "integer", "minimum": 1, "maximum": 200, "description": "Default 50."},
                "order": {"type": "string", "enum": ["asc", "desc"]}
                """), true, false, ListPacketsAsync));

        tools.Add(new Tool("npa_wait_packets",
            "Wait until at least minCount packets matching the filter arrive after afterId, or until the timeout. " +
            "Call it right after triggering an in-game action. If afterId is omitted, waits for packets newer than now.",
            Schema(SelectionProps + """
                , "minCount": {"type": "integer", "minimum": 1, "maximum": 200, "description": "Default 1."},
                "timeoutMs": {"type": "integer", "minimum": 100, "maximum": 30000, "description": "Default 5000."},
                "settleMs": {"type": "integer", "minimum": 0, "maximum": 5000, "description": "After the condition is met, keep collecting for this long so a burst is returned together. Default 300."},
                "limit": {"type": "integer", "minimum": 1, "maximum": 200, "description": "Default 50."}
                """), true, true, WaitPacketsAsync));

        tools.Add(new Tool("npa_get_packet",
            "Read one packet: metadata, a hex slice of the payload, and the fields parsed with the plugin's struct " +
            "definition when one exists for this opcode. Page through large payloads with offset/count.",
            Schema("""
                "id": {"type": "integer"},
                "offset": {"type": "integer", "minimum": 0, "description": "Start offset in bytes. Default 0."},
                "count": {"type": "integer", "minimum": 1, "maximum": 4096, "description": "Bytes to return. Default 512."},
                "includeHeader": {"type": "boolean", "description": "Read from the start of the IPC header instead of the payload. Default false."},
                "parseStruct": {"type": "boolean", "description": "Include parsed struct fields. Default true."},
                "dump": {"type": "boolean", "description": "Also return hex/ASCII dump lines. Default false."}
                """, "id"), true, false, GetPacketAsync));

        tools.Add(new Tool("npa_opcode_stats",
            "Histogram of captured packets grouped by direction, channel and opcode: count, bytes, length range, " +
            "first and last packet id. Use it to tell periodic noise from the packets caused by an action.",
            Schema(SelectionProps + """
                , "top": {"type": "integer", "minimum": 1, "maximum": 200, "description": "Default 50 groups, most frequent first."}
                """), true, false, OpcodeStatsAsync));

        tools.Add(new Tool("npa_diff_packets",
            "Compare the payloads of two packets byte by byte (differing ranges with both values), and field by field " +
            "when both use the same struct definition. Best used on two samples of the same opcode.",
            Schema("""
                "idA": {"type": "integer"},
                "idB": {"type": "integer"},
                "maxRanges": {"type": "integer", "minimum": 1, "maximum": 256, "description": "Default 64."}
                """, "idA", "idB"), true, false, DiffPacketsAsync));

        tools.Add(new Tool("npa_find_value",
            "Search packet payloads for a known value and report where it occurs. Useful for locating an entity id, " +
            "item id, quantity, name or coordinate that you read from game state elsewhere.",
            Schema(SelectionProps + """
                , "value": {"type": "string", "description": "Number (decimal or 0x hex), float, text, or hex bytes such as 'DE AD BE EF'."},
                "type": {"type": "string", "enum": ["auto", "u8", "u16", "u32", "u64", "i16", "i32", "i64", "f32", "utf8", "hex"], "description": "How to encode the value (integers are little-endian). 'auto' tries u16/u32/u64 for numbers by magnitude, otherwise utf8. Default auto."},
                "tolerance": {"type": "number", "minimum": 0, "description": "For f32 only: match floats within this distance, e.g. 0.05 for coordinates."},
                "limit": {"type": "integer", "minimum": 1, "maximum": 200, "description": "Max packets returned. Default 50."}
                """, "value"), true, false, FindValueAsync));

        tools.Add(new Tool("npa_decode_fields",
            "Decode a packet payload with a layout you declare, to test a hypothesis about an unknown packet. " +
            "Offsets are payload-relative plus baseOffset. Missing bytes are reported as unavailable, never zero-filled.",
            Schema("""
                "id": {"type": "integer"},
                "baseOffset": {"type": "integer", "minimum": 0, "description": "Added to every field offset. Default 0."},
                "fields": {"type": "array", "minItems": 1, "maxItems": 64, "items": {"type": "object", "properties": {
                    "name": {"type": "string"},
                    "type": {"type": "string", "enum": ["u8", "i8", "u16", "i16", "u32", "i32", "u64", "i64", "f32", "f64", "bool", "hex", "utf8"]},
                    "offset": {"type": "integer", "minimum": 0},
                    "count": {"type": "integer", "minimum": 1, "maximum": 256, "description": "Element count for scalars, byte count for hex/utf8. Default 1."},
                    "endian": {"type": "string", "enum": ["little", "big"], "description": "Default little."}
                }, "required": ["name", "type", "offset"]}}
                """, "id", "fields"), true, false, DecodeFieldsAsync));

        tools.Add(new Tool("npa_lookup_opcode",
            "Look up the opcode name table loaded for the current game version, by number or by name substring.",
            Schema("""
                "opcode": {"type": "integer", "description": "Opcode number to look up."},
                "query": {"type": "string", "description": "Case-insensitive substring of the name."},
                "direction": {"type": "string", "enum": ["send", "recv"]},
                "limit": {"type": "integer", "minimum": 1, "maximum": 200, "description": "Default 50."}
                """), true, false, LookupOpcodeAsync));

        tools.Add(new Tool("npa_describe_struct",
            "Show the field layout (offset, name, type, size) of the plugin's struct definition for an opcode name.",
            Schema("""
                "name": {"type": "string", "description": "Opcode / struct name, e.g. 'DOWN_ActorControl'."}
                """, "name"), true, false, DescribeStructAsync));

        tools.Add(new Tool("npa_get_filter",
            "Show the filter currently set in the plugin window, the filter presets the user saved, and the filter syntax. " +
            "Presets can be passed by name to the 'preset' argument of the query tools.",
            Schema(""), true, false, GetFilterAsync));

        tools.Add(new Tool("npa_set_filter",
            "Change the filter of the plugin window (what the user sees in the packet list). Either apply a saved preset, " +
            "reset everything, or set individual fields; fields you omit keep their current value. " +
            "This does not delete packets and does not affect what is captured.",
            Schema(FilterFieldProps + """
                , "preset": {"type": "string", "description": "Start from this saved preset instead of the current filter."},
                "reset": {"type": "boolean", "description": "Start from 'show everything' instead of the current filter."}
                """), false, false, SetFilterAsync));

        tools.Add(new Tool("npa_save_filter_preset",
            "Save a named filter preset in the plugin so the user and later queries can reuse it. " +
            "With no filter fields, saves the filter currently set in the plugin window; otherwise saves the given fields " +
            "(omitted fields default to 'show everything').",
            Schema(FilterFieldProps + """
                , "name": {"type": "string", "description": "Preset name, at most 40 characters."},
                "overwrite": {"type": "boolean", "description": "Replace an existing preset with the same name. Default false."}
                """, "name"), false, false, SaveFilterPresetAsync));

        tools.Add(new Tool("npa_set_capture",
            "Pause or resume packet capture in the plugin. While paused, packets are not recorded.",
            Schema("""
                "enabled": {"type": "boolean"}
                """, "enabled"), false, false, SetCaptureAsync));

        tools.Add(new Tool("npa_new_session",
            "Start a new capture session tab. Later packets are recorded there; earlier sessions are kept for comparison.",
            Schema("""
                "name": {"type": "string", "description": "Optional session name, e.g. the experiment being run."}
                """), false, false, NewSessionAsync));

        tools.Add(new Tool("npa_show_packet",
            "Open the plugin window and select a packet there so the user can inspect it.",
            Schema("""
                "id": {"type": "integer"}
                """, "id"), false, false, ShowPacketAsync));
    }

    // ------------------------------------------------------------------ 参数读取

    private static bool TryGetNumber(JsonObject args, string key, out double value)
    {
        value = 0;
        if (args[key] is not JsonValue v)
            return false;
        if (v.TryGetValue<double>(out value))
            return true;
        if (v.TryGetValue<string>(out var text) &&
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return true;
        throw new McpToolException($"'{key}' must be a number.");
    }

    private static long? GetLong(JsonObject args, string key) =>
        TryGetNumber(args, key, out var value) ? (long)value : null;

    private static long RequireLong(JsonObject args, string key) =>
        GetLong(args, key) ?? throw new McpToolException($"Missing required argument '{key}'.");

    private static int GetInt(JsonObject args, string key, int defaultValue, int min, int max) =>
        TryGetNumber(args, key, out var value) ? (int)Math.Clamp(value, min, max) : defaultValue;

    private static bool GetBool(JsonObject args, string key, bool defaultValue)
    {
        if (args[key] is not JsonValue v)
            return defaultValue;
        if (v.TryGetValue<bool>(out var flag))
            return flag;
        if (v.TryGetValue<string>(out var text) && bool.TryParse(text, out flag))
            return flag;
        throw new McpToolException($"'{key}' must be true or false.");
    }

    private static string? GetString(JsonObject args, string key)
    {
        if (args[key] is not JsonValue v)
            return null;
        if (v.TryGetValue<string>(out var text))
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        return v.ToString();
    }

    private static HashSet<int>? GetIntSet(JsonObject args, string key)
    {
        if (args[key] is not JsonArray array || array.Count == 0)
            return null;

        var set = new HashSet<int>();
        foreach (var item in array)
        {
            if (item is JsonValue v && v.TryGetValue<double>(out var number))
                set.Add((int)number);
            else if (item is JsonValue s && s.TryGetValue<string>(out var text) && TryParseInteger(text, out var parsed))
                set.Add((int)parsed);
            else
                throw new McpToolException($"'{key}' must be an array of integers.");
        }

        return set;
    }

    private static bool TryParseInteger(string text, out long value)
    {
        text = text.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return long.TryParse(text[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
        return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
    }

    // ------------------------------------------------------------------ 选择 / 输出

    private static bool IsKnown(PacketInfo p) =>
        !string.IsNullOrWhiteSpace(p.OpcodeName) && p.OpcodeName != "Unknown";

    private static IEnumerable<PacketInfo> SessionPackets(NpaSnapshot snapshot, JsonObject args, out string scope)
    {
        var session = GetString(args, "session") ?? "live";
        scope = session;

        if (session.Equals("all", StringComparison.OrdinalIgnoreCase))
            return snapshot.Sessions.SelectMany(s => s.Packets).OrderBy(p => p.Id);

        NpaSessionSnapshot? found;
        if (session.Equals("live", StringComparison.OrdinalIgnoreCase))
            found = snapshot.Sessions.FirstOrDefault(s => s.IsLive);
        else if (session.Equals("current", StringComparison.OrdinalIgnoreCase))
            found = snapshot.Sessions.FirstOrDefault(s => s.IsCurrent);
        else if (long.TryParse(session, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sessionId))
            found = snapshot.Sessions.FirstOrDefault(s => s.SessionId == sessionId);
        else
            throw new McpToolException("'session' must be 'live', 'current', 'all' or a numeric sessionId from npa_status.");

        if (found == null)
            throw new McpToolException($"Session '{session}' was not found. Call npa_status to list sessions.");

        scope = found.Name;
        return found.Packets;
    }

    private static List<PacketInfo> Select(NpaSnapshot snapshot, JsonObject args, out string scope, long? afterIdOverride = null)
    {
        var source = SessionPackets(snapshot, args, out scope);

        long? afterId = afterIdOverride ?? GetLong(args, "afterId");
        long? beforeId = GetLong(args, "beforeId");
        var direction = GetString(args, "direction")?.ToLowerInvariant();
        var channelText = GetString(args, "channel");
        var opcodes = GetIntSet(args, "opcodes");
        var exclude = GetIntSet(args, "excludeOpcodes");
        var name = GetString(args, "name");
        bool knownOnly = GetBool(args, "knownOnly", false);
        var filters = BuildFilters(snapshot, args);

        PacketDirection? wantDirection = direction switch
        {
            null => null,
            "send" => PacketDirection.Send,
            "recv" or "receive" => PacketDirection.Receive,
            _ => throw new McpToolException("'direction' must be 'send' or 'recv'."),
        };

        PacketChannel? wantChannel = null;
        if (channelText != null)
        {
            if (!Enum.TryParse<PacketChannel>(channelText, true, out var parsed))
                throw new McpToolException("'channel' must be Zone, Chat or Lobby.");
            wantChannel = parsed;
        }

        var result = new List<PacketInfo>();
        foreach (var p in source)
        {
            if (afterId.HasValue && p.Id <= afterId.Value) continue;
            if (beforeId.HasValue && p.Id >= beforeId.Value) continue;
            if (wantDirection.HasValue && p.Direction != wantDirection.Value) continue;
            if (wantChannel.HasValue && p.Channel != wantChannel.Value) continue;
            if (opcodes != null && !opcodes.Contains(p.Opcode)) continue;
            if (exclude != null && exclude.Contains(p.Opcode)) continue;
            if (knownOnly && !IsKnown(p)) continue;
            if (name != null && !p.OpcodeName.Contains(name, StringComparison.OrdinalIgnoreCase)) continue;
            if (filters != null && !PassesAll(filters, p)) continue;
            result.Add(p);
        }

        return result;
    }

    private static PacketInfo FindPacket(NpaSnapshot snapshot, long id)
    {
        foreach (var session in snapshot.Sessions)
        {
            foreach (var p in session.Packets)
            {
                if (p.Id == id)
                    return p;
            }
        }

        throw new McpToolException(
            $"Packet {id} was not found. It may have been dropped (each session keeps at most " +
            $"{snapshot.MaxPacketsPerSession} packets) or deleted. Use npa_list_packets to get current ids.");
    }

    private static string DirectionText(PacketInfo p) => p.Direction == PacketDirection.Send ? "send" : "recv";

    private static JsonObject Meta(PacketInfo p) => new()
    {
        ["id"] = p.Id,
        ["time"] = p.Timestamp.ToString("yyyy-MM-dd'T'HH:mm:ss.fff", CultureInfo.InvariantCulture),
        ["direction"] = DirectionText(p),
        ["channel"] = p.Channel.ToString(),
        ["segment"] = p.Segment.ToString(),
        ["opcode"] = p.Opcode,
        ["opcodeHex"] = $"0x{p.Opcode:X4}",
        ["name"] = IsKnown(p) ? p.OpcodeName : null,
        ["payloadLength"] = p.PayloadLength,
        ["headerLength"] = p.PacketHeaderSize,
        ["sourceId"] = $"0x{p.SourceID:X8}",
        ["targetId"] = $"0x{p.TargetID:X8}",
    };

    private static JsonArray MetaList(IEnumerable<PacketInfo> packets)
    {
        var array = new JsonArray();
        foreach (var p in packets)
            array.Add(Meta(p));
        return array;
    }

    private static JsonObject StructJson(NpaStructView view, bool withValues)
    {
        var fields = new JsonArray();
        foreach (var f in view.Fields)
        {
            var field = new JsonObject
            {
                ["offset"] = f.Offset,
                ["name"] = f.Path,
                ["type"] = f.Type,
                ["size"] = f.Size,
            };
            if (withValues)
            {
                field["value"] = f.Value;
                if (f.IsError)
                    field["error"] = true;
            }

            fields.Add(field);
        }

        return new JsonObject
        {
            ["name"] = view.Name,
            ["size"] = view.Size,
            ["fields"] = fields,
            ["semanticsVerified"] = false,
        };
    }

    // ------------------------------------------------------------------ 过滤（与插件窗口共用同一套规则）

    private static NpaFilterPreset FindPreset(NpaSnapshot snapshot, string name)
    {
        foreach (var preset in snapshot.Presets)
        {
            if (preset.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                return preset;
        }

        var available = snapshot.Presets.Length == 0
            ? "No presets are saved yet."
            : "Available: " + string.Join(", ", snapshot.Presets.Select(p => $"'{p.Name}'")) + ".";
        throw new McpToolException($"Filter preset '{name}' was not found. {available}");
    }

    private static List<PacketFilter>? BuildFilters(NpaSnapshot snapshot, JsonObject args)
    {
        List<PacketFilter>? filters = null;

        var text = GetString(args, "filter");
        if (text != null)
        {
            if (text.Length > PacketFilterSpec.MaxTextLength)
                throw new McpToolException($"'filter' is too long (max {PacketFilterSpec.MaxTextLength} characters).");
            (filters ??= []).Add(new PacketFilter(PacketFilterSpec.None with { Text = text }));
        }

        var presetName = GetString(args, "preset");
        if (presetName != null)
            (filters ??= []).Add(new PacketFilter(FindPreset(snapshot, presetName).Spec));

        if (GetBool(args, "useUiFilter", false) && !snapshot.UiFilter.IsEmpty)
            (filters ??= []).Add(new PacketFilter(snapshot.UiFilter));

        return filters;
    }

    private static bool PassesAll(List<PacketFilter> filters, PacketInfo packet)
    {
        foreach (var filter in filters)
        {
            if (!filter.Matches(packet))
                return false;
        }

        return true;
    }

    private static JsonObject SpecJson(PacketFilterSpec spec) => new()
    {
        ["text"] = spec.Text,
        ["actorControl"] = spec.ActorControl,
        ["send"] = spec.Send,
        ["receive"] = spec.Receive,
        ["zone"] = spec.Zone,
        ["chat"] = spec.Chat,
        ["lobby"] = spec.Lobby,
        ["knownOnly"] = spec.KnownOnly,
        ["showsEverything"] = spec.IsEmpty,
    };

    /// <summary>用参数里给出的字段覆盖 baseSpec；anyGiven 表示是否给出了至少一个字段。</summary>
    private static PacketFilterSpec ReadSpecFields(JsonObject args, PacketFilterSpec baseSpec, out bool anyGiven)
    {
        anyGiven = false;
        var spec = baseSpec;

        if (args["text"] is JsonValue textValue)
        {
            var text = textValue.TryGetValue<string>(out var t) ? t : textValue.ToString();
            if (text.Length > PacketFilterSpec.MaxTextLength)
                throw new McpToolException($"'text' is too long (max {PacketFilterSpec.MaxTextLength} characters).");
            spec = spec with { Text = text };
            anyGiven = true;
        }

        if (args["actorControl"] is JsonValue actorValue)
        {
            var actor = actorValue.TryGetValue<string>(out var a) ? a : actorValue.ToString();
            if (actor.Length > PacketFilterSpec.MaxActorControlLength)
                throw new McpToolException($"'actorControl' is too long (max {PacketFilterSpec.MaxActorControlLength} characters).");
            spec = spec with { ActorControl = actor };
            anyGiven = true;
        }

        bool Flag(string key, bool current)
        {
            if (args[key] == null)
                return current;
            return GetBool(args, key, current);
        }

        var updated = spec with
        {
            Send = Flag("send", spec.Send),
            Receive = Flag("receive", spec.Receive),
            Zone = Flag("zone", spec.Zone),
            Chat = Flag("chat", spec.Chat),
            Lobby = Flag("lobby", spec.Lobby),
            KnownOnly = Flag("knownOnly", spec.KnownOnly),
        };

        foreach (var key in (string[])["send", "receive", "zone", "chat", "lobby", "knownOnly"])
            anyGiven |= args[key] != null;

        return updated.Normalized();
    }

    private static JsonArray PresetsJson(NpaSnapshot snapshot)
    {
        var presets = new JsonArray();
        foreach (var preset in snapshot.Presets)
        {
            var entry = SpecJson(preset.Spec);
            entry["name"] = preset.Name;
            presets.Add(entry);
        }

        return presets;
    }

    /// <summary>某组过滤条件在窗口当前会话里显示多少个包。</summary>
    private static JsonObject VisibleCount(NpaSnapshot snapshot, PacketFilterSpec spec)
    {
        var session = snapshot.Sessions.FirstOrDefault(s => s.IsCurrent);
        if (session == null)
            return new JsonObject();

        var filter = new PacketFilter(spec);
        int shown = 0;
        foreach (var p in session.Packets)
        {
            if (filter.Matches(p))
                shown++;
        }

        return new JsonObject { ["session"] = session.Name, ["shown"] = shown, ["total"] = session.Packets.Length };
    }

    private async Task<JsonNode> GetFilterAsync(JsonObject args, CancellationToken ct)
    {
        var snapshot = await backend.SnapshotAsync(ct).ConfigureAwait(false);
        return new JsonObject
        {
            ["uiFilter"] = SpecJson(snapshot.UiFilter),
            ["visibleInWindow"] = VisibleCount(snapshot, snapshot.UiFilter),
            ["presets"] = PresetsJson(snapshot),
            ["syntax"] = FilterSyntax,
            ["usage"] = "Pass filter='<expression>', preset='<name>' or useUiFilter=true to npa_list_packets, " +
                        "npa_wait_packets, npa_opcode_stats and npa_find_value.",
        };
    }

    private async Task<JsonNode> SetFilterAsync(JsonObject args, CancellationToken ct)
    {
        var snapshot = await backend.SnapshotAsync(ct).ConfigureAwait(false);
        var presetName = GetString(args, "preset");
        bool reset = GetBool(args, "reset", false);

        var baseSpec = presetName != null ? FindPreset(snapshot, presetName).Spec
            : reset ? PacketFilterSpec.None
            : snapshot.UiFilter;

        var spec = ReadSpecFields(args, baseSpec, out var anyGiven);
        if (!anyGiven && presetName == null && !reset)
            throw new McpToolException("Nothing to change: pass 'preset', 'reset' or at least one filter field.");

        var applied = await backend.SetUiFilterAsync(spec, ct).ConfigureAwait(false);
        snapshot = await backend.SnapshotAsync(ct).ConfigureAwait(false);

        var result = new JsonObject
        {
            ["uiFilter"] = SpecJson(applied),
            ["visibleInWindow"] = VisibleCount(snapshot, applied),
        };
        if (!applied.Send && !applied.Receive || !applied.Zone && !applied.Chat && !applied.Lobby)
            result["warning"] = "This filter hides every packet (no direction or no channel is enabled).";
        return result;
    }

    private async Task<JsonNode> SaveFilterPresetAsync(JsonObject args, CancellationToken ct)
    {
        var name = GetString(args, "name") ?? throw new McpToolException("Missing required argument 'name'.");
        if (name.Length > 40)
            throw new McpToolException("'name' is too long (max 40 characters).");
        bool overwrite = GetBool(args, "overwrite", false);

        var snapshot = await backend.SnapshotAsync(ct).ConfigureAwait(false);
        var spec = ReadSpecFields(args, PacketFilterSpec.None, out var anyGiven);
        if (!anyGiven)
            spec = snapshot.UiFilter;

        var error = await backend.SaveFilterPresetAsync(name, spec, overwrite, ct).ConfigureAwait(false);
        if (error != null)
            throw new McpToolException(error);

        snapshot = await backend.SnapshotAsync(ct).ConfigureAwait(false);
        var saved = SpecJson(spec);
        saved["name"] = name;
        return new JsonObject
        {
            ["saved"] = saved,
            ["source"] = anyGiven ? "arguments" : "current window filter",
            ["presets"] = new JsonArray(snapshot.Presets.Select(p => (JsonNode?)JsonValue.Create(p.Name)).ToArray()),
        };
    }

    // ------------------------------------------------------------------ 工具实现

    private async Task<JsonNode> StatusAsync(JsonObject args, CancellationToken ct)
    {
        var snapshot = await backend.SnapshotAsync(ct).ConfigureAwait(false);
        var sessions = new JsonArray();
        foreach (var s in snapshot.Sessions)
        {
            sessions.Add(new JsonObject
            {
                ["sessionId"] = s.SessionId.ToString(CultureInfo.InvariantCulture),
                ["name"] = s.Name,
                ["packets"] = s.Packets.Length,
                ["live"] = s.IsLive,
                ["current"] = s.IsCurrent,
                ["firstId"] = s.Packets.Length > 0 ? s.Packets[0].Id : null,
                ["lastId"] = s.Packets.Length > 0 ? s.Packets[^1].Id : null,
            });
        }

        return new JsonObject
        {
            ["plugin"] = "FFXIV Network Packet Analysis Tool",
            ["pluginVersion"] = backend.PluginVersion,
            ["gameVersion"] = backend.GameVersion,
            ["captureEnabled"] = snapshot.CaptureEnabled,
            ["lastPacketId"] = snapshot.LastPacketId,
            ["pendingInQueue"] = snapshot.QueueLength,
            ["maxPacketsPerSession"] = snapshot.MaxPacketsPerSession,
            ["opcodeTable"] = new JsonObject
            {
                ["send"] = backend.UpOpcodes.Count,
                ["recv"] = backend.DownOpcodes.Count,
                ["region"] = "CN",
            },
            ["channels"] = new JsonArray("Zone", "Chat", "Lobby"),
            ["sessions"] = sessions,
            ["uiFilterActive"] = !snapshot.UiFilter.IsEmpty,
            ["filterPresets"] = new JsonArray(snapshot.Presets.Select(p => (JsonNode?)JsonValue.Create(p.Name)).ToArray()),
            ["notes"] = "Offsets are payload-relative. headerLength is 32 for Zone sends and 16 for other IPC packets. " +
                        "A recorded send means the client queued the packet; it does not prove the server accepted it.",
        };
    }

    private static JsonObject ListResult(NpaSnapshot snapshot, List<PacketInfo> matched, string scope, int limit, bool ascending)
    {
        List<PacketInfo> page = ascending
            ? matched.Take(limit).ToList()
            : matched.AsEnumerable().Reverse().Take(limit).ToList();

        var result = new JsonObject
        {
            ["session"] = scope,
            ["matched"] = matched.Count,
            ["returned"] = page.Count,
            ["hasMore"] = matched.Count > page.Count,
            ["order"] = ascending ? "asc" : "desc",
            ["lastPacketId"] = snapshot.LastPacketId,
            ["packets"] = MetaList(page),
        };

        if (ascending)
            result["nextAfterId"] = page.Count > 0 ? page[^1].Id : null;

        return result;
    }

    private async Task<JsonNode> ListPacketsAsync(JsonObject args, CancellationToken ct)
    {
        var snapshot = await backend.SnapshotAsync(ct).ConfigureAwait(false);
        var matched = Select(snapshot, args, out var scope);
        int limit = GetInt(args, "limit", 50, 1, MaxListLimit);

        var order = GetString(args, "order")?.ToLowerInvariant();
        bool ascending = order switch
        {
            "asc" => true,
            "desc" => false,
            null => args["afterId"] != null,
            _ => throw new McpToolException("'order' must be 'asc' or 'desc'."),
        };

        return ListResult(snapshot, matched, scope, limit, ascending);
    }

    private async Task<JsonNode> WaitPacketsAsync(JsonObject args, CancellationToken ct)
    {
        int minCount = GetInt(args, "minCount", 1, 1, MaxListLimit);
        int timeoutMs = GetInt(args, "timeoutMs", 5000, 100, MaxWaitMs);
        int settleMs = GetInt(args, "settleMs", 300, 0, 5000);
        int limit = GetInt(args, "limit", 50, 1, MaxListLimit);

        var snapshot = await backend.SnapshotAsync(ct).ConfigureAwait(false);
        long afterId = GetLong(args, "afterId") ?? snapshot.LastPacketId;

        var started = Environment.TickCount64;
        long deadline = started + timeoutMs;
        long? settleUntil = null;
        List<PacketInfo> matched;
        string scope;

        while (true)
        {
            matched = Select(snapshot, args, out scope, afterId);
            long now = Environment.TickCount64;

            if (matched.Count >= minCount)
            {
                settleUntil ??= Math.Min(now + settleMs, deadline);
                if (now >= settleUntil.Value)
                    break;
            }
            else if (now >= deadline)
            {
                break;
            }

            await Task.Delay(100, ct).ConfigureAwait(false);
            snapshot = await backend.SnapshotAsync(ct).ConfigureAwait(false);
        }

        var result = ListResult(snapshot, matched, scope, limit, true);
        result["afterId"] = afterId;
        result["satisfied"] = matched.Count >= minCount;
        result["waitedMs"] = Environment.TickCount64 - started;
        if (!snapshot.CaptureEnabled)
            result["warning"] = "Capture is paused, so no new packets are being recorded. Use npa_set_capture.";
        return result;
    }

    private static byte[] ViewBytes(PacketInfo p, bool includeHeader) =>
        includeHeader ? p.RawData ?? [] : p.GetPayloadData().ToArray();

    private async Task<JsonNode> GetPacketAsync(JsonObject args, CancellationToken ct)
    {
        long id = RequireLong(args, "id");
        bool includeHeader = GetBool(args, "includeHeader", false);
        bool parseStruct = GetBool(args, "parseStruct", true);
        bool dump = GetBool(args, "dump", false);
        int offset = GetInt(args, "offset", 0, 0, int.MaxValue);
        int count = GetInt(args, "count", 512, 1, MaxReadBytes);

        var snapshot = await backend.SnapshotAsync(ct).ConfigureAwait(false);
        var packet = FindPacket(snapshot, id);
        var data = ViewBytes(packet, includeHeader);

        if (offset > data.Length)
            throw new McpToolException($"offset {offset} is beyond the data length {data.Length}.");

        int available = Math.Min(count, data.Length - offset);
        var slice = data.AsSpan(offset, available);

        var result = new JsonObject
        {
            ["packet"] = Meta(packet),
            ["view"] = includeHeader ? "header+payload" : "payload",
            ["totalLength"] = data.Length,
            ["offset"] = offset,
            ["count"] = available,
            ["nextOffset"] = offset + available < data.Length ? offset + available : null,
            ["hex"] = Convert.ToHexString(slice),
        };

        if (dump)
        {
            var lines = new JsonArray();
            for (int i = 0; i < slice.Length; i += 16)
            {
                var row = slice.Slice(i, Math.Min(16, slice.Length - i));
                var ascii = new StringBuilder(row.Length);
                foreach (var b in row)
                    ascii.Append(b >= 32 && b < 127 ? (char)b : '.');
                lines.Add($"{offset + i:X4}: {Convert.ToHexString(row)}  {ascii}");
            }

            result["dump"] = lines;
        }

        if (parseStruct)
        {
            var view = backend.ParseStruct(packet);
            result["struct"] = view == null ? null : StructJson(view, true);
            if (view == null)
                result["structNote"] = "No struct definition for this opcode. Use npa_decode_fields to test a layout.";
        }

        return result;
    }

    private async Task<JsonNode> OpcodeStatsAsync(JsonObject args, CancellationToken ct)
    {
        var snapshot = await backend.SnapshotAsync(ct).ConfigureAwait(false);
        var matched = Select(snapshot, args, out var scope);
        int top = GetInt(args, "top", 50, 1, MaxListLimit);

        var groups = matched
            .GroupBy(p => (p.Direction, p.Channel, p.Opcode))
            .Select(g => new
            {
                First = g.First(),
                Count = g.Count(),
                Bytes = g.Sum(p => (long)p.PayloadLength),
                MinLength = g.Min(p => p.PayloadLength),
                MaxLength = g.Max(p => p.PayloadLength),
                FirstId = g.Min(p => p.Id),
                LastId = g.Max(p => p.Id),
            })
            .OrderByDescending(g => g.Count)
            .ThenBy(g => g.First.Opcode)
            .ToList();

        var rows = new JsonArray();
        foreach (var g in groups.Take(top))
        {
            rows.Add(new JsonObject
            {
                ["direction"] = DirectionText(g.First),
                ["channel"] = g.First.Channel.ToString(),
                ["opcode"] = g.First.Opcode,
                ["opcodeHex"] = $"0x{g.First.Opcode:X4}",
                ["name"] = IsKnown(g.First) ? g.First.OpcodeName : null,
                ["count"] = g.Count,
                ["payloadBytes"] = g.Bytes,
                ["minLength"] = g.MinLength,
                ["maxLength"] = g.MaxLength,
                ["firstId"] = g.FirstId,
                ["lastId"] = g.LastId,
            });
        }

        double seconds = matched.Count > 1 ? (matched[^1].Timestamp - matched[0].Timestamp).TotalSeconds : 0;
        return new JsonObject
        {
            ["session"] = scope,
            ["packets"] = matched.Count,
            ["distinctOpcodes"] = groups.Count,
            ["spanSeconds"] = Math.Round(seconds, 3),
            ["lastPacketId"] = snapshot.LastPacketId,
            ["groups"] = rows,
        };
    }

    private async Task<JsonNode> DiffPacketsAsync(JsonObject args, CancellationToken ct)
    {
        long idA = RequireLong(args, "idA");
        long idB = RequireLong(args, "idB");
        int maxRanges = GetInt(args, "maxRanges", 64, 1, 256);

        var snapshot = await backend.SnapshotAsync(ct).ConfigureAwait(false);
        var a = FindPacket(snapshot, idA);
        var b = FindPacket(snapshot, idB);
        var dataA = ViewBytes(a, false);
        var dataB = ViewBytes(b, false);

        int common = Math.Min(dataA.Length, dataB.Length);
        var ranges = new JsonArray();
        int differingBytes = 0;
        int rangeCount = 0;

        for (int i = 0; i < common;)
        {
            if (dataA[i] == dataB[i])
            {
                i++;
                continue;
            }

            int start = i;
            while (i < common && dataA[i] != dataB[i])
                i++;

            int length = i - start;
            differingBytes += length;
            rangeCount++;
            if (ranges.Count < maxRanges)
            {
                int shown = Math.Min(length, 32);
                ranges.Add(new JsonObject
                {
                    ["offset"] = start,
                    ["length"] = length,
                    ["a"] = Convert.ToHexString(dataA, start, shown),
                    ["b"] = Convert.ToHexString(dataB, start, shown),
                    ["truncated"] = length > shown ? true : null,
                });
            }
        }

        var result = new JsonObject
        {
            ["a"] = Meta(a),
            ["b"] = Meta(b),
            ["sameOpcode"] = a.Opcode == b.Opcode && a.Direction == b.Direction && a.Channel == b.Channel,
            ["lengthA"] = dataA.Length,
            ["lengthB"] = dataB.Length,
            ["comparedBytes"] = common,
            ["differingBytes"] = differingBytes,
            ["differingRanges"] = rangeCount,
            ["ranges"] = ranges,
        };

        var structA = backend.ParseStruct(a);
        var structB = backend.ParseStruct(b);
        if (structA != null && structB != null && structA.Name == structB.Name)
        {
            var fields = new JsonArray();
            for (int i = 0; i < Math.Min(structA.Fields.Length, structB.Fields.Length); i++)
            {
                var fa = structA.Fields[i];
                var fb = structB.Fields[i];
                if (fa.Value == fb.Value)
                    continue;

                fields.Add(new JsonObject
                {
                    ["offset"] = fa.Offset,
                    ["name"] = fa.Path,
                    ["type"] = fa.Type,
                    ["a"] = fa.Value,
                    ["b"] = fb.Value,
                });
            }

            result["struct"] = structA.Name;
            result["differingFields"] = fields;
        }

        return result;
    }

    private sealed record Needle(string Label, byte[] Bytes);

    private static List<Needle> BuildNeedles(string value, string type)
    {
        static byte[] Le(ulong v, int size)
        {
            Span<byte> buffer = stackalloc byte[8];
            BinaryPrimitives.WriteUInt64LittleEndian(buffer, v);
            return buffer[..size].ToArray();
        }

        static byte[] ParseHex(string text)
        {
            var clean = text.Replace(" ", "").Replace("-", "").Replace(",", "").Replace("0x", "", StringComparison.OrdinalIgnoreCase);
            if (clean.Length == 0 || clean.Length % 2 != 0)
                throw new McpToolException("Hex value must contain an even number of hex digits.");
            try
            {
                return Convert.FromHexString(clean);
            }
            catch (FormatException)
            {
                throw new McpToolException("Hex value contains non-hex characters.");
            }
        }

        long ParseSigned()
        {
            if (!TryParseInteger(value, out var parsed))
                throw new McpToolException($"'{value}' is not an integer (use decimal or 0x hex).");
            return parsed;
        }

        var needles = new List<Needle>();
        switch (type)
        {
            case "hex":
                needles.Add(new Needle("hex", ParseHex(value)));
                break;
            case "utf8":
                needles.Add(new Needle("utf8", Encoding.UTF8.GetBytes(value)));
                break;
            case "u8":
                needles.Add(new Needle("u8", Le((ulong)ParseSigned(), 1)));
                break;
            case "u16" or "i16":
                needles.Add(new Needle(type, Le((ulong)ParseSigned(), 2)));
                break;
            case "u32" or "i32":
                needles.Add(new Needle(type, Le((ulong)ParseSigned(), 4)));
                break;
            case "u64" or "i64":
                needles.Add(new Needle(type, Le((ulong)ParseSigned(), 8)));
                break;
            case "f32":
                if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var f))
                    throw new McpToolException($"'{value}' is not a float.");
                var floatBytes = new byte[4];
                BinaryPrimitives.WriteSingleLittleEndian(floatBytes, f);
                needles.Add(new Needle("f32", floatBytes));
                break;
            case "auto":
                if (TryParseInteger(value, out var number))
                {
                    var unsigned = (ulong)number;
                    if (number >= 0 && unsigned <= 0xFFFF)
                        needles.Add(new Needle("u16", Le(unsigned, 2)));
                    if (number >= int.MinValue && number <= uint.MaxValue)
                        needles.Add(new Needle("u32", Le(unsigned, 4)));
                    else
                        needles.Add(new Needle("u64", Le(unsigned, 8)));
                }
                else
                {
                    needles.Add(new Needle("utf8", Encoding.UTF8.GetBytes(value)));
                }

                break;
            default:
                throw new McpToolException($"Unsupported type '{type}'.");
        }

        if (needles.Any(n => n.Bytes.Length == 0))
            throw new McpToolException("The value is empty.");
        return needles;
    }

    private async Task<JsonNode> FindValueAsync(JsonObject args, CancellationToken ct)
    {
        var value = GetString(args, "value") ?? throw new McpToolException("Missing required argument 'value'.");
        var type = (GetString(args, "type") ?? "auto").ToLowerInvariant();
        int limit = GetInt(args, "limit", 50, 1, MaxListLimit);
        double tolerance = TryGetNumber(args, "tolerance", out var t) ? Math.Max(0, t) : 0;

        bool floatRange = type == "f32" && tolerance > 0;
        float target = 0;
        if (floatRange && !float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out target))
            throw new McpToolException($"'{value}' is not a float.");

        var needles = floatRange ? new List<Needle>() : BuildNeedles(value, type);

        var snapshot = await backend.SnapshotAsync(ct).ConfigureAwait(false);
        var candidates = Select(snapshot, args, out var scope);

        var matches = new JsonArray();
        int matchedPackets = 0;
        const int MaxOffsetsPerPacket = 8;

        foreach (var p in candidates)
        {
            ct.ThrowIfCancellationRequested();
            var payload = p.GetPayloadData();
            JsonArray? hits = null;

            if (floatRange)
            {
                for (int i = 0; i + 4 <= payload.Length && (hits?.Count ?? 0) < MaxOffsetsPerPacket; i++)
                {
                    var candidate = BinaryPrimitives.ReadSingleLittleEndian(payload.Slice(i, 4));
                    if (float.IsFinite(candidate) && Math.Abs(candidate - target) <= tolerance)
                    {
                        hits ??= new JsonArray();
                        hits.Add(new JsonObject
                        {
                            ["offset"] = i,
                            ["as"] = "f32",
                            ["value"] = Math.Round(candidate, 4),
                        });
                    }
                }
            }
            else
            {
                foreach (var needle in needles)
                {
                    int from = 0;
                    while (from <= payload.Length - needle.Bytes.Length && (hits?.Count ?? 0) < MaxOffsetsPerPacket)
                    {
                        int index = payload[from..].IndexOf(needle.Bytes);
                        if (index < 0)
                            break;

                        hits ??= new JsonArray();
                        hits.Add(new JsonObject { ["offset"] = from + index, ["as"] = needle.Label });
                        from += index + 1;
                    }
                }
            }

            if (hits == null)
                continue;

            matchedPackets++;
            if (matches.Count < limit)
            {
                var entry = Meta(p);
                entry["hits"] = hits;
                matches.Add(entry);
            }
        }

        return new JsonObject
        {
            ["session"] = scope,
            ["value"] = value,
            ["searchedAs"] = floatRange
                ? new JsonArray($"f32 within {tolerance.ToString(CultureInfo.InvariantCulture)}")
                : new JsonArray(needles.Select(n => (JsonNode?)JsonValue.Create(n.Label)).ToArray()),
            ["searchedPackets"] = candidates.Count,
            ["matchedPackets"] = matchedPackets,
            ["returned"] = matches.Count,
            ["matches"] = matches,
            ["note"] = "A byte match is a candidate, not proof of meaning; short values such as u16 match by coincidence. " +
                       "Confirm with a second sample where the value differs.",
        };
    }

    private static JsonNode? ReadScalar(ReadOnlySpan<byte> data, string type, bool big)
    {
        return type switch
        {
            "u8" => data[0],
            "i8" => (sbyte)data[0],
            "bool" => data[0] != 0,
            "u16" => big ? BinaryPrimitives.ReadUInt16BigEndian(data) : BinaryPrimitives.ReadUInt16LittleEndian(data),
            "i16" => big ? BinaryPrimitives.ReadInt16BigEndian(data) : BinaryPrimitives.ReadInt16LittleEndian(data),
            "u32" => big ? BinaryPrimitives.ReadUInt32BigEndian(data) : BinaryPrimitives.ReadUInt32LittleEndian(data),
            "i32" => big ? BinaryPrimitives.ReadInt32BigEndian(data) : BinaryPrimitives.ReadInt32LittleEndian(data),
            // 64 位整数用字符串返回，避免 JSON 数字精度丢失。
            "u64" => (big ? BinaryPrimitives.ReadUInt64BigEndian(data) : BinaryPrimitives.ReadUInt64LittleEndian(data))
                .ToString(CultureInfo.InvariantCulture),
            "i64" => (big ? BinaryPrimitives.ReadInt64BigEndian(data) : BinaryPrimitives.ReadInt64LittleEndian(data))
                .ToString(CultureInfo.InvariantCulture),
            "f32" => FloatNode(big ? BinaryPrimitives.ReadSingleBigEndian(data) : BinaryPrimitives.ReadSingleLittleEndian(data)),
            "f64" => FloatNode(big ? BinaryPrimitives.ReadDoubleBigEndian(data) : BinaryPrimitives.ReadDoubleLittleEndian(data)),
            _ => null,
        };

        static JsonNode FloatNode(double v) =>
            double.IsFinite(v) ? JsonValue.Create(v) : JsonValue.Create(v.ToString(CultureInfo.InvariantCulture));
    }

    private static int ScalarSize(string type) => type switch
    {
        "u8" or "i8" or "bool" => 1,
        "u16" or "i16" => 2,
        "u32" or "i32" or "f32" => 4,
        "u64" or "i64" or "f64" => 8,
        _ => 0,
    };

    private async Task<JsonNode> DecodeFieldsAsync(JsonObject args, CancellationToken ct)
    {
        long id = RequireLong(args, "id");
        int baseOffset = GetInt(args, "baseOffset", 0, 0, int.MaxValue);
        if (args["fields"] is not JsonArray fieldArray || fieldArray.Count == 0)
            throw new McpToolException("'fields' must be a non-empty array.");
        if (fieldArray.Count > 64)
            throw new McpToolException("At most 64 fields per call.");

        var snapshot = await backend.SnapshotAsync(ct).ConfigureAwait(false);
        var packet = FindPacket(snapshot, id);
        var payload = packet.GetPayloadData();

        var decoded = new JsonArray();
        foreach (var item in fieldArray)
        {
            if (item is not JsonObject field)
                throw new McpToolException("Each field must be an object.");

            var name = GetString(field, "name") ?? throw new McpToolException("A field is missing 'name'.");
            var type = (GetString(field, "type") ?? throw new McpToolException($"Field '{name}' is missing 'type'.")).ToLowerInvariant();
            long offset = (GetLong(field, "offset") ?? throw new McpToolException($"Field '{name}' is missing 'offset'.")) + baseOffset;
            int count = GetInt(field, "count", 1, 1, 256);
            bool big = (GetString(field, "endian") ?? "little").Equals("big", StringComparison.OrdinalIgnoreCase);

            var entry = new JsonObject { ["name"] = name, ["type"] = type, ["offset"] = offset };

            int elementSize = type is "hex" or "utf8" ? 1 : ScalarSize(type);
            if (elementSize == 0)
                throw new McpToolException($"Field '{name}' has unsupported type '{type}'.");

            long byteLength = (long)elementSize * count;
            if (offset < 0 || offset + byteLength > payload.Length)
            {
                entry["available"] = false;
                entry["reason"] = $"needs bytes {offset}..{offset + byteLength - 1}, payload has {payload.Length}";
                decoded.Add(entry);
                continue;
            }

            var slice = payload.Slice((int)offset, (int)byteLength);
            entry["available"] = true;

            if (type == "hex")
            {
                entry["value"] = Convert.ToHexString(slice);
            }
            else if (type == "utf8")
            {
                int end = slice.IndexOf((byte)0);
                var textBytes = end >= 0 ? slice[..end] : slice;
                try
                {
                    entry["value"] = new UTF8Encoding(false, true).GetString(textBytes);
                }
                catch (ArgumentException)
                {
                    entry["available"] = false;
                    entry["reason"] = "not valid UTF-8";
                }
            }
            else if (count == 1)
            {
                entry["value"] = ReadScalar(slice, type, big);
            }
            else
            {
                var values = new JsonArray();
                for (int i = 0; i < count; i++)
                    values.Add(ReadScalar(slice.Slice(i * elementSize, elementSize), type, big));
                entry["value"] = values;
            }

            decoded.Add(entry);
        }

        return new JsonObject
        {
            ["packet"] = Meta(packet),
            ["baseOffset"] = baseOffset,
            ["fields"] = decoded,
            ["semanticsVerified"] = false,
        };
    }

    private Task<JsonNode> LookupOpcodeAsync(JsonObject args, CancellationToken ct)
    {
        long? opcode = GetLong(args, "opcode");
        var query = GetString(args, "query");
        var direction = GetString(args, "direction")?.ToLowerInvariant();
        int limit = GetInt(args, "limit", 50, 1, MaxListLimit);

        if (opcode == null && query == null)
            throw new McpToolException("Provide 'opcode' or 'query'.");

        var entries = new JsonArray();
        int total = 0;

        void Scan(IReadOnlyDictionary<int, string> table, string label)
        {
            foreach (var (number, name) in table.OrderBy(e => e.Key))
            {
                if (opcode.HasValue && number != opcode.Value)
                    continue;
                if (query != null && !name.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;

                total++;
                if (entries.Count >= limit)
                    continue;

                entries.Add(new JsonObject
                {
                    ["direction"] = label,
                    ["opcode"] = number,
                    ["opcodeHex"] = $"0x{number:X4}",
                    ["name"] = name,
                    ["hasStruct"] = backend.DescribeStruct(name) != null,
                });
            }
        }

        if (direction is null or "send")
            Scan(backend.UpOpcodes, "send");
        if (direction is null or "recv" or "receive")
            Scan(backend.DownOpcodes, "recv");

        return Task.FromResult<JsonNode>(new JsonObject
        {
            ["gameVersion"] = backend.GameVersion,
            ["region"] = "CN",
            ["matched"] = total,
            ["returned"] = entries.Count,
            ["entries"] = entries,
        });
    }

    private Task<JsonNode> DescribeStructAsync(JsonObject args, CancellationToken ct)
    {
        var name = GetString(args, "name") ?? throw new McpToolException("Missing required argument 'name'.");
        var view = backend.DescribeStruct(name)
                   ?? throw new McpToolException($"No struct definition found for '{name}'. Use npa_lookup_opcode to find names with hasStruct=true.");
        return Task.FromResult<JsonNode>(StructJson(view, false));
    }

    private async Task<JsonNode> SetCaptureAsync(JsonObject args, CancellationToken ct)
    {
        if (args["enabled"] == null)
            throw new McpToolException("Missing required argument 'enabled'.");

        bool enabled = GetBool(args, "enabled", true);
        await backend.SetCaptureAsync(enabled, ct).ConfigureAwait(false);
        var snapshot = await backend.SnapshotAsync(ct).ConfigureAwait(false);
        return new JsonObject
        {
            ["captureEnabled"] = snapshot.CaptureEnabled,
            ["lastPacketId"] = snapshot.LastPacketId,
        };
    }

    private async Task<JsonNode> NewSessionAsync(JsonObject args, CancellationToken ct)
    {
        var name = GetString(args, "name");
        if (name is { Length: > 48 })
            name = name[..48];

        long sessionId = await backend.NewSessionAsync(name, ct).ConfigureAwait(false);
        var snapshot = await backend.SnapshotAsync(ct).ConfigureAwait(false);
        return new JsonObject
        {
            ["sessionId"] = sessionId.ToString(CultureInfo.InvariantCulture),
            ["name"] = snapshot.Sessions.FirstOrDefault(s => s.SessionId == sessionId)?.Name,
            ["lastPacketId"] = snapshot.LastPacketId,
        };
    }

    private async Task<JsonNode> ShowPacketAsync(JsonObject args, CancellationToken ct)
    {
        long id = RequireLong(args, "id");
        bool shown = await backend.ShowPacketAsync(id, ct).ConfigureAwait(false);
        if (!shown)
            throw new McpToolException($"Packet {id} was not found; it may have been dropped or deleted.");

        return new JsonObject { ["shown"] = true, ["id"] = id };
    }
}
