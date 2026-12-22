using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Actions;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Runs;
using STS2_MCP.Rewards;

namespace STS2_MCP;

public static partial class McpMod
{
    private sealed class RewardPotionPreparation(RewardPotionRequest request, RewardPotionInput input, RewardPotionSlot slot)
    {
        internal RewardPotionRequest Request { get; } = request;
        internal RewardPotionInput Input { get; } = input;
        internal PotionModel Potion { get; } = slot.Potion!;
        /// <summary>Null when the game runs without screens.</summary>
        internal NPotionHolder? Holder { get; } = slot.Holder;
        internal string Id { get; } = Guid.NewGuid().ToString("N");
        internal bool IsUse => Request.Mode == "use";
        internal string Stage { get; private set; } = "pending";
        internal string? Result { get; private set; }
        internal string? Reason { get; private set; }
        internal RewardPotionInputToken? Completion { get; private set; }
        internal GameAction? Action { get; set; }
        internal Task? Body { get; set; }
        internal bool ReservationReleased { get; set; }

        internal void Fail(string reason)
        {
            if (Stage == "failed") return;
            Stage = "failed";
            Result = null;
            Reason = reason;
            Completion = null;
        }

        internal bool TryComplete(RewardPotionInputStamp stamp)
        {
            if (Stage != "pending" || Input.Stamp.GetSlotResult(stamp, Request.Slot) is not { } result)
                return false;
            Result = result;
            if (result == "opened") Completion = new RewardPotionInputToken(stamp);
            Stage = "completed";
            return true;
        }

        internal Dictionary<string, object?> Describe() => new()
        {
            ["operation_id"] = Id, ["mode"] = Request.Mode, ["expected_input_id"] = Request.InputId,
            ["reward_id"] = Request.RewardId, ["screen_revision"] = Request.Revision, ["potion_id"] = Request.OfferId,
            ["slot"] = Request.Slot, ["expected_potion_id"] = Request.HeldId, ["target"] = Request.Target,
            ["reward_session_id"] = Request.SessionId, ["stage"] = Stage, ["result"] = Result, ["reason"] = Reason,
            ["input_id"] = Completion?.Id
        };
    }

    private static bool _rewardPotionHooksAvailable;
    [ThreadStatic] private static RewardPotionPreparation? _submittingRewardPotion;
    private static readonly ConditionalWeakTable<GameAction, RewardPotionPreparation> RewardPotionActions = new();

    private static void ClearRewardPotionState()
    {
        _rewardPotionExchangeInput = null;
        _rewardPotionPreparation?.Fail("reward_input_changed");
        _rewardPotionPreparation = null;
    }

    private static void InvalidateCoveredRewardPotionState()
    {
        _rewardPotionExchangeInput = null;
        _rewardPotionPreparation?.Fail("reward_screen_covered");
    }

    private static void ObserveRewardPotionPreparation(RewardPotionInput? input)
    {
        if (_rewardPotionPreparation is not { } prepared) return;

        if (input == null || !prepared.Input.Stamp.SameList(input.Stamp)
            || input.Block is not (null or "resolving"))
            prepared.Fail("reward_input_changed");
        else if (prepared.Completion is { } complete && !complete.Stamp.Matches(input.Stamp))
            prepared.Fail("prepared_input_changed");
        else if (prepared.Stage == "pending" && prepared.Body == null
            && (prepared.Request.Slot >= input.Slots.Length
                || !ReferenceEquals(input.Slots[prepared.Request.Slot].Potion, prepared.Potion)))
            prepared.Fail("held_potion_changed");

        if (prepared.Stage == "failed") _rewardPotionExchangeInput = null;
    }

