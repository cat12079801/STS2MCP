using System.Collections.Generic;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;

namespace STS2_MCP;

public static partial class McpMod
{
    // The permanent deck is visible in NDeckViewScreen during combat as well.
    private static void AddDeckState(Dictionary<string, object?> state, Player player, bool inCombat)
    {
        // Player.Deck is created with the Player, but a run in character select has not been
        // through PopulateStartingDeck yet, so an empty deck is a normal state, not an error.
        var deckCards = player.Deck?.Cards;
        if (deckCards == null)
            return;

        state["deck_count"] = deckCards.Count;
        var deck = new List<Dictionary<string, object?>>();
        int deckIndex = 0;
        foreach (var card in deckCards)
        {
            var cardInfo = BuildCardInfo(card, PileType.Deck);
            cardInfo["index"] = deckIndex;
            if (inCombat)
            {
                AttachPermanentCardValues(cardInfo, card, $"player.deck[{deckIndex}]");
                cardInfo["combat_uids"] = GetDeckCombatUids(card);
            }
            AttachAllowlistedState(cardInfo, "card", card, "deck");
            deck.Add(cardInfo);
            deckIndex++;
        }
        state["deck"] = deck;
    }

    private static void AttachPermanentCardValues(Dictionary<string, object?> row, CardModel card, string context)
    {
        ReadInternalStateValue(row, "floor_added_to_deck", () => card.FloorAddedToDeck, context);
        ReadInternalStateValue(row, "enchantment", () =>
            card.Enchantment is { } enchantment ? new Dictionary<string, object?>
            {
                ["id"] = enchantment.Id.Entry,
                ["amount"] = enchantment.Amount,
                ["status"] = enchantment.Status.ToString()
            } : null, context);
        // 札の本文に出る、恒久札ごとに違う値。戦闘の札の行の tinker_time_rider・dynamic_vars と同じ形。
        if (card is MadScience madScience)
        {
            ReadInternalStateValue(row, "type", () => madScience.Type.ToString(), context);
            ReadInternalStateValue(row, "tinker_time_rider", () => madScience.TinkerTimeRider.ToString(), context);
        }
        else if (card is Guilty guilty)
            ReadInternalStateValue(row, "dynamic_vars", () => new Dictionary<string, object?>
                { ["Combats"] = guilty.DynamicVars["Combats"].BaseValue }, context);
    }

    private static Dictionary<string, object?> BuildStolenDeckCard(CardModel card)
    {
        var row = new Dictionary<string, object?>
        {
            ["id"] = card.Id.Entry,
            ["upgrade_level"] = card.CurrentUpgradeLevel
        };
        AttachPermanentCardValues(row, card, "status.SWIPE_POWER.stolen_card.deck_card");
        return row;
    }
}
