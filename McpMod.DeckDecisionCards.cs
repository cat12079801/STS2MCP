using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private sealed record PublishedDeck(IReadOnlyList<CardModel> Cards, List<Dictionary<string, object?>> Rows);

    // AddDeckState and this reader run in the same main-thread response. Validate
    // every published position, including cards a selector would filter out.
    private static PublishedDeck ReadPublishedDeck(Player? player, Dictionary<string, object?>? playerState,
        ref string path, bool verifyInstances = false)
    {
        path = "player.deck";
        var pile = player?.Deck;
        var cards = pile?.Cards;
        if (cards == null || playerState?.GetValueOrDefault("deck") is not List<Dictionary<string, object?>> deck ||
            deck.Count != cards.Count)
            throw new InvalidOperationException("Published deck is unavailable or differs in size.");
        path = "player.deck_count";
        if (!Equals(playerState.GetValueOrDefault("deck_count"), cards.Count))
            throw new InvalidOperationException("Published deck count does not match the local deck.");

        var seen = new HashSet<CardModel>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            path = $"player.deck[{i}].id";
            string cardId = card.Id.Entry;
            if (string.IsNullOrWhiteSpace(cardId) || !Equals(deck[i].GetValueOrDefault("id"), cardId))
                throw new InvalidOperationException("Card ID does not match the published deck.");
            path = $"player.deck[{i}].index";
            if (!Equals(deck[i].GetValueOrDefault("index"), i) || (verifyInstances && !seen.Add(card)))
                throw new InvalidOperationException("Card does not have a unique matching deck index.");
            if (verifyInstances)
            {
                path = $"player.deck[{i}].owner";
                if (!ReferenceEquals(card.Owner, player))
                    throw new InvalidOperationException("Card owner does not match the local player.");
                path = $"player.deck[{i}].pile";
                if (!ReferenceEquals(card.Pile, pile))
                    throw new InvalidOperationException("Card does not belong to the local deck pile.");
            }
        }
        return new(cards, deck);
    }

    private static void AttachDeckCardFields(PublishedDeck deck, bool includeTransformable, bool includePreviews)
    {
        for (int i = 0; i < deck.Cards.Count; i++)
        {
            var card = deck.Cards[i];
            var row = deck.Rows[i];
            string context = $"player.deck[{i}]";
            // CardModel.Tags initializes _tags on demand. Keep that write on a copy,
            // just as we keep the actual upgrade and all of its changes on a copy.
            ReadInternalStateValue(row, "tags", () => ((CardModel)ShallowCloneMethod.Invoke(card, null)!).Tags
                .OrderBy(tag => (int)tag).Select(tag => tag.ToString()).ToArray(), context);
            ReadInternalStateValue(row, "is_removable", () => card.IsRemovable, context);
            if (includeTransformable)
                ReadInternalStateValue(row, "is_transformable", () => card.IsTransformable, context);
            if (includePreviews && row.GetValueOrDefault("is_upgradable") is true)
                AttachDeckUpgradePreview(row, card, context);
        }
    }

    private static void AttachDeckUpgradePreview(Dictionary<string, object?> row, CardModel card, string context)
    {
        CardModel preview;
        try { preview = BuildUpgradedCardPreview(card); }
        catch (Exception ex)
        {
            row["upgrade_preview"] = null;
            RecordInternalStateFailure(row, "upgrade_preview", ex, context);
            return;
        }

        row["upgrade_preview"] = ReadDeckDecisionDisplay(preview, PileType.Hand,
            (key, error) => RecordInternalStateFailure(row, $"upgrade_preview.{key}", error, context), strict: false);
    }

    private static Dictionary<string, object?>? ReadDeckDecisionDisplay(CardModel card, PileType pile,
        Action<string, Exception> fail, bool strict = true)
    {
        var display = new Dictionary<string, object?>();
        bool complete = true;
        void Read(string key, Func<object?> read)
        {
            try { display[key] = read(); }
            catch (Exception ex)
            {
                complete = false;
                fail(key, ex);
            }
        }

        Read("name", () => RequiredPreviewText(card.Title));
        Read("cost", () => RequiredPreviewText(GetCostDisplay(card)));
        Read("star_cost", () => GetStarCostDisplay(card));
        // SafeGetCardDescription falls back to the base localization on failure.
        // The fallback cannot establish what the upgraded card actually displays.
        Read("description", () =>
        {
            RefreshEnchantedCardDisplay(card);
            return RequiredPreviewText(StripRichTextTags(card.GetDescriptionForPile(pile)).Replace("\n", " "));
        });
        Read("keywords", () => BuildHoverTips(card.HoverTips, strict));
        return complete ? display : null;
    }

    /// <summary>
    /// Puts the enchantment into the numbers the card's text prints, as NCard.UpdateVisuals does when the game draws the
    /// card. Cloning, upgrading and downgrading a card all reset them (DynamicVar.ResetToBase), and nothing draws the
    /// copies read here nor, without the UI, any card. Only the display values (PreviewValue, EnchantedValue) are written.
    /// Cards in a combat pile are left alone: their numbers also carry powers and targets, and other readers own them.
    /// </summary>
    private static void RefreshEnchantedCardDisplay(CardModel card)
    {
        if (card.Enchantment != null && card.CombatState == null) HeadlessRefreshCardPreview(card);
    }

    private static string RequiredPreviewText(string? text) => !string.IsNullOrWhiteSpace(text)
        ? text : throw new InvalidOperationException("Required upgrade display text is empty.");

    private static void AttachRestOrShopDeckFields(Dictionary<string, object?> state, RunState run, Player player)
    {
        if (run.GameMode == GameMode.Blitz || RunManager.Instance.IsChangingRooms || !ReferenceEquals(player.RunState, run))
            return;

        var restOptions = state.GetValueOrDefault("state_type") is "rest_site"
            && state.GetValueOrDefault("rest_site") is Dictionary<string, object?> rest
            ? rest.GetValueOrDefault("options") as List<Dictionary<string, object?>>
            : null;
        bool HasRestButton(string id) => restOptions?.Any(option =>
            option.GetValueOrDefault("id") is string optionId && optionId == id
                && option.GetValueOrDefault("has_button") is true) == true;
        bool smith = HasRestButton("SMITH");
        bool cook = HasRestButton("COOK");
        bool removal = state.GetValueOrDefault("state_type") is "shop"
            && state.GetValueOrDefault("shop") is Dictionary<string, object?> shop
            && shop.GetValueOrDefault("items") is List<Dictionary<string, object?>> items
            && items.Any(item => item.GetValueOrDefault("category") is "card_removal" && item.GetValueOrDefault("is_stocked") is true);
        if (!smith && !cook && !removal) return;

        string path = "player.deck";
        try
        {
            var deck = ReadPublishedDeck(player, state.GetValueOrDefault("player") as Dictionary<string, object?>,
                ref path, verifyInstances: true);
            AttachDeckCardFields(deck, includeTransformable: smith, includePreviews: smith);
        }
        catch (Exception ex) { RecordInternalStateFailure(state, path, ex, "state"); }
    }
}
