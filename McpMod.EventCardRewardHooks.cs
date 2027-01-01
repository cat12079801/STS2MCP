using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private enum EventCardHookStage { Generation, UpgradeRoll, Offer, RewardSet, Acquisition, Discard }

    private sealed record EventCardHook(string Method, EventCardHookStage Stage, string Effect, params Type[] Parameters);
    private sealed record EventCardHookOverride(EventCardHook Hook, Type Declarer);
    private sealed record EventCardHookTarget(string Kind, string? ModelId, string? OwnerId, int? Position)
    {
        public Dictionary<string, object?> ToRow() => new()
        {
            ["target_kind"] = Kind, ["model_id"] = ModelId, ["owner_id"] = OwnerId, ["position"] = Position
        };
    }

    private sealed record EventCardHookListener(AbstractModel Instance, EventCardHookTarget Target, Player? Owner = null,
        bool OwnerVerified = true);

    private static readonly EventCardHook[] EventCardRewardHooks =
    [
        new(nameof(AbstractModel.ModifyCardRewardCreationOptions), EventCardHookStage.Generation, "candidates",
            typeof(Player), typeof(CardCreationOptions)),
        new(nameof(AbstractModel.ModifyCardRewardCreationOptionsLate), EventCardHookStage.Generation, "candidates",
            typeof(Player), typeof(CardCreationOptions)),
        new(nameof(AbstractModel.ModifyCardRewardUpgradeOdds), EventCardHookStage.UpgradeRoll, "upgrade",
            typeof(Player), typeof(CardModel), typeof(decimal)),
        new(nameof(AbstractModel.TryModifyCardRewardOptions), EventCardHookStage.Offer, "candidates",
            typeof(Player), typeof(List<CardCreationResult>), typeof(CardCreationOptions)),
        new(nameof(AbstractModel.TryModifyCardRewardOptionsLate), EventCardHookStage.Offer, "candidates",
            typeof(Player), typeof(List<CardCreationResult>), typeof(CardCreationOptions)),
        new(nameof(AbstractModel.AfterModifyingCardRewardOptions), EventCardHookStage.Offer, "candidates"),
        new(nameof(AbstractModel.TryModifyCardRewardAlternatives), EventCardHookStage.RewardSet, "alternatives",
            typeof(Player), typeof(CardReward), typeof(List<CardRewardAlternative>)),
        new(nameof(AbstractModel.TryModifyRewards), EventCardHookStage.RewardSet, "candidates",
            typeof(Player), typeof(List<Reward>), typeof(AbstractRoom)),
        new(nameof(AbstractModel.TryModifyRewardsLate), EventCardHookStage.RewardSet, "candidates",
            typeof(Player), typeof(List<Reward>), typeof(AbstractRoom)),
        new(nameof(AbstractModel.AfterModifyingRewards), EventCardHookStage.RewardSet, "candidates"),
        new(nameof(AbstractModel.ShouldAllowSelectingMoreCardRewards), EventCardHookStage.RewardSet, "alternatives",
            typeof(Player), typeof(CardReward)),
        new(nameof(AbstractModel.ShouldAddToDeck), EventCardHookStage.Acquisition, "on_acquire", typeof(CardModel)),
        new(nameof(AbstractModel.AfterAddToDeckPrevented), EventCardHookStage.Acquisition, "on_acquire", typeof(CardModel)),
        new(nameof(AbstractModel.TryModifyCardBeingAddedToDeck), EventCardHookStage.Acquisition, "on_acquire",
            typeof(CardModel), typeof(CardModel).MakeByRefType()),
        new(nameof(AbstractModel.TryModifyCardBeingAddedToDeckLate), EventCardHookStage.Acquisition, "on_acquire",
            typeof(CardModel), typeof(CardModel).MakeByRefType()),
        new(nameof(AbstractModel.AfterCardChangedPiles), EventCardHookStage.Acquisition, "on_acquire",
            typeof(CardModel), typeof(PileType), typeof(AbstractModel)),
        new(nameof(AbstractModel.AfterCardChangedPilesLate), EventCardHookStage.Acquisition, "on_acquire",
            typeof(CardModel), typeof(PileType), typeof(AbstractModel)),
        new(nameof(AbstractModel.AfterPotionDiscarded), EventCardHookStage.Discard, "on_discard", typeof(PotionModel))
    ];

    private static readonly ConcurrentDictionary<Type, EventCardHookOverride[]> EventCardHookOverrideCache = new();

    private static EventCardHookOverride[] ReadEventCardHookOverrides(Type type)
        => ReadEventCardHookOverrides(type, EventCardRewardHooks);

    private static EventCardHookOverride[] ReadEventCardHookOverrides(Type type, IEnumerable<EventCardHook> hooks)
    {
        const BindingFlags declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly | BindingFlags.ExactBinding;
        var overrides = new List<EventCardHookOverride>();
        foreach (var hook in hooks)
        {
            var baseMethod = typeof(AbstractModel).GetMethod(hook.Method, declared, null, hook.Parameters, null)
                ?? throw new MissingMethodException(nameof(AbstractModel), hook.Method);
            // A hidden method can have the same signature as a hook without overriding
            // its virtual slot. Continue looking for the implementation of that slot.
            for (Type? current = type; current != typeof(AbstractModel) && current != null; current = current.BaseType)
            {
                var method = current.GetMethod(hook.Method, declared, null, hook.Parameters, null);
                if (method == null || !method.GetBaseDefinition().Equals(baseMethod)) continue;
                overrides.Add(new(hook, current));
                break;
            }
        }
        return overrides.ToArray();
    }

    private static List<EventCardHookListener> ReadEventCardRewardHookRoster(EventModel localEvent, Player owner,
        EventCardReward[] rewards, List<Dictionary<string, object?>> issues)
    {
        for (int group = 0; group < rewards.Length; group++)
        {
            var reward = rewards[group];
            if (reward.Options.Source != CardCreationSource.Other || reward.Options.Flags.HasFlag(CardCreationFlags.IsFromCombat) ||
                (reward.Context == EventCardRewardContext.CustomNullRoom) != (reward.Destination == "reward"))
                AddEventCardHookIssue(issues, "inspection_failed", "group_context", group);
        }
        return ReadEventCardHookRoster(localEvent, owner, issues,
            () => !rewards.Any(reward => reward.DiscardedPotion != null) || owner.Creature.CombatState == null);
    }

    private static List<EventCardHookListener> ReadEventCardHookRoster(EventModel localEvent, Player owner,
        List<Dictionary<string, object?>> issues, Func<bool>? verifyContext = null)
    {
        try
        {
            if (CountModHookSubscribers("_runHookSubscribers") != 0)
                AddEventCardHookIssue(issues, "external_subscriber", "run_subscriber");
        }
        catch (Exception)
        {
            AddEventCardHookIssue(issues, "inspection_failed", "run_subscriber");
        }

        var listeners = new List<EventCardHookListener>();
        if (owner.RunState is RunState run)
        {
            try
            {
                if (run.CurrentRoom is not EventRoom room || !ReferenceEquals(room.LocalMutableEvent, localEvent) ||
                    !owner.IsActiveForHooks || run.Players.Count(player => ReferenceEquals(player, owner)) != 1 ||
                    verifyContext?.Invoke() == false)
                    AddEventCardHookIssue(issues, "inspection_failed", "run_context");
            }
            catch (Exception)
            {
                AddEventCardHookIssue(issues, "inspection_failed", "run_context");
            }
            try
            {
                // AddRange preserves the entries read before an iterator throws.
                listeners.AddRange(ReadEventCardHookListeners(run));
            }
            catch (Exception)
            {
                AddEventCardHookIssue(issues, "inspection_failed", "run_roster");
            }
        }
        else AddEventCardHookIssue(issues, "inspection_failed", "run_context");

        return listeners;
    }

    private static HashSet<CardType> ReadEventCardRewardEggTypes(List<EventCardHookListener> listeners, Player owner)
    {
        var types = new HashSet<CardType>();
        foreach (var listener in listeners)
        {
            // The hook inspection reports unverified relics. Derive displays only
            // from stock relic instances whose ownership could be verified.
            if (listener.Target.Kind != "relic" || !listener.OwnerVerified ||
                listener.Target.ModelId == null || !ReferenceEquals(listener.Owner, owner))
                continue;
            switch (listener.Instance)
            {
                case MoltenEgg: types.Add(CardType.Attack); break;
                case ToxicEgg: types.Add(CardType.Skill); break;
                case FrozenEgg: types.Add(CardType.Power); break;
            }
        }
        return types;
    }

    private static void InspectEventCardRewardHooks(List<EventCardHookListener> listeners, Player owner,
        EventCardReward[] rewards, List<CardModel[]> populations, List<Dictionary<string, object?>> rows,
        List<Dictionary<string, object?>> issues)
    {
        var seen = new HashSet<AbstractModel>(ReferenceEqualityComparer.Instance);
        foreach (var listener in listeners)
        {
            var target = listener.Target;
            bool verified = listener.OwnerVerified && seen.Add(listener.Instance) && target.ModelId != null;
            if (!verified)
                AddEventCardHookIssue(issues, "inspection_failed", target.Kind, target.Position, target.ModelId, target.OwnerId);
            for (int group = 0; group < rewards.Length; group++)
            {
                InspectEventCardHookTarget(listener, owner, rewards[group], Effects(rows[group]), issues, verified);
            }
        }

        foreach (var reward in rewards)
        {
            if (reward.DiscardedPotion is { } potion && !seen.Contains(potion))
                AddEventCardHookIssue(issues, "inspection_failed", "potion", modelId: PublicEventHookModelId(potion));
        }

        // RewardsSet populates all groups before acquisition. A candidate acquired from
        // any other group can already be in the deck when another reward is opened.
        for (int group = 0; group < rewards.Length; group++)
        {
            var population = populations[group];
            InspectCandidates(population, group, previouslyAcquired: rewards[group].Choose > 1);
            if (rewards[group].Context == EventCardRewardContext.CustomNullRoom)
                InspectCandidates(populations.Where((_, i) => i != group).SelectMany(cards => cards).Except(population),
                    group, previouslyAcquired: true);
        }

        void InspectCandidates(IEnumerable<CardModel> cards, int group, bool previouslyAcquired)
        {
            foreach (var card in cards.OrderBy(card => card.Id?.Entry, StringComparer.Ordinal))
            {
                InspectCandidate(card, "candidate_card");
                try
                {
                    if (card.Enchantment is { } enchantment) InspectCandidate(enchantment, "candidate_enchantment");
                }
                catch (Exception)
                {
                    AddEventCardHookIssue(issues, "inspection_failed", "candidate_enchantment", modelId: PublicEventHookModelId(card),
                        ownerId: owner.NetId.ToString());
                }
            }

            void InspectCandidate(AbstractModel model, string kind)
            {
                var target = new EventCardHookTarget(kind, PublicEventHookModelId(model), owner.NetId.ToString(), null);
                if (target.ModelId == null) AddEventCardHookIssue(issues, "inspection_failed", kind, ownerId: target.OwnerId);
                InspectEventCardHookTarget(new(model, target, owner), owner, rewards[group], Effects(rows[group]), issues,
                    target.ModelId != null, previouslyAcquired);
            }
        }
    }

    // RunState.IterateHookListeners(null) adds deck cards and their enchantments, then
    // inventory and run listeners. Contains filters removed models. Calling the actual
    // iterator would also execute ModHelper's external subscriber delegates.
    private static IEnumerable<EventCardHookListener> ReadEventCardHookListeners(RunState run)
    {
        var players = run.Players.Where(player => player.IsActiveForHooks).ToArray();
        var playerIds = run.Players.Select(player => player.NetId).ToLookup(id => id);
        foreach (var player in players)
        {
            bool uniqueOwner = playerIds[player.NetId].Count() == 1 && ReferenceEquals(player.RunState, run);
            var pile = player.Deck ?? throw new InvalidOperationException("Hook owner deck is unavailable.");
            int index = 0;
            foreach (var card in pile.Cards)
            {
                int position = index++;
                if (card.HasBeenRemovedFromState) continue;
                bool verified = uniqueOwner && VerifyOwner(() => ReferenceEquals(card.Owner, player) && ReferenceEquals(card.Pile, pile));
                yield return Owned(card, "deck_card", player, position, verified);
                if (card.Enchantment is { } enchantment)
                    yield return Owned(enchantment, "enchantment", player, position,
                        verified && VerifyOwner(() => enchantment.HasCard && ReferenceEquals(enchantment.Card, card)));
            }
        }
        foreach (var player in players)
        {
            bool uniqueOwner = playerIds[player.NetId].Count() == 1 && ReferenceEquals(player.RunState, run);
            int index = 0;
            foreach (var relic in player.Relics)
            {
                int position = index++;
                if (relic.IsMelted || relic.HasBeenRemovedFromState) continue;
                yield return Owned(relic, "relic", player, position, uniqueOwner && VerifyOwner(() => ReferenceEquals(relic.Owner, player)));
            }
            index = 0;
            foreach (var potion in player.PotionSlots)
            {
                int slot = index++;
                if (potion == null || potion.HasBeenRemovedFromState) continue;
                yield return Owned(potion, "potion", player, slot, uniqueOwner && VerifyOwner(() => ReferenceEquals(potion.Owner, player)));
            }
        }
        foreach (var listener in RunTargets(run.Modifiers, "modifier")) yield return listener;
        foreach (var listener in RunTargets(run.BadgeModels, "badge")) yield return listener;
        foreach (var listener in RunTargets(run.RunModels, "run_model")) yield return listener;
        if (run.Dominion is { } dominion)
            yield return new(dominion, new("dominion", PublicEventHookModelId(dominion), null, null));

        static EventCardHookListener Owned(AbstractModel model, string kind, Player player, int position, bool verified)
            => new(model, new(kind, PublicEventHookModelId(model), verified ? player.NetId.ToString() : null, position), player, verified);

        static IEnumerable<EventCardHookListener> RunTargets(IEnumerable<AbstractModel> models, string kind)
            => models.Select((model, i) => new EventCardHookListener(model, new(kind, PublicEventHookModelId(model), null, i)));

        static bool VerifyOwner(Func<bool> verify)
        {
            // Owner/attachment getters assert mutability. Keep inspecting other targets
            // if the instance or the reference expected at this position is invalid.
            try { return verify(); }
            catch (Exception) { return false; }
        }
    }

    private static string? PublicEventHookModelId(AbstractModel model)
        => model.GetType().Assembly == typeof(AbstractModel).Assembly &&
            model.Id?.Entry is { } id && !string.IsNullOrWhiteSpace(id) ? id : null;

    private static void InspectEventCardHookTarget(EventCardHookListener listener, Player owner, EventCardReward reward,
        List<Dictionary<string, object?>> effects, List<Dictionary<string, object?>> issues, bool verified, bool previouslyAcquired = false)
    {
        var target = listener.Target;
        try
        {
            var type = listener.Instance.GetType();
            var overrides = EventCardHookOverrideCache.GetOrAdd(type, ReadEventCardHookOverrides);
            var verdicts = new Dictionary<string, string>();
            foreach (var entry in overrides)
            {
                var hook = entry.Hook;
                bool candidate = target.Kind is "candidate_card" or "candidate_enchantment";
                bool ownEntryNotification = hook.Method is nameof(AbstractModel.AfterCardChangedPiles) or nameof(AbstractModel.AfterCardChangedPilesLate);
                if (candidate && !ownEntryNotification)
                {
                    if (!previouslyAcquired || (hook.Stage != EventCardHookStage.Acquisition &&
                        hook.Method is not (nameof(AbstractModel.TryModifyCardRewardAlternatives) or nameof(AbstractModel.ShouldAllowSelectingMoreCardRewards))))
                        continue;
                }
                var (effect, verdict, reason) = verified
                    ? ClassifyEventCardHook(listener, owner, reward, entry, verdicts)
                    : (hook.Effect, "unresolved", "unidentified_target");
                if (candidate && !ownEntryNotification && previouslyAcquired && verdict == "unresolved" && verified)
                    reason = "earlier_acquisition";
                verdicts[hook.Method] = verdict;
                effects.Add(EventCardHookEffect(target, hook.Method, effect, verdict, reason));
            }
        }
        catch (Exception)
        {
            AddEventCardHookIssue(issues, "inspection_failed", target.Kind, target.Position, target.ModelId, target.OwnerId);
        }
    }

    private static (string Effect, string Verdict, string Reason) ClassifyEventCardHook(EventCardHookListener listener,
        Player owner, EventCardReward reward, EventCardHookOverride entry, Dictionary<string, string> verdicts)
    {
        var hook = entry.Hook;
        var flags = reward.Options.Flags;
        if (ReferenceEquals(listener.Instance, reward.DiscardedPotion) ||
            (hook.Stage == EventCardHookStage.RewardSet && reward.Context == EventCardRewardContext.NoRewardSet) ||
            (hook.Stage == EventCardHookStage.UpgradeRoll && flags.HasFlag(CardCreationFlags.NoUpgradeRoll)) ||
            (hook.Stage == EventCardHookStage.Offer && flags.HasFlag(CardCreationFlags.NoModifyHooks)) ||
            (hook.Stage == EventCardHookStage.Discard && reward.DiscardedPotion == null))
            return (hook.Effect, "inactive", "not_called");

        // These callbacks are called only on the models that changed the preceding result.
        bool MayHaveRun(string method) => verdicts.TryGetValue(method, out string? verdict) && verdict != "inactive";
        bool callbackNotCalled = hook.Method switch
        {
            nameof(AbstractModel.AfterModifyingCardRewardOptions) => !MayHaveRun(nameof(AbstractModel.TryModifyCardRewardOptions)) &&
                !MayHaveRun(nameof(AbstractModel.TryModifyCardRewardOptionsLate)),
            nameof(AbstractModel.AfterModifyingRewards) => !MayHaveRun(nameof(AbstractModel.TryModifyRewards)) &&
                !MayHaveRun(nameof(AbstractModel.TryModifyRewardsLate)),
            nameof(AbstractModel.AfterAddToDeckPrevented) => !MayHaveRun(nameof(AbstractModel.ShouldAddToDeck)),
            _ => false
        };
        if (callbackNotCalled) return (hook.Effect, "inactive", "not_called");

        // Stock proofs require the exact runtime type and the implementation declared by it.
        var model = listener.Instance;
        if (model.GetType() != entry.Declarer) return (hook.Effect, "unresolved", "unsupported_override");

        bool otherOwner = listener.Owner != null && !ReferenceEquals(listener.Owner, owner);
        switch (hook.Method, model)
        {
            case (nameof(AbstractModel.TryModifyRewards), AmethystAubergine or LavaRock or PrayerWheel or WhiteStar or BlackStar or WongosMysteryTicket):
                return ("candidates", "inactive", "room_null");
            case (nameof(AbstractModel.TryModifyCardRewardOptions), LastingCandy) when reward.Options.Source == CardCreationSource.Other:
                return ("candidates", "inactive", "source_other");
            case (nameof(AbstractModel.AfterCardChangedPiles), SpoilsMap or SovereignBlade) when listener.Target.Kind == "deck_card":
                return ("on_acquire", "inactive", "different_card");
            case (nameof(AbstractModel.AfterCardChangedPiles), SpoilsMap or SovereignBlade):
                return ("on_acquire", "unresolved", "candidate_notification");
            case (nameof(AbstractModel.ModifyCardRewardCreationOptions), PrismaticGem or DingyRug):
                if (flags.HasFlag(CardCreationFlags.NoCardPoolModifications)) return ("candidates", "inactive", "no_pool_modifications");
                if (!flags.HasFlag(CardCreationFlags.IsCardReward)) return ("candidates", "inactive", "not_card_reward");
                break;
            case (nameof(AbstractModel.TryModifyCardRewardOptionsLate), LavaLamp):
                return listener.Owner?.RunState.CurrentRoom is EventRoom
                    ? ("upgrade", "inactive", "non_combat_room") : ("upgrade", "unresolved", "unverified_room");
            case (nameof(AbstractModel.AfterPotionDiscarded), BeltBuckle):
                return !CombatManager.Instance.IsInProgress
                    ? ("on_discard", "inactive", "combat_not_in_progress") : ("on_discard", "unresolved", "combat_in_progress");
            case (nameof(AbstractModel.TryModifyCardRewardOptionsLate) or nameof(AbstractModel.AfterModifyingCardRewardOptions), SilkenTress):
                return ClassifyCardRewardOnly("candidates", "enchantment");
            case (nameof(AbstractModel.TryModifyCardRewardOptionsLate) or nameof(AbstractModel.AfterModifyingCardRewardOptions), SilverCrucible):
                return ClassifyCardRewardOnly("upgrade", "presentation_upgrade");
            case (nameof(AbstractModel.TryModifyCardRewardAlternatives), PaelsWing):
                return otherOwner ? ("alternatives", "inactive", "different_owner") : ("alternatives", "applies", "sacrifice");
            case (nameof(AbstractModel.TryModifyRewardsLate), Driftwood):
                return otherOwner ? ("alternatives", "inactive", "different_owner") : ("alternatives", "applies", "reroll");
            case (nameof(AbstractModel.AfterCardChangedPiles), BookOfFiveRings):
                return OwnerEffect("on_acquire", "heal_on_acquire");
            case (nameof(AbstractModel.AfterCardChangedPiles), LuckyFysh):
                return OwnerEffect("on_acquire", "gold_on_acquire");
            case (nameof(AbstractModel.AfterCardChangedPiles), BingBong):
                return OwnerEffect("on_acquire", "duplicate_on_acquire");
            case (nameof(AbstractModel.TryModifyCardRewardOptionsLate), MoltenEgg or ToxicEgg or FrozenEgg):
                return OwnerEffect("upgrade", "egg_upgrade");
            case (nameof(AbstractModel.TryModifyCardBeingAddedToDeck), MoltenEgg or ToxicEgg or FrozenEgg):
                return OwnerEffect("on_acquire", "egg_upgrade");
            case (nameof(AbstractModel.TryModifyCardRewardOptionsLate), FresnelLens or Glitter or WingCharm):
                return OwnerEffect("candidates", "enchantment");
            case (nameof(AbstractModel.TryModifyCardBeingAddedToDeck), FresnelLens):
                return OwnerEffect("on_acquire", "enchantment");
        }
        return (hook.Effect, "unresolved", "unsupported_override");

        (string, string, string) ClassifyCardRewardOnly(string effect, string reason)
            => !flags.HasFlag(CardCreationFlags.IsCardReward)
                ? (effect, "inactive", "not_card_reward") : OwnerEffect(effect, reason);

        (string, string, string) OwnerEffect(string effect, string reason)
            => otherOwner ? (effect, "inactive", "different_owner") : (effect, "unresolved", reason);
    }

    private static List<Dictionary<string, object?>> Effects(Dictionary<string, object?> row)
        => (List<Dictionary<string, object?>>)row["hook_effects"]!;

    private static Dictionary<string, object?> EventCardHookEffect(EventCardHookTarget target, string method,
        string effect, string verdict, string reason)
    {
        var row = target.ToRow();
        row["method"] = method;
        row["effect"] = effect;
        row["verdict"] = verdict;
        row["reason_code"] = reason;
        return row;
    }

    private static void AddEventCardHookIssue(List<Dictionary<string, object?>> issues, string code, string targetKind,
        int? position = null, string? modelId = null, string? ownerId = null)
    {
        var issue = new EventCardHookTarget(targetKind, modelId, ownerId, position).ToRow();
        issue["code"] = code;
        issues.Add(issue);
    }

    private static void FinishEventCardRewardHookCheck(Dictionary<string, object?> inputs,
        List<Dictionary<string, object?>> issues, Dictionary<string, string> reasons)
    {
        var groups = inputs.GetValueOrDefault("card_rewards") as List<Dictionary<string, object?>>;
        if (groups is not { Count: > 0 } && issues.Count == 0)
            AddEventCardHookIssue(issues, "inspection_failed", "card_rewards");
        bool complete = issues.Count == 0;
        inputs["hook_check"] = EventCardHookCheck(issues);

        var summaries = issues.Select(issue => $"inspection {DescribeEventCardHookTarget(issue)}: {issue["code"]}").ToList();
        if (groups != null)
        {
            foreach (var group in groups)
            {
                var blocking = Effects(group).Where(effect => !Equals(effect["verdict"], "inactive")).ToArray();
                group["hooks_clear"] = complete && blocking.Length == 0;
                if (!complete && blocking.Length == 0) summaries.Add($"group {group["group_index"]}: incomplete inspection");
                summaries.AddRange(blocking.Select(effect => $"group {group["group_index"]} {DescribeEventCardHookTarget(effect)}" +
                    $".{effect["method"]}: {effect["reason_code"]}"));
            }
        }
        if (summaries.Count == 0) return;
        string headline = complete
            ? "An active model or external subscriber can change generation, reward options or deck addition."
            : "The active hooks for generation, reward options or deck addition could not be verified.";
        reasons["card_rewards.hooks"] = $"{headline} {string.Join("; ", summaries)}";
    }

    private static Dictionary<string, object?> EventCardHookCheck(List<Dictionary<string, object?>> issues)
        => new() { ["version"] = 1, ["complete"] = issues.Count == 0, ["issues"] = issues };

    private static string DescribeEventCardHookTarget(Dictionary<string, object?> row)
    {
        string position = row["position"] is int index ? $"[{index}]" : "";
        string id = row["model_id"] is string modelId ? $" {modelId}" : "";
        string owner = row["owner_id"] is string ownerId ? $" (owner {ownerId})" : "";
        return $"{row["target_kind"]}{position}{id}{owner}";
    }

    private static void FormatEventCardRewardHooksMarkdown(StringBuilder sb, Dictionary<string, object?> inputs)
    {
        if (inputs.GetValueOrDefault("hook_check") is not Dictionary<string, object?> check) return;
        sb.AppendLine($"    - Hook check: {(check["complete"] is true ? "complete" : "incomplete")}");
        foreach (var issue in (List<Dictionary<string, object?>>)check["issues"]!)
            sb.AppendLine($"      - {DescribeEventCardHookTarget(issue)}: {issue["code"]}");
        if (inputs.TryGetValue("hooks_clear", out var clear))
        {
            sb.AppendLine($"    - Deck addition: {(clear is true ? "hooks clear" : "hooks unresolved")}");
            FormatEventCardHookEffectsMarkdown(sb, Effects(inputs));
        }
        if (inputs.GetValueOrDefault("card_rewards") is not List<Dictionary<string, object?>> groups) return;
        foreach (var group in groups)
        {
            sb.AppendLine($"    - Group {group["group_index"]}: {group["creation_source"]}, {group["reward_context"]}, " +
                $"{(group["hooks_clear"] is true ? "hooks clear" : "hooks unresolved")}");
            FormatEventCardHookEffectsMarkdown(sb, Effects(group));
        }
    }

    private static void FormatEventCardHookEffectsMarkdown(StringBuilder sb, List<Dictionary<string, object?>> effects)
    {
        foreach (var effect in effects)
            sb.AppendLine($"      - {DescribeEventCardHookTarget(effect)}.{effect["method"]}: " +
                $"{effect["effect"]}, {effect["verdict"]} ({effect["reason_code"]})");
    }
}
