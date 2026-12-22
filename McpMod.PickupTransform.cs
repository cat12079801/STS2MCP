using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;

namespace STS2_MCP;

public static partial class McpMod
{
    /// <summary>
    /// <c>card_select.pickup_transform</c>: what each eligible deck card can become on the transform screen of
    /// Astrolabe, NewLeaf and Claws, and the picks in the order the screen returns them. Rows follow
    /// CardSelectCmd.FromDeckForTransformation's filter over the deck and must match the shown cards one to one
    /// by reference. The candidates are the public set; the draw and its RNG are never read
    /// (McpMod.PickupTransformCandidates.cs).
    /// </summary>
    private static void AttachPickupTransform(Dictionary<string, object?> state, NCardGridSelectionScreen screen,
        AncientPickup? pickup, Player? player, string? unavailable, IReadOnlyCollection<CardModel>? selection)
    {
        if (pickup?.Result == null) return;

        var reasons = new Dictionary<string, string>();
        List<Dictionary<string, object?>>? rows = null;
        List<int>? selected = null;
        void Fail(string field, Exception error)
        {
            reasons[field] = Flatten($"{error.GetType().Name}: {error.Message}");
            Warn($"card_select.pickup_transform.{field}", error);
        }

        string path = "context";
        try
        {
            if (player == null)
                throw new InvalidOperationException(unavailable ?? "The local player's deck selection is unavailable.");

            path = "cards";
            if (!TryGetCardSelectCandidates(screen, out _, out var shown, out var reason))
                throw new InvalidOperationException(reason);
            var positions = new Dictionary<CardModel, int>(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < shown.Length; i++)
                if (!positions.TryAdd(shown[i], i))
                    throw new InvalidOperationException($"Candidate {i} occurs more than once in the selection.");

            try
            {
                if (selection == null) throw new InvalidOperationException("The screen's selected cards are unavailable.");
                selected = selection.Select(card => positions.TryGetValue(card, out int index) ? index
                    : throw new InvalidOperationException("A selected card is not among the candidates.")).ToList();
            }
            catch (Exception ex) { Fail("selected_indices", ex); }

            path = "rows";
            var eligible = ReadTransformableDeckCards(player, positions);
            rows = eligible.Select(entry => new Dictionary<string, object?>
            {
                ["deck_index"] = entry.DeckIndex,
                ["card_id"] = entry.Card.Id.Entry,
                ["enchantment_id"] = entry.Card.Enchantment?.Id.Entry,
                ["candidates"] = null
            }).ToList();
            for (int i = 0; i < rows.Count; i++)
            {
                try { rows[i]["candidates"] = ReadPickupTransformCandidates(pickup.Result.Value, eligible[i].Card, player); }
                catch (Exception ex) { Fail($"rows[{i}].candidates", ex); }
            }
        }
        catch (Exception ex)
        {
            rows = null;
            Fail(path, ex);
        }

        state["pickup_transform"] = new Dictionary<string, object?>
        {
            ["known"] = reasons.Count == 0,
            ["source"] = $"{pickup.RelicType}.{nameof(RelicModel.AfterObtained)}",
            ["unavailable_reasons"] = reasons,
            ["rows"] = rows,
            ["selected_indices"] = selected
        };
    }

    private static List<(int DeckIndex, CardModel Card)> ReadTransformableDeckCards(Player player,
        Dictionary<CardModel, int> shown)
    {
        var pile = PileType.Deck.GetPile(player);
        var seen = new HashSet<CardModel>(ReferenceEqualityComparer.Instance);
        var eligible = new List<(int, CardModel)>();
        for (int i = 0; i < pile.Cards.Count; i++)
        {
            var card = pile.Cards[i];
            if (!seen.Add(card))
                throw new InvalidOperationException($"Deck card {i} occurs more than once in the local deck.");
            if (!ReferenceEquals(card.Owner, player) || !ReferenceEquals(card.Pile, pile))
                throw new InvalidOperationException($"Deck card {i} does not belong to the local deck.");
            if (card.Type == CardType.Quest || !card.IsTransformable) continue;
            if (!shown.ContainsKey(card))
                throw new InvalidOperationException($"Transformable deck card {i} is not among the candidates.");
            eligible.Add((i, card));
        }
        if (eligible.Count != shown.Count)
            throw new InvalidOperationException("The selection shows a card that is not a transformable deck card.");
        return eligible;
    }
}