    private static Dictionary<string, object?> ExecutePrepareRewardPotion(Player player, Dictionary<string, JsonElement> data)
    {
        if (!RewardPotionRequest.TryRead(data, out var request) || request == null)
            return Error("Invalid prepare_reward_potion fields; supply a numeric slot and the exact required identifiers");
        if (_rewardPotionPreparation is { Stage: "pending" } || _submittingRewardPotion != null)
            return Error("This rewards input already has a potion preparation; re-read rewards state");
        var input = ReadCurrentRewardPotionInput();
        if (input is not { Full: true, Block: null } || !ReferenceEquals(input.Player, player)
            || _rewardPotionExchangeInput?.Matches(request.InputId, input.Stamp) != true
            || !input.MatchesSession(request.SessionId)
            || _rewardSession.Resolve(request.RewardId, null, request.Revision, out _) != null
            || input.UnopenedOffer(request.RewardId)?.Potion?.Id.Entry != request.OfferId)
            return RewardPotionInputError(input);

        if (request.Slot >= input.Slots.Length || input.Slots[request.Slot] is not { Potion: { } potion } slot
            || potion.Id.Entry != request.HeldId)
            return Error("The held potion slot or identifier changed; re-read rewards state");

        if (request.Mode == "use")
        {
            var rejection = RewardPotionUseRejection(input, slot, request, out string stage);
            if (rejection != null)
                return PotionGuardError(rejection, stage, request.Slot, request.HeldId, potion.Id.Entry, slot.Use);
        }
        else if (slot.CanDiscard != true)
            return Error($"The potion cannot be discarded now ({slot.Reason})");

        var preparation = new RewardPotionPreparation(request, input, slot);
        _rewardPotionPreparation = preparation;
        _rewardPotionExchangeInput = null;
        _submittingRewardPotion = preparation;
        try
        {
            if (preparation.IsUse)
            {
                // Singleplayer raises ActionEnqueued with the same instance before the executor
                // can start, including if the JIT has inlined the RequestEnqueue call.
                var queue = RunManager.Instance.ActionQueueSet;
                queue.ActionEnqueued += BindSubmittedRewardPotionUse;
                try
                {
                    using (Recorder.CombatRecorder.ExpectApiAction(typeof(UsePotionAction)))
                        potion.EnqueueManualUse(player.Creature);
                }
                finally { queue.ActionEnqueued -= BindSubmittedRewardPotionUse; }
            }
            else
            {
                slot.Holder?.DisableUntilPotionRemoved();
                var action = new DiscardPotionGameAction(player, (uint)request.Slot, isCombatInProgress: false);
                BindRewardPotionAction(action, preparation);
                using (Recorder.CombatRecorder.ExpectApiAction(typeof(DiscardPotionGameAction)))
                    RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(action);
            }
        }
        catch (Exception ex)
        {
            Warn("rewards.potion_preparation.enqueue", ex);
            preparation.Fail("enqueue_failed");
        }
        finally
        {
            _submittingRewardPotion = null;
        }

        bool sent = preparation.Action?.Id != null;
        if (!sent)
        {
            preparation.Fail("enqueue_unobserved");
            ReleaseRewardPotionReservation(preparation);
        }
        var response = preparation.Describe();
        response.Remove("stage");
        response.Remove("result");
        response.Remove("reason");
        response.Remove("input_id");
        response["status"] = sent ? "ok" : "error";
        response["action_stage"] = sent ? "submitted" : null;
        response["operation_check"] = new Dictionary<string, object?>
        {
            ["stage"] = sent ? "passed" : "enqueue_unobserved",
            ["screen_revision"] = request.Revision, ["input_id"] = request.InputId,
            ["reward_id"] = request.RewardId, ["potion_id"] = request.OfferId, ["slot"] = request.Slot,
            ["actual_potion_id"] = potion.Id.Entry, ["target"] = request.Target,
            ["reward_session_id"] = request.SessionId
        };
        if (!sent) response["error"] = preparation.Reason;
        return response;
    }

    private static string? RewardPotionUseRejection(RewardPotionInput input, RewardPotionSlot slot,
        RewardPotionRequest request, out string stage)
    {
        var potion = slot.Potion!;
        var rejection = PotionUseGuardRejection(request.Slot, potion.Id.Entry, request.HeldId, slot.Use, request.Target,
            out var target, out stage);
        if (rejection != null) return rejection;

        stage = "target";
        return target == PotionPlayerTargetId(input.Player.NetId.ToString())
            && potion.TargetType is TargetType.Self or TargetType.AnyPlayer
            && potion.IsValidTarget(input.Player.Creature)
            ? null : "prepare_reward_potion can only use a potion directly on the local player";
    }

    private static Dictionary<string, object?> RewardPotionInputError(RewardPotionInput? input) =>
        Error($"Rewards potion input changed or is unavailable ({input?.Block ?? "input_mismatch"}); re-read rewards state");

