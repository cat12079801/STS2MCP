using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.CardRewardAlternatives;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private sealed class UnknownRewardHook : RelicModel
    {
        public override ModelId Id => new("PRISMATIC_GEM");
        public override CardCreationOptions ModifyCardRewardCreationOptions(Player player, CardCreationOptions options)
            => throw EventCardRewardHookProbe.Executed();
        public override CardCreationOptions ModifyCardRewardCreationOptionsLate(Player player, CardCreationOptions options)
            => throw EventCardRewardHookProbe.Executed();
    }

    private sealed class HiddenRewardHook : RelicModel
    {
        public new bool TryModifyRewards(Player player, List<Reward> rewards, AbstractRoom? room)
            => throw EventCardRewardHookProbe.Executed();
        public bool TryModifyCardRewardOptions(Player player, IReadOnlyList<CardCreationResult> cards, CardCreationOptions options)
            => throw EventCardRewardHookProbe.Executed();
    }

    private sealed class ReflectionFailureRelic : RelicModel
    {
        public override CardCreationOptions ModifyCardRewardCreationOptions(Player player, CardCreationOptions options)
            => throw EventCardRewardHookProbe.Executed();
        public CardCreationOptions ModifyCardRewardCreationOptions<T>(Player player, CardCreationOptions options)
            => throw EventCardRewardHookProbe.Executed();
    }

    private sealed class HookBadge : AbstractModel
    {
        public override bool ShouldAddToDeck(CardModel card) => throw EventCardRewardHookProbe.Executed();
    }

    private sealed class HookRunModel : AbstractModel
    {
        public override bool ShouldAllowSelectingMoreCardRewards(Player player, CardReward reward)
            => throw EventCardRewardHookProbe.Executed();
    }

    private sealed class HookModifier : AbstractModel
    {
        public override decimal ModifyCardRewardUpgradeOdds(Player player, CardModel card, decimal odds)
            => throw EventCardRewardHookProbe.Executed();
    }

    private sealed class HookEnchantment() : EnchantmentModel("HOOK_ENCHANTMENT")
    {
        public override Task AfterCardChangedPilesLate(CardModel card, PileType oldPile, AbstractModel? clonedBy)
            => throw EventCardRewardHookProbe.Executed();
    }

    private sealed class HookPotion(string id, PotionRarity rarity) : PotionModel(id, rarity)
    {
        public override Task AfterPotionDiscarded(PotionModel potion) => throw EventCardRewardHookProbe.Executed();
    }

    private sealed class EarlierCandidate() : CardModel("EARLIER_CANDIDATE", CardType.Attack)
    {
        public override bool ShouldAddToDeck(CardModel card) => throw EventCardRewardHookProbe.Executed();
        public override bool TryModifyCardRewardAlternatives(Player player, CardReward reward, List<CardRewardAlternative> alternatives)
            => throw EventCardRewardHookProbe.Executed();
        public override Task AfterCardChangedPilesLate(CardModel card, PileType oldPile, AbstractModel? clonedBy)
            => throw EventCardRewardHookProbe.Executed();
    }

    private sealed class FailingRelicList(RelicModel first) : IReadOnlyList<RelicModel>
    {
        public int Count => 2;
        public RelicModel this[int index] => index == 0 ? first : throw new InvalidOperationException("Missing relic.");
        public IEnumerator<RelicModel> GetEnumerator()
        {
            yield return first;
            throw new InvalidOperationException("Interrupted relic enumeration.");
        }
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed record RewardRoute(string Key, string Source, string Destination, CardCreationFlags Flags,
        int Draw = 1, int Choose = 1, int Groups = 1, bool Uniform = false);

    private static void CheckEventCardRewardHooks()
    {
        const CardCreationFlags n = CardCreationFlags.NoUpgradeRoll, p = CardCreationFlags.NoCardPoolModifications,
            r = CardCreationFlags.NoRarityModification, c = CardCreationFlags.IsCardReward;
        var study = new RewardRoute("INITIAL.options.STUDY", "InfestedAutomaton.Study", "deck", n);
        var core = new RewardRoute("INITIAL.options.TOUCH_CORE", "InfestedAutomaton.TouchCore", "deck", n | p);
        var share = new RewardRoute("INITIAL.options.SHARE_KNOWLEDGE", "BrainLeech.ShareKnowledge", "grid", n, Draw: 5);
        var rip = new RewardRoute("INITIAL.options.RIP", "BrainLeech.Rip", "reward", n | p | r | c, Draw: 3);
        var gorge = new RewardRoute("INITIAL.options.GORGE", "RoomFullOfCheese.Gorge", "grid", n | r, Draw: 8, Choose: 2, Uniform: true);
        var negotiate = new RewardRoute("ENTER.options.NEGOTIATE", "WaterfallOfObviousSecrets.Negotiate", "deck", n, Uniform: true);
        var trade = new RewardRoute("INITIAL.options.POTION", "TheFutureOfPotions.Trade", "reward", n | p | r | c, Draw: 3, Uniform: true);
        var eel = new RewardRoute("ALL.options.FRIED_EEL", "EndlessConveyor.FriedEel", "deck", n);
        var colors = new[] { "NECROBINDER", "IRONCLAD", "REGENT", "FOOL", "SILENT", "DEFECT" };
        var philosophers = colors.Select(color => new RewardRoute("INITIAL.options." + color, "ColorfulPhilosophers.OfferRewards",
            "reward", p | r | c, Draw: 3, Groups: 3, Uniform: true)).ToArray();
        var benefitFree = new RelicModel[] { new AmethystAubergine(), new LavaRock(), new PrayerWheel(), new WhiteStar(),
            new BlackStar(), new LastingCandy(), new WongosMysteryTicket() };

        var run = new RunState { CurrentActIndex = 1 };
        var map = new SpoilsMap();
        var sword = new SovereignBlade();
        var deckCard = new CardModel("DECK_CARD", CardType.Attack);
        var player = new Player(new CardPile([map, sword, deckCard])) { RunState = run };
        var other = new Player(new CardPile([])) { RunState = run, NetId = 2 };
        run.Players = [player];
        foreach (var card in player.Deck!.Cards)
        {
            card.Owner = player;
            card.Pile = player.Deck;
        }

        var rarities = new[] { CardRarity.Common, CardRarity.Uncommon, CardRarity.Rare };
        var cards = (from rarity in rarities
            from type in new[] { CardType.Attack, CardType.Skill, CardType.Power }
            from i in Enumerable.Range(0, 3)
            select new CardModel($"{rarity}_{type}_{i}", type)
            {
                BaseRarity = rarity, CanonicalCost = i, FinalDisplayDiffers = true, StarCost = "X"
            }).ToArray();
        var pools = colors.Select(color => new CardPoolModel { Cards = cards, EnergyColorName = color.ToLowerInvariant() }).ToArray();
        player.Character.CardPool = pools[1];
        player.UnlockState.CharacterCardPools = pools;
        player.PotionSlots = [new("COMMON_POTION", PotionRarity.Common) { Owner = player }, null,
            new("UNCOMMON_POTION", PotionRarity.Uncommon) { Owner = player }, new("RARE_POTION", PotionRarity.Event) { Owner = player }];

        var ui = new NEventRoom();
        NEventRoom.Instance = ui;
        EventModel local = null!;
        EventRoom room = null!;

        void Show<T>(T canonical, T mutable, params RewardRoute[] routes) where T : EventModel
            => ShowKeys(canonical, mutable, routes.Select(route => route.Key).ToArray());

        void ShowKeys(EventModel canonical, EventModel mutable, params string[] keys)
        {
            local = mutable;
            local.CanonicalInstance = canonical;
            local.Owner = player;
            local.Description = new LocString("shown page");
            local.SetDynamicVars(new() { ["FromCardChoiceCount"] = new(5), ["RewardCount"] = new(1), ["Cards"] = new(3) });
            local.CurrentOptions = keys.Select(key => new EventOption(new("option"), new("description"))
            {
                TextKey = canonical.Id.Entry + ".pages." + key
            }).ToArray();
            if (local is TheFutureOfPotions)
            {
                for (int i = 0; i < local.CurrentOptions.Count; i++)
                {
                    var description = local.CurrentOptions[i].Description;
                    description.Add("Potion", player.Potions.ElementAt(i).Id.Entry);
                    description.Add("Type", new[] { "Attack", "Skill", "Power" }[i]);
                    description.Add("Rarity", rarities[i].ToString());
                }
            }
            room = new(canonical, local);
            run.CurrentRoom = room;
            ui.Buttons = local.CurrentOptions.Select(option => new NEventOptionButton(option) { Event = local }).ToArray();
        }

        (JsonElement Options, string Markdown) Read()
        {
            BeginStateWarnings();
            var playerState = new Dictionary<string, object?>();
            AddDeckState(playerState, player, false);
            var state = BuildEventState(room, run, player, playerState);
            EndStateWarnings(state);
            var markdown = new StringBuilder();
            FormatEventMarkdown(markdown, state);
            return (JsonSerializer.SerializeToElement(state["options"], WireOptions), markdown.ToString());
        }

        void Hold(params RelicModel[] relics)
        {
            foreach (var relic in relics) relic.Owner = player;
            player.Relics = relics;
        }

        void CheckPage(params RewardRoute[] routes)
        {
            Hold();
            var baseline = Read().Options;
            foreach (var relic in benefitFree)
            {
                Hold(relic);
                var (options, markdown) = Read();
                for (int i = 0; i < routes.Length; i++)
                {
                    var route = routes[i];
                    var input = Input(options, i);
                    var check = input.GetProperty("hook_check");
                    var groups = Groups(input);
                    string label = $"{route.Key}/{relic.Id.Entry}";
                    Check(check.GetProperty("version").GetInt32() == 1 && Complete(input) &&
                        check.GetProperty("issues").GetArrayLength() == 0 && Known(input) &&
                        input.GetProperty("source").GetString() == route.Source && groups.GetArrayLength() == route.Groups &&
                        !HasReason(input, "card_rewards.hooks"), $"{label}: a verified row with the public group count");
                    for (int group = 0; group < route.Groups; group++)
                    {
                        var row = groups[group];
                        Check(row.GetProperty("group_index").GetInt32() == group && Clear(row) &&
                            Is(row, "creation_source", "Other") && Is(row, "destination", route.Destination) &&
                            Is(row, "reward_context", route.Destination == "reward" ? "custom_null_room" : "no_reward_set") &&
                            Is(row, "rarity_odds", route.Uniform ? "uniform" : "regular_encounter_base") &&
                            Enum.Parse<CardCreationFlags>(row.GetProperty("flags").GetString()!) == route.Flags &&
                            row.GetProperty("draw_count").GetInt32() == route.Draw &&
                            row.GetProperty("choose_count").GetInt32() == route.Choose, $"{label}: group {group} route and flags");
                        var plain = Groups(Input(baseline, i))[group];
                        Check(row.EnumerateObject().Where(field => field.Name != "hook_effects")
                            .All(field => field.Value.GetRawText() == plain.GetProperty(field.Name).GetRawText()),
                            $"{label}: base pool and all other public inputs stay identical");
                        var effects = EffectsFor(row, relic.Id.Entry);
                        Check(effects.Length >= 1 && effects.All(effect => Is(effect, "target_kind", "relic") &&
                            Is(effect, "owner_id", "1") && effect.GetProperty("position").GetInt32() == 0 && Is(effect, "verdict", "inactive")) &&
                            Is(effects[0], "reason_code", relic is LastingCandy ? "source_other" :
                                route.Destination == "reward" ? "room_null" : "not_called"), $"{label}: documented proof and identity");
                        Check(EffectsFor(row, map.Id.Entry).Concat(EffectsFor(row, sword.Id.Entry)).Count(effect =>
                            Is(effect, "target_kind", "deck_card") && Is(effect, "reason_code", "different_card")) == 2,
                            $"{label}: attached roster includes existing map and blade independently");
                        if (route.Groups == 3)
                            Check(row.TryGetProperty("upgrade_thresholds", out _) &&
                                row.GetProperty("candidates").EnumerateArray().All(card => Is(card, "rarity", rarities[group].ToString())),
                                $"{label}: rarity order and natural upgrade threshold");
                    }
                    Check(markdown.Contains("Group 0: Other", StringComparison.Ordinal) && markdown.Contains(relic.Id.Entry, StringComparison.Ordinal),
                        $"{label}: Markdown exposes the group proof");
                }
            }
            CheckEggDisplays(baseline, routes);
            Hold();
        }

        void CheckEggDisplays(JsonElement baseline, RewardRoute[] routes)
        {
            var eggs = new RelicModel[] { new ToxicEgg(), new FrozenEgg() };
            Hold(eggs);
            var before = cards.ToDictionary(card => card.Id.Entry, card => card.Upgrades[0]);
            var upgrades = new Dictionary<string, int>();
            var withEggs = Read().Options;
            for (int i = 0; i < routes.Length; i++)
            {
                var route = routes[i];
                var input = Input(withEggs, i);
                var groups = Groups(input);
                var plainGroups = Groups(Input(baseline, i));
                bool rollsUpgrade = !route.Flags.HasFlag(CardCreationFlags.NoUpgradeRoll);
                bool usuallyUpgrades = rollsUpgrade || route == trade;
                Check(Complete(input) && !Known(input) && input.GetProperty("hook_check").GetProperty("version").GetInt32() == 1,
                    $"{route.Key}: known egg instances leave the two effects unresolved");
                for (int group = 0; group < groups.GetArrayLength(); group++)
                {
                    var row = groups[group];
                    var plain = plainGroups[group];
                    bool hasThresholds = row.TryGetProperty("upgrade_thresholds", out var thresholds);
                    Check(hasThresholds == rollsUpgrade && (!hasThresholds ||
                        thresholds.GetRawText() == plain.GetProperty("upgrade_thresholds").GetRawText()), $"{route.Key}: upgrade odds stay the same");
                    Check(!Clear(row) && eggs.All(egg =>
                        EffectsFor(row, egg.Id.Entry).Length == 2 &&
                        HasEffect(row, egg.Id.Entry, "upgrade", "unresolved", "egg_upgrade") &&
                        HasEffect(row, egg.Id.Entry, "on_acquire", "unresolved", "egg_upgrade")),
                        $"{route.Key}: both unresolved egg effects remain for both types");
                    var candidates = row.GetProperty("candidates");
                    var plainCandidates = plain.GetProperty("candidates");
                    Check(candidates.GetArrayLength() == plainCandidates.GetArrayLength(), $"{route.Key}: the population is preserved");
                    for (int j = 0; j < candidates.GetArrayLength(); j++)
                    {
                        var candidate = candidates[j];
                        var original = plainCandidates[j];
                        bool expectedUpgrade = usuallyUpgrades || candidate.GetProperty("type").GetString() is "Skill" or "Power";
                        bool hasUpgrade = candidate.TryGetProperty("upgrade_after", out var after);
                        Check(candidate.EnumerateObject().Where(field => field.Name != "upgrade_after")
                            .All(field => field.Value.GetRawText() == original.GetProperty(field.Name).GetRawText()) &&
                            original.TryGetProperty("upgrade_after", out _) == usuallyUpgrades && hasUpgrade == expectedUpgrade,
                            $"{route.Key}: preserve the original form and add the eligible one-step display");
                        if (!hasUpgrade) continue;
                        var id = candidate.GetProperty("id").GetString()!;
                        upgrades[id] = upgrades.GetValueOrDefault(id) + 1;
                        Check(after.GetProperty("upgrade_level").GetInt32() == 1 && after.GetProperty("max_upgrade_level").GetInt32() == 1 &&
                            !after.GetProperty("is_upgradable").GetBoolean() && Is(after, "name", id) && Is(after, "cost", "1") &&
                            after.GetProperty("keywords").ValueKind == JsonValueKind.Array &&
                            (id.StartsWith("COLORLESS_", StringComparison.Ordinal) ? Is(after, "description", "Next level 1") :
                                Is(after, "star_cost", "X") && Is(after, "description", "Next level 1 (final)")),
                            $"{route.Key}/{id}: the finalized display and upgrade state are published");
                    }
                }
            }
            Check(cards.All(card => card.Upgrades[0] - before[card.Id.Entry] == upgrades.GetValueOrDefault(card.Id.Entry) &&
                card.CurrentUpgradeLevel == 0 && card.Owner == null), "each form is calculated once on a copy, including overlapping routes");
            Check(Read().Options.GetRawText() == withEggs.GetRawText(), "re-reading the same egg input gives identical output");
            Hold(new ToxicEgg { IsMelted = true }, new FrozenEgg { HasBeenRemovedFromState = true });
            Check(Read().Options.GetRawText() == baseline.GetRawText(), "melted and removed eggs leave the no-egg result");
        }

        Show(new BrainLeech(), new BrainLeech(), share, rip);
        CheckPage(share, rip);
        Show(new InfestedAutomaton(), new InfestedAutomaton(), study, core);
        CheckPage(study, core);
        Show(new RoomFullOfCheese(), new RoomFullOfCheese(), gorge);
        CheckPage(gorge);
        Show(new WaterfallOfObviousSecrets(), new WaterfallOfObviousSecrets(), negotiate);
        CheckPage(negotiate);
        Show(new TheFutureOfPotions(), new TheFutureOfPotions(), trade, trade, trade);
        CheckPage(trade, trade, trade);
        Check(Groups(Input(Read().Options, 2))[0].GetProperty("upgrade_after_generation").GetBoolean(), "Trade upgrades after generation");
        Show(new ColorfulPhilosophers(), new ColorfulPhilosophers(), philosophers[0], philosophers[2], philosophers[3]);
        CheckPage(philosophers[0], philosophers[2], philosophers[3]);
        player.Character.CardPool = pools[2];
        Show(new ColorfulPhilosophers(), new ColorfulPhilosophers(), philosophers[1], philosophers[4], philosophers[5]);
        CheckPage(philosophers[1], philosophers[4], philosophers[5]);
        player.Character.CardPool = pools[1];
        ShowKeys(new EndlessConveyor(), new EndlessConveyor(), eel.Key, "INITIAL.options.OBSERVE_CHEF");
        CheckPage(eel);
        ShowKeys(new EndlessConveyor(), new EndlessConveyor(), eel.Key, "GRAB_SOMETHING_OFF_THE_BELT.options.LEAVE");
        CheckPage(eel);

        Show(new BrainLeech(), new BrainLeech(), share, rip);
        var originalCharacterPool = player.Character.CardPool;
        var cappedAttack = new CardModel("CAPPED_ATTACK", CardType.Attack) { UpgradeLevel = 1 };
        var nonUpgradeableAttack = new CardModel("NO_UPGRADE_ATTACK", CardType.Attack) { MaxUpgradeLevel = 0 };
        var multilevelSkill = new CardModel("MULTILEVEL_SKILL", CardType.Skill) { UpgradeLevel = 1, MaxUpgradeLevel = 3 };
        player.Character.CardPool = new CardPoolModel { Cards = [.. cards, cappedAttack, nonUpgradeableAttack, multilevelSkill] };
        Hold(new MoltenEgg(), new ToxicEgg());
        var eligible = Groups(Input(Read().Options))[0].GetProperty("candidates").EnumerateArray()
            .ToDictionary(row => row.GetProperty("id").GetString()!);
        Check(eligible["Common_Attack_0"].TryGetProperty("upgrade_after", out _) &&
            !eligible["Common_Power_0"].TryGetProperty("upgrade_after", out _) &&
            !eligible[cappedAttack.Id.Entry].TryGetProperty("upgrade_after", out _) &&
            !eligible[nonUpgradeableAttack.Id.Entry].TryGetProperty("upgrade_after", out _) &&
            cappedAttack.Upgrades[0] == 0 && nonUpgradeableAttack.Upgrades[0] == 0 &&
            eligible[multilevelSkill.Id.Entry].GetProperty("upgrade_after").GetProperty("upgrade_level").GetInt32() == 2 &&
            multilevelSkill.Upgrades[0] == 1 && multilevelSkill.CurrentUpgradeLevel == 1,
            "Molten Egg recognizes attacks and a matching card below its cap gains exactly one stage");
        player.Character.CardPool = originalCharacterPool;

        player.Relics = [new MoltenEgg()];
        var eggOwnerMissing = Input(Read().Options);
        Check(!Complete(eggOwnerMissing) && !Known(eggOwnerMissing) && HasIssue(eggOwnerMissing, "inspection_failed", "relic") &&
            EffectsFor(Groups(eggOwnerMissing)[0], "MOLTEN_EGG").Count(effect =>
                Is(effect, "verdict", "unresolved") && Is(effect, "reason_code", "unidentified_target")) == 2 &&
            Groups(eggOwnerMissing)[0].GetProperty("candidates").EnumerateArray().All(card => !card.TryGetProperty("upgrade_after", out _)),
            "an egg with an unverifiable owner leaves an explicit inspection failure");
        Hold();
        run.Players = [player, other];
        other.Relics = [new MoltenEgg { Owner = other }];
        var foreignEgg = Input(Read().Options);
        Check(Known(foreignEgg) && HasEffect(Groups(foreignEgg)[0], "MOLTEN_EGG", "upgrade", "inactive", "different_owner") &&
            Groups(foreignEgg)[0].GetProperty("candidates").EnumerateArray().All(card => !card.TryGetProperty("upgrade_after", out _)),
            "another player's verified egg does not apply to this owner");
        run.Players = [player];

        Hold(new PaelsWing(), new Driftwood(), new SilkenTress(), new SilverCrucible(), new PrismaticGem(), new DingyRug(), new LavaLamp());
        var routeSpecific = Read().Options;
        JsonElement shareGroup = Groups(Input(routeSpecific))[0], ripGroup = Groups(Input(routeSpecific, 1))[0];
        Check(Known(Input(routeSpecific)) && !Known(Input(routeSpecific, 1)) && Complete(Input(routeSpecific, 1)) &&
            Is(EffectsFor(shareGroup, "PAELS_WING")[0], "reason_code", "not_called") &&
            Is(EffectsFor(shareGroup, "SILKEN_TRESS")[0], "reason_code", "not_card_reward") &&
            Is(EffectsFor(shareGroup, "PRISMATIC_GEM")[0], "reason_code", "not_card_reward") &&
            Is(EffectsFor(shareGroup, "LAVA_LAMP")[0], "reason_code", "non_combat_room") &&
            HasEffect(ripGroup, "PAELS_WING", "alternatives", "applies", "sacrifice") &&
            HasEffect(ripGroup, "DRIFTWOOD", "alternatives", "applies", "reroll") &&
            HasEffect(ripGroup, "SILKEN_TRESS", "candidates", "unresolved", "enchantment") &&
            HasEffect(ripGroup, "SILVER_CRUCIBLE", "upgrade", "unresolved", "presentation_upgrade") &&
            HasEffect(ripGroup, "DINGY_RUG", "candidates", "inactive", "no_pool_modifications"),
            "the same listeners can clear the grid but affect the reward set");

        Hold(new LastingCandy(), new WhiteStar(), new BookOfFiveRings(), new LuckyFysh(), new FrozenEgg(),
            new MoltenEgg(), new ToxicEgg(), new FresnelLens(), new Glitter(), new WingCharm());
        var mixed = Read().Options;
        Hold(player.Relics.Reverse().ToArray());
        var reversed = Read().Options;
        foreach (var options in new[] { mixed, reversed })
        {
            var input = Input(options, 1);
            var group = Groups(input)[0];
            Check(Complete(input) && !Clear(group) && !Known(input) && HasReason(input, "card_rewards.hooks") &&
                HasEffect(group, "LASTING_CANDY", "candidates", "inactive", "source_other") &&
                HasEffect(group, "BOOK_OF_FIVE_RINGS", "on_acquire", "unresolved", "heal_on_acquire") &&
                HasEffect(group, "LUCKY_FYSH", "on_acquire", "unresolved", "gold_on_acquire") &&
                new[] { nameof(FrozenEgg), "MOLTEN_EGG", "TOXIC_EGG" }.All(id =>
                    HasEffect(group, id, "upgrade", "unresolved", "egg_upgrade") && HasEffect(group, id, "on_acquire", "unresolved", "egg_upgrade")) &&
                HasEffect(group, "FRESNEL_LENS", "on_acquire", "unresolved", "enchantment") &&
                HasEffect(group, "GLITTER", "candidates", "unresolved", "enchantment") &&
                HasEffect(group, "WING_CHARM", "candidates", "unresolved", "enchantment"), "mixed effects are retained in either roster order");
        }

        Hold(new LastingCandy(), new LastingCandy());
        var duplicate = EffectsFor(Groups(Input(Read().Options, 1))[0], "LASTING_CANDY");
        Check(duplicate.Select(effect => effect.GetProperty("position").GetInt32()).SequenceEqual(new[] { 0, 1 }),
            "two physical copies carry different public positions");
        Hold(new PaelsWing { IsMelted = true }, new PaelsWing { HasBeenRemovedFromState = true }, new HiddenRewardHook());
        Check(Known(Input(Read().Options, 1)), "melted, removed, hidden and incorrectly typed overloads cannot affect the result");

        Hold(new UnknownRewardHook());
        var unknown = Input(Read().Options, 1);
        Check(Complete(unknown) && !Known(unknown) &&
            EffectsFor(Groups(unknown)[0], "PRISMATIC_GEM").Select(effect => effect.GetProperty("method").GetString()).SequenceEqual(
                new[] { nameof(AbstractModel.ModifyCardRewardCreationOptions), nameof(AbstractModel.ModifyCardRewardCreationOptionsLate) }) &&
            EffectsFor(Groups(unknown)[0], "PRISMATIC_GEM").All(effect => Is(effect, "reason_code", "unsupported_override")),
            "P does not suppress unknown normal and Late overrides with a known ID");

        var externalAssembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("ExternalEventRewardContract"), AssemblyBuilderAccess.Run);
        var externalType = externalAssembly.DefineDynamicModule("ExternalHooks").DefineType("UnknownRelic",
            TypeAttributes.Public | TypeAttributes.Sealed, typeof(RelicModel)).CreateType()!;
        Hold((RelicModel)Activator.CreateInstance(externalType)!);
        var unrecognized = Input(Read().Options, 1);
        Check(!Complete(unrecognized) && !Known(unrecognized) &&
            unrecognized.GetProperty("hook_check").GetProperty("issues").EnumerateArray().Any(issue =>
                Is(issue, "target_kind", "relic") && issue.GetProperty("model_id").ValueKind == JsonValueKind.Null),
            "an unrecognized runtime type cannot be identified from its purported public ID");

        Hold(new LastingCandy());
        run.Players = [player, other];
        other.Relics = [new PaelsWing { Owner = other }, new UnknownRewardHook { Owner = other }];
        var foreignOwner = Input(Read().Options, 1);
        Check(HasEffect(Groups(foreignOwner)[0], "PAELS_WING", "alternatives", "inactive", "different_owner") &&
            EffectsFor(Groups(foreignOwner)[0], "PRISMATIC_GEM").All(effect => Is(effect, "owner_id", "2") && Is(effect, "verdict", "unresolved")) &&
            !Known(foreignOwner), "a known owner guard cannot prove an unknown override belonging to another player inactive");
        other.IsActiveForHooks = false;
        Check(Known(Input(Read().Options, 1)), "inactive players are outside the run roster");
        other.IsActiveForHooks = true;
        other.Relics = [new PaelsWing()];
        var missingOwner = Input(Read().Options, 1);
        Check(!Complete(missingOwner) && !Known(missingOwner) && HasIssue(missingOwner, "inspection_failed", "relic") &&
            HasEffect(Groups(missingOwner)[0], "PAELS_WING", "alternatives", "unresolved", "unidentified_target"),
            "missing owner cannot clear the row");
        run.Players = [player];

        var retainedPotion = new HookPotion("RETAINED_POTION", PotionRarity.Uncommon) { Owner = player };
        var offeredPotion = new HookPotion("TRADED_POTION", PotionRarity.Common) { Owner = player };
        var originalSlots = player.PotionSlots;
        player.PotionSlots = [null, offeredPotion, null, retainedPotion];
        Hold(new BeltBuckle());
        Check(Known(Input(Read().Options, 1)), "a potion discard hook is not called for Rip");
        Show(new TheFutureOfPotions(), new TheFutureOfPotions(), trade, trade);
        var traded = Input(Read().Options);
        var tradedGroup = Groups(traded)[0];
        Check(!Known(traded) &&
            HasEffect(tradedGroup, "BELT_BUCKLE", "on_discard", "inactive", "combat_not_in_progress") &&
            HasEffect(tradedGroup, "TRADED_POTION", "on_discard", "inactive", "not_called") &&
            EffectsFor(tradedGroup, "RETAINED_POTION").Single().GetProperty("position").GetInt32() == 3 &&
            HasEffect(tradedGroup, "RETAINED_POTION", "on_discard", "unresolved", "unsupported_override"),
            "Trade discards the selected potion before notifying the remaining potion slots");
        offeredPotion.HasBeenRemovedFromState = true;
        Check(HasIssue(Input(Read().Options), "inspection_failed", "potion"), "the traded bottle must still be on the verified roster");
        offeredPotion.HasBeenRemovedFromState = false;
        CombatManager.Instance.IsInProgress = true;
        Check(HasEffect(Groups(Input(Read().Options))[0], "BELT_BUCKLE", "on_discard", "unresolved", "combat_in_progress"),
            "Belt Buckle requires a verified noncombat check");
        CombatManager.Instance.IsInProgress = false;
        player.PotionSlots = originalSlots;

        deckCard.Attached = new HookEnchantment { Card = deckCard };
        run.Modifiers = [new HookModifier()];
        run.BadgeModels = [new HookBadge()];
        run.RunModels = [new HookRunModel()];
        run.Dominion = new LatePileChange();
        Hold();
        Show(new ColorfulPhilosophers(), new ColorfulPhilosophers(), philosophers[0]);
        var roster = Input(Read().Options);
        foreach (var group in Groups(roster).EnumerateArray())
        {
            var effects = group.GetProperty("hook_effects").EnumerateArray().ToArray();
            Check(!Clear(group) && Complete(roster) &&
                effects.Any(effect => Is(effect, "target_kind", "enchantment") && effect.GetProperty("position").GetInt32() == 2) &&
                effects.Where(effect => new[] { "modifier", "badge", "run_model", "dominion" }.Contains(effect.GetProperty("target_kind").GetString()))
                    .Count(effect => effect.GetProperty("owner_id").ValueKind == JsonValueKind.Null && Is(effect, "verdict", "unresolved")) == 4 &&
                HasEffect(group, nameof(HookModifier), "upgrade", "unresolved", "unsupported_override") &&
                HasEffect(group, nameof(HookRunModel), "alternatives", "unresolved", "unsupported_override"),
                "run listeners and deck enchantment have distinct identities and do not clear any affected group");
        }
        deckCard.Attached!.Card = map;
        Check(HasIssue(Input(Read().Options), "inspection_failed", "enchantment"), "enchantment must be attached to the listed card");
        deckCard.Attached = null;
        Show(new InfestedAutomaton(), new InfestedAutomaton(), core);
        Check(HasEffect(Groups(Input(Read().Options))[0], nameof(HookModifier), "upgrade", "inactive", "not_called"),
            "NoUpgradeRoll makes the natural upgrade modifier unreachable");
        Show(new ColorfulPhilosophers(), new ColorfulPhilosophers(), philosophers[0]);
        run.Modifiers = [];
        run.BadgeModels = [];
        run.RunModels = [];
        run.Dominion = null;

        var originalPool = pools[0];
        pools[0] = new CardPoolModel { Cards = [.. cards, new SpoilsMap(), new EarlierCandidate()], EnergyColorName = "necrobinder" };
        var candidate = Input(Read().Options);
        Check(HasEffect(Groups(candidate)[0], "SPOILS_MAP", "on_acquire", "unresolved", "candidate_notification") &&
            HasEffect(Groups(candidate)[1], "EARLIER_CANDIDATE", "alternatives", "unresolved", "earlier_acquisition") &&
            !Clear(Groups(candidate)[1]) && !Clear(Groups(candidate)[2]) && !Known(candidate),
            "new candidates and a candidate acquired from another group can change the outcome");

        pools[0] = new CardPoolModel { Cards = [.. cards, new("BAD_PREVIEW", CardType.Power)
            { BaseRarity = CardRarity.Uncommon, FailClone = true }], EnergyColorName = "necrobinder" };
        var populationFailed = Input(Read().Options);
        Check(!Complete(populationFailed) && !Known(populationFailed) && HasReason(populationFailed, "card_rewards") &&
            HasIssue(populationFailed, "inspection_failed", "group") &&
            populationFailed.GetProperty("unavailable_reasons").GetProperty("card_rewards").GetString()!
                .Contains("group 1: candidate BAD_PREVIEW.copy", StringComparison.Ordinal) &&
            Groups(populationFailed)[0].GetProperty("candidates").ValueKind == JsonValueKind.Array &&
            Groups(populationFailed)[1].GetProperty("candidates").ValueKind == JsonValueKind.Null &&
            Groups(populationFailed)[2].GetProperty("candidates").ValueKind == JsonValueKind.Array &&
            Groups(populationFailed).EnumerateArray().All(group => !Clear(group)), "partial population failure keeps both successful groups");
        pools[0] = new CardPoolModel
        {
            Cards = [.. pools[0].Cards, new("BAD_RARE_FORM", CardType.Power)
                { BaseRarity = CardRarity.Rare, FailFinalUpgradeDescription = true }],
            EnergyColorName = "necrobinder"
        };
        var failedReasons = Input(Read().Options).GetProperty("unavailable_reasons");
        Check(failedReasons.GetProperty("card_rewards[1].candidates").GetString()!
                .Contains("group 1: candidate BAD_PREVIEW.copy", StringComparison.Ordinal) &&
            failedReasons.GetProperty("card_rewards[2].candidates").GetString()!
                .Contains("group 2: candidate BAD_RARE_FORM.upgrade_after.description", StringComparison.Ordinal),
            "candidate diagnostics remain available for each failed group");
        pools[0] = originalPool;

        Show(new BrainLeech(), new BrainLeech(), share, rip);
        player.Character.CardPool = new CardPoolModel
        {
            Cards = [.. cards, new("BAD_EGG_FORM", CardType.Power) { FailFinalUpgradeDescription = true }]
        };
        Check(Known(Input(Read().Options)), "the original display can be read before an egg applies");
        Hold(new FrozenEgg());
        var eggFormFailed = Input(Read().Options);
        Check(!Complete(eggFormFailed) && !Known(eggFormFailed) && !Clear(Groups(eggFormFailed)[0]) &&
            HasIssue(eggFormFailed, "inspection_failed", "group") &&
            eggFormFailed.GetProperty("unavailable_reasons").GetProperty("card_rewards").GetString()!
                .Contains("group 0: candidate BAD_EGG_FORM.upgrade_after.description", StringComparison.Ordinal) &&
            Groups(eggFormFailed)[0].GetProperty("candidates").ValueKind == JsonValueKind.Null,
            "a failed egg display reports the group, card and field without a shortened population");
        player.Character.CardPool = originalCharacterPool;

        Hold(new LastingCandy());
        int subscriberCalls = 0;
        RunSubscribers.Add(() => { subscriberCalls++; throw EventCardRewardHookProbe.Executed(); });
        var external = Input(Read().Options, 1);
        RunSubscribers.Clear();
        Check(!Complete(external) && !Known(external) && !Clear(Groups(external)[0]) &&
            HasIssue(external, "external_subscriber", "run_subscriber") && subscriberCalls == 0 &&
            HasEffect(Groups(external)[0], "LASTING_CANDY", "candidates", "inactive", "source_other"),
            "external subscribers are counted without invoking them or losing inspected targets");

        FailRunSubscriberRead = true;
        var readFailed = Input(Read().Options, 1);
        FailRunSubscriberRead = false;
        Check(!Complete(readFailed) && !Known(readFailed) && HasIssue(readFailed, "inspection_failed", "run_subscriber"),
            "failure to read the subscriber registry cannot be treated as zero subscribers");
        player.Relics = new FailingRelicList(player.Relics[0]);
        var rosterFailed = Input(Read().Options, 1);
        Check(!Complete(rosterFailed) && !Known(rosterFailed) && !Clear(Groups(rosterFailed)[0]) &&
            HasIssue(rosterFailed, "inspection_failed", "run_roster") &&
            HasEffect(Groups(rosterFailed)[0], "LASTING_CANDY", "candidates", "inactive", "source_other"),
            "interrupted enumeration retains already inspected entries and cannot clear a group");

        Hold(new ReflectionFailureRelic(), new LastingCandy());
        var methodFailed = Input(Read().Options, 1);
        Check(!Complete(methodFailed) && !Clear(Groups(methodFailed)[0]) &&
            HasIssue(methodFailed, "inspection_failed", "relic") &&
            HasEffect(Groups(methodFailed)[0], "LASTING_CANDY", "candidates", "inactive", "source_other"),
            "failed signature lookup retains results for other targets");
        Hold(new LastingCandy());
        local.SetDynamicVars(new() { ["FromCardChoiceCount"] = new(500), ["RewardCount"] = new(2) });
        var otherReasons = Read().Options;
        Check(!Known(Input(otherReasons)) && Clear(Groups(Input(otherReasons))[0]) &&
            HasReason(Input(otherReasons), "card_rewards[0].candidates") &&
            !Known(Input(otherReasons, 1)) && Clear(Groups(Input(otherReasons, 1))[0]) &&
            HasReason(Input(otherReasons, 1), "card_rewards.later_batches") && !HasReason(Input(otherReasons, 1), "card_rewards.hooks"),
            "verified hook inactivity does not clear candidate shortage or later batches");
        Hold(new PaelsWing());
        var alongside = Input(Read().Options, 1);
        Check(!Known(alongside) && HasReason(alongside, "card_rewards.later_batches") && HasReason(alongside, "card_rewards.hooks"),
            "hook and later batch reasons coexist");

        local.SetDynamicVars(new() { ["FromCardChoiceCount"] = new(5), ["RewardCount"] = new(0) });
        var missingGroup = Input(Read().Options, 1);
        Check(!Complete(missingGroup) && !Known(missingGroup) && !missingGroup.TryGetProperty("card_rewards", out _) &&
            HasReason(missingGroup, "card_rewards") && HasReason(missingGroup, "card_rewards.hooks"), "no invented group when the rule failed");
        Check(EventCardRewardHookProbe.Calls == 0 && local.CurrentOptions.All(option => !option.WasChosen) &&
            local.Rng.Next() == new Random(EventModel.RngSeed).Next() && player.Gold == 120 && player.HitPoints == 45 &&
            player.RewardQueue.Count == 0 && player.RelicBag.SequenceEqual(new[] { "sentinel", "second" }),
            "observation leaves hooks, event selection, random state, rewards and resources untouched");
        Check(player.Deck.Cards.SequenceEqual(new[] { map, sword, deckCard }), "reward observation preserves deck order and card instances");
        foreach (var card in player.Deck.Cards)
            Check(card.Owner == player && card.CurrentUpgradeLevel == 0,
                $"reward observation preserves the owner and stage of {card.Id.Entry}");

        static JsonElement Input(JsonElement options, int i = 0) => options[i].GetProperty("random_effect_inputs");
        static JsonElement Groups(JsonElement input) => input.GetProperty("card_rewards");
        static bool Known(JsonElement input) => input.GetProperty("known").GetBoolean();
        static bool Complete(JsonElement input) => input.GetProperty("hook_check").GetProperty("complete").GetBoolean();
        static bool Clear(JsonElement group) => group.GetProperty("hooks_clear").GetBoolean();
        static bool Is(JsonElement item, string field, string expected) => item.GetProperty(field).GetString() == expected;
        static bool HasReason(JsonElement input, string key) => input.GetProperty("unavailable_reasons").TryGetProperty(key, out _);
        static bool HasIssue(JsonElement input, string code, string kind)
            => input.GetProperty("hook_check").GetProperty("issues").EnumerateArray()
                .Any(issue => Is(issue, "code", code) && Is(issue, "target_kind", kind));
        static JsonElement[] EffectsFor(JsonElement group, string id)
            => group.GetProperty("hook_effects").EnumerateArray().Where(effect => Is(effect, "model_id", id)).ToArray();
        static bool HasEffect(JsonElement group, string id, string effect, string verdict, string reason)
            => EffectsFor(group, id).Any(row => Is(row, "effect", effect) && Is(row, "verdict", verdict) && Is(row, "reason_code", reason));
    }
}
