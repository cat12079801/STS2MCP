using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    // Keep only weak object identities across reads. The input and its phase are derived afresh
    // from the game's screen, holder mapping and pending selector on each GET and guarded POST.
    private sealed record PickupObjectId(long Value);
    private static readonly ConditionalWeakTable<object, PickupObjectId> PickupObjectIds = new();
    private static long _nextPickupObjectId;

    private static long GetPickupObjectId(object instance) =>
        PickupObjectIds.GetValue(instance, _ => new(Interlocked.Increment(ref _nextPickupObjectId))).Value;

    private sealed record PickupChoiceObservation(string Phase, string? InputId = null,
        OpenCardSelection? Record = null, Task? Completion = null, NChoiceSelectionSkipButton? Skip = null)
    {
        internal Dictionary<string, object?> ToState() => new() { ["input_id"] = InputId, ["phase"] = Phase };
    }

    private static PickupChoiceObservation? ObservePickupChoice(NChooseACardSelectionScreen screen, RunState run,
        IReadOnlyList<NGridCardHolder> holders, IReadOnlyList<CardModel?> holderCards)
    {
        if (run.GameMode != GameMode.Standard || CombatManager.Instance.IsInProgress || _choiceSourceTrackingError != null)
            return null;

        bool pickupSourceKnown = false;
        try
        {
            var screenType = typeof(NChooseACardSelectionScreen);
            // ShowScreen stores the selector's exact list before _Ready creates its holders.
            // Match the call independently of visual ordering, then validate all posted indices.
            var screenCards = ReadDeclaredStateField<IReadOnlyList<CardModel>>(screen, screenType, "_cards");
            var record = OpenCardSelections.MatchPickupChoose(screenCards);
            if (record?.Opener is not Dictionary<string, object?> opener || opener.GetValueOrDefault("kind") is not "relic"
                || opener.GetValueOrDefault("method") is not nameof(RelicModel.AfterObtained))
                return null;
            string? relicId = opener.GetValueOrDefault("model_type") switch
            {
                nameof(LeadPaperweight) => "LEAD_PAPERWEIGHT",
                nameof(HeftyTablet) => "HEFTY_TABLET",
                nameof(MassiveScroll) => "MASSIVE_SCROLL",
                _ => null
            };
            if (relicId == null || !Equals(opener.GetValueOrDefault("model_id"), relicId)) return null;
            pickupSourceKnown = true;

            var local = LocalContext.GetMe(run);
            var shown = new HashSet<CardModel?>(holderCards, ReferenceEqualityComparer.Instance);
            if (local == null || !ReferenceEquals(record.Player, local) || !ReferenceEquals(local.RunState, run)
                || record.ChooserPlayerId != local.NetId.ToString()
                || shown.Count != holderCards.Count || holderCards.Count != screenCards.Count
                || !shown.SetEquals(screenCards)
                || screenCards.Any(card => !ReferenceEquals(card.Owner, local)))
                return new("unavailable");

            string inputId = "pickup/" + Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Session = Recorder.CombatRecorder.SessionId,
                Screen = GetPickupObjectId(screen),
                Call = record.Sequence,
                Chooser = record.ChooserPlayerId,
                Relic = relicId,
                Candidates = holders.Select((holder, index) => new
                {
                    Holder = GetPickupObjectId(holder), Card = GetPickupObjectId(holderCards[index]!)
                }).ToArray()
            })));

            var completion = ReadDeclaredStateField<TaskCompletionSource<IEnumerable<CardModel>>>(screen, screenType, "_completionSource").Task;
            if (ReadDeclaredStateField<bool>(screen, screenType, "_screenComplete") || completion.IsCompleted)
                return new("closed", inputId, record);

            if (record.ChooseActionSubmitted || !ReferenceEquals(NOverlayStack.Instance?.Peek(), screen)
                || !GetCardSelectVisibility(screen).Visible
                || !ReferenceEquals(ActiveScreenContext.Instance.GetCurrentScreen(), screen)
                || IsMapScreenOpenOrVisible() || GetOpenModalNode() != null
                || holders.Any(holder => !IsNodeVisible(holder)
                    || !ReadDeclaredStateField<bool>(holder, typeof(NCardHolder), "_isClickable"))
                || (Engine.GetMainLoop() is SceneTree tree && (GetOpenRunSubmenu(tree.Root) != null || IsAnyFtueVisible(tree.Root))))
                return new("unavailable", inputId, record);

            ulong opened = ReadDeclaredStateField<ulong>(screen, screenType, "_openedTicks");
            ulong now = Time.GetTicksMsec();
            if (now < opened) return new("unavailable", inputId, record);
            // NChooseACardSelectionScreen.SelectHolder uses a strict > 350 test.
            var skip = ReadDeclaredStateField<NChoiceSelectionSkipButton>(screen, screenType, "_skipButton");
            if (!ReferenceEquals(skip, GetChooseSkipButton(screen))) return new("unavailable", inputId, record);
            string phase = now - opened > 350 ? "ready" : "opening";
            return new(phase, inputId, record, completion, skip.IsEnabled && IsNodeVisible(skip) ? skip : null);
        }
        catch (Exception ex)
        {
            Warn("card_select.pickup_choice", ex);
            return pickupSourceKnown ? new("unavailable") : null;
        }
    }

    private static Dictionary<string, object?> ExecutePickupChoiceAction(Dictionary<string, JsonElement> data,
        JsonElement expected, int? index = null)
    {
        if (expected.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(expected.GetString()))
            return Error("expected_pickup_input must be a non-empty string; nothing was pressed");
        if (data.ContainsKey("expected_selection_id") || data.ContainsKey("expected_uid"))
            return Error("expected_pickup_input cannot be combined with expected_selection_id or expected_uid; nothing was pressed");

        if (RunManager.Instance.DebugOnlyGetState() is not { } run
            || NOverlayStack.Instance?.Peek() is not NChooseACardSelectionScreen screen)
            return PickupChoiceMismatch();
        var holders = GetChooseCardHolders(screen);
        var holderCards = holders.Select(holder => holder.CardModel).ToList();
        var input = ObservePickupChoice(screen, run, holders, holderCards);
        if (input is not { Phase: "ready", Record: { } record, Completion: { } completion }
            || !string.Equals(input.InputId, expected.GetString(), StringComparison.Ordinal))
            return PickupChoiceMismatch();

        if (index is int pick && (pick < 0 || pick >= holders.Count))
            return Error($"Card index {pick} is not an available pickup candidate; nothing was pressed");
        if (index == null && input.Skip == null)
            return Error("No visible and enabled skip option is available; nothing was pressed");
        if (!OpenCardSelections.TrySubmitChooseAction(record)) return PickupChoiceMismatch();

        var result = index is int position ? PressChooseCard(holders[position]) : SkipCardChoice(input.Skip!);
        return completion.IsCompletedSuccessfully ? result
            : Error("The pickup choice press did not complete the screen; re-read state");
    }

    private static Dictionary<string, object?> PickupChoiceMismatch() =>
        Error("expected_pickup_input does not match a ready pickup choice; nothing was pressed - re-read state");
}
