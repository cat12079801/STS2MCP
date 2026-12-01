using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;

namespace STS2_MCP;

public static partial class McpMod
{
    // ToastyMittens.AfterPlayerTurnStart calls PowerCmd.Apply<StrengthPower> on its owner.
    // Match CombatState.IterateHookListeners' IsMelted filter and read the game's gate.
    private static void AttachPlayerCanReceivePowers(Dictionary<string, object?> state,
        IEnumerable<RelicModel> relics, Creature creature)
    {
        if (relics.Any(relic => relic is ToastyMittens && !relic.IsMelted))
            ReadInternalStateValue(state, "can_receive_powers", () => creature.CanReceivePowers, "player");
    }
}
