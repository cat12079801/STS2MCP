using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;
using STS2_MCP.Rewards;

namespace STS2_MCP;

public static partial class McpMod
{
    private sealed record RewardPotionSlot(PotionModel? Potion, NPotionHolder? Holder,
        bool? CanDiscard, string? Reason, PotionUsabilityVerdict? Use, object? Decision)
    {
        internal Dictionary<string, object?> Describe(int slot) => new()
        {
            ["slot"] = slot, ["id"] = Potion?.Id.Entry, ["can_discard_now"] = CanDiscard, ["reason"] = Reason
        };
    }

    private sealed record RewardPotionOffer(NRewardButton Button, RewardSession.Entry? Entry, PotionModel? Potion,
        bool? WouldProcure, string? Reason)
    {
        internal Dictionary<string, object?> Describe() => new()
        {
            ["reward_id"] = Entry?.Id, ["potion_id"] = Potion?.Id.Entry,
            ["would_procure"] = WouldProcure, ["reason"] = Reason
        };
    }

    private sealed record RewardPotionInput(NRewardsScreen Screen, RunState Run, Player Player, bool Full, int Capacity,
        string? SphereSession, NProceedButton? Proceed, RewardPotionSlot[] Slots, RewardPotionOffer[] Offers,
        RewardPotionInputStamp Stamp, string? Block)
    {
        internal RewardPotionOffer? UnopenedOffer(string id) => Offers.FirstOrDefault(offer =>
            offer.Entry is { SelectionState: "unopened" } entry && entry.Id == id && offer.WouldProcure == true
            && IsControlVisibleOrActionable(offer.Button));

        internal bool MatchesSession(string? expected) => SphereSession == expected;
    }

    private static RewardPotionInputToken? _rewardPotionExchangeInput;
    private static RewardPotionPreparation? _rewardPotionPreparation;

    private static void AttachRewardPotionState(Dictionary<string, object?> state, NRewardsScreen screen, RunState run,
        List<NRewardButton> buttons)
    {
        var preparation = _rewardPotionPreparation;
        if (preparation != null && (!ReferenceEquals(preparation.Input.Screen, screen)
            || !ReferenceEquals(preparation.Input.Run, run)))
            ClearRewardPotionState();

        int? fullCapacity = null;
        try
        {
            if (buttons.Any(button => button.Reward is PotionReward)
                && LocalContext.GetMe(run) is { HasOpenPotionSlots: false } player
                && player.PotionSlots.Count > 0 && player.PotionSlots.All(potion => potion != null))
                fullCapacity = player.MaxPotionCount;
        }
        catch (Exception ex) { Warn("rewards.potion_exchange.capacity", ex); }

        if (fullCapacity == null && _rewardPotionPreparation == null)
        {
            _rewardPotionExchangeInput = null;
            return;
        }

        var input = ReadRewardPotionInput(screen, run, buttons, state);
        ObserveRewardPotionPreparation(input);

        string? reason = input?.Block;
        if (_rewardPotionPreparation is { } current)
        {
            state["potion_preparation"] = current.Describe();
            if (current.Stage is "pending" or "failed")
                reason ??= "preparation_" + current.Stage;
        }

        if (input is not { Full: true, Offers.Length: > 0 })
        {
            _rewardPotionExchangeInput = null;
            if (fullCapacity != null)
                state["potion_exchange"] = new Dictionary<string, object?>
                {
                    ["input_id"] = null, ["reason"] = "unobserved:reward_potion_input",
                    ["capacity"] = fullCapacity, ["slots"] = null, ["offers"] = null
                };
            return;
        }

        if (reason != null)
            _rewardPotionExchangeInput = null;
        else if (_rewardPotionExchangeInput?.Stamp.Matches(input.Stamp) != true)
            _rewardPotionExchangeInput = new RewardPotionInputToken(input.Stamp);

        state["potion_exchange"] = new Dictionary<string, object?>
        {
            ["input_id"] = _rewardPotionExchangeInput?.Id, ["reason"] = reason, ["capacity"] = input.Capacity,
            ["slots"] = input.Slots.Select((slot, index) => slot.Describe(index)).ToArray(),
            ["offers"] = input.Offers.Select(offer => offer.Describe()).ToArray()
        };
    }

    private static RewardPotionInput? ReadCurrentRewardPotionInput(RewardPotionPreparation? executing = null,
        GameAction? finishing = null)
    {
        if (RunManager.Instance.DebugOnlyGetState() is not { } run || NOverlayStack.Instance?.Peek() is not NRewardsScreen screen)
            return null;
        var buttons = GetRewardButtons(screen);
        return ReadRewardPotionInput(screen, run, buttons, BuildRewardListState(screen, run, buttons), executing, finishing);
    }

