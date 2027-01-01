using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private sealed class ChangingCardReward : RelicModel
    {
        public override bool TryModifyCardRewardOptions(Player player, List<CardCreationResult> cards, CardCreationOptions options)
            => throw new InvalidOperationException("Do not invoke the hook.");
    }

    private sealed class LatePileChange : AbstractModel
    {
        public override Task AfterCardChangedPilesLate(CardModel card, PileType oldPile, AbstractModel? clonedBy)
            => throw new InvalidOperationException("Do not invoke a Dominion's notification.");
    }

    private sealed class LateDeckReplacement : RelicModel
    {
        public override bool TryModifyCardBeingAddedToDeckLate(CardModel card, out CardModel? replacement)
            => throw new InvalidOperationException("Do not invoke the late replacement hook.");
    }

    private static void CheckEventRandomInputs()
    {
        var run = new RunState();
        var alternate = new CardModel("OTHER", CardType.Skill);
        var destination = new CardModel("TARGET", CardType.Attack);
        var single = new CardModel("STRIKE", CardType.Attack) { TransformationOptions = [destination, destination, alternate] };
        var enchantment = new EnchantmentModel("APPLIED");
        var multi = new CardModel("STRIKE", CardType.Attack)
        {
            UpgradeLevel = 2, MaxUpgradeLevel = 3, FinalDisplayDiffers = true,
            TransformationOptions = [alternate], StarCost = "X", Attached = enchantment
        };
        var cap = new CardModel("ASCENDERS_BANE", CardType.Curse) { MaxUpgradeLevel = 0, Eternal = true };
        enchantment.Card = multi;
        var player = new Player(new CardPile([single, multi, cap])) { RunState = run };
        run.Players = [player];
        foreach (var card in player.Deck!.Cards)
        {
            card.Owner = player;
            card.Pile = player.Deck;
        }
        var ui = new NEventRoom();
        NEventRoom.Instance = ui;
        EventModel local = new EndlessConveyor();
        EventRoom room = new(local, local);

        void Show(EventModel canonical, EventModel mutable, params string[] keys)
        {
            local = mutable;
            local.Owner = player;
            room = new(canonical, mutable);
            run.CurrentRoom = room;
            local.CurrentOptions = keys.Select(key => new EventOption(new("option"), new("description"))
            {
                TextKey = canonical.Id.Entry + ".pages." + key
            }).ToArray();
            ui.Buttons = local.CurrentOptions.Select(option => new NEventOptionButton(option) { Event = local }).ToArray();
        }

        void ShowMuseum(MuseumOfTorture museum, RelicModel relic)
        {
            Show(museum, new MuseumOfTorture { CanonicalInstance = museum, Shown = relic }, "DISPLAY.options.TAKE");
            var description = new LocString("description") { RawText = "{Relic}" };
            description.Variables.Add("Relic", relic.Title.GetFormattedText());
            var option = local.CurrentOptions[0] with
            {
                Description = description,
                HoverTips = [new HoverTip(relic.Id.Entry, relic.Title.GetFormattedText(), "Relic description", relic)]
            };
            local.CurrentOptions = [option];
            ui.Buttons = [new NEventOptionButton(option) { Event = local }];
        }

        (JsonElement Options, JsonElement Deck, string Markdown) Read(Player? reading = null,
            Action<Dictionary<string, object?>>? alter = null, bool multiplayer = false)
        {
            reading ??= player;
            BeginStateWarnings();
            var playerState = new Dictionary<string, object?>();
            AddDeckState(playerState, reading, false);
            alter?.Invoke(playerState);
            var state = multiplayer ? BuildMultiplayerEventState(room, run, reading, playerState)
                : BuildEventState(room, run, reading, playerState);
            EndStateWarnings(state);
            var markdown = new StringBuilder();
            FormatEventMarkdown(markdown, state);
            if (alter == null) FormatMasterDeckMarkdown(markdown, playerState);
            var options = JsonSerializer.SerializeToElement(state, WireOptions).GetProperty("options");
            var deck = JsonSerializer.SerializeToElement(playerState, WireOptions).GetProperty("deck");
            return (options, deck, markdown.ToString());
        }

        static JsonElement Inputs(JsonElement options, int i = 0) => options[i].GetProperty("random_effect_inputs");
        static int[] Indices(JsonElement input, string key) => input.GetProperty(key).EnumerateArray().Select(value => value.GetInt32()).ToArray();
        static bool Missing(JsonElement options, int i = 0) => !options[i].TryGetProperty("random_effect_inputs", out _);
        static bool Known(JsonElement input) => input.GetProperty("known").GetBoolean();
        static bool Reason(JsonElement input, string field) => input.GetProperty("unavailable_reasons").TryGetProperty(field, out _);

        var conveyor = new EndlessConveyor();
        Show(conveyor, new EndlessConveyor { CanonicalInstance = conveyor }, "ALL.options.JELLY_LIVER", "INITIAL.options.OBSERVE_CHEF");
        var before = Read();
        var chef = Inputs(before.Options, 1);
        Check(Known(chef) && Indices(chef, "upgrade_deck_indices").SequenceEqual(new[] { 0, 1 })
            && chef.GetProperty("upgrade_count").GetInt32() == 1
            && !before.Options[1].TryGetProperty("deck_effect_targets", out _)
            && !chef.TryGetProperty("min_select", out _), "chef uses positions, with no manual selector");
        Check(before.Deck[1].GetProperty("upgrade_preview").GetProperty("description").GetString() == "Next level 3 (preview)"
            && before.Deck[1].GetProperty("upgrade_after").GetProperty("description").GetString() == "Next level 3 (final)"
            && before.Deck[1].GetProperty("upgrade_after").GetProperty("star_cost").GetString() == "X"
            && !before.Deck[2].TryGetProperty("upgrade_preview", out _) && before.Markdown.Contains("Finalized upgrade (level 3)"),
            "legacy preview and stable finalized display remain separate");
        var actual = multi.ToMutable();
        actual.UpgradeInternal(true);
        actual.FinalizeUpgradeInternal();
        var published = BuildCardInfo(actual, PileType.Deck);
        foreach (string key in new[] { "name", "cost", "star_cost", "description", "keywords", "upgrade_level", "max_upgrade_level", "is_upgradable" })
            Check(before.Deck[1].GetProperty("upgrade_after").GetProperty(key).GetRawText() ==
                JsonSerializer.Serialize(published[key], WireOptions), $"finalized display matches next deck read at {key}");

        var origins = Inputs(before.Options).GetProperty("transformations");
        Check(before.Options[0].GetProperty("deck_effect_targets").GetProperty("known").GetBoolean()
            && origins.GetArrayLength() == 2
            && origins[0].GetProperty("deck_index").GetInt32() == 0
            && origins[1].GetProperty("deck_index").GetInt32() == 1
            && origins[0].GetProperty("card_id").GetString() == origins[1].GetProperty("card_id").GetString()
            && origins[0].GetProperty("candidates")[1].GetProperty("id").GetString() == "TARGET"
            && origins[0].GetProperty("candidates")[1].GetProperty("multiplicity").GetInt32() == 2
            && origins[1].GetProperty("candidates").GetArrayLength() == 1, "per-instance transform stays alongside manual targets");
        var repeat = Read(multiplayer: true);
        Check(before.Options.GetRawText() == repeat.Options.GetRawText() && before.Deck.GetRawText() == repeat.Deck.GetRawText()
            && multi.UpgradeLevel == 2 && ReferenceEquals(multi.Attached, enchantment) &&
            local.Rng.Next() == new Random(EventModel.RngSeed).Next() && player.Gold == 120 && player.HitPoints == 45 &&
            player.RelicBag.SequenceEqual(new[] { "sentinel", "second" }) && player.RewardQueue.Count == 0 &&
            local.CurrentOptions.All(option => !option.WasChosen), "rereads preserve the deck, event RNG, bag, queue and resources");
        var wrong = new Player(new CardPile([])) { RunState = run };
        Check(Missing(Read(wrong).Options, 1), "omit a different owner's inputs");
        ui.Buttons[1].Visible = false;
        Check(Missing(Read().Options, 1), "omit hidden button");
        ui.Buttons[1].Visible = true;
        local.CurrentOptions[0].WasChosen = true;
        Check(Missing(Read().Options, 1), "omit while another option is chosen");
        local.CurrentOptions[0].WasChosen = false;
        var oldButton = ui.Buttons[1];
        ui.Buttons[1] = new(oldButton.Option with { }) { Event = local };
        Check(Missing(Read().Options, 1), "omit a stale option instance");
        ui.Buttons[1] = oldButton;
        run.GameMode = GameMode.Blitz;
        Check(Missing(Read().Options, 1), "omit Blitz");
        run.GameMode = GameMode.Standard;
        var mismatch = Inputs(Read(alter: state => state["deck_count"] = 5).Options, 1);
        Check(!Known(mismatch) && Reason(mismatch, "player.deck_count") && !mismatch.TryGetProperty("upgrade_deck_indices", out _),
            "deck count failure is distinct from empty");
        multi.FailClone = true;
        var failed = Inputs(Read().Options, 1);
        Check(!Known(failed) && failed.GetProperty("upgrade_deck_indices").ValueKind == JsonValueKind.Null,
            "clone failure does not return a partial population");
        multi.FailClone = false;

        Show(conveyor, new EndlessConveyor { CanonicalInstance = conveyor }, "AFTER.options.OBSERVE_CHEF");
        Check(Missing(Read().Options), "ignore an unregistered page even when the option suffix matches");
        Show(conveyor, new EndlessConveyor { CanonicalInstance = conveyor }, "ALL.options.SPICY_SNAPPY");
        Check(Known(Inputs(Read().Options)), "spicy dish uses the same upgrade population");

        var mirror = new Reflections();
        Show(mirror, new Reflections { CanonicalInstance = mirror }, "INITIAL.options.TOUCH_A_MIRROR");
        var reflection = Read();
        var down = reflection.Deck[1].GetProperty("downgrade_preview");
        Check(Indices(Inputs(reflection.Options), "downgrade_deck_indices").SequenceEqual(new[] { 1 })
            && down.GetProperty("upgrade_level").GetInt32() == 1
            && down.GetProperty("is_upgradable").GetBoolean()
            && down.GetProperty("reupgrade_after").GetProperty("upgrade_level").GetInt32() == 2
            && down.GetProperty("reupgrade_after").GetProperty("description").GetString() == "Next level 2 (final)",
            "mirror downgrades one level and re-upgrades from that copy");
        var wongos = new WelcomeToWongos();
        Show(wongos, new WelcomeToWongos { CanonicalInstance = wongos }, "INITIAL.options.LEAVE", "INITIAL.options.BARGAIN_BIN");
        var leaving = Read();
        Check(!leaving.Deck[1].GetProperty("downgrade_preview").TryGetProperty("reupgrade_after", out _)
            && !Known(Inputs(leaving.Options, 1)) && Reason(Inputs(leaving.Options, 1), "effect"),
            "Wongos does one downgrade, with a separate hidden bag diagnosis");

        var tablet = new TabletOfTruth();
        for (int i = 0; i < 5; i++)
        {
            int cost = new[] { 3, 6, 12, 24, 79 }[i];
            Show(tablet, new TabletOfTruth(i) { CanonicalInstance = tablet },
                i == 0 ? "INITIAL.options.DECIPHER_1" : $"DECIPHER_{i}.options.DECIPHER");
            local.SetDynamicVars(new() { ["DecipherMaxHpLoss"] = new(cost) });
            var decipher = Inputs(Read().Options);
            Check(Known(decipher) && decipher.GetProperty("decipher_count").GetInt32() == i &&
                decipher.GetProperty("max_hp_loss").GetDecimal() == cost &&
                decipher.GetProperty("upgrade_count").ToString() == (i == 4 ? "all" : "1"), $"tablet count {i} and displayed cost");
        }
        local.SetDynamicVars(new() { ["DecipherMaxHpLoss"] = new(80) });
        Check(Indices(Inputs(Read().Options), "upgrade_deck_indices").Length == 0, "lethal tablet branch has no upgrades");
        Show(tablet, new TabletOfTruth { CanonicalInstance = tablet }, "DECIPHER_2.options.DECIPHER");
        Check(Reason(Inputs(Read().Options), "decipher_count") && !local.HasInitializedVars, "tablet page and counter must agree");
        Show(tablet, new TabletOfTruth { CanonicalInstance = tablet }, "INITIAL.options.DECIPHER_1");
        Check(Reason(Inputs(Read().Options), "max_hp_loss") && !local.HasInitializedVars, "missing variables do not initialize on read");

        var empty = new Player(new CardPile([])) { RunState = run };
        Show(conveyor, new EndlessConveyor { CanonicalInstance = conveyor }, "INITIAL.options.OBSERVE_CHEF", "ALL.options.JELLY_LIVER");
        local.Owner = empty;
        run.Players = [empty];
        var zero = Read(empty);
        Check(Known(Inputs(zero.Options)) && Indices(Inputs(zero.Options), "upgrade_deck_indices").Length == 0
            && Known(Inputs(zero.Options, 1)) && Inputs(zero.Options, 1).GetProperty("transformations").GetArrayLength() == 0,
            "known zero upgrades and zero transformation origins");
        var one = new Player(new CardPile([multi])) { RunState = run };
        local.Owner = one;
        run.Players = [one];
        multi.Owner = one;
        multi.Pile = one.Deck;
        Check(Indices(Inputs(Read(one).Options), "upgrade_deck_indices").SequenceEqual(new[] { 0 }),
            "one eligible already upgraded card can advance a level");
        multi.Owner = player;
        multi.Pile = player.Deck;
        run.Players = [player];

        var courier = new PotionCourier();
        Show(courier, new PotionCourier { CanonicalInstance = courier }, "INITIAL.options.RANSACK");
        var potions = Inputs(Read(alter: state =>
        {
            state["potion_generation_pool"] = new Dictionary<string, object?>
            {
                ["known"] = true, ["player_id"] = "1",
                ["potions"] = new List<Dictionary<string, object?>>
                {
                    new() { ["id"] = "U", ["rarity"] = "Uncommon" }, new() { ["id"] = "R", ["rarity"] = "Rare" },
                    new() { ["id"] = "U", ["rarity"] = "Uncommon" }
                }
            };
        }).Options);
        Check(Known(potions) && potions.GetProperty("potion_candidates").GetArrayLength() == 1
            && potions.GetProperty("potion_candidates")[0].GetProperty("multiplicity").GetInt32() == 2
            && potions.GetProperty("potion_draw_rule").GetString() == "uniform", "ransack filters only uncommon potions");
        Check(Reason(Inputs(Read().Options), "potion_candidates"), "missing pool is distinct from zero");

        var heap = new TrashHeap();
        Show(heap, new TrashHeap { CanonicalInstance = heap }, "INITIAL.options.GRAB", "INITIAL.options.DIVE_IN");
        var trash = Read();
        Check(Inputs(trash.Options).GetProperty("card_candidates").GetArrayLength() == 2
            && Inputs(trash.Options, 1).GetProperty("relic_candidates").GetArrayLength() == 2, "fixed pools are read without a draw");
        var museum = new MuseumOfTorture();
        ShowMuseum(museum, ModelDb.Relic<ObsidianVice>());
        Check(Known(Inputs(Read().Options)) && Inputs(Read().Options).GetProperty("card_candidates")[0].GetProperty("id").GetString() == "DOUBT",
            "museum applies its modifier predicate");

        var automaton = new InfestedAutomaton();
        Show(automaton, new InfestedAutomaton { CanonicalInstance = automaton }, "INITIAL.options.STUDY", "INITIAL.options.TOUCH_CORE");
        var power = new CardModel("POWER", CardType.Power);
        player.Character.CardPool = new()
        {
            Cards = [power, power, new("ZERO", CardType.Attack) { CanonicalCost = 0 },
                new("X", CardType.Skill) { CanonicalCost = 0, CostsX = true },
                new("EXCLUDED", CardType.Power) { AllowedInRun = false }]
        };
        var machine = Read();
        var study = Inputs(machine.Options).GetProperty("card_rewards")[0];
        var touch = Inputs(machine.Options, 1).GetProperty("card_rewards")[0];
        Check(Known(Inputs(machine.Options)) && study.GetProperty("candidates").GetArrayLength() == 1 &&
            study.GetProperty("candidates")[0].GetProperty("multiplicity").GetInt32() == 1 &&
            study.GetProperty("rarity_odds").GetString() == "regular_encounter_base" &&
            touch.GetProperty("candidates")[0].GetProperty("id").GetString() == "ZERO", "reward filter, run constraint, distinct and base odds");
        player.Relics = [new ChangingCardReward { Owner = player }];
        Check(Reason(Inputs(Read().Options), "card_rewards.hooks"), "read stock hook metadata without invoking a hook");
        player.Relics = [];
        RunSubscriberCount = 1;
        Check(Reason(Inputs(Read().Options), "card_rewards.hooks"), "external hooks make the output uncertain");
        RunSubscriberCount = 0;

        static bool HookUncertain(JsonElement input, string path) => !Known(input)
            && input.GetProperty("unavailable_reasons").TryGetProperty(path, out var reason)
            && reason.GetString()!.StartsWith("An active model or external subscriber", StringComparison.Ordinal);

        var bingBong = new BingBong { Owner = player };
        player.Relics = [bingBong];
        Check(HookUncertain(Inputs(Read().Options), "card_rewards.hooks"), "BingBong can duplicate the Automaton's card");

        var aroma = new AromaOfChaos();
        Show(aroma, new AromaOfChaos { CanonicalInstance = aroma }, "INITIAL.options.LET_GO");
        string transformationPool = Inputs(Read().Options).GetProperty("transformations").GetRawText();
        var moltenEgg = new MoltenEgg { Owner = player };
        player.Relics = [moltenEgg];
        Check(Inputs(Read().Options).GetProperty("transformations").GetRawText() == transformationPool,
            "the Molten Egg leaves the base forms of transformation candidates intact");
        foreach (var relic in new RelicModel[] { bingBong, new FrozenEgg { Owner = player }, new LateDeckReplacement { Owner = player } })
        {
            player.Relics = [relic];
            var option = Read().Options[0];
            var input = option.GetProperty("random_effect_inputs");
            bool described = relic is LateDeckReplacement
                ? !HookUncertain(input, "transformations.hooks") && input.GetProperty("hook_effects").EnumerateArray().Any(row =>
                    row.GetProperty("method").GetString() == "TryModifyCardBeingAddedToDeckLate" &&
                    row.GetProperty("reason_code").GetString() == "unsupported_override")
                : HookUncertain(input, "transformations.hooks");
            Check(!Known(input) && Reason(input, "transformations.hooks") && described
                && input.GetProperty("transformations").GetArrayLength() == 2
                && option.GetProperty("deck_effect_targets").GetProperty("known").GetBoolean(),
                $"{relic.Id.Entry} makes transformation outcomes uncertain while keeping manual targets and base candidates");
        }
        bingBong.IsMelted = true;
        player.Relics = [bingBong];
        Check(Known(Inputs(Read().Options)), "a melted relic is outside the hook roster");
        bingBong.IsMelted = false;
        player.Relics = [];
        run.Dominion = new LatePileChange();
        var late = Inputs(Read().Options);
        Check(!Known(late) && Reason(late, "transformations.hooks") && !HookUncertain(late, "transformations.hooks") &&
            late.GetProperty("hook_effects").EnumerateArray().Any(row => row.GetProperty("target_kind").GetString() == "dominion" &&
                row.GetProperty("method").GetString() == "AfterCardChangedPilesLate" &&
                row.GetProperty("reason_code").GetString() == "unsupported_override"),
            "Dominion's late pile hook is included");
        run.Dominion = null;
        Check(Known(Inputs(Read().Options)), "ordinary transformations recover after a listener leaves");

        var trial = new Trial();
        Show(trial, new Trial { CanonicalInstance = trial }, "NONDESCRIPT.options.GUILTY", "NONDESCRIPT.options.INNOCENT");
        var verdict = Read();
        var innocent = Inputs(verdict.Options, 1);
        var sources = innocent.GetProperty("transformations");
        Check(Missing(verdict.Options) && Known(innocent)
            && innocent.EnumerateObject().Select(field => field.Name).ToHashSet().SetEquals(
                new[] { "source", "unavailable_reasons", "transformations", "hook_check", "hook_effects", "hooks_clear", "known" })
            && innocent.GetProperty("source").GetString() == "Trial.NondescriptInnocent"
            && sources.EnumerateArray().Select(row => (row.GetProperty("deck_index").GetInt32(), row.GetProperty("card_id").GetString()))
                .SequenceEqual(verdict.Options[1].GetProperty("deck_effect_targets").GetProperty("rows").EnumerateArray()
                    .Select(row => (row.GetProperty("deck_index").GetInt32(), row.GetProperty("card_id").GetString())))
            && sources.GetArrayLength() == 2
            && sources[0].GetProperty("candidates")[1].GetProperty("multiplicity").GetInt32() == 2
            && sources[1].GetProperty("candidates")[0].GetProperty("id").GetString() == "OTHER",
            "the innocent verdict lists options for the current deck only, without the added Doubt");
        player.Relics = [bingBong];
        var verdictWithBing = Read().Options[1];
        Check(HookUncertain(Inputs(Read().Options, 1), "transformations.hooks")
            && verdictWithBing.GetProperty("deck_effect_targets").GetProperty("known").GetBoolean()
            && verdictWithBing.GetProperty("deck_effect_targets").GetProperty("pending_additions").GetArrayLength() == 1,
            "BingBong can also duplicate the added Doubt");
        player.Relics = [];
        Show(trial, new Trial { CanonicalInstance = trial }, "MERCHANT.options.GUILTY", "MERCHANT.options.INNOCENT");
        var merchantVerdict = Read();
        Check(Reason(Inputs(merchantVerdict.Options), "effect") && Missing(merchantVerdict.Options, 1),
            "the merchant verdict keeps its random inputs");

        player.Relics = [bingBong];
        Show(heap, new TrashHeap { CanonicalInstance = heap }, "INITIAL.options.GRAB", "INITIAL.options.DIVE_IN");
        var heapWithBing = Read();
        Check(HookUncertain(Inputs(heapWithBing.Options), "card_candidates.hooks")
            && Inputs(heapWithBing.Options).GetProperty("card_candidates").GetArrayLength() == 2
            && Known(Inputs(heapWithBing.Options, 1)), "BingBong affects Trash Heap's card but the relic pool remains known");
        player.Relics = [moltenEgg];
        Check(Inputs(Read().Options).GetProperty("card_candidates").GetRawText() ==
            Inputs(heapWithBing.Options).GetProperty("card_candidates").GetRawText(),
            "the Molten Egg leaves the base forms of fixed candidates intact");
        player.Relics = [bingBong];
        ShowMuseum(museum, ModelDb.Relic<ObsidianVice>());
        var museumWithBing = Inputs(Read().Options);
        Check(HookUncertain(museumWithBing, "card_candidates.hooks")
            && museumWithBing.GetProperty("card_candidates")[0].GetProperty("id").GetString() == "DOUBT",
            "BingBong affects Museum's curse addition");

        var dolls = new DollRoom();
        Show(dolls, new DollRoom { CanonicalInstance = dolls }, "INITIAL.options.RANDOM",
            "INITIAL.options.TAKE_SOME_TIME", "INITIAL.options.EXAMINE");
        var dollOptions = Read().Options;
        for (int i = 0; i < 3; i++)
        {
            var input = Inputs(dollOptions, i);
            var candidates = input.GetProperty("relic_candidates");
            Check(Known(input) && input.GetProperty("draw_count").GetInt32() == i + 1
                && input.GetProperty("choose_from_draw").GetBoolean() == (i > 0)
                && candidates.EnumerateArray().Select(row => row.GetProperty("id").GetString())
                    .SequenceEqual(new[] { "BING_BONG", "DAUGHTER_OF_THE_WIND", "MR_STRUGGLES" })
                && candidates.EnumerateArray().All(row => row.GetProperty("multiplicity").GetInt32() == 1),
                "Doll Room reads the fixed relic pool for each option");
        }

        // SlipperyBridge keeps OVERCOME's INITIAL key on every HOLD_ON page.
        player.Relics = [];
        var bridge = new SlipperyBridge();
        void ShowBridge(CardModel? shown, MegaCrit.Sts2.Core.HoverTips.IHoverTip? hover, string? title, string holdKey = "INITIAL.options.HOLD_ON_0")
        {
            Show(bridge, new SlipperyBridge { CanonicalInstance = bridge, Shown = shown }, "INITIAL.options.OVERCOME", holdKey);
            local.CurrentOptions = [local.CurrentOptions[0] with { HoverTips = hover == null ? [] : [hover] }, local.CurrentOptions[1]];
            ui.Buttons = local.CurrentOptions.Select(option => new NEventOptionButton(option) { Event = local }).ToArray();
            if (title != null)
                local.SetDynamicVars(new() { ["RandomCard"] = new StringVar(title), ["HpLoss"] = new(3) });
        }
        static bool Removal(JsonElement input, int? index, string? id)
            => (index == null ? input.GetProperty("removal_deck_index").ValueKind == JsonValueKind.Null
                    : input.GetProperty("removal_deck_index").GetInt32() == index)
                && (id == null ? input.GetProperty("removal_card_id").ValueKind == JsonValueKind.Null
                    : input.GetProperty("removal_card_id").GetString() == id);

        ShowBridge(multi, new MegaCrit.Sts2.Core.HoverTips.CardHoverTip(multi), multi.Title);
        var crossing = Read();
        var overcome = Inputs(crossing.Options);
        Check(Known(overcome) && Removal(overcome, 1, "STRIKE")
            && overcome.GetProperty("source").GetString() == "SlipperyBridge.Overcome;SlipperyBridge.GetNewRandomCard"
            && !overcome.GetProperty("unavailable_reasons").EnumerateObject().Any(),
            "the shown instance is located among same-ID cards by reference");
        Check(crossing.Options[0].GetProperty("text_key").GetString() == "SLIPPERY_BRIDGE.pages.INITIAL.options.OVERCOME"
            && crossing.Options[1].GetProperty("text_key").GetString() == "SLIPPERY_BRIDGE.pages.INITIAL.options.HOLD_ON_0"
            && Missing(crossing.Options, 1), "hold on has a key and no random inputs");
        Check(crossing.Deck.EnumerateArray().Select(row => row.GetProperty("is_removable").GetBoolean()).SequenceEqual(new[] { true, true, false })
            && crossing.Deck.EnumerateArray().All(row => row.GetProperty("tags").ValueKind == JsonValueKind.Array
                && !row.TryGetProperty("is_transformable", out _) && !row.TryGetProperty("upgrade_preview", out _)),
            "the bridge publishes removal fields without transform or upgrade displays");
        Check(crossing.Markdown.Contains("removal_deck_index: 1") && crossing.Markdown.Contains("removal_card_id: STRIKE"),
            "Markdown shows the shown removal");
        Check(Read(multiplayer: true).Options.GetRawText() == crossing.Options.GetRawText()
            && ReferenceEquals(((SlipperyBridge)local).Shown, multi) && player.Deck!.Cards.Count == 3
            && local.Rng.Next() == new Random(EventModel.RngSeed).Next(), "rereads keep the shown card, deck and event RNG");

        ShowBridge(multi, new MegaCrit.Sts2.Core.HoverTips.CardHoverTip(multi), multi.Title, "HOLD_ON_3.options.HOLD_ON_4");
        var holding = Read();
        Check(Known(Inputs(holding.Options)) && Removal(Inputs(holding.Options), 1, "STRIKE")
            && holding.Options[1].GetProperty("text_key").GetString() == "SLIPPERY_BRIDGE.pages.HOLD_ON_3.options.HOLD_ON_4",
            "a later page keeps the INITIAL removal key");

        void BridgeFailure(string reason, string context)
        {
            var input = Inputs(Read().Options);
            Check(!Known(input) && Reason(input, reason) && Removal(input, null, null), context);
        }
        ShowBridge(multi, new MegaCrit.Sts2.Core.HoverTips.CardHoverTip(single), multi.Title);
        BridgeFailure("removal_card.hover_tip", "the hover previews another same-ID instance");
        ShowBridge(multi, null, multi.Title);
        BridgeFailure("removal_card.hover_tip", "the option has no card preview");
        ShowBridge(multi, new MegaCrit.Sts2.Core.HoverTips.CardHoverTip(multi), "OTHER");
        BridgeFailure("removal_card.title", "the title names another card");
        ShowBridge(multi, new MegaCrit.Sts2.Core.HoverTips.CardHoverTip(multi), null);
        BridgeFailure("removal_card.title", "missing variables are a failure");
        Check(!local.HasInitializedVars, "the bridge does not initialize the variables");
        var stranger = new CardModel("STRIKE", CardType.Attack);
        ShowBridge(stranger, new MegaCrit.Sts2.Core.HoverTips.CardHoverTip(stranger), stranger.Title);
        BridgeFailure("removal_deck_index", "a card outside the local deck has no position");
        ShowBridge(null, null, "STRIKE");
        BridgeFailure("removal_deck_index", "no shown card");
        ShowBridge(cap, new MegaCrit.Sts2.Core.HoverTips.CardHoverTip(cap), cap.Title);
        BridgeFailure("player.deck[2].is_removable", "an Eternal card cannot be the removal");
        ShowBridge(multi, new MegaCrit.Sts2.Core.HoverTips.CardHoverTip(multi), multi.Title);
        var bridgeMismatch = Inputs(Read(alter: state => state["deck_count"] = 5).Options);
        Check(!Known(bridgeMismatch) && Reason(bridgeMismatch, "player.deck_count") && Removal(bridgeMismatch, null, null),
            "deck mismatch publishes no position");
        run.GameMode = GameMode.Blitz;
        Check(Missing(Read().Options), "omit the bridge in Blitz");
        run.GameMode = GameMode.Standard;
        Check(Known(Inputs(Read().Options)), "the bridge recovers after a failure");
    }
}
