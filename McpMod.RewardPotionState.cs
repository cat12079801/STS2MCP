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
    // Holder is null when the game runs without screens, so Observed says whether the slot itself was read.
    private sealed record RewardPotionSlot(PotionModel? Potion, NPotionHolder? Holder, bool Observed,
        bool? CanDiscard, string? Reason, PotionUsabilityVerdict? Use, object? Decision)
    {
        internal Dictionary<string, object?> Describe(int slot) => new()
        {
            ["slot"] = slot, ["id"] = Potion?.Id.Entry, ["can_discard_now"] = CanDiscard, ["reason"] = Reason
        };
    }

    private sealed record RewardPotionOffer(NRewardButton? Button, RewardSession.Entry? Entry, PotionModel? Potion,
        bool? WouldProcure, string? Reason)
    {
        internal Dictionary<string, object?> Describe() => new()
        {
            ["reward_id"] = Entry?.Id, ["potion_id"] = Potion?.Id.Entry,
            ["would_procure"] = WouldProcure, ["reason"] = Reason
        };
    }

    // Screen is the NRewardsScreen, or the RewardsSet when the game runs without screens. Buttons and Proceed are null then.
    private sealed record RewardPotionInput(object Screen, RunState Run, Player Player, bool Full, int Capacity,
        string? SphereSession, NProceedButton? Proceed, bool CanProceed, RewardPotionSlot[] Slots, RewardPotionOffer[] Offers,
        RewardPotionInputStamp Stamp, string? Block)
    {
        internal RewardPotionOffer? UnopenedOffer(string id) => Offers.FirstOrDefault(offer =>
            offer.Entry is { SelectionState: "unopened" } entry && entry.Id == id && offer.WouldProcure == true
            && (offer.Button == null || IsControlVisibleOrActionable(offer.Button)));

        internal bool MatchesSession(string? expected) => SphereSession == expected;
    }

    private static RewardPotionInputToken? _rewardPotionExchangeInput;
    private static RewardPotionPreparation? _rewardPotionPreparation;

    private static void AttachRewardPotionState(Dictionary<string, object?> state, NRewardsScreen screen, RunState run,
        List<NRewardButton> buttons) =>
        AttachRewardPotionState(state, screen, run, buttons.Any(button => button.Reward is PotionReward),
            () => ReadRewardPotionInput(screen, run, buttons, state));

    private static void AttachRewardPotionState(Dictionary<string, object?> state, object screen, RunState run,
        bool hasPotionReward, Func<RewardPotionInput?> readInput)
    {
        var preparation = _rewardPotionPreparation;
        if (preparation != null && (!ReferenceEquals(preparation.Input.Screen, screen)
            || !ReferenceEquals(preparation.Input.Run, run)))
            ClearRewardPotionState();

        int? fullCapacity = null;
        try
        {
            if (hasPotionReward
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

        var input = readInput();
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
        if (RunManager.Instance.DebugOnlyGetState() is not { } run)
            return null;
        if (_headlessRun != null)
            return ReadCurrentHeadlessRewardPotionInput(run, executing, finishing);
        if (NOverlayStack.Instance?.Peek() is not NRewardsScreen screen)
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
            var proceed = state.GetValueOrDefault("reward_session_id") is string
                ? FindCrystalSphereRewardProceedButton(screen) : FindFirst<NProceedButton>(screen);
            if (!IsControlVisibleOrActionable(proceed)) proceed = null;
            return ReadRewardPotionInput(screen, run, state, buttons, buttons.Where(button => button.Reward is PotionReward)
                .Select(button => ((PotionReward)button.Reward!, (NRewardButton?)button)),
                proceed, proceed != null, executing, finishing);
        }
        catch (Exception ex)
        {
            Warn("rewards.potion_exchange", ex);
            return null;
        }
    }

    private static RewardPotionInput? ReadRewardPotionInput(object screen, RunState run, Dictionary<string, object?> state,
        IEnumerable<object> rewardRows, IEnumerable<(PotionReward Reward, NRewardButton? Button)> potionRewards,
        NProceedButton? proceed, bool canProceed, RewardPotionPreparation? executing, GameAction? finishing)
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
            string? block = RewardPotionContextBlock(screen, run, player, executing?.Action, finishing);
            var slots = belt.Select((potion, index) =>
                ReadRewardPotionSlot(player, index, potion, executing?.Request.Slot == index ? executing : null,
                    headless: screen is RewardsSet)).ToArray();
            var offers = potionRewards.Select(source => ReadRewardPotionOffer(player, source.Reward, source.Button)).ToArray();

            var pool = BuildPotionGenerationPool(player);
            block ??= !validBelt ? "unobserved:belt"
                : slots.Any(slot => !slot.Observed || slot.Potion != null && slot.Use?.CanUse == null)
                    ? "unobserved:slot"
                : offers.Any(offer => offer.WouldProcure == null) ? "unobserved:offer"
                : pool["known"] is not true ? "unobserved:potion_generation_pool"
                : null;

            var list = JsonSerializer.Serialize(new
            {
                Revision = state["screen_revision"], Session = sphereSession, Items = state["items"],
                History = state["selection_history"], Proceed = canProceed, BossExit = state.GetValueOrDefault("boss_exit")
            });
            var rewardObjects = rewardRows.Cast<object?>().Concat(offers.Select(offer => offer.Potion))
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
                capacity, sphereSession, proceed, canProceed, slots, offers, stamp, block);
        }
        catch (Exception ex)
        {
            Warn("rewards.potion_exchange", ex);
            return null;
        }
    }

    private static string? RewardPotionContextBlock(object screen, RunState run, Player player,
        GameAction? executing, GameAction? finishing)
    {
        var manager = RunManager.Instance;
        var live = screen as NRewardsScreen;
        if (!_rewardPotionHooksAvailable || !_rewardTrackingAvailable || (live != null && (GetLiveOverlayOrder() == null
            || (FindDirectCrystalSphereParent(live) != null && GetCrystalSphereRewardSessionId(live) == null))))
            return "unobserved:tracking";
        if ((live != null ? !ReferenceEquals(ReadDeclaredStateField<IRunState>(live, typeof(NRewardsScreen), "_runState"), run)
                : !ReferenceEquals((screen as RewardsSet)?.Player, player))
            || !manager.IsInProgress || !ReferenceEquals(manager.DebugOnlyGetState(), run))
            return "different_run";
        string probe = "";
        if (!ReadCrystalSphereStandardSolo(run, player, ref probe)) return "not_standard_solo";
        if (CombatManager.Instance.IsInProgress || manager.ActionQueueSynchronizer.CombatState != ActionSynchronizerCombatState.NotInCombat)
            return "combat";
        if (live != null
            ? !ReferenceEquals(NOverlayStack.Instance?.Peek(), live) || !ActiveScreenContext.Instance.IsCurrent(live)
                || !IsNodeVisible(live) || IsMapScreenOpenOrVisible() || GetOpenModalNode() != null
                || GetGameplayActionBlockingError("prepare_reward_potion") != null
            : !ReferenceEquals(_headlessRun?.RewardInput?.Invoke()?.Set, screen))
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
        RewardPotionPreparation? executing, bool headless)
    {
        try
        {
            NPotionHolder? holder = null;
            if ((!headless && !ReadLivePotionHolder(player, slot, potion, out holder))
                || !ReferenceEquals(player.GetPotionAtSlotIndex(slot), potion)
                || (potion != null && !ReferenceEquals(potion.Owner, player)))
                throw new InvalidOperationException("the belt holder, slot and owner do not match");
            if (potion == null) return new RewardPotionSlot(null, holder, true, null, "empty", null, null);
            // The host addresses the model slot checked above; the holder and its flags belong to the live UI.
            bool usable = headless || ReadPotionPrivateField<bool>(holder!, typeof(NPotionHolder), "_isUsable");
            bool disabled = !headless && ReadPotionPrivateField<bool>(holder!, typeof(NPotionHolder), "_disabledUntilPotionRemoved");
            bool queued = potion.IsQueued;
            bool ownUse = executing?.IsUse == true;
            bool ownDiscard = !headless && executing?.IsUse == false;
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
            return new RewardPotionSlot(potion, holder, true, reason == null, reason, use, decision);
        }
        catch (Exception ex)
        {
            Warn($"rewards.potion_exchange.slots.{slot}", ex);
            return new RewardPotionSlot(potion, null, false, null, headless ? "unobserved:slot" : "unobserved:live_slot", null, null);
        }
    }

    private static RewardPotionOffer ReadRewardPotionOffer(Player player, PotionReward reward, NRewardButton? button)
    {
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