    private static RewardPotionInput? ReadRewardPotionInput(NRewardsScreen screen, RunState run,
        List<NRewardButton> buttons, Dictionary<string, object?> state, RewardPotionPreparation? executing = null,
        GameAction? finishing = null)
    {
        try
        {
            var player = LocalContext.GetMe(run);
            if (player == null || run.CurrentRoom is not { } room)
                throw new InvalidOperationException("local player or room unavailable");
            var belt = player.PotionSlots.ToArray();
            int capacity = player.MaxPotionCount;
            bool full = !player.HasOpenPotionSlots;
            bool validBelt = capacity > 0 && capacity == belt.Length && full == belt.All(potion => potion != null)
                && belt.OfType<PotionModel>().Distinct(ReferenceEqualityComparer.Instance).Count() == belt.Count(p => p != null);
            var sphereSession = state.GetValueOrDefault("reward_session_id") as string;
            var proceed = sphereSession != null ? FindCrystalSphereRewardProceedButton(screen) : FindFirst<NProceedButton>(screen);
            if (!IsControlVisibleOrActionable(proceed)) proceed = null;

            string? block = RewardPotionContextBlock(screen, run, player, executing?.Action, finishing);
            var slots = belt.Select((potion, index) =>
                ReadRewardPotionSlot(player, index, potion, executing?.Request.Slot == index ? executing : null)).ToArray();
            var offers = buttons.Where(button => button.Reward is PotionReward).Select(button =>
                ReadRewardPotionOffer(player, button)).ToArray();

            var pool = BuildPotionGenerationPool(player);
            block ??= !validBelt ? "unobserved:belt"
                : slots.Any(slot => slot.Holder == null || slot.Potion != null && slot.Use?.CanUse == null)
                    ? "unobserved:slot"
                : offers.Any(offer => offer.WouldProcure == null) ? "unobserved:offer"
                : pool["known"] is not true ? "unobserved:potion_generation_pool"
                : null;

            var list = JsonSerializer.Serialize(new
            {
                Revision = state["screen_revision"], Session = sphereSession, Items = state["items"],
                History = state["selection_history"], Proceed = proceed != null, BossExit = state.GetValueOrDefault("boss_exit")
            });
            var rewardObjects = buttons.Select(button => (object?)button).Concat(offers.Select(offer => offer.Potion))
                .Append(proceed).ToArray();
            var decision = JsonSerializer.Serialize(new
            {
                Capacity = capacity, Full = full, PlayerId = player.NetId, Character = player.Character.Id.Entry,
                Hp = player.Creature.CurrentHp, MaxHp = player.Creature.MaxHp, player.Gold,
                player.CanUseOrRemovePotions, PotionLock = RunManager.Instance.IsPotionUseLocked,
                Alive = player.Creature.IsAlive, GameOver = run.IsGameOver,
                Relics = player.Relics.Select(relic => relic.Id.Entry), Pool = pool["potions"],
                Slots = slots.Select(slot => slot.Decision), Offers = offers.Select(offer => new
                {
                    offer.WouldProcure, offer.Reason, Rarity = offer.Potion?.Rarity
                })
            });

            var stamp = new RewardPotionInputStamp(run, room, player, screen, list, rewardObjects, decision, belt);
            return new RewardPotionInput(screen, run, player, full && belt.Length > 0 && belt.All(p => p != null),
                capacity, sphereSession, proceed, slots, offers, stamp, block);
        }
        catch (Exception ex)
        {
            Warn("rewards.potion_exchange", ex);
            return null;
        }
    }

    private static string? RewardPotionContextBlock(NRewardsScreen screen, RunState run, Player player,
        GameAction? executing, GameAction? finishing)
    {
        var manager = RunManager.Instance;
        if (!_rewardPotionHooksAvailable || !_rewardTrackingAvailable || GetLiveOverlayOrder() == null
            || (FindDirectCrystalSphereParent(screen) != null && GetCrystalSphereRewardSessionId(screen) == null))
            return "unobserved:tracking";
        if (!ReferenceEquals(ReadDeclaredStateField<IRunState>(screen, typeof(NRewardsScreen), "_runState"), run)
            || !manager.IsInProgress || !ReferenceEquals(manager.DebugOnlyGetState(), run))
            return "different_run";
        string probe = "";
        if (!ReadCrystalSphereStandardSolo(run, player, ref probe)) return "not_standard_solo";
        if (CombatManager.Instance.IsInProgress || manager.ActionQueueSynchronizer.CombatState != ActionSynchronizerCombatState.NotInCombat)
            return "combat";
        if (!ReferenceEquals(NOverlayStack.Instance?.Peek(), screen) || !ActiveScreenContext.Instance.IsCurrent(screen)
            || !IsNodeVisible(screen) || IsMapScreenOpenOrVisible() || GetOpenModalNode() != null
            || GetGameplayActionBlockingError("prepare_reward_potion") != null)
            return "covered";
        if (run.IsGameOver || !player.Creature.IsAlive || manager.IsPotionUseLocked) return "potion_input_locked";
        var running = manager.ActionExecutor.CurrentlyRunningAction;
        if (manager.ActionQueueSet.WasReset) return "queue_reset";
        if (_rewardSession.Entries.Any(entry => entry.Resolving) || manager.ActionExecutor.IsPaused
            || (executing != null && !ReferenceEquals(running, executing))
            || (finishing != null && (!manager.ActionQueueSet.IsEmpty || running != null && !ReferenceEquals(running, finishing)))
            || (executing == null && finishing == null && (!manager.ActionQueueSet.IsEmpty || manager.ActionExecutor.IsRunning)))
            return "resolving";
        return null;
    }

