using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private sealed record EventEnchantmentOption(Func<EnchantmentModel> GetModel,
        Func<EventModel, int>? ReadAmount = null, Func<EventModel, int>? ReadCount = null,
        CardType? Restriction = null);

    // Event callbacks pass the amount and CardSelectorPrefs to FromDeckForEnchantment.
    // The default for the other rows is one application of amount 1 per selected card.
    private static EventEnchantmentOption? GetEventEnchantmentOption(EventModel canonical, string textKey)
        => (canonical, textKey) switch
        {
            (SelfHelpBook, "SELF_HELP_BOOK.pages.INITIAL.options.READ_THE_BACK") =>
                new(() => ModelDb.Enchantment<Sharp>(), _ => 2, Restriction: CardType.Attack),
            (SelfHelpBook, "SELF_HELP_BOOK.pages.INITIAL.options.READ_PASSAGE") =>
                new(() => ModelDb.Enchantment<Nimble>(), _ => 2, Restriction: CardType.Skill),
            (SelfHelpBook, "SELF_HELP_BOOK.pages.INITIAL.options.READ_ENTIRE_BOOK") =>
                new(() => ModelDb.Enchantment<Swift>(), _ => 2, Restriction: CardType.Power),
            (StoneOfAllTime, "STONE_OF_ALL_TIME.pages.INITIAL.options.PUSH") =>
                new(() => ModelDb.Enchantment<Vigorous>(), local => ReadEventEnchantmentVars(local)["PushVigorousAmount"].IntValue),
            (Symbiote, "SYMBIOTE.pages.INITIAL.options.APPROACH") => new(() => ModelDb.Enchantment<Corrupted>()),
            (SapphireSeed, "SAPPHIRE_SEED.pages.INITIAL.options.PLANT") => new(() => ModelDb.Enchantment<Sown>()),
            (WoodCarvings, "WOOD_CARVINGS.pages.INITIAL.options.SNAKE") => new(() => ModelDb.Enchantment<Slither>()),
            (SpiralingWhirlpool, "SPIRALING_WHIRLPOOL.pages.INITIAL.options.OBSERVE") => new(() => ModelDb.Enchantment<Spiral>()),
            (WaterloggedScriptorium, "WATERLOGGED_SCRIPTORIUM.pages.INITIAL.options.TENTACLE_QUILL") => new(() => ModelDb.Enchantment<Steady>()),
            (WaterloggedScriptorium, "WATERLOGGED_SCRIPTORIUM.pages.INITIAL.options.PRICKLY_SPONGE") =>
                new(() => ModelDb.Enchantment<Steady>(), ReadCount: local => ReadEventEnchantmentVars(local).Cards.IntValue),
            (FieldOfManSizedHoles, "FIELD_OF_MAN_SIZED_HOLES.pages.INITIAL.options.ENTER_YOUR_HOLE") =>
                new(() => ModelDb.Enchantment<PerfectFit>()),
            (GraveOfTheForgotten, "GRAVE_OF_THE_FORGOTTEN.pages.INITIAL.options.CONFRONT") => new(() => ModelDb.Enchantment<SoulsPower>()),
            _ => null
        };

    // EventModel.DynamicVars initializes on access. ToMutable already clones these
    // variables for the player; an absent backing set means the amount is unavailable.
    private static DynamicVarSet ReadEventEnchantmentVars(EventModel localEvent)
        => GetInstanceFieldValue(localEvent, "_dynamicVars") as DynamicVarSet
            ?? throw new InvalidOperationException("Local event dynamic variables are unavailable.");

    private static void AttachEventEnchantmentOption(Dictionary<string, object?> option, int index,
        NEventOptionButton button, EventRoom eventRoom, RunState runState, Player? localPlayer,
        Dictionary<string, object?>? playerState)
    {
        var canonical = eventRoom.CanonicalEvent;
        if (runState.GameMode == GameMode.Blitz || canonical is not (SelfHelpBook or StoneOfAllTime or Symbiote
            or SapphireSeed or WoodCarvings or SpiralingWhirlpool or WaterloggedScriptorium
            or FieldOfManSizedHoles or GraveOfTheForgotten))
            return;

        var opt = button.Option;
        if (!IsNodeVisible(button) || opt.IsProceed || opt.WasChosen || (!opt.IsLocked && !button.IsEnabled))
            return;

        string textKey = opt.TextKey;
        if (textKey == null || !textKey.StartsWith($"{canonical.Id.Entry}.pages.INITIAL.options.", StringComparison.Ordinal))
            return;

        var definition = opt.IsLocked ? null : GetEventEnchantmentOption(canonical, textKey);
        var reasons = new Dictionary<string, string>();
        string path = "event_room";
        void RecordFailure(Exception ex)
        {
            string field = definition == null ? EventOptionTextKey : "enchantment_targets";
            reasons[path] = Flatten($"{ex.GetType().Name}: {ex.Message}");
            Warn($"event.options[{index}].{field}.{path}", ex);
        }

        EventModel? localEvent = null;
        try
        {
            if (RunManager.Instance.IsChangingRooms || !ReferenceEquals(runState.CurrentRoom, eventRoom))
                throw new InvalidOperationException("Event room is changing or is no longer current.");

            path = "local_event";
            localEvent = eventRoom.LocalMutableEvent;
            if (localEvent == null || !ReferenceEquals(localEvent.CanonicalInstance, canonical))
                throw new InvalidOperationException("Local event is unavailable or belongs to another template.");
            if (localEvent.IsFinished)
                return;

            path = "owner";
            if (localPlayer == null || !ReferenceEquals(localEvent.Owner, localPlayer) ||
                !ReferenceEquals(localPlayer.RunState, runState))
                throw new InvalidOperationException("Local event owner does not match the player in this run.");

            path = "button.event";
            if (!ReferenceEquals(button.Event, localEvent))
                throw new InvalidOperationException("Button belongs to a different event instance.");

            path = "current_options";
            // CurrentOptions initializes its list on demand. Observe the existing list
            // so even an input seen partway through room setup leaves the event untouched.
            if (GetInstanceFieldValue(localEvent, "_currentOptions") is not IReadOnlyList<EventOption> currentOptions ||
                index >= currentOptions.Count || !ReferenceEquals(currentOptions[index], opt) ||
                currentOptions.Any(currentOption => currentOption.WasChosen))
                throw new InvalidOperationException("Button does not match a current, unchosen event page.");

            option[EventOptionTextKey] = textKey;
        }
        catch (Exception ex) { RecordFailure(ex); }

        if (definition == null)
            return;

        string? enchantmentId = null;
        int? enchantmentAmount = null;
        int? requiredCount = null;
        var rows = new List<Dictionary<string, object?>>();
        try
        {
            path = "enchantment_id";
            var enchantment = definition.GetModel();
            string id = enchantment.Id.Entry;
            if (string.IsNullOrWhiteSpace(id))
                throw new InvalidOperationException("Enchantment model ID is empty.");
            enchantmentId = id;

            if (reasons.Count == 0)
            {
                path = "enchantment_amount";
                enchantmentAmount = definition.ReadAmount?.Invoke(localEvent!) ?? 1;
                path = "required_count";
                requiredCount = definition.ReadCount?.Invoke(localEvent!) ?? 1;

                path = "player.deck";
                var cards = localPlayer?.Deck?.Cards;
                if (cards == null || playerState?.GetValueOrDefault("deck") is not List<Dictionary<string, object?>> deck ||
                    deck.Count != cards.Count)
                    throw new InvalidOperationException("Published deck is unavailable or differs in size.");
                path = "player.deck_count";
                if (!Equals(playerState.GetValueOrDefault("deck_count"), cards.Count))
                    throw new InvalidOperationException("Published deck count does not match the local deck.");

                // AddDeckState and this reader share one main-thread snapshot. Match
                // every position before evaluating eligibility, including excluded cards.
                var cardIds = new string[cards.Count];
                for (int i = 0; i < cards.Count; i++)
                {
                    path = $"player.deck[{i}].id";
                    string cardId = cards[i].Id.Entry;
                    if (string.IsNullOrWhiteSpace(cardId) || !Equals(deck[i].GetValueOrDefault("id"), cardId))
                        throw new InvalidOperationException("Card ID does not match the published deck.");
                    path = $"player.deck[{i}].index";
                    if (!Equals(deck[i].GetValueOrDefault("index"), i))
                        throw new InvalidOperationException("Card index does not match the published deck.");
                    cardIds[i] = cardId;
                }

                for (int i = 0; i < cards.Count; i++)
                {
                    path = $"player.deck[{i}].can_enchant";
                    // ObserveTheSpiral's additional filter repeats CanEnchant.
                    // SelectAndEnchant adds the book's card-type restriction.
                    var card = cards[i];
                    if (enchantment.CanEnchant(card) && (definition.Restriction == null || card.Type == definition.Restriction))
                        rows.Add(new Dictionary<string, object?> { ["deck_index"] = i, ["card_id"] = cardIds[i] });
                }
            }
        }
        catch (Exception ex)
        {
            rows.Clear();
            RecordFailure(ex);
        }

        option["enchantment_targets"] = new Dictionary<string, object?>
        {
            ["enchantment_id"] = enchantmentId,
            ["enchantment_amount"] = enchantmentAmount,
            ["required_count"] = requiredCount,
            ["known"] = reasons.Count == 0,
            ["rows"] = rows,
            ["unavailable_reasons"] = reasons
        };
    }

    private static void FormatEventEnchantmentOptionMarkdown(StringBuilder sb, Dictionary<string, object?> option)
    {
        if (option.GetValueOrDefault(EventOptionTextKey) is string textKey)
            sb.AppendLine($"  - Option key: `{textKey}`");
        if (option.GetValueOrDefault("enchantment_targets") is not Dictionary<string, object?> targets)
            return;

        var enchantment = targets["enchantment_id"] is string id ? $"`{id}`" : "Unknown enchantment";
        var amount = targets["enchantment_amount"]?.ToString() ?? "unknown";
        var required = targets["required_count"]?.ToString() ?? "unknown";
        sb.AppendLine($"  - Amount per card: {amount} | Required cards: {required}");
        if (targets["known"] is true && targets["rows"] is List<Dictionary<string, object?>> rows)
        {
            var cards = rows.Select(row => $"[{row["deck_index"]}] `{row["card_id"]}`");
            sb.AppendLine($"  - {enchantment} targets: {(rows.Count == 0 ? "0 eligible cards" : string.Join(", ", cards))}");
        }
        else if (targets["unavailable_reasons"] is Dictionary<string, string> reasons)
            sb.AppendLine($"  - {enchantment} targets: unavailable ({string.Join(", ", reasons.Keys)})");
    }
}
