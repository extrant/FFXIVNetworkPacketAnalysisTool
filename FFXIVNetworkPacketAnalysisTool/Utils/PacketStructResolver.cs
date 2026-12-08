using FFXIVNetworkPacketAnalysisTool.PacketStructures;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;

namespace FFXIVNetworkPacketAnalysisTool.Utils;

public enum PacketStructSource
{
    None = 0,
    FFCS = 1,
    Manual = 2
}

public readonly record struct PacketStructResolveResult(Type? Type, PacketStructSource Source);

public static class PacketStructResolver
{
    private static readonly object InitLock = new();
    private static bool _initialized;

    private static readonly ConcurrentDictionary<string, PacketStructResolveResult> ResolveCache =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, Type> ManualExactTypes =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, List<Type>> ManualNormalizedTypes =
        new(StringComparer.Ordinal);

    private static readonly Dictionary<string, List<Type>> FfcsExactTypes =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, List<Type>> FfcsNormalizedTypes =
        new(StringComparer.Ordinal);

    private static readonly HashSet<string> IndexedAssemblies =
        new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> AliasMap =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["DOWN_Effect"] = "ActionEffect1",
            ["DOWN_AoeEffect8"] = "ActionEffect8",
            ["DOWN_AoeEffect16"] = "ActionEffect16",
            ["DOWN_AoeEffect24"] = "ActionEffect24",
            ["DOWN_AoeEffect32"] = "ActionEffect32",
            ["DOWN_UpdateHpMpGp"] = "UpdateHpMpTp",
            ["DOWN_ObjectSpawn"] = "SpawnObject",
            ["DOWN_PlayerSpawn"] = "SpawnPlayer",
            ["DOWN_NpcSpawn"] = "SpawnNPC",
            ["DOWN_NpcSpawn2"] = "SpawnBoss"
        };

    public static PacketStructResolveResult Resolve(string opcodeName)
    {
        if (string.IsNullOrWhiteSpace(opcodeName))
            return new PacketStructResolveResult(null, PacketStructSource.None);

        EnsureInitialized();
        EnsureFfcsIndexed();

        if (ResolveCache.TryGetValue(opcodeName, out var cached))
            return cached;

        var candidates = BuildCandidates(opcodeName);

        var ffcsType = ResolveFromLookup(candidates.ExactNames, candidates.NormalizedNames, FfcsExactTypes, FfcsNormalizedTypes);
        if (ffcsType != null)
        {
            var ffcsResult = new PacketStructResolveResult(ffcsType, PacketStructSource.FFCS);
            ResolveCache[opcodeName] = ffcsResult;
            return ffcsResult;
        }

        var manualType = ResolveFromManualLookup(candidates.ExactNames, candidates.NormalizedNames);
        if (manualType != null)
        {
            var manualResult = new PacketStructResolveResult(manualType, PacketStructSource.Manual);
            ResolveCache[opcodeName] = manualResult;
            return manualResult;
        }

        var missResult = new PacketStructResolveResult(null, PacketStructSource.None);
        ResolveCache[opcodeName] = missResult;
        return missResult;
    }

    public static Type? ResolveType(string opcodeName) => Resolve(opcodeName).Type;

    public static bool TryGetStructSize(string opcodeName, out int size)
    {
        size = 0;
        var result = Resolve(opcodeName);
        if (result.Type == null)
            return false;

        var structLayout = result.Type.GetCustomAttribute<StructLayoutAttribute>(inherit: false);
        if (structLayout != null && structLayout.Size > 0)
        {
            size = structLayout.Size;
            return true;
        }

        try
        {
            size = Marshal.SizeOf(result.Type);
            return size > 0;
        }
        catch
        {
            return false;
        }
    }

    private static void EnsureInitialized()
    {
        if (_initialized)
            return;

        lock (InitLock)
        {
            if (_initialized)
                return;

            RebuildLookup();
            _initialized = true;
        }
    }

    private static void EnsureFfcsIndexed()
    {
        lock (InitLock)
        {
            var beforeCount = FfcsExactTypes.Count + FfcsNormalizedTypes.Count;

            // FFCS assemblies might be loaded after plugin initialization, so re-index lazily.
            IndexLoadedFfcsAssemblies();

            var afterCount = FfcsExactTypes.Count + FfcsNormalizedTypes.Count;
            if (afterCount > beforeCount)
            {
                // New FFCS types were indexed; clear cache so previous misses can be retried.
                ResolveCache.Clear();
            }
        }
    }

    private static void RebuildLookup()
    {
        ResolveCache.Clear();
        ManualExactTypes.Clear();
        ManualNormalizedTypes.Clear();
        FfcsExactTypes.Clear();
        FfcsNormalizedTypes.Clear();
        IndexedAssemblies.Clear();

        IndexAssembly(Assembly.GetExecutingAssembly(), PacketStructSource.Manual);
        IndexLoadedFfcsAssemblies();
    }

    private static void IndexLoadedFfcsAssemblies()
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var name = assembly.GetName().Name;
            if (string.IsNullOrWhiteSpace(name))
                continue;

            if (!name.Contains("FFXIVClientStructs", StringComparison.OrdinalIgnoreCase))
                continue;

            IndexAssembly(assembly, PacketStructSource.FFCS);
        }
    }

    private static void IndexAssembly(Assembly assembly, PacketStructSource source)
    {
        var assemblyId = assembly.FullName ?? assembly.GetName().Name ?? string.Empty;
        if (IndexedAssemblies.Contains(assemblyId))
            return;

        IndexedAssemblies.Add(assemblyId);

        var allTypes = GetTypesSafe(assembly);
        foreach (var type in allTypes)
        {
            if (!IsCandidateStructType(type, source))
                continue;

            var typeName = type.Name;
            var normalized = Normalize(typeName);
            if (string.IsNullOrEmpty(normalized))
                continue;

            switch (source)
            {
                case PacketStructSource.Manual:
                    ManualExactTypes[typeName] = type;
                    AddLookupList(ManualNormalizedTypes, normalized, type);
                    break;
                case PacketStructSource.FFCS:
                    AddLookupList(FfcsExactTypes, typeName, type);
                    AddLookupList(FfcsNormalizedTypes, normalized, type);
                    break;
            }
        }
    }

    private static Type[] GetTypesSafe(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(t => t != null).Cast<Type>().ToArray();
        }
        catch
        {
            return Array.Empty<Type>();
        }
    }

    private static bool IsCandidateStructType(Type type, PacketStructSource source)
    {
        if (!type.IsValueType || type.IsEnum || type.IsGenericTypeDefinition)
            return false;

        var name = type.Name;
        if (string.IsNullOrWhiteSpace(name))
            return false;

        if (name.StartsWith("<", StringComparison.Ordinal) ||
            name.StartsWith("FixedSizeArray", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("InlineArray", StringComparison.OrdinalIgnoreCase))
            return false;

        var ns = type.Namespace ?? string.Empty;
        if (source == PacketStructSource.Manual)
            return ns == typeof(DOWN_Effect).Namespace;

        if (!ns.StartsWith("FFXIVClientStructs.", StringComparison.Ordinal))
            return false;

        if (!ns.Contains(".Network", StringComparison.Ordinal))
            return false;

        return true;
    }

    private static void AddLookupList(Dictionary<string, List<Type>> dict, string key, Type type)
    {
        if (!dict.TryGetValue(key, out var types))
        {
            types = new List<Type>();
            dict[key] = types;
        }

        if (!types.Contains(type))
            types.Add(type);
    }

    private static Type? ResolveFromManualLookup(IReadOnlyList<string> exactNames, IReadOnlyList<string> normalizedNames)
    {
        foreach (var name in exactNames)
        {
            if (ManualExactTypes.TryGetValue(name, out var type))
                return type;
        }

        foreach (var normalized in normalizedNames)
        {
            if (ManualNormalizedTypes.TryGetValue(normalized, out var types))
                return PickBestType(types);
        }

        return null;
    }

    private static Type? ResolveFromLookup(
        IReadOnlyList<string> exactNames,
        IReadOnlyList<string> normalizedNames,
        Dictionary<string, List<Type>> exactLookup,
        Dictionary<string, List<Type>> normalizedLookup)
    {
        foreach (var name in exactNames)
        {
            if (exactLookup.TryGetValue(name, out var types))
                return PickBestType(types);
        }

        foreach (var normalized in normalizedNames)
        {
            if (normalizedLookup.TryGetValue(normalized, out var types))
                return PickBestType(types);
        }

        return null;
    }

    private static Type? PickBestType(List<Type> types)
    {
        if (types.Count == 0)
            return null;

        if (types.Count == 1)
            return types[0];

        Type? best = null;
        var bestScore = int.MinValue;

        foreach (var type in types)
        {
            var score = 0;
            var ns = type.Namespace ?? string.Empty;

            if (ns.Contains(".Client.Game.Network", StringComparison.Ordinal))
                score += 20;
            else if (ns.Contains(".Network", StringComparison.Ordinal))
                score += 10;

            var layout = type.GetCustomAttribute<StructLayoutAttribute>(inherit: false);
            if (layout != null && layout.Size > 0)
            {
                score += 5;
                if (layout.Size <= 4)
                    score -= 5;
            }

            if (score > bestScore)
            {
                best = type;
                bestScore = score;
            }
        }

        return best ?? types[0];
    }

    private static (List<string> ExactNames, List<string> NormalizedNames) BuildCandidates(string opcodeName)
    {
        var exactSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalizedSet = new HashSet<string>(StringComparer.Ordinal);
        var exactNames = new List<string>();
        var normalizedNames = new List<string>();

        void AddExact(string? name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return;

            if (!exactSet.Add(name))
                return;

            exactNames.Add(name);

            var normalized = Normalize(name);
            if (!string.IsNullOrWhiteSpace(normalized) && normalizedSet.Add(normalized))
                normalizedNames.Add(normalized);
        }

        AddExact(opcodeName);

        var strippedName = StripDirectionPrefix(opcodeName);
        AddExact(strippedName);

        if (AliasMap.TryGetValue(opcodeName, out var aliasByOpcode))
            AddExact(aliasByOpcode);
        if (!string.IsNullOrWhiteSpace(strippedName) && AliasMap.TryGetValue(strippedName, out var aliasByStripped))
            AddExact(aliasByStripped);

        if (!string.IsNullOrWhiteSpace(strippedName))
        {
            if (strippedName.StartsWith("AoeEffect", StringComparison.OrdinalIgnoreCase))
                AddExact(strippedName.Replace("AoeEffect", "ActionEffect", StringComparison.OrdinalIgnoreCase));
            else if (strippedName.Equals("Effect", StringComparison.OrdinalIgnoreCase))
                AddExact("ActionEffect1");

            if (strippedName.EndsWith("Gp", StringComparison.OrdinalIgnoreCase))
                AddExact(strippedName[..^2] + "Tp");
        }

        // Some FFCS packet structs use Packet/Ipc suffixes, so add them as candidates.
        var snapshot = exactNames.ToArray();
        foreach (var candidate in snapshot)
        {
            AddExact(candidate + "Packet");
            AddExact(candidate + "Ipc");
        }

        return (exactNames, normalizedNames);
    }

    private static string? StripDirectionPrefix(string? opcodeName)
    {
        if (string.IsNullOrWhiteSpace(opcodeName))
            return opcodeName;

        const string downPrefix = "DOWN_";
        const string upPrefix = "UP_";

        if (opcodeName.StartsWith(downPrefix, StringComparison.OrdinalIgnoreCase))
            return opcodeName[downPrefix.Length..];
        if (opcodeName.StartsWith(upPrefix, StringComparison.OrdinalIgnoreCase))
            return opcodeName[upPrefix.Length..];

        return opcodeName;
    }

    private static string Normalize(string name)
    {
        Span<char> buffer = stackalloc char[name.Length];
        var idx = 0;

        foreach (var c in name)
        {
            if (!char.IsLetterOrDigit(c))
                continue;

            buffer[idx++] = char.ToUpperInvariant(c);
        }

        if (idx == 0)
            return string.Empty;

        return new string(buffer[..idx]);
    }
}
