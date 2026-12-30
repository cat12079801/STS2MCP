using System;
using System.Collections.Generic;
using System.Linq;
using MegaCrit.Sts2.Core.Entities.Ascension;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Odds;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    // CardPileCmd.Add and CardCmd.Transform both run these hooks on deck additions.
    private static readonly IReadOnlySet<string> EventDeckAdditionHooks = new HashSet<string>(StringComparer.Ordinal)
    {
        nameof(AbstractModel.TryModifyCardBeingAddedToDeck),
        nameof(AbstractModel.TryModifyCardBeingAddedToDeckLate),
        nameof(AbstractModel.AfterCardChangedPiles),
        nameof(AbstractModel.AfterCardChangedPilesLate)
    };

    private enum EventCardRewardContext { NoRewardSet, CustomNullRoom }

    private sealed record EventCardReward(CardCreationOptions Options, int Draw, int Choose,
        string Destination, EventCardRewardContext Context, bool UpgradeAfterGeneration = false, PotionModel? DiscardedPotion = null);

    private static void AttachEventCardRewards(Dictionary<string, object?> inputs, int index,
        EventRandomOption definition, EventModel localEvent, EventOption option, Player player,
        List<Dictionary<string, object?>> issues, Dictionary<string, string> reasons, Action<string, Exception> fail)
    {
        var rewards = ReadEventCardRewardRules(inputs, index, definition, localEvent, option, player);
        var listeners = ReadEventCardRewardHookRoster(localEvent, player, rewards, issues);
        var eggTypes = ReadEventCardRewardEggTypes(listeners, player);
        var rows = new List<Dictionary<string, object?>>();
        inputs["card_rewards"] = rows;
        var populations = new List<CardModel[]>();
        foreach (var reward in rewards)
        {
            int group = rows.Count;
            var rules = reward.Options;
            bool uniform = rules.RarityOdds == CardRarityOddsType.Uniform;
            bool rollsUpgrade = !rules.Flags.HasFlag(CardCreationFlags.NoUpgradeRoll);
            var row = new Dictionary<string, object?>
            {
                ["group_index"] = group,
                ["creation_source"] = rules.Source.ToString(),
                ["reward_context"] = reward.Context == EventCardRewardContext.CustomNullRoom ? "custom_null_room" : "no_reward_set",
                ["draw_count"] = reward.Draw,
                ["choose_count"] = reward.Choose,
                ["destination"] = reward.Destination,
                ["flags"] = rules.Flags.ToString(),
                ["rarity_odds"] = uniform ? "uniform" : "regular_encounter_base",
                ["candidates"] = null,
                ["hook_effects"] = new List<Dictionary<string, object?>>(),
                ["hooks_clear"] = false
            };
            rows.Add(row);
            CardModel[] population = [];
            string field = "candidates";
            try
            {
                // CardFactory.CreateForReward uses Except(blacklist), even for the first draw.
                population = rules.GetPossibleCards(player).Distinct()
                    .Where(card => ReadEventCardRewardField(card, "is_allowed_in_run", () => card.IsAllowedInRun(player.RunState)))
                    .Where(card => !uniform || ReadEventCardRewardField(card, "rarity", () => card.Rarity)
                        is not (CardRarity.Basic or CardRarity.Ancient)).ToArray();
                var candidates = BuildEventCardCandidates(population, player,
                    includeUpgrade: rollsUpgrade || reward.UpgradeAfterGeneration, eggTypes: eggTypes);
                row["candidates"] = candidates;
                if (candidates.Count < reward.Draw)
                    reasons[$"card_rewards[{group}].candidates"] = "The base pool cannot fill the reward.";
                if (!uniform)
                {
                    field = "rarity_thresholds";
                    float rare = CardRarityOdds.RegularRareOdds;
                    row["rarity_thresholds"] = new Dictionary<string, float>
                    {
                        ["rare_below"] = rare,
                        ["uncommon_below"] = rare + CardRarityOdds.regularUncommonOdds
                    };
                }
                if (rollsUpgrade)
                {
                    field = "upgrade_thresholds";
                    row["upgrade_thresholds"] = new Dictionary<string, decimal>
                    {
                        ["rare_at_most"] = 0m,
                        ["nonrare_at_most"] = player.RunState.CurrentActIndex *
                            AscensionHelper.GetValueIfAscension(AscensionLevel.Scarcity, 0.125m, 0.25m)
                    };
                }
            }
            catch (Exception ex)
            {
                AddEventCardHookIssue(issues, "inspection_failed", "group", group);
                string groupField = $"card_rewards[{group}].{field}";
                fail(groupField, new InvalidOperationException($"group {group}: {ex.Message}", ex));
                reasons.TryAdd("card_rewards", reasons[groupField]);
            }
            if (reward.UpgradeAfterGeneration) row["upgrade_after_generation"] = true;
            populations.Add(population);
        }

        InspectEventCardRewardHooks(listeners, player, rewards, populations, rows, issues);
        if (inputs.GetValueOrDefault("reward_batches") is int batches && batches > 1)
            reasons["card_rewards.later_batches"] = "Later batches follow a reward choice that can change the run.";
    }

    private static void CheckEventCardHooks(Player owner, Dictionary<string, string> reasons, string field,
        IReadOnlySet<string>? hooks = null, string effects = "deck addition")
    {
        try
        {
            if (HasEventCardHooks(owner, hooks ?? EventDeckAdditionHooks))
                reasons[field] = $"An active model or external subscriber can change {effects}.";
        }
        catch (Exception)
        {
            reasons[field] = $"The active hooks for {effects} could not be verified.";
        }
    }

    // Inspect stock listener types only. RunState.IterateHookListeners also invokes
    // ModHelper's subscriber delegates, which must not run during observation.
    private static bool HasEventCardHooks(Player owner, IReadOnlySet<string> hooks)
    {
        if (CountModHookSubscribers("_runHookSubscribers") > 0) return true;
        var run = (RunState)owner.RunState;
        IEnumerable<AbstractModel> models = run.Modifiers.Cast<AbstractModel>().Concat(run.RunModels).Concat(run.BadgeModels);
        if (run.Dominion is { } dominion) models = models.Append(dominion);
        foreach (var player in run.Players.Where(player => player.IsActiveForHooks))
        {
            var deck = player.Deck?.Cards ?? throw new InvalidOperationException("Hook owner deck is unavailable.");
            models = models.Concat(deck).Concat(deck.Select(card => card.Enchantment).OfType<AbstractModel>())
                .Concat(player.Relics.Where(relic => !relic.IsMelted)).Concat(player.Potions);
        }
        return models.Any(model => model.GetType().GetMethods().Any(method => hooks.Contains(method.Name) &&
            method.DeclaringType != typeof(AbstractModel) && method.GetBaseDefinition().DeclaringType == typeof(AbstractModel)));
    }

    private static EventCardReward[] ReadEventCardRewardRules(Dictionary<string, object?> inputs, int index,
        EventRandomOption definition, EventModel localEvent, EventOption option, Player player)
    {
        CardPoolModel[] character = [player.Character.CardPool];
        const CardCreationFlags fixedPool = CardCreationFlags.NoRarityModification | CardCreationFlags.NoCardPoolModifications;
        const CardCreationFlags cardReward = CardCreationFlags.IsCardReward;
        const EventCardRewardContext direct = EventCardRewardContext.NoRewardSet;
        const EventCardRewardContext custom = EventCardRewardContext.CustomNullRoom;
        return definition.Source switch
        {
            "InfestedAutomaton.Study" =>
                [new(CardCreationOptions.ForNonCombatWithDefaultOdds(character,
                    card => ReadEventCardRewardField(card, "type", () => card.Type) == CardType.Power), 1, 1, "deck", direct)],
            "InfestedAutomaton.TouchCore" =>
                [new(CardCreationOptions.ForNonCombatWithDefaultOdds(character,
                    card => ReadEventCardRewardField(card, "cost", () => HasZeroCanonicalCost(card)))
                    .WithFlags(CardCreationFlags.NoCardPoolModifications), 1, 1, "deck", direct)],
            "WaterfallOfObviousSecrets.Negotiate" =>
                [new(new CardCreationOptions(character, CardCreationSource.Other, CardRarityOddsType.Uniform,
                    card => ReadEventCardRewardField(card, "rarity", () => card.Rarity) == CardRarity.Rare)
                    .WithFlags(CardCreationFlags.NoUpgradeRoll), 1, 1, "deck", direct)],
            "BrainLeech.ShareKnowledge" =>
                [new(CardCreationOptions.ForNonCombatWithDefaultOdds(character),
                    ReadEventRewardCount(localEvent, "FromCardChoiceCount"), 1, "grid", direct)],
            "BrainLeech.Rip" => ReadBrainLeechRip(inputs, localEvent),
            "RoomFullOfCheese.Gorge" =>
                [new(CardCreationOptions.ForNonCombatWithUniformOdds(character,
                    card => ReadEventCardRewardField(card, "rarity", () => card.Rarity) == CardRarity.Common)
                    .WithFlags(CardCreationFlags.NoRarityModification), 8, 2, "grid", direct)],
            "EndlessConveyor.FriedEel" =>
                [new(CardCreationOptions.ForNonCombatWithDefaultOdds([ModelDb.CardPool<ColorlessCardPool>()]), 1, 1, "deck", direct)],
            "ColorfulPhilosophers.OfferRewards" => ReadPhilosopherRewards(definition.Key, localEvent),
            "TheFutureOfPotions.Trade" => ReadPotionTrade(inputs, index, option, player),
            _ => throw new InvalidOperationException("Card reward rule is unavailable.")
        };

        EventCardReward[] ReadBrainLeechRip(Dictionary<string, object?> state, EventModel model)
        {
            state["reward_batches"] = ReadEventRewardCount(model, "RewardCount");
            return [new(CardCreationOptions.ForNonCombatWithDefaultOdds([ModelDb.CardPool<ColorlessCardPool>()])
                .WithFlags(fixedPool | cardReward), 3, 1, "reward", custom)];
        }

        EventCardReward[] ReadPhilosopherRewards(string key, EventModel model)
        {
            var pool = player.UnlockState.CharacterCardPools.Single(candidate =>
                candidate != player.Character.CardPool && key == "INITIAL.options." + candidate.EnergyColorName.ToUpperInvariant());
            int count = ReadEventRewardCount(model, "Cards");
            return new[] { CardRarity.Common, CardRarity.Uncommon, CardRarity.Rare }.Select(rarity =>
                new EventCardReward(new CardCreationOptions([pool], CardCreationSource.Other, CardRarityOddsType.Uniform,
                    card => ReadEventCardRewardField(card, "rarity", () => card.Rarity) == rarity)
                    .WithFlags(fixedPool | cardReward), count, 1, "reward", custom)).ToArray();
        }

        EventCardReward[] ReadPotionTrade(Dictionary<string, object?> state, int optionIndex, EventOption shown, Player owner)
        {
            var potion = owner.Potions.Take(3).ElementAt(optionIndex);
            if (!Equals(shown.Description.Variables.GetValueOrDefault("Potion"), potion.Title.GetFormattedText()))
                throw new InvalidOperationException("Shown potion does not match the local potion slot.");
            var type = new[] { CardType.Attack, CardType.Skill, CardType.Power }.Single(candidate =>
                Equals(shown.Description.Variables.GetValueOrDefault("Type"), candidate.ToLocString().GetFormattedText()));
            var rarity = potion.Rarity switch
            {
                PotionRarity.Rare or PotionRarity.Event => CardRarity.Rare,
                PotionRarity.Uncommon => CardRarity.Uncommon,
                PotionRarity.Common or PotionRarity.Token => CardRarity.Common,
                _ => throw new InvalidOperationException("The potion rarity is unavailable for trade.")
            };
            if (!Equals(shown.Description.Variables.GetValueOrDefault("Rarity"), rarity.ToLocString().GetFormattedText()))
                throw new InvalidOperationException("Shown card rarity does not match the potion trade.");
            state["trade_potion_id"] = potion.Id.Entry;
            state["trade_card_type"] = type.ToString();
            state["trade_card_rarity"] = rarity.ToString();
            return [new(CardCreationOptions.ForNonCombatWithUniformOdds(character, card =>
                ReadEventCardRewardField(card, "rarity", () => card.Rarity) == rarity &&
                ReadEventCardRewardField(card, "type", () => card.Type) == type).WithFlags(fixedPool | cardReward), 3, 1, "reward", custom,
                UpgradeAfterGeneration: true, DiscardedPotion: potion)];
        }
    }

    private static T ReadEventCardRewardField<T>(CardModel card, string field, Func<T> read)
    {
        try { return read(); }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"candidate {card?.Id?.Entry ?? "<unavailable ID>"}.{field}: {ex.Message}", ex);
        }
    }

    private static int ReadEventRewardCount(EventModel model, string key)
    {
        int count = ReadInitializedEventVars(model)[key].IntValue;
        return count > 0 ? count : throw new InvalidOperationException($"{key} is not positive.");
    }

    // CardModel.EnergyCost is lazy. Apply TouchCore's predicate on a detached copy.
    private static bool HasZeroCanonicalCost(CardModel canonical)
    {
        var card = (CardModel)ShallowCloneMethod.Invoke(canonical, null)!;
        return card.EnergyCost is { Canonical: 0, CostsX: false };
    }
}
