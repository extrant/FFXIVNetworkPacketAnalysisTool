using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Framework = FFXIVClientStructs.FFXIV.Client.System.Framework;

namespace FFXIVNetworkPacketAnalysisTool.Utils;

/// <summary>
/// Opcode 名称表加载。
///
/// 优先使用 Yarukon/FFXIVNetworkOpcodes (https://github.com/Yarukon/FFXIVNetworkOpcodes)
/// 按游戏版本号发布的【国服】Opcode：output/CN_{yyyy.MM.dd}/opcodes_internal.json。
/// 在线表拉取完成前、或当前版本尚未发布 (404) / 网络失败时，使用内置固定表 + 本地解析兜底。
///
/// 本插件只适配国服。如果需要国际服 / 韩服，请自行修改源码：
/// 把 <see cref="OnlineRegion"/> 改为 "Global" / "KR"（需该仓库有对应版本目录），
/// 并按需替换 ClientZoneOpcodeMap / ServerZoneOpcodeMap 中的内置兜底表。
/// </summary>
public sealed class OnlineOpcode
{
    private const string OnlineRegion = "CN";

    private const string OnlineUrlFormat =
        "https://raw.githubusercontent.com/Yarukon/FFXIVNetworkOpcodes/master/output/{0}_{1}/opcodes_internal.json";

    // 在线表名称 -> 本插件结构体名称（名称不一致的条目）。
    private static readonly Dictionary<string, string> OnlineServerNameAliases = new(StringComparer.Ordinal)
    {
        ["ActionEffect1"] = "DOWN_Effect",
        ["ActionEffect8"] = "DOWN_AoeEffect8",
        ["ActionEffect16"] = "DOWN_AoeEffect16",
        ["ActionEffect24"] = "DOWN_AoeEffect24",
        ["ActionEffect32"] = "DOWN_AoeEffect32",
        ["UpdateHpMpTp"] = "DOWN_UpdateHpMpGp",
        ["UpdateParty"] = "DOWN_PartyUpdate",
    };

    private static readonly Dictionary<string, string> OnlineClientNameAliases = new(StringComparer.Ordinal)
    {
        ["ActionRequest"] = "UP_ActionSend",
        ["ActionRequestGroundTargeted"] = "UP_ActionSendPos",
        ["StartTalkEvent"] = "UP_EventStart",
        ["Dive"] = "UP_DiveStart",
        ["UpdatePositionHandlerInstance"] = "UP_UpdatePositionInstance",
        ["SendChatMessage"] = "UP_ChatHandler",
    };

    private readonly Configuration _configuration;
    private readonly LocalDownOpcodeParser _downOpcodeParser = new();

    public OnlineOpcode(Plugin plugin)
    {
        _configuration = plugin.Configuration;
    }

    public void Run()
    {
        var gameVersion = ReadGameVersion();
        _configuration.GameVersion = gameVersion;

        // 本地解析结果来自当前游戏二进制，与版本一致；只解析一次，在线 / 兜底两条路径共用。
        var parsedDownOpcodes = new Dictionary<int, string>();
        var parserOk = _downOpcodeParser.TryPopulate(parsedDownOpcodes, out var mappedCount, out var parserMessage);
        if (parserOk)
            Plugin.Log.Info($"[LocalOpcode] {parserMessage} Parsed={mappedCount}.");
        else
            Plugin.Log.Warning($"[LocalOpcode] {parserMessage}");

        // 1. 立即加载内置兜底表，保证插件启动后马上可以识别包名。
        ApplyFallback(gameVersion, parsedDownOpcodes, parserOk);

        // 2. 后台拉取在线表，成功后整体替换。
        _ = Task.Run(() => LoadOnlineAsync(gameVersion, parsedDownOpcodes));
    }

    // 插件随游戏启动加载时，Framework 的版本字符串可能还是空的；这时读游戏目录下的 ffxivgame.ver（同一个版本号）。
    private static string ReadGameVersion()
    {
        string gameVersion;
        unsafe
        {
            var framework = Framework.Framework.Instance();
            gameVersion = framework == null ? string.Empty : framework->GameVersionString;
        }

        if (!string.IsNullOrWhiteSpace(gameVersion))
            return gameVersion;

        try
        {
            var gameDirectory = Path.GetDirectoryName(Environment.ProcessPath);
            var versionFile = gameDirectory == null ? null : Path.Combine(gameDirectory, "ffxivgame.ver");
            if (versionFile != null && File.Exists(versionFile))
            {
                var fileVersion = File.ReadAllText(versionFile).Trim();
                Plugin.Log.Info($"[OnlineOpcode] Framework game version is empty; using {versionFile}: {fileVersion}.");
                return fileVersion;
            }
        }
        catch (Exception ex)
        {
            Plugin.Log.Warning($"[OnlineOpcode] Could not read ffxivgame.ver: {ex.Message}");
        }

        return gameVersion ?? string.Empty;
    }