    private static Dictionary<string, object?>? CheckPreparedPotionClaim(Dictionary<string, JsonElement> data, RewardSession.Entry entry)
    {
        var expected = RewardPotionRequest.ReadString(data, RewardPotionRequest.InputKey);
        var input = ReadCurrentRewardPotionInput();
        ObserveRewardPotionPreparation(input);
        if (input is not { Full: false, Block: null } || _rewardPotionPreparation is not { Completion: { } completion } prepared
            || !completion.Matches(expected, input.Stamp) || prepared.Request.RewardId != entry.Id
            || RewardPotionRequest.ReadString(data, "reward_id") != entry.Id
            || input.UnopenedOffer(entry.Id) is not { } offer || !ReferenceEquals(offer.Entry, entry)
            || input.Slots[prepared.Request.Slot].Potion != null
            || (data.ContainsKey(RewardPotionRequest.SessionKey)
                && (input.SphereSession == null || RewardPotionRequest.ReadString(data, RewardPotionRequest.SessionKey) != input.SphereSession)))
            return RewardPotionInputError(input);
        return null;
    }

    private static Dictionary<string, object?> ExecuteRewardPotionProceed(Dictionary<string, JsonElement> data)
    {
        if (CheckRewardPotionProceed(data, out var input, out var expected) is { } error) return error;
        var response = TryProceedFromCrystalSphereRewards(data);
        if (response == null)
        {
            input!.Proceed!.ForceClick(); // CanProceed means that the live button was found.
            response = new Dictionary<string, object?> { ["status"] = "ok", ["message"] = "Proceeding from rewards" };
        }
        if (response.GetValueOrDefault("status") as string == "ok")
            response["input_id"] = expected;
        return response;
    }

    // Accepting the input spends it: the same id cannot leave the list twice.
    private static Dictionary<string, object?>? CheckRewardPotionProceed(Dictionary<string, JsonElement> data,
        out RewardPotionInput? input, out string? expected)
    {
        input = null;
        expected = null;
        if (data.ContainsKey(FakeMerchantGuard) || data.ContainsKey("expected_treasure_input"))
            return Error("Provide only one expected input for proceed");
        input = ReadCurrentRewardPotionInput();
        expected = RewardPotionRequest.ReadString(data, RewardPotionRequest.InputKey);
        if (input is not { Full: true, Block: null, CanProceed: true }
            || _rewardPotionPreparation is { Stage: "pending" }
            || _rewardPotionExchangeInput?.Matches(expected, input.Stamp) != true
            || !input.MatchesSession(RewardPotionRequest.ReadString(data, RewardPotionRequest.SessionKey))
            || (input.SphereSession == null && data.ContainsKey(RewardPotionRequest.SessionKey)))
            return RewardPotionInputError(input);

        _rewardPotionExchangeInput = null;
        return null;
    }

