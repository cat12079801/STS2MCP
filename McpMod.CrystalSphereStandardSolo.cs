using System;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private const string CrystalSphereStandardSoloKey = "standard_solo";

    private static bool ReadCrystalSphereStandardSolo(IRunState run, Player? player, ref string path)
    {
        path = "local_player";
        if (player == null)
            throw new InvalidOperationException("Local player is unavailable.");
        path = "run.modifiers";
        int modifierCount = run.Modifiers?.Count ?? throw new InvalidOperationException("Run modifiers are unavailable.");
        path = "run.players";
        var players = run.Players ?? throw new InvalidOperationException("Run players are unavailable.");
        bool soleLocalPlayer = players.Count == 1 && ReferenceEquals(players[0], player);
        path = "net_service";
        var netType = RunManager.Instance.NetService?.Type
            ?? throw new InvalidOperationException("Run network service is unavailable.");

        path = "run";
        var mode = run.GameMode;
        bool custom = run.IsCustomGame;
        return mode == GameMode.Standard && !custom && modifierCount == 0
            && soleLocalPlayer && netType == NetGameType.Singleplayer;
    }
}
