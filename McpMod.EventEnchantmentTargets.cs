using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void AttachEventEnchantmentOption(Dictionary<string, object?> option, int index,
        NEventOptionButton button, EventRoom eventRoom, RunState runState, Player? localPlayer,
        Dictionary<string, object?>? playerState)
    {
        var canonical = eventRoom.CanonicalEvent;
        if (canonical is not (SpiralingWhirlpool or WaterloggedScriptorium) || runState.GameMode == GameMode.Blitz)
            return;

        var opt = button.Option;
        if (!IsNodeVisible(button) || opt.IsProceed || opt.WasChosen || (!opt.IsLocked && !button.IsEnabled))
            return;

        string textKey = opt.TextKey;
        if (textKey == null || !textKey.StartsWith($"{canonical.Id.Entry}.pages.INITIAL.options.", StringComparison.Ordinal))
            return;

        Func<EnchantmentModel>? getEnchantment = opt.IsLocked ? null : (canonical, textKey) switch
        {
            (SpiralingWhirlpool, "SPIRALING_WHIRLPOOL.pages.INITIAL.options.OBSERVE") =>
                () => ModelDb.Enchantment<Spiral>(),
            (WaterloggedScriptorium, "WATERLOGGED_SCRIPTORIUM.pages.INITIAL.options.TENTACLE_QUILL"
                or "WATERLOGGED_SCRIPTORIUM.pages.INITIAL.options.PRICKLY_SPONGE") =>
                () => ModelDb.Enchantment<Steady>(),
            _ => null
        };

        var reasons = new Dictionary<string, string>();
        string path = "event_room";
        void RecordFailure(Exception ex)
        {
            string field = getEnchantment == null ? EventOptionTextKey : "enchantment_targets";
            reasons[path] = Flatten($"{ex.GetType().Name}: {ex.Message}");
            Warn($"event.options[{index}].{field}.{path}", ex);
        }

        try
        {
            if (RunManager.Instance.IsChangingRooms || !ReferenceEquals(runState.CurrentRoom, eventRoom))
                throw new InvalidOperationException("Event room is changing or is no longer current.");

            path = "local_event";
            var localEvent = eventRoom.LocalMutableEvent;
            if (localEvent == null || !ReferenceEquals(localEvent.CanonicalInstance, canonical) || localEvent.IsFinished)
                throw new InvalidOperationException("Local event is unavailable, finished or belongs to another template.");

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

        if (getEnchantment == null)
            return;

        string? enchantmentId = null;
        var rows = new List<Dictionary<string, object?>>();
        try
        {
            path = "enchantment_id";
            var enchantment = getEnchantment();
            string id = enchantment.Id.Entry;
            if (string.IsNullOrWhiteSpace(id))
                throw new InvalidOperationException("Enchantment model ID is empty.");
            enchantmentId = id;

            if (reasons.Count == 0)
            {
                path = "player.deck";
                var cards = localPlayer?.Deck?.Cards;
                if (cards == null || playerState?.GetValueOrDefault("deck") is not List<Dictionary<string, object?>> deck ||
                    deck.Count != cards.Count)
                    throw new InvalidOperationException("Published deck is unavailable or differs in size.");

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
                    // ObserveTheSpiral passes the same predicate as its additional
                    // filter. The two Steady options have no additional filter.
                    if (enchantment.CanEnchant(cards[i]))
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
        if (targets["known"] is true && targets["rows"] is List<Dictionary<string, object?>> rows)
        {
            var cards = rows.Select(row => $"[{row["deck_index"]}] `{row["card_id"]}`");
            sb.AppendLine($"  - {enchantment} targets: {(rows.Count == 0 ? "0 eligible cards" : string.Join(", ", cards))}");
        }
        else if (targets["unavailable_reasons"] is Dictionary<string, string> reasons)
            sb.AppendLine($"  - {enchantment} targets: unavailable ({string.Join(", ", reasons.Keys)})");
    }
}
