using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static bool _headlessCombat;
    private static bool _headlessSelecting;
    private static Action<Action>? _headlessDispatch;

    private sealed record HeadlessFurCoatRoom(bool AffectsRoom);
    private static readonly ConditionalWeakTable<RelicModel, HeadlessFurCoatRoom> _headlessFurCoat = new();

    public static void HeadlessSetFurCoatRoom(RelicModel relic, bool affectsRoom)
    {
        if (!_headlessCombat) throw new InvalidOperationException("Headless combat is not initialized");
        _headlessFurCoat.AddOrUpdate(relic, new HeadlessFurCoatRoom(affectsRoom));
    }

    public static bool? HeadlessReadFurCoatRoom(RelicModel relic) =>
        _headlessCombat && _headlessFurCoat.TryGetValue(relic, out var room) ? room.AffectsRoom : null;

    // The host already owns the game's main thread, selection callback and input loop.
    public static void InitializeHeadlessCombat(Action<Action> dispatch)
    {
        if (_listener != null || _serverThread != null)
            throw new InvalidOperationException("Headless mode cannot run with the HTTP bridge");
        _headlessCombat = true;
        _headlessDispatch = dispatch;
        InstallChoiceSourceTracking();
        InstallAutoPlayReservationTracking();
        InstallCombatLogTracking();
        InstallCardDamageInputTracking();
        InstallDecisionContextTracking();
        InstallDepartureTracking();
    }

    public static string HeadlessSelectionUid(CardModel card) => GetStableCardUid(card);

    public static bool TryGuardHeadlessChoose(RunState run, IReadOnlyList<CardModel> options,
        Dictionary<string, JsonElement> data)
    {
        if (ReadExpectedSelectionId(data, out var expected) != null)
            return false;
        if (expected == null)
            return true;
        if (data.ContainsKey("index") && !data.ContainsKey("expected_uid"))
            return false;
        var attempt = CaptureCombatAttempt(CombatManager.Instance.DebugOnlyGetState(), liveOnly: true);
        var (record, reason) = MatchChooseScreen(attempt, run, options.Cast<CardModel?>().ToList());
        return record != null && attempt != null && IsLiveCombatAttempt(attempt)
            && Equals(CombatAttempt.ChoiceIdentity(attempt, record, reason)["selection_id"], expected)
            && OpenCardSelections.TrySubmitChooseAction(record);
    }

    public static long HeadlessEndSequence => EndedCombatCaptures.Sequence;
    public static void AttachHeadlessEnd(Dictionary<string, object?> reply, long before)
        => AppendEndedCombat(reply, before);

    public static Dictionary<string, object?> ActHeadlessCombat(RunState run, string action,
        Dictionary<string, JsonElement> data)
    {
        var player = run.Players[0];
        return action switch
        {
            "play_card" => ExecutePlayCard(player, data),
            "use_potion" => ExecuteUsePotion(player, data),
            "end_turn" => ExecuteEndTurn(player),
            _ => Error($"unsupported headless combat action: {action}")
        };
    }

    public static Dictionary<string, object?> ReadHeadlessCombat(RunState run, string version, string commit,
        bool? victory, string? selectionMethod, string? promptTable, string? promptKey, IReadOnlyList<CardModel>? options,
        IReadOnlyList<int> selected, int min, int max, bool cancelable)
    {
        BeginStateWarnings();
        _headlessSelecting = options != null;
        var state = NewStateResult();
        var room = (CombatRoom)run.CurrentRoom!;
        var player = run.Players[0];
        // NCard.UpdateVisuals refreshes every hand card's preview values; without the UI the text would keep stale ones.
        foreach (var card in player.PlayerCombatState?.Hand.Cards.ToList() ?? new List<CardModel>())
        {
            card.DynamicVars.ClearPreview();
            card.UpdateDynamicVarPreview(CardPreviewMode.Normal, card.CurrentTarget, card.DynamicVars);
            if (card.Enchantment is not { } enchantment) continue;
            enchantment.DynamicVars.ClearPreview();
            card.UpdateDynamicVarPreview(CardPreviewMode.Normal, card.CurrentTarget, enchantment.DynamicVars);
        }
        state["game_version"] = version;
        state["game_commit"] = commit;
        state["run"] = BuildRunState(run);
        state["is_resolving"] = false; // The caller has reached a settled RunSession decision.
        if (victory is bool won)
        {
            state["state_type"] = won ? "rewards" : "game_over";
        }
        else
        {
            state["state_type"] = ReadCombatScreenType(room);
            state["battle"] = BuildBattleState(run, room, player);
            if (options != null)
                AttachHeadlessSelection(state, run, options, selected, min, max, cancelable, selectionMethod,
                    promptTable, promptKey);
        }
        AttachLocalPlayerState(state, run, player);
        EndStateWarnings(state);
        return state;
    }

    private static void AttachHeadlessSelection(Dictionary<string, object?> state, RunState run,
        IReadOnlyList<CardModel> options, IReadOnlyList<int> selected, int min, int max,
        bool cancelable, string? method, string? promptTable, string? promptKey)
    {
        var combat = CombatManager.Instance.DebugOnlyGetState()!;
        var cards = options.Cast<CardModel?>().ToList();
        if (method == "FromChooseACardScreen")
        {
            state["state_type"] = "card_select";
            var rows = BuildChooseCardRows(cards, combat);
            for (int i = 0; i < rows.Count; i++)
                rows[i]["continuation_listeners"] = BuildCandidateContinuationListenersSafe(options[i]);
            var attempt = CaptureCombatAttempt(combat, liveOnly: true);
            var (record, reason) = MatchChooseScreen(attempt, run, cards);
            if (record != null && !OpenCardSelections.ObserveChoose(record))
            {
                record = null;
                reason = "the choose call closed during the read";
            }
            var source = BuildChoiceSource("choose", cards, run, record, reason);
            var decision = BuildDecisionContext("choose", cards, run, source, record, reason);
            decision["choice_identity"] = CombatAttempt.ChoiceIdentity(attempt, record, reason);
            var screen = new Dictionary<string, object?>
            {
                ["screen_type"] = "choose",
                ["prompt"] = "Choose a card.",
                ["cards"] = rows,
                ["can_skip"] = min == 0,
                ["can_cancel"] = min == 0,
                ["can_confirm"] = false,
                ["preview_showing"] = false,
                ["choice_source"] = source,
                ["decision_context"] = decision,
                ["continuation_context"] = BuildChoiceContinuationContext(run, combat)
            };
            AddCardSelectVisibilityFields(screen, new CardSelectVisibility(true, null, false, null));
            state["card_select"] = screen;
            return;
        }
        if (method is "FromCombatPile" or "FromSimpleGrid" or "FromSimpleGridForRewards")
        {
            bool pile = method == "FromCombatPile";
            string choiceKind = pile ? "combat_pile" : "simple_grid";
            state["state_type"] = "card_select";
            var rows = HeadlessGridOrder(options).Select((originalIndex, index) =>
            {
                var card = options[originalIndex];
                var row = BuildCardInfo(card);
                row["index"] = index;
                row["uid"] = GetStableCardUid(card);
                row["selected"] = selected.Contains(originalIndex);
                row["exhaust_on_next_play"] = SafeGetBool(() => card.ExhaustOnNextPlay);
                row["energy_cost"] = BuildCardEnergyCostState(card);
                row["combat_instance"] = BuildSelectionCandidateInstance(card);
                return row;
            }).ToList();
            var source = BuildChoiceSource(choiceKind, null, run);
            var screen = new Dictionary<string, object?>
            {
                ["screen_type"] = pile ? "NCombatPileCardSelectScreen" : "NSimpleCardSelectScreen",
                ["cards"] = rows,
                ["min_select"] = min,
                ["max_select"] = max,
                ["required_count"] = min == max ? min : null,
                ["selected_count"] = selected.Count,
                ["can_cancel"] = cancelable,
                ["can_confirm"] = selected.Count >= min && selected.Count <= max,
                ["preview_showing"] = false,
                ["choice_source"] = source,
                ["decision_context"] = BuildDecisionContext(choiceKind, null, run, source)
            };
            AddCardSelectVisibilityFields(screen, new CardSelectVisibility(true, null, false, null));
            AttachHeadlessPrompt(screen, promptTable, promptKey);
            state["card_select"] = screen;
            return;
        }
        if (method is "FromHand" or "FromHandForDiscard" or "FromHandForUpgrade")
        {
            state["state_type"] = "hand_select";
            var upgrade = method == "FromHandForUpgrade";
            var rows = options.Where((_, index) => !selected.Contains(index)).Select((card, index) =>
            {
                var row = BuildCardInfo(card);
                row["index"] = index;
                row["uid"] = GetStableCardUid(card);
                row["enabled"] = true;
                row["description"] = SafeGetCardDescription(card);
                row["combat_instance"] = BuildSelectionCandidateInstance(card);
                if (upgrade) AttachUpgradePreview(row, card);
                return row;
            }).ToList();
            var selectedRows = selected.Select((index, ordinal) =>
            {
                var card = options[index];
                return new Dictionary<string, object?>
                {
                    ["index"] = ordinal,
                    ["id"] = card.Id.Entry,
                    ["name"] = SafeGetText(() => card.Title),
                    ["uid"] = GetStableCardUid(card)
                };
            }).ToList();
            var source = BuildChoiceSource("hand", null, run);
            var screen = new Dictionary<string, object?>
            {
                ["mode"] = upgrade ? "upgrade_select" : "simple_select",
                ["peeking"] = false,
                ["cards"] = rows,
                ["selected_cards"] = selectedRows,
                ["min_select"] = min,
                ["max_select"] = max,
                ["can_confirm"] = selected.Count >= min && selected.Count <= max,
                ["choice_source"] = source,
                ["decision_context"] = BuildDecisionContext("hand", null, run, source)
            };
            AttachHeadlessPrompt(screen, promptTable, promptKey);
            state["hand_select"] = screen;
            return;
        }
        throw new NotSupportedException($"headless selection unavailable: {method ?? "unknown"}");
    }

    public static int[] HeadlessGridOrder(IReadOnlyList<CardModel> cards)
    {
        var indices = Enumerable.Range(0, cards.Count);
        // Choose from the public set, with UID as a tie-break rather than hidden draw order.
        return (cards.Any(card => card.Pile?.Type == PileType.Draw)
            ? indices.OrderBy(index => cards[index].Rarity).ThenBy(index => cards[index])
                .ThenBy(index => GetStableCardUid(cards[index]), StringComparer.Ordinal)
            : indices).ToArray();
    }

    private static void AttachHeadlessPrompt(Dictionary<string, object?> screen, string? table, string? key)
    {
        var prompt = _headlessRun?.Prompt is { } live ? SafeGetText(() => live) : table != null && key != null ? SafeGetText(() => new LocString(table, key)) : null;
        screen["prompt"] = prompt;
        if (prompt == null)
            screen["unavailable_reasons"] = new Dictionary<string, string> { ["prompt"] = "selection prompt unavailable in host" };
    }
}
