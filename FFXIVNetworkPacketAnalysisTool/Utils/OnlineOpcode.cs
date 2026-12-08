using System;
using System.Collections.Generic;
using Framework = FFXIVClientStructs.FFXIV.Client.System.Framework;

namespace FFXIVNetworkPacketAnalysisTool.Utils;

public sealed class OnlineOpcode
{
    private readonly Configuration _configuration;
    private readonly LocalDownOpcodeParser _downOpcodeParser = new();

    public OnlineOpcode(Plugin plugin)
    {
        _configuration = plugin.Configuration;
    }

    public void Run()
    {
        string gameVersion;
        unsafe
        {
            gameVersion = Framework.Framework.Instance()->GameVersionString;
        }

        _configuration.GameVersion = gameVersion;
        _configuration.UpOpcodes.Clear();
        _configuration.DownOpcodes.Clear();

        // Up opcodes prefer the fixed mapping, then use the local signature resolver as supplement.
        ClientZoneOpcodeMap.ApplyTo(_configuration.UpOpcodes);

        // Down opcodes prefer a fixed 7.5 mapping, then use local parsing as supplement.
        ServerZoneOpcodeMap.ApplyTo(_configuration.DownOpcodes);
        var fixedCount = _configuration.DownOpcodes.Count;

        var parsedOpcodes = new Dictionary<int, string>();
        if (_downOpcodeParser.TryPopulate(parsedOpcodes, out var mappedCount, out var message))
        {
            var mergedCount = 0;
            var conflictCount = 0;

            foreach (var (opcode, name) in parsedOpcodes)
            {
                if (_configuration.DownOpcodes.TryAdd(opcode, name))
                {
                    mergedCount++;
                    continue;
                }

                if (!_configuration.DownOpcodes[opcode].Equals(name, StringComparison.Ordinal))
                {
                    conflictCount++;
                }
            }

            // Local signature / hand-written mappings (up + down) only fill remaining gaps.
            LocalOpcode.SetLocalOpcodes(_configuration.UpOpcodes, _configuration.DownOpcodes);
            Plugin.ChatGui.Print($"{gameVersion} opcodes loaded: up {_configuration.UpOpcodes.Count}, down fixed {fixedCount}, parsed +{mergedCount}.");
            Plugin.Log.Info($"[LocalOpcode] {message} Parsed={mappedCount}, Merged={mergedCount}, Conflicts={conflictCount}.");
            return;
        }

        // Local signature / hand-written mappings (up + down) only fill remaining gaps.
        LocalOpcode.SetLocalOpcodes(_configuration.UpOpcodes, _configuration.DownOpcodes);
        Plugin.ChatGui.Print($"{gameVersion} opcodes loaded: up {_configuration.UpOpcodes.Count}, down fixed {fixedCount} (parser failed).");
        Plugin.Log.Warning($"[LocalOpcode] {message}");
    }
}
