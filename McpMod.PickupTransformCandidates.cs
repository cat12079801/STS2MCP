using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;

namespace STS2_MCP;

public static partial class McpMod
{
    private static readonly MethodInfo? CreateMaulMethod = typeof(Claws).GetMethod("CreateMaulFromOriginal",
        BindingFlags.Instance | BindingFlags.NonPublic, new[] { typeof(CardModel), typeof(bool) });

    /// <summary>
    /// The cards one deck card can become. Random results are the set CardFactory.CreateRandomCardForTransform
    /// draws from; listing it takes no Rng, and every displayed copy is detached from the run. Claws has one
    /// fixed result, read from the sample its own preview shows.
    /// </summary>
    private static List<Dictionary<string, object?>> ReadPickupTransformCandidates(PickupTransformResult result,
        CardModel original, Player player)
    {
        if (result == PickupTransformResult.Maul)
            return new() { ReadMaulResult(original, player) };

        var candidates = BuildEventCardCandidates(
            CardFactory.GetDefaultTransformationOptions(
                (CardModel)ShallowCloneMethod.Invoke(original, null)!, isInCombat: false),
            player, includeUpgrade: result == PickupTransformResult.RandomUpgraded);
        return candidates.Count > 0 ? candidates
            : throw new InvalidOperationException("The card has no transformation options.");
    }

    // forPreview: true builds the card from the canonical Maul and a clone of the enchantment. Only forPreview: false
    // creates a card in the run. FinalizeUpgradeInternal is the step CardCmd.Upgrade and CardCmd.Enchant add to it.
    private static Dictionary<string, object?> ReadMaulResult(CardModel original, Player player)
    {
        if (CreateMaulMethod == null)
            throw new MissingMethodException(nameof(Claws), "CreateMaulFromOriginal");
        var relic = player.Relics.OfType<Claws>().LastOrDefault()
            ?? throw new InvalidOperationException("The local player does not hold the relic.");
        var maul = CreateMaulMethod.Invoke(relic, BindingFlags.DoNotWrapExceptions, null,
            new object[] { original, true }, null) as CardModel
            ?? throw new InvalidOperationException("The preview returned no card.");
        maul.Owner = player;
        maul.FinalizeUpgradeInternal();
        var row = ReadEventDeckStage(maul, (_, error) => throw error)!;
        row["id"] = maul.Id.Entry;
        row["type"] = maul.Type.ToString();
        row["rarity"] = maul.Rarity.ToString();
        row["multiplicity"] = 1;
        row["enchantment_id"] = maul.Enchantment?.Id.Entry;
        row["enchantment_amount"] = maul.Enchantment?.Amount;
        return row;
    }
}