    private static void InstallRewardPotionTracking()
    {
        var harmony = new Harmony("com.sts2mcp.rewardpotion");
        try
        {
            HarmonyMethod PatchMethod(string name) => new(typeof(McpMod), name);
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ActionQueueSynchronizer), nameof(ActionQueueSynchronizer.RequestEnqueue),
                    new[] { typeof(GameAction) }), prefix: PatchMethod(nameof(BindSubmittedRewardPotionUse)));
            foreach (var type in new[] { typeof(UsePotionAction), typeof(DiscardPotionGameAction) })
            {
                harmony.Patch(AccessTools.DeclaredMethod(type, "ExecuteAction", Type.EmptyTypes),
                    prefix: PatchMethod(nameof(CheckRewardPotionAtExecution)), postfix: PatchMethod(nameof(ObserveRewardPotionBody)));
                harmony.Patch(AccessTools.DeclaredMethod(type, "CancelAction", Type.EmptyTypes),
                    prefix: PatchMethod(nameof(CancelRewardPotion)));
            }
            harmony.Patch(AccessTools.DeclaredMethod(typeof(GameAction), nameof(GameAction.Execute), Type.EmptyTypes),
                postfix: PatchMethod(nameof(ObserveRewardPotionExecution)));
            // Without screens, HeadlessRunView.RewardInput says whether something covers the list.
            if (_headlessRun == null)
                harmony.Patch(AccessTools.DeclaredMethod(typeof(NRewardsScreen), nameof(NRewardsScreen.AfterOverlayHidden)),
                    prefix: PatchMethod(nameof(RewardPotionScreenHidden)));
            _rewardPotionHooksAvailable = true;
        }
        catch (Exception ex)
        {
            _rewardPotionHooksAvailable = false;
            try { harmony.UnpatchAll(harmony.Id); }
            catch (Exception cleanup) { GD.PrintErr($"[STS2 MCP] Reward potion patch cleanup failed: {cleanup.Message}"); }
            GD.PrintErr($"[STS2 MCP] Reward potion preparation unavailable: {ex}");
        }
    }

    private static void RewardPotionScreenHidden(NRewardsScreen __instance)
    {
        if (_rewardSession.IsScreen(__instance)) InvalidateCoveredRewardPotionState();
    }

    private static void BindSubmittedRewardPotionUse(GameAction __0)
    {
        // EnqueueManualUse sets IsQueued on the original model immediately before RequestEnqueue.
        if (_submittingRewardPotion is { IsUse: true, Action: null } preparation
            && __0 is UsePotionAction && preparation.Potion.IsQueued)
            BindRewardPotionAction(__0, preparation);
    }

    private static void BindRewardPotionAction(GameAction action, RewardPotionPreparation preparation)
    {
        RewardPotionActions.Add(action, preparation);
        preparation.Action = action;
    }

    private static bool CheckRewardPotionAtExecution(GameAction __instance, ref Task __result)
    {
        if (!RewardPotionActions.TryGetValue(__instance, out var preparation)) return true;
        try
        {
            var request = preparation.Request;
            if (ReferenceEquals(_rewardPotionPreparation, preparation) && preparation.Stage == "pending"
                && ReadCurrentRewardPotionInput(preparation) is { Full: true, Block: null } input
                && preparation.Input.Stamp.Matches(input.Stamp)
                && input.UnopenedOffer(request.RewardId) != null
                && __instance.Id is uint id && unchecked(id + 1) == RunManager.Instance.ActionQueueSet.NextActionId
                && (preparation.IsUse
                    ? __instance is UsePotionAction { WasEnqueuedInCombat: false } use
                        && ReferenceEquals(use.Player, input.Player) && use.PotionIndex == request.Slot
                        && RewardPotionUseRejection(input, input.Slots[request.Slot], request, out _) == null
                    : input.Slots[request.Slot].CanDiscard == true))
                return true;
        }
        catch (Exception ex) { Warn("rewards.potion_preparation.execution_check", ex); }

        preparation.Fail("execution_input_changed");
        ReleaseRewardPotionReservation(preparation);
        __result = Task.CompletedTask;
        return false;
    }

    private static void ObserveRewardPotionBody(GameAction __instance, Task __result)
    {
        if (RewardPotionActions.TryGetValue(__instance, out var preparation)) preparation.Body = __result;
    }

    private static bool CancelRewardPotion(GameAction __instance)
    {
        if (!RewardPotionActions.TryGetValue(__instance, out var preparation)) return true;
        preparation.Fail("action_canceled");
        ReleaseRewardPotionReservation(preparation);
        return false;
    }

    private static void ReleaseRewardPotionReservation(RewardPotionPreparation preparation)
    {
        if (preparation.ReservationReleased) return;
        preparation.ReservationReleased = true;
        try
        {
            if (preparation.IsUse) preparation.Potion.AfterUsageCanceled();
            else if (preparation.Holder is { } holder && GodotObject.IsInstanceValid(holder)
                && ReferenceEquals(holder.Potion?.Model, preparation.Potion))
                holder.CancelPotionUseOrDiscard();
        }
        catch (Exception ex) { Warn("rewards.potion_preparation.release", ex); }
    }

    private static void ObserveRewardPotionExecution(GameAction __instance, ref Task __result)
    {
        if (RewardPotionActions.TryGetValue(__instance, out var preparation))
            __result = FinishRewardPotionExecution(__instance, __result, preparation);
    }

    private static async Task FinishRewardPotionExecution(GameAction action, Task execution, RewardPotionPreparation preparation)
    {
        try { await execution; }
        catch
        {
            preparation.Fail("action_execution_failed");
            ReleaseRewardPotionReservation(preparation);
            throw;
        }

        if (preparation.Stage != "pending" || action.State != GameActionState.Finished) return;
        if (preparation.Body?.IsCompletedSuccessfully != true || !action.CompletionTask.IsCompletedSuccessfully
            || action.Exception != null)
        {
            preparation.Fail("action_body_failed");
            ReleaseRewardPotionReservation(preparation);
            return;
        }

        try
        {
            var after = ReadCurrentRewardPotionInput(finishing: action);
            if (ReferenceEquals(_rewardPotionPreparation, preparation) && after is { Block: null }
                && after.UnopenedOffer(preparation.Request.RewardId) != null
                && preparation.TryComplete(after.Stamp))
                return;
        }
        catch (Exception ex) { Warn("rewards.potion_preparation.completion", ex); }
        preparation.Fail("opened_slot_unconfirmed");
    }
}