    private void ApplyFallback(string gameVersion, Dictionary<int, string> parsedDownOpcodes, bool parserOk)
    {
        var up = new Dictionary<int, string>();
        var down = new Dictionary<int, string>();

        // 内置固定表（编写时的版本，可能落后于当前游戏版本）。
        ClientZoneOpcodeMap.ApplyTo(up);
        ServerZoneOpcodeMap.ApplyTo(down);
        var fixedCount = down.Count;

        var mergedCount = MergeDown(down, parsedDownOpcodes, out var conflictCount);

        // 本地签名 / 手写映射只补缺。
        LocalOpcode.SetLocalOpcodes(up, down);

        SwapTables(up, down);

        Plugin.ChatGui.Print(parserOk
            ? Loc.F("opcode.fallbackLoaded", gameVersion, up.Count, fixedCount, mergedCount)
            : Loc.F("opcode.fallbackLoaded.noParser", gameVersion, up.Count, fixedCount));
        if (conflictCount > 0)
            Plugin.Log.Info($"[LocalOpcode] Fallback conflicts with fixed table: {conflictCount}.");
    }

    private async Task LoadOnlineAsync(string gameVersion, Dictionary<int, string> parsedDownOpcodes)
    {
        try
        {
            // GameVersionString 形如 2026.11.25.0000.0000，取日期部分对应仓库目录 CN_2026.11.25。
            if (gameVersion.Length < 10)
            {
                Plugin.ChatGui.PrintError(Loc.F("opcode.badVersion", gameVersion));
                return;
            }

            var versionDate = gameVersion[..10];
            var url = string.Format(OnlineUrlFormat, OnlineRegion, versionDate);

            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            using var response = await client.GetAsync(url);
            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                Plugin.ChatGui.PrintError(Loc.F("opcode.notPublished", $"{OnlineRegion}_{versionDate}"));
                return;
            }

            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync();

            if (!TryParseOnline(json, out var onlineUp, out var onlineDown, out var onlineVersion))
            {
                Plugin.ChatGui.PrintError(Loc.T("opcode.parseFailed"));
                return;
            }

            var up = new Dictionary<int, string>(onlineUp);
            var down = new Dictionary<int, string>(onlineDown);
            var onlineUpCount = up.Count;
            var onlineDownCount = down.Count;

            // 在线表与当前版本一致，不再混入旧版本的内置固定表；只用本地解析 / 签名结果补缺。
            var mergedCount = MergeDown(down, parsedDownOpcodes, out var conflictCount);
            LocalOpcode.SetLocalOpcodes(up, down);

            SwapTables(up, down);

            Plugin.ChatGui.Print(Loc.F("opcode.onlineLoaded", $"{OnlineRegion} {onlineVersion}", onlineUpCount, onlineDownCount, mergedCount));
            Plugin.Log.Info($"[OnlineOpcode] {url} loaded. Up={up.Count}, Down={down.Count}, ParserMerged={mergedCount}, ParserConflicts={conflictCount}.");
        }
        catch (Exception ex)
        {
            try
            {
                Plugin.ChatGui.PrintError(Loc.F("opcode.fetchFailed", ex.Message));
            }
            catch
            {
                // 插件可能已被卸载。
            }
        }
    }

    private static bool TryParseOnline(string json, out Dictionary<int, string> up, out Dictionary<int, string> down, out string version)
    {
        up = new Dictionary<int, string>();
        down = new Dictionary<int, string>();
        version = string.Empty;

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("version", out var versionElement))
            version = versionElement.GetString() ?? string.Empty;

        if (!root.TryGetProperty("lists", out var lists))
            return false;

        if (lists.TryGetProperty("ServerZoneIpcType", out var server))
            ReadList(server, down, "DOWN_", OnlineServerNameAliases);

        if (lists.TryGetProperty("ClientZoneIpcType", out var client))
            ReadList(client, up, "UP_", OnlineClientNameAliases);

        return up.Count > 0 || down.Count > 0;
    }

    private static void ReadList(JsonElement list, Dictionary<int, string> destination, string prefix, Dictionary<string, string> aliases)
    {
        foreach (var entry in list.EnumerateObject())
        {
            // 跳过 _record_unkXX_ 之类的占位条目。
            if (entry.Name.StartsWith('_') || !entry.Value.TryGetInt32(out var opcode))
                continue;

            var name = aliases.TryGetValue(entry.Name, out var alias) ? alias : prefix + entry.Name;
            destination.TryAdd(opcode, name);
        }
    }

    private static int MergeDown(Dictionary<int, string> down, Dictionary<int, string> parsed, out int conflictCount)
    {
        var mergedCount = 0;
        conflictCount = 0;

        foreach (var (opcode, name) in parsed)
        {
            if (down.TryAdd(opcode, name))
            {
                mergedCount++;
                continue;
            }

            if (!down[opcode].Equals(name, StringComparison.Ordinal))
                conflictCount++;
        }

        return mergedCount;
    }

    // 抓包线程会并发读取这两个表：构建好新字典后整体替换引用，避免在读取时修改同一个字典。
    private void SwapTables(Dictionary<int, string> up, Dictionary<int, string> down)
    {
        _configuration.UpOpcodes = up;
        _configuration.DownOpcodes = down;
    }
}
