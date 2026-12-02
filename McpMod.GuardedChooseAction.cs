using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static string? ReadExpectedSelectionId(Dictionary<string, JsonElement> data, out string? id)
    {
        id = null;
        if (!data.TryGetValue("expected_selection_id", out var value)) return null;
        if (value.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(value.GetString()))
            return "'expected_selection_id' must be a non-empty string; nothing was pressed";
        id = value.GetString();
        return null;
    }

    // Called by both POST dispatchers on the game thread. The guarded path never reveals an overlay.
    private static Dictionary<string, object?> ExecuteGuardedChooseAction(
        object? overlay, string expectedSelectionId, int? index = null, string? expectedUid = null)
    {
        if (index.HasValue && expectedUid == null)
            return Error("expected_uid is required with expected_selection_id; nothing was pressed");
        if (overlay is not NChooseACardSelectionScreen screen || !GetCardSelectVisibility(screen).Visible
            || !ReferenceEquals(ActiveScreenContext.Instance.GetCurrentScreen(), screen))
            return Error("expected_selection_id requires a visible choose-a-card screen; nothing was pressed");
        if (ReadDeclaredStateField<bool>(screen, typeof(NChooseACardSelectionScreen), "_screenComplete")
            || GetLiveCombatStateForSelection() is not { RunState: RunState runState } combat)
            return GuardedChooseMismatch();

        var holders = GetChooseCardHolders(screen);
        var cards = holders.Select(holder => holder.CardModel).ToList();
        var attempt = CaptureCombatAttempt(combat, liveOnly: true);
        var (record, reason) = MatchChooseScreen(attempt, runState, cards);
        if (record == null || attempt == null || !IsLiveCombatAttempt(attempt)) return GuardedChooseMismatch();
        var identity = CombatAttempt.ChoiceIdentity(attempt, record, reason);
        if (!string.Equals(expectedSelectionId, identity["selection_id"] as string, StringComparison.Ordinal))
            return GuardedChooseMismatch();

        if (index is int pick)
        {
            if (pick < 0 || pick >= cards.Count || cards[pick] is not { } card)
                return Error($"Card index {pick} is not an available choose candidate; nothing was pressed");
            string? uid = TryGetRegisteredCardUid(card, out string registeredUid) ? registeredUid : null;
            if (ExpectedUidMismatch(expectedUid!, pick, uid) is { } mismatch)
                return Error(mismatch);
            // SelectHolder ignores presses for the first 350 ms after AfterOverlayOpened.
            ulong opened = ReadDeclaredStateField<ulong>(screen, typeof(NChooseACardSelectionScreen), "_openedTicks");
            if (Time.GetTicksMsec() - opened <= 350)
                return Error("The choose-a-card screen is still opening; nothing was pressed");
            if (!OpenCardSelections.TrySubmitChooseAction(record)) return GuardedChooseMismatch();
            return PressChooseCard(holders[pick]);
        }

        var skip = GetChooseSkipButton(screen);
        if (skip is not { IsEnabled: true } || !IsNodeVisible(skip))
            return Error("No skip option available - a card must be chosen");
        if (!OpenCardSelections.TrySubmitChooseAction(record)) return GuardedChooseMismatch();
        return SkipCardChoice(skip);
    }

    private static Dictionary<string, object?> GuardedChooseMismatch() =>
        Error("expected_selection_id does not match an actionable choose-a-card screen; nothing was pressed - re-read state");

    private static (OpenCardSelection? Record, string Reason) MatchChooseScreen(CombatAttempt? attempt, RunState runState,
        IReadOnlyList<CardModel?> holderCards)
    {
        if (attempt == null) return (null, "no current live combat ID for the choose screen");
        if (_choiceSourceTrackingError != null) return (null, $"choice source tracking unavailable: {_choiceSourceTrackingError}");
        var local = LocalContext.GetMe(runState);
        if (local == null || !ReferenceEquals(local.Creature.CombatState, attempt.Combat))
            return (null, "local chooser is not in this combat");
        return OpenCardSelections.MatchChoose(attempt, local, holderCards);
    }
}