    private static RewardPotionSlot ReadRewardPotionSlot(Player player, int slot, PotionModel? potion,
        RewardPotionPreparation? executing)
    {
        try
        {
            if (!ReadLivePotionHolder(player, slot, potion, out var holder)
                || !ReferenceEquals(player.GetPotionAtSlotIndex(slot), potion)
                || (potion != null && !ReferenceEquals(potion.Owner, player)))
                throw new InvalidOperationException("the belt holder, slot and owner do not match");
            if (potion == null) return new RewardPotionSlot(null, holder, null, "empty", null, null);
            bool usable = ReadPotionPrivateField<bool>(holder, typeof(NPotionHolder), "_isUsable");
            bool disabled = ReadPotionPrivateField<bool>(holder, typeof(NPotionHolder), "_disabledUntilPotionRemoved");
            bool queued = potion.IsQueued;
            bool ownUse = executing?.IsUse == true;
            bool ownDiscard = executing?.IsUse == false;
            // Only these exact, self-induced flag changes are normalized at the game's execution boundary.
            if (executing != null && (!ReferenceEquals(potion, executing.Potion)
                || !ReferenceEquals(holder, executing.Holder) || queued != ownUse || disabled != ownDiscard))
                throw new InvalidOperationException("potion reservation changed");

            string? reason = !usable ? "holder_unusable"
                : disabled && !ownDiscard ? "holder_disabled"
                : queued && !ownUse ? "queued"
                : !player.Creature.IsAlive ? "owner_dead"
                : player.RunState.IsGameOver ? "game_over"
                : !player.CanUseOrRemovePotions ? "player_cannot_use_or_remove_potions"
                : RunManager.Instance.IsPotionUseLocked ? "potion_use_locked"
                : null;
            var use = ReadLivePotionUsability(player, potion, slot, ownUse, ownDiscard);
            var decision = new
            {
                Id = potion.Id.Entry, potion.Rarity, potion.Usage, potion.TargetType, Vars = ReadPotionPublicVars(potion),
                CanDiscard = reason == null, DiscardReason = reason, use.CanUse, use.Reason, use.TargetIds, use.TargetOptional
            };
            return new RewardPotionSlot(potion, holder, reason == null, reason, use, decision);
        }
        catch (Exception ex)
        {
            Warn($"rewards.potion_exchange.slots.{slot}", ex);
            return new RewardPotionSlot(potion, null, null, "unobserved:live_slot", null, null);
        }
    }

    private static RewardPotionOffer ReadRewardPotionOffer(Player player, NRewardButton button)
    {
        var reward = (PotionReward)button.Reward!;
        var entry = _rewardSession.Find(reward);
        var potion = reward.Potion;
        if (entry == null)
            return new RewardPotionOffer(button, null, potion, null, "unobserved:reward_entry");
        try
        {
            if (potion == null || !ReferenceEquals(reward.Player, player))
                return new RewardPotionOffer(button, entry, potion, null, "unobserved:reward_potion_or_player");

            var combat = player.Creature.CombatState;
            if (CombatManager.Instance.IsInProgress || CountModHookSubscribers("_runHookSubscribers") != 0
                || combat != null && CountModHookSubscribers("_combatHookSubscribers") != 0
                || player.RunState.IterateHookListeners(combat)
                    .Any(model => model.GetType().Assembly != typeof(PotionModel).Assembly))
                return new RewardPotionOffer(button, entry, potion, null, "unobserved:procurement_listeners");

            bool allows = Hook.ShouldProcurePotion(player.RunState, combat, potion, player);
            return new RewardPotionOffer(button, entry, potion, allows, allows ? null : "procurement_hook_refused");
        }
        catch (Exception ex)
        {
            Warn($"rewards.potion_exchange.offers.{entry.Id}", ex);
            return new RewardPotionOffer(button, entry, potion, null, "unobserved:procurement_hook");
        }
    }
}
