using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void AttachEventDeckOptions(List<Dictionary<string, object?>> options,
        IReadOnlyList<NEventOptionButton> buttons, EventRoom room, RunState run, Player? player,
        Dictionary<string, object?>? playerState)
    {
        if (run.GameMode == GameMode.Blitz || RunManager.Instance.IsChangingRooms)
            return;

        var eventType = room.CanonicalEvent.GetType();
        EventDeckOptions.TryGetValue(eventType, out var definitions);
        bool hasRandomOptions = run.GameMode == GameMode.Standard && EventRandomOptions.ContainsKey(eventType);
        // Every normal event publishes the keys of its matched current page. Ancients keep
        // their relic-option contract (deck_targets) and have no registered rows here.
        if (definitions == null && !hasRandomOptions && room.CanonicalEvent is AncientEventModel) return;

        var active = new List<(int Index, EventDeckOption Definition, EventModel? Event, string? Path, Exception? Error)>();
        var random = new List<(int Index, EventRandomOption Definition, EventModel Event)>();
        for (int i = 0; i < buttons.Count; i++)
        {
            var button = buttons[i];
            var opt = button.Option;
            if (!IsNodeVisible(button) || opt.IsProceed || opt.WasChosen || (!opt.IsLocked && !button.IsEnabled))
                continue;

            string textKey = opt.TextKey;
            string prefix = $"{room.CanonicalEvent.Id.Entry}.pages.";
            if (textKey == null || !textKey.StartsWith(prefix, StringComparison.Ordinal))
                continue;

            var definition = opt.IsLocked || definitions == null ? null : Array.Find(definitions, entry => entry.TextKey == textKey);
            var randomDefinition = opt.IsLocked || !hasRandomOptions ? null : FindEventRandomOption(eventType, textKey[prefix.Length..]);
            string path = "event_room";
            try
            {
                var localEvent = ReadCurrentEventOption(i, button, room, run, player, ref path, skipChosenPage: true);
                if (localEvent == null)
                    continue;
                if (definitions != null || !opt.IsLocked)
                    options[i][EventOptionTextKey] = textKey;
                if (definition != null)
                    active.Add((i, definition, localEvent, null, null));
                if (randomDefinition != null)
                    random.Add((i, randomDefinition, localEvent));
            }
            catch (Exception ex)
            {
                if (definition != null)
                    active.Add((i, definition, null, path, ex));
                else
                    Warn($"event.options[{i}].{EventOptionTextKey}.{path}", ex);
            }
        }

        string deckPath = "player.deck";
        Exception? deckError = null;
        PublishedDeck? deck = null;
        bool manualDeck = active.Any(entry => entry.Event != null);
        if (manualDeck || random.Any(entry => entry.Definition.UsesDeck))
        {
            try
            {
                deck = ReadPublishedDeck(player, playerState, ref deckPath, verifyInstances: true);
                if (manualDeck)
                    AttachDeckCardFields(deck, includeTransformable: true,
                        includePreviews: active.Any(entry => entry.Event != null && entry.Definition.Effect == "upgrade"));
                else if (random.Any(entry => entry.Definition.Kind == EventRandomKind.ShownRemoval))
                    AttachDeckCardFields(deck, includeTransformable: false, includePreviews: false);
            }
            catch (Exception ex)
            {
                deckError = ex;
                deck = null;
            }
        }

        foreach (var (index, definition, localEvent, optionPath, optionError) in active)
        {
            var rows = new List<Dictionary<string, object?>>();
            List<Dictionary<string, object?>>? pending = null;
            var reasons = new Dictionary<string, string>();
            void Fail(string path, Exception error)
            {
                reasons[path] = Flatten($"{error.GetType().Name}: {error.Message}");
                Warn($"event.options[{index}].deck_effect_targets.{path}", error);
            }

            int? count = definition.Count;
            if (optionError != null)
                Fail(optionPath!, optionError);
            else
            {
                if (count == null)
                {
                    try
                    {
                        count = ReadInitializedEventVars(localEvent!).Cards.IntValue;
                        if (count < 0) throw new InvalidOperationException("Selection count is negative.");
                    }
                    catch (Exception ex)
                    {
                        count = null;
                        Fail("required_count", ex);
                    }
                }

                if (deckError != null)
                    Fail(deckPath, deckError);

                if (reasons.Count == 0 && deck != null)
                {
                    string path = "player.deck";
                    try
                    {
                        for (int i = 0; i < deck.Cards.Count; i++)
                        {
                            if (IsEligibleEventDeckCard(definition, deck.Cards[i], deck.Rows[i], i, ref path))
                                rows.Add(new() { ["deck_index"] = i, ["card_id"] = deck.Rows[i]["id"] });
                        }
                        if (definition.PendingAddition != null)
                        {
                            path = EventPendingAdditionsKey;
                            pending = [ReadEventPendingAddition(definition.PendingAddition, definition.Effect, player!, deck.Cards.Count)];
                        }
                    }
                    catch (Exception ex)
                    {
                        rows.Clear();
                        Fail(path, ex);
                    }
                }
            }

            var targets = new Dictionary<string, object?>
            {
                ["effect"] = definition.Effect,
                ["min_select"] = count,
                ["max_select"] = count,
                ["required_count"] = count,
                ["known"] = reasons.Count == 0,
                ["rows"] = rows,
                ["unavailable_reasons"] = reasons
            };
            if (optionError == null && definition.ResultCardId != null)
                targets["result_card_id"] = definition.ResultCardId;
            if (definition.PendingAddition != null)
                targets[EventPendingAdditionsKey] = pending;
            options[index]["deck_effect_targets"] = targets;
        }

        foreach (var (index, definition, localEvent) in random)
            AttachEventRandomInputs(options[index], index, definition, localEvent, deck, deckPath, deckError, playerState, buttons[index].Option);
    }

    // NEventOptionButton flashes red when EventOption.WillKillPlayer is true for the event owner
    // (ThatDoesDamage, ThatDecreasesMaxHp, ThatWillKillPlayerIf). Rows without a predicate are null.
    private static void AttachEventOptionWillKillPlayer(Dictionary<string, object?> option, int index,
        EventOption opt, Player? player)
    {
        try
        {
            var predicate = opt.WillKillPlayer;
            if (predicate == null)
            {
                option[EventOptionWillKillPlayerKey] = null;
                return;
            }
            if (player == null)
                throw new InvalidOperationException("Local player is unavailable.");
            option[EventOptionWillKillPlayerKey] = predicate(player);
        }
        catch (Exception ex)
        {
            option.Remove(EventOptionWillKillPlayerKey);
            Warn($"event.options[{index}].{EventOptionWillKillPlayerKey}", ex);
        }
    }

    private const string EventOptionWillKillPlayerKey = "will_kill_player";

    private static string EligibilityField(EventDeckOption option) => option.Effect switch
    {
        "upgrade" => "is_upgradable",
        "remove" => "is_removable",
        _ => "is_transformable"
    };

    private static bool IsEligibleEventDeckCard(EventDeckOption option, CardModel card,
        Dictionary<string, object?> row, int index, ref string path)
    {
        string field = EligibilityField(option);
        path = $"player.deck[{index}].{field}";
        if (row.GetValueOrDefault(field) is not bool eligible)
            throw new InvalidOperationException($"Cannot read {field}.");
        if (!eligible) return false;

        if (option.BasicTag != null || option.ResultCardId != null)
        {
            path = $"player.deck[{index}].rarity";
            if (card.Rarity != CardRarity.Basic) return false;
            if (option.BasicTag == null) return true;

            path = $"player.deck[{index}].tags";
            if (row.GetValueOrDefault("tags") is not string[] tags)
                throw new InvalidOperationException("Cannot read tags.");
            return tags.Contains(option.BasicTag.Value.ToString(), StringComparer.Ordinal);
        }
        if (option.Effect != "transform") return true;
        path = $"player.deck[{index}].type";
        return card.Type != CardType.Quest;
    }

    private const string EventPendingAdditionsKey = "pending_additions";

    // CardPileCmd.AddCursesToDeck creates the card for its owner (RunState.CreateCard) and appends it to the deck.
    // Read a separate copy; no card joins the run. The row describes the card before any deck addition hook;
    // the transform rows report those hooks in random_effect_inputs.
    // FromDeckForUpgrade lists IsUpgradable. FromDeckForTransformation lists Type != Quest && IsTransformable, and
    // CardModel.IsTransformable equals IsRemovable for a card in the deck. It is always true for this copy, which
    // is in no pile. No removal row adds a card first.
    private static Dictionary<string, object?> ReadEventPendingAddition(Type cardType, string effect, Player player,
        int deckIndex)
    {
        var card = ModelDb.GetById<CardModel>(ModelDb.GetId(cardType)).ToMutable();
        card.Owner = player;
        return new()
        {
            ["card_id"] = card.Id.Entry,
            ["deck_index"] = deckIndex,
            ["eligible"] = effect switch
            {
                "upgrade" => card.IsUpgradable,
                "transform" => card.Type != CardType.Quest && card.IsRemovable,
                _ => throw new InvalidOperationException($"No selection condition for a card added before {effect}.")
            }
        };
    }

    private static void FormatEventDeckOptionMarkdown(StringBuilder sb, Dictionary<string, object?> option)
    {
        if (option.GetValueOrDefault("deck_effect_targets") is not Dictionary<string, object?> targets)
            return;

        string result = targets.GetValueOrDefault("result_card_id") is string id ? $" into `{id}`" : "";
        string count = targets["required_count"]?.ToString() ?? "unknown";
        sb.AppendLine($"  - Deck effect: {targets["effect"]}{result} | Required cards: {count}");
        if (targets["known"] is true && targets["rows"] is List<Dictionary<string, object?>> rows)
        {
            var cards = rows.Select(row => $"[{row["deck_index"]}] `{row["card_id"]}`");
            sb.AppendLine($"  - Targets: {(rows.Count == 0 ? "0 eligible cards" : string.Join(", ", cards))}");
            if (targets.GetValueOrDefault(EventPendingAdditionsKey) is List<Dictionary<string, object?>> pending)
                sb.AppendLine("  - Added before selection: " + string.Join(", ", pending.Select(row =>
                    $"[{row["deck_index"]}] `{row["card_id"]}` ({(row["eligible"] is true ? "selectable" : "not selectable")})")));
        }
        else if (targets["unavailable_reasons"] is Dictionary<string, string> reasons)
            sb.AppendLine($"  - Targets: unavailable ({string.Join(", ", reasons.Select(reason => $"{reason.Key}: {reason.Value}"))})");
    }
}
