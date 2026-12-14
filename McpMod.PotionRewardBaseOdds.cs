using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Odds;

namespace STS2_MCP;

public static partial class McpMod
{
    private static bool ShouldAttachPotionRewardBaseOdds(string? screen, bool hasCurrentBattle)
        => screen == "map" || hasCurrentBattle;

    private static void AttachPotionRewardBaseOdds(Dictionary<string, object?> state, Player player, string? screen,
        bool hasCurrentBattle)
    {
        if (ShouldAttachPotionRewardBaseOdds(screen, hasCurrentBattle))
            ReadInternalStateValue(state, PotionRewardBaseOddsKey, () => ReadPotionRewardBaseOdds(player), "player");
    }

    // PotionRewardOdds.Roll uses this value before adjusting the roll for the room or checking its result.
    private static float ReadPotionRewardBaseOdds(Player player)
    {
        var odds = ReadDeclaredStateField<PlayerOddsSet>(player, typeof(Player), "<PlayerOdds>k__BackingField");
        var potionReward = ReadDeclaredStateField<PotionRewardOdds>(odds, typeof(PlayerOddsSet), "<PotionReward>k__BackingField");
        var value = ReadDeclaredStateField<float>(potionReward, typeof(AbstractOdds), "<CurrentValue>k__BackingField");
        if (!float.IsFinite(value))
            throw new InvalidOperationException("PotionRewardOdds.CurrentValue is not finite");
        return value;
    }
}
