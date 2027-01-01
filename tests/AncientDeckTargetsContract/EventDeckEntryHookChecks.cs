using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private class MapIdCard() : CardModel("SPOILS_MAP", CardType.Quest)
    {
        public override Task AfterCardChangedPiles(CardModel card, PileType oldPile, AbstractModel? clonedBy)
            => throw EventCardRewardHookProbe.Executed();
    }

    private sealed class HiddenMapHook : MapIdCard
    {
        public new Task AfterCardChangedPiles(CardModel card, PileType oldPile, AbstractModel? clonedBy)
            => throw EventCardRewardHookProbe.Executed();
    }

    private sealed class HiddenDeckHook : RelicModel
    {
        public new bool ShouldAddToDeck(CardModel card) => throw EventCardRewardHookProbe.Executed();
    }

    private sealed class DeckRejector : RelicModel
    {
        public override bool ShouldAddToDeck(CardModel card) => throw EventCardRewardHookProbe.Executed();
        public override Task AfterAddToDeckPrevented(CardModel card) => throw EventCardRewardHookProbe.Executed();
    }

    private sealed class LateEntryPotion() : PotionModel("LATE_ENTRY", PotionRarity.Event)
    {
        public override Task AfterCardChangedPilesLate(CardModel card, PileType oldPile, AbstractModel? clonedBy)
            => throw EventCardRewardHookProbe.Executed();
    }

    private sealed class EarlierEntryCard() : CardModel("EARLIER", CardType.Skill)
    {
        public override bool TryModifyCardBeingAddedToDeckLate(CardModel card, out CardModel? replacement)
            => throw EventCardRewardHookProbe.Executed();
    }

    private static void CheckEventDeckEntryHooks()
    {
        int hookCalls = EventCardRewardHookProbe.Calls;
        const string legacy = "An active model or external subscriber can change deck addition.";
        var target = new CardModel("TARGET", CardType.Skill);
        var origin = new CardModel("ORIGIN", CardType.Attack) { TransformationOptions = [target, target] };
        var another = new CardModel("ANOTHER", CardType.Skill) { TransformationOptions = [target] };
        var cards = new List<CardModel> { origin, another };
        var run = new RunState();
        var player = new Player(new CardPile(cards)) { RunState = run, NetId = 42 };
        run.Players = [player];
        foreach (var card in cards) (card.Owner, card.Pile) = (player, player.Deck);
        var map = new SpoilsMap { Owner = player, Pile = player.Deck };
        var map2 = new SpoilsMap { Owner = player, Pile = player.Deck };

        EventRoom Open(EventModel model, string key, RelicModel? shown = null)
        {
            model.Owner = player;
            var description = new LocString("description") { RawText = "{Relic}" };
            if (shown != null) description.Variables.Add("Relic", shown.Title.GetFormattedText());
            var option = new EventOption(new("title"), description)
            {
                TextKey = model.Id.Entry + ".pages." + key,
                HoverTips = shown == null ? [] : [new HoverTip(shown.Id.Entry, shown.Title.GetFormattedText(), "Relic tip", shown)]
            };
            model.CurrentOptions = [option];
            NEventRoom.Instance = new NEventRoom { Buttons = [new NEventOptionButton(option) { Event = model }] };
            return run.CurrentRoom = new EventRoom(model, model);
        }

        JsonElement Read(EventRoom room, out string markdown)
        {
            BeginStateWarnings();
            var playerState = new Dictionary<string, object?>();
            AddDeckState(playerState, player, false);
            var output = BuildEventState(room, run, player, playerState);
            EndStateWarnings(output);
            var text = new StringBuilder();
            FormatEventMarkdown(text, output);
            markdown = text.ToString();
            return JsonSerializer.SerializeToElement(output, WireOptions).GetProperty("options")[0].GetProperty("random_effect_inputs");
        }

        static JsonElement CheckRow(JsonElement input) => input.GetProperty("hook_check");
        static bool Complete(JsonElement input) => CheckRow(input).GetProperty("complete").GetBoolean();
        static bool Clear(JsonElement input) => input.GetProperty("hooks_clear").GetBoolean();
        static JsonElement[] EffectsOf(JsonElement input) => input.GetProperty("hook_effects").EnumerateArray().ToArray();
        static string? Text(JsonElement row, string field) => row.GetProperty(field).GetString();
        static bool Issue(JsonElement input, string kind, string code = "inspection_failed")
            => CheckRow(input).GetProperty("issues").EnumerateArray().Any(row => Text(row, "target_kind") == kind && Text(row, "code") == code);
        static string? Reason(JsonElement input, string field = "transformations.hooks")
            => input.GetProperty("unavailable_reasons").TryGetProperty(field, out var reason) ? reason.GetString() : null;
        static string? Verdict(JsonElement row) => Text(row, "verdict");
        static string? Code(JsonElement row) => Text(row, "reason_code");
        static string? Method(JsonElement row) => Text(row, "method");

        const string aromaKey = "INITIAL.options.LET_GO";
        const string groveKey = "INITIAL.options.GROUP";
        const string trialKey = "NONDESCRIPT.options.INNOCENT";
        const string heapKey = "INITIAL.options.GRAB";
        const string museumKey = "DISPLAY.options.TAKE";
        var aroma = Open(new AromaOfChaos(), aromaKey);
        var clean = Read(aroma, out _);
        Check(Clear(clean) && Complete(clean) && EffectsOf(clean).Length == 0 &&
            CheckRow(clean).GetProperty("version").GetInt32() == 1, "verified empty entry roster on the wire");
        cards.Add(map);
        var only = Read(aroma, out var markdown);
        var evidence = EffectsOf(only).Single();
        Check(Clear(only) && Complete(only) && only.GetProperty("known").GetBoolean() &&
            Text(evidence, "target_kind") == "deck_card" && Text(evidence, "model_id") == "SPOILS_MAP" &&
            Text(evidence, "owner_id") == "42" && evidence.GetProperty("position").GetInt32() == 2 &&
            Method(evidence) == "AfterCardChangedPiles" && Text(evidence, "effect") == "on_acquire" &&
            Verdict(evidence) == "inactive" && Code(evidence) == "different_card" &&
            markdown.Contains("Hook check: complete") && markdown.Contains("inactive (different_card)"),
            "an owned map's notification is inactive and appears in JSON and Markdown");
        Check(JsonElement.DeepEquals(clean.GetProperty("transformations"), only.GetProperty("transformations")),
            "owned map does not change candidate rows, including weights");
        cards.Add(map2);
        var both = Read(aroma, out _);
        Check(Clear(both) && EffectsOf(both).Select(row => row.GetProperty("position").GetInt32()).SequenceEqual([2, 3]),
            "each map gets its own position");

        foreach (var (relic, reason) in new (RelicModel, string)[]
        {
            (new BookOfFiveRings(), "heal_on_acquire"), (new LuckyFysh(), "gold_on_acquire"),
            (new BingBong(), "duplicate_on_acquire"), (new DarkstonePeriapt(), "curse_max_hp"),
            (new MoltenEgg(), "egg_upgrade"), (new ToxicEgg(), "egg_upgrade"), (new FrozenEgg(), "egg_upgrade"),
            (new FresnelLens(), "enchantment")
        })
        {
            relic.Owner = player;
            player.Relics = [relic];
            var read = Read(aroma, out _);
            var active = EffectsOf(read).Single(row => Verdict(row) == "unresolved");
            Check(Complete(read) && !Clear(read) && Reason(read) == legacy && Code(active) == reason &&
                Text(active, "owner_id") == "42" && active.GetProperty("position").GetInt32() == 0,
                $"the map does not clear {relic.Id.Entry}");
            relic.IsMelted = true;
            Check(Clear(Read(aroma, out _)), $"melted {relic.Id.Entry} is absent from the roster");
        }

        player.Relics = [new HiddenDeckHook { Owner = player }];
        Check(Clear(Read(Open(new TrashHeap(), heapKey), out _)), "a hidden method does not implement the virtual slot");
        player.Relics = [new ReflectionFailureRelic { Owner = player }];
        Check(Clear(Read(Open(new TrashHeap(), heapKey), out _)), "reward-only methods are outside the entry inspection");
        var rejector = new DeckRejector { Owner = player };
        player.Relics = [rejector];
        Check(Clear(Read(Open(new AromaOfChaos(), aromaKey), out _)), "standalone transformation has no rejection hooks");
        foreach (var (model, key) in new (EventModel, string)[] { (new TrashHeap(), heapKey), (new Trial(), trialKey) })
        {
            var read = Read(Open(model, key), out _);
            Check(Complete(read) && !Clear(read) &&
                EffectsOf(read).Where(row => Verdict(row) == "unresolved").Select(Method)
                    .SequenceEqual(["ShouldAddToDeck", "AfterAddToDeckPrevented"]),
                $"{model.Id.Entry} audits rejection and its callback");
        }
        player.Relics = [];

        foreach (var impostor in new CardModel[] { new MapIdCard(), new HiddenMapHook(), new SovereignBlade() })
        {
            (impostor.Owner, impostor.Pile) = (player, player.Deck);
            cards.Add(impostor);
            var read = Read(Open(new TrashHeap(), heapKey), out _);
            Check(Complete(read) && !Clear(read) && Code(EffectsOf(read).Last()) == "unsupported_override",
                $"{impostor.GetType().Name} cannot inherit the proof for SpoilsMap");
            cards.RemoveAt(cards.Count - 1);
        }

        var candidateMap = new SpoilsMap();
        var candidateEnchantment = new HookEnchantment { Card = candidateMap };
        candidateMap.Attached = candidateEnchantment;
        origin.TransformationOptions = [new CardModel("SPOILS_MAP", CardType.Quest), candidateMap, candidateMap];
        another.TransformationOptions = [candidateMap];
        var candidate = Read(Open(new MorphicGrove(), groveKey), out _);
        var newEffects = EffectsOf(candidate).Where(row => Verdict(row) == "unresolved").ToArray();
        Check(Complete(candidate) && !Clear(candidate) && newEffects.Length == 2 &&
            Text(newEffects[0], "target_kind") == "candidate_card" && Text(newEffects[1], "target_kind") == "candidate_enchantment" &&
            newEffects.All(row => Code(row) == "candidate_notification" && row.GetProperty("position").ValueKind == JsonValueKind.Null) &&
            candidate.GetProperty("transformations")[0].GetProperty("candidates")[0].GetProperty("multiplicity").GetInt32() == 3 &&
            candidateMap.Owner == null && ReferenceEquals(candidateMap.Attached, candidateEnchantment),
            "audit before ID grouping, deduplicate evidence across origins, and retain candidate ownership");
        var earlier = new EarlierEntryCard();
        origin.TransformationOptions = [earlier];
        another.TransformationOptions = [target];
        Check(Clear(Read(Open(new AromaOfChaos(), aromaKey), out _)), "a single new card is absent from the pre-add roster");
        var sequential = Read(Open(new MorphicGrove(), groveKey), out _);
        Check(!Clear(sequential) && EffectsOf(sequential).Any(row => Method(row) == "TryModifyCardBeingAddedToDeckLate"),
            "the first of two replacements may listen to the second");
        origin.TransformationOptions = [target, target];
        ModelDb.CardOverride = new Doubt { TransformationOptions = [earlier] };
        var fromDoubt = Read(Open(new Trial(), trialKey), out _);
        ModelDb.CardOverride = null;
        Check(!Clear(fromDoubt) && EffectsOf(fromDoubt).Any(row => Text(row, "model_id") == "EARLIER") &&
            fromDoubt.GetProperty("transformations").GetArrayLength() == 2,
            "inspect candidates possible from the pending Doubt while preserving published original rows");

        player.PotionSlots = [null, new LateEntryPotion { Owner = player }];
        var potion = EffectsOf(Read(Open(new TrashHeap(), heapKey), out _)).Last();
        Check(Text(potion, "target_kind") == "potion" && potion.GetProperty("position").GetInt32() == 1 &&
            Method(potion) == "AfterCardChangedPilesLate", "a Late listener keeps its slot across empty potion slots");
        player.PotionSlots = [];

        int subscriberCalls = 0;
        RunSubscribers.Add(() => { subscriberCalls++; throw EventCardRewardHookProbe.Executed(); });
        aroma = Open(new AromaOfChaos(), aromaKey);
        var external = Read(aroma, out _);
        var book = new BookOfFiveRings { Owner = player };
        player.Relics = [book];
        var mixed = Read(aroma, out _);
        FailRunSubscriberRead = true;
        var unreadable = Read(aroma, out _);
        FailRunSubscriberRead = false;
        RunSubscribers.Clear();
        Check(!Complete(external) && !Clear(external) && Issue(external, "run_subscriber", "external_subscriber") &&
            EffectsOf(external).Length == 2 && !Clear(mixed) && Reason(mixed) != legacy &&
            EffectsOf(mixed).Any(row => Code(row) == "heal_on_acquire") &&
            !Complete(unreadable) && Issue(unreadable, "run_subscriber") && subscriberCalls == 0,
            "external subscribers and unreadable registry stay separate from known effects without executing subscribers");
        player.Relics = new FailingRelicList(book);
        var partial = Read(aroma, out _);
        Check(!Complete(partial) && !Clear(partial) && Issue(partial, "run_roster") &&
            EffectsOf(partial).Any(row => Code(row) == "heal_on_acquire"),
            "a partially read roster keeps earlier effects");
        player.Relics = [];

        var other = new Player(new CardPile([])) { RunState = run, NetId = 71 };
        run.Players = [player, other];
        var otherBook = new BookOfFiveRings { Owner = other };
        other.Relics = [otherBook];
        var foreign = Read(aroma, out _);
        Check(Complete(foreign) && !Clear(foreign) && Text(EffectsOf(foreign).Last(), "owner_id") == "71" &&
            Reason(foreign) != legacy, "another player's relic cannot justify the legacy warning");
        other.IsActiveForHooks = false;
        Check(Clear(Read(aroma, out _)), "inactive players do not provide listeners");
        run.Players = [player];
        player.IsActiveForHooks = false;
        Check(Issue(Read(aroma, out _), "run_context"), "an inactive event owner makes the context incomplete");
        player.IsActiveForHooks = true;
        player.Creature.CombatState = new object();
        Check(Issue(Read(aroma, out _), "run_context"), "the entry inspection covers an out-of-combat context");
        player.Creature.CombatState = null;
        map2.Owner = other;
        var mismatched = Read(aroma, out _);
        Check(Issue(mismatched, "deck_card") && !Clear(mismatched) &&
            Code(EffectsOf(mismatched).Last()) == "unidentified_target", "mismatched ownership is not an inactivity proof");
        map2.Owner = player;
        cards.Add(map2);
        Check(Issue(Read(Open(new TrashHeap(), heapKey), out _), "deck_card"), "duplicate listener instances fail inspection");
        cards.RemoveAt(cards.Count - 1);
        map2.HasBeenRemovedFromState = true;
        Check(EffectsOf(Read(Open(new TrashHeap(), heapKey), out _)).Length == 1, "removed listener is skipped");
        map2.HasBeenRemovedFromState = false;

        foreach (var relic in new RelicModel[] { ModelDb.Relic<ObsidianVice>(), ModelDb.Relic<Thumbscrew>(), ModelDb.Relic<TormentousCollar>() })
        {
            var museum = new MuseumOfTorture { Shown = relic };
            Check(Clear(Read(Open(museum, museumKey, relic), out _)), $"{relic.Id.Entry} adds no deck entry override");
        }
        var unexpected = new DeckRejector();
        var replaced = Read(Open(new MuseumOfTorture { Shown = unexpected }, museumKey, unexpected), out _);
        Check(!Clear(replaced) && Issue(replaced, "relic_offer") &&
            EffectsOf(replaced).Any(row => Text(row, "target_kind") == "relic_offer" && Code(row) == "unidentified_target"),
            "an unexpected displayed relic is not a verified acquisition");
        var missingOffer = Read(Open(new MuseumOfTorture { Shown = ModelDb.Relic<Thumbscrew>() },
            museumKey, ModelDb.Relic<ObsidianVice>()), out _);
        Check(!Clear(missingOffer) && Issue(missingOffer, "relic_offer") &&
            missingOffer.GetProperty("card_candidates").GetArrayLength() > 0, "display mismatch preserves base curse candidates");

        origin.TransformationOptions = [new CardModel("BAD", CardType.Attack) { FailClone = true }];
        aroma = Open(new AromaOfChaos(), aromaKey);
        var unavailable = Read(aroma, out _);
        Check(!Clear(unavailable) && Issue(unavailable, "transformations[0].candidates") &&
            Reason(unavailable, "transformations[0].candidates") != null &&
            unavailable.GetProperty("transformations")[0].GetProperty("candidates").ValueKind == JsonValueKind.Null &&
            EffectsOf(unavailable).Length == 2, "a missing candidate display preserves per-origin diagnostics and map evidence");
        Check(EventCardRewardHookProbe.Calls == hookCalls && player.Gold == 120 && player.Relics.Count == 0 &&
            player.RewardQueue.Count == 0 && ReferenceEquals(map.Pile, player.Deck) &&
            aroma.LocalMutableEvent!.Rng.Next() == new Random(EventModel.RngSeed).Next() &&
            !NEventRoom.Instance!.Buttons[0].Option.WasChosen && NEventRoom.Instance.Buttons[0].Clicks == 0,
            "observation does not execute selection, effects, reward generation, or RNG");
    }
}
