using System.Reflection;
using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Timeline.Epochs;
using Row = System.Collections.Generic.Dictionary<string, object?>;

namespace STS2_MCP;

public static partial class McpMod
{
    private static readonly MethodInfo ShallowCloneMethod =
        typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;

    private static int _checks;

    private static void Main()
    {
        CheckBuilderEntries();
        CheckStableContext();
        CheckMissingValues();
        CheckDeckPredicates();
        CheckScope();
        Check(ForbiddenGameRead.Count == 0, "no private state, effects or subscribers were accessed");
        Console.WriteLine($"Map event context contract passed ({_checks} checks)");
    }

    private static void CheckBuilderEntries()
    {
        string ReadSource(string section) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
            "Sources", $"McpMod.{section}.cs")).ReplaceLineEndings("\n");
        string live = ReadSource("StateBuilder");
        Check(live.Contains("AddResolvingState(result, result.GetValueOrDefault(\"state_type\")?.ToString(), combatBoundaryReason);\n"
            + "        AttachMapEventContext(result, runState, localPlayer);"), "live: common reader after the resolving flag");
        string headless = ReadSource("HeadlessRun");
        Check(headless.Contains("state[\"is_resolving\"] = preparing;\n"
            + "        if (preparing) state[\"resolving_reasons\"] = new List<string> { \"reward_potion_preparation_pending\" };\n"
            + "        AttachMapEventContext(state, run, player);"), "headless: common reader after the resolving flag");
        Check(!ReadSource("MultiplayerState").Contains("AttachMapEventContext("), "multiplayer builder has no call");
        Check(ReadSource("Formatting").Contains("FormatMapEventContextMarkdown(sb, map);"), "map markdown calls the context formatter");
    }

    private static void CheckStableContext()
    {
        var (run, player) = CreateRun();
        var empty = Observe(run, player);
        Check(((string[])empty["visited_event_ids"]!).Length == 0 && Reasons(empty).Count == 0, "known empty visited set");
        Check(Value(empty, "non_fool_pool_count", 0) && Value(empty, "tradable_count", 0)
            && Value(empty, "has_event_pet", false), "known empty player inputs");
        CheckDeck(empty, 0, 0, 0, 0, 0, false, false, false);

        var eventIds = new ModelId[] { new("EVENT", "THIS_OR_THAT"), new("EVENT", "Z_EVENT"), new("EVENT", "A_EVENT") };
        run.VisitedEventIds = eventIds.Append(eventIds[0]);
        run.UnlockState.Epochs[typeof(Event1Epoch)] = true;
        run.UnlockState.Epochs[typeof(Event3Epoch)] = true;
        player.UnlockState.Epochs[typeof(Event2Epoch)] = true;
        player.UnlockState.CharacterCardPools = [new FoolCardPool(), new CardPoolModel(), new CardPoolModel()];
        player.Relics.Add(new() { Owner = player, Tradable = true });
        player.Relics.Add(new() { Owner = player, AddsPet = true });

        var state = BuildState(player);
        var map = (Row)state["map"]!;
        var previousKeys = map.Keys.ToArray();
        var previousValues = JsonSerializer.Serialize(map);
        AttachMapEventContext(state, run, player);
        var context = (Row)map[MapEventContextKey]!;
        Check(Value(context, "region_id", "UNDERDOCKS") && Value(context, "non_fool_pool_count", 2),
            "region and owner's non-Fool count");
        Check(((string[])context["visited_event_ids"]!).SequenceEqual(new[] { "A_EVENT", "THIS_OR_THAT", "Z_EVENT" }),
            "ordinal set with no insertion order or duplicates");
        Check(Value(Section(context, "epochs"), "EVENT1_EPOCH", true)
            && Value(Section(context, "epochs"), "EVENT2_EPOCH", false)
            && Value(Section(context, "epochs"), "EVENT3_EPOCH", true), "run epochs, independent of player unlocks");
        Check(Value(context, "has_event_pet", true) && Value(context, "tradable_count", 1), "AddsPet and tradable inventory");
        Check(JsonSerializer.Serialize(previousKeys.ToDictionary(key => key, key => map[key])) == previousValues,
            "the existing map fields, including potion input and current-act history, are untouched");

        var first = JsonSerializer.Serialize(context);
        run.VisitedEventIds = eventIds.Reverse();
        Check(JsonSerializer.Serialize(Observe(run, player)) == first, "stable context with reversed enumeration");
        run.Act = new(new("ACT", "HIVE"));
        var nextAct = Observe(run, player);
        Check(Value(nextAct, "region_id", "HIVE") && ((string[])nextAct["visited_event_ids"]!).SequenceEqual(
            (string[])context["visited_event_ids"]!), "the set survives a region change");

        var markdown = new StringBuilder();
        FormatMapEventContextMarkdown(markdown, map);
        Check(markdown.ToString().Contains("UNDERDOCKS") && markdown.ToString().Contains("A_EVENT, THIS_OR_THAT, Z_EVENT")
            && markdown.ToString().Contains("EVENT2_EPOCH = locked"), "markdown summarizes the observed fields");
    }

    private static void CheckMissingValues()
    {
        var (run, player) = CreateRun();
        run.VisitedEventIds = FailingHistory();
        run.UnlockState.FailingEpoch = typeof(Event2Epoch);
        run.UnlockState.Epochs[typeof(Event3Epoch)] = true;
        player.UnlockState.CharacterCardPools = [null!];
        player.Relics.Add(new() { Owner = player, TradableThrows = true });
        var context = Observe(run, player);
        CheckMissing(context, "visited_event_ids", "read_failed");
        CheckMissing(context, "epochs.EVENT2_EPOCH", "read_failed");
        CheckMissing(context, "non_fool_pool_count", "read_failed");
        CheckMissing(context, "tradable_count", "read_failed");
        Check(Value(Section(context, "epochs"), "EVENT3_EPOCH", true) && Value(context, "region_id", "UNDERDOCKS")
            && Value(context, "has_event_pet", false), "independent successful fields survive failures");
        var markdown = new StringBuilder();
        FormatMapEventContextMarkdown(markdown, new() { [MapEventContextKey] = context });
        Check(markdown.ToString().Contains("visited_event_ids (read_failed)") && !markdown.ToString().Contains("detail"),
            "markdown shows fixed diagnostic codes");
        Check(!JsonSerializer.Serialize(context).Contains("detail"), "exception text stays out of JSON");

        foreach (var badId in new ModelId[] { new("RELIC", "A"), new("EVENT", " "), null! })
        {
            run.VisitedEventIds = [new("EVENT", "THIS_OR_THAT"), badId];
            CheckMissing(Observe(run, player), "visited_event_ids", "read_failed");
        }
        run.Act = new(new("ACT", "UNKNOWN"));
        CheckMissing(Observe(run, player), "region_id", "read_failed");

        player.Relics.Clear();
        player.Relics.Add(new() { Owner = new Player() });
        context = Observe(run, player);
        CheckMissing(context, "has_event_pet", "owned_relics_unverified");
        CheckMissing(context, "tradable_count", "owned_relics_unverified");

        static IEnumerable<ModelId> FailingHistory()
        {
            yield return new("EVENT", "THIS_OR_THAT");
            throw new InvalidOperationException("history detail");
        }
    }

    private static void CheckDeckPredicates()
    {
        var (run, player) = CreateRun();
        var both = new CardModel("DUAL") { CanonicalTags = [CardTag.Strike, CardTag.Defend] };
        var eternal = new CardModel("ETERNAL") { CanonicalTags = [CardTag.Strike], CanonicalKeywords = [CardKeyword.Eternal] };
        var unplayable = new CardModel("UNPLAYABLE") { CanonicalTags = [CardTag.Defend], CanonicalKeywords = [CardKeyword.Unplayable, CardKeyword.Exhaust] };
        var enchanted = new CardModel("ENCHANTED") { CanonicalTags = [CardTag.Strike], Enchantment = new PerfectFit(),
            CanonicalKeywords = [CardKeyword.Exhaust] };
        var exhaust = new CardModel("EXHAUST") { Rarity = CardRarity.Common, CanonicalKeywords = [CardKeyword.Exhaust] };
        var globalExhaust = new CardModel("GLOBAL") { Rarity = CardRarity.Common, GlobalKeywords = [CardKeyword.Exhaust] };
        var egg = new ByrdonisEgg { Type = CardType.Quest, Rarity = CardRarity.Common };

        SetDeck(player, both, eternal, unplayable, enchanted, exhaust, egg);
        var first = Observe(run, player);
        CheckDeck(first, 5, 5, 3, 2, 2, true, true, true);
        Check(Value(first, "has_event_pet", true), "ByrdonisEgg is an event pet");
        Check(JsonSerializer.Serialize(Observe(run, player)) == JsonSerializer.Serialize(first), "continuous reads agree");
        Check(player.Deck.Cards.SequenceEqual(new CardModel[] { both, eternal, unplayable, enchanted, exhaust, egg })
            && player.Deck.Cards.All(card => card.CachesPristine), "no real card reorder or cache initialization");

        SetDeck(player, unplayable, enchanted, egg);
        CheckDeck(Observe(run, player), 3, 3, 2, 1, 1, false, false, false);
        SetDeck(player, eternal);
        CheckDeck(Observe(run, player), 0, 0, 0, 0, 0, true, true, false);
        SetDeck(player, globalExhaust);
        CheckDeck(Observe(run, player), 1, 1, 0, 0, 0, false, true, false);

        SetDeck(player, both, new CardModel("BAD_TAG") { TagsThrow = true });
        var brokenTag = Observe(run, player);
        foreach (string key in new[] { "strike_count", "defend_count", "can_spiral" })
            CheckMissing(brokenTag, $"deck.{key}", "read_failed");
        Check(Value(Section(brokenTag, "deck"), "removable_basic_count", 2) && Value(Section(brokenTag, "deck"), "can_perfect_fit", true),
            "tag read failure only affects tag-dependent facts");

        SetDeck(player, new CardModel("BAD_TYPE") { Type = (CardType)(-1) });
        var brokenType = Observe(run, player);
        foreach (string key in new[] { "can_spiral", "can_perfect_fit", "can_souls_power" })
            CheckMissing(brokenType, $"deck.{key}", "read_failed");

        SetDeck(player, both);
        CheckDeckUnverified(Observe(run, player, state => Section(state, "player")["deck_count"] = 0));
        CheckDeckUnverified(Observe(run, player, state =>
            ((List<Row>)Section(state, "player")["deck"]!)[0]["index"] = 1));
        both.OtherPile = new(PileType.Draw);
        CheckDeckUnverified(Observe(run, player));
        both.OtherPile = null;
        both.Owner = new Player();
        CheckDeckUnverified(Observe(run, player));
        SetDeck(player, both, both);
        CheckDeckUnverified(Observe(run, player));
        SetDeck(player, both);
        both.CombatState = new object();
        CheckDeckUnverified(Observe(run, player));

        static void CheckDeckUnverified(Row context)
        {
            Check(Section(context, "deck").Count == 8, "unverified deck retains all fields");
            foreach (var key in Section(context, "deck").Keys)
                CheckMissing(context, $"deck.{key}", "published_deck_unverified");
            CheckMissing(context, "has_event_pet", "published_deck_unverified");
            Check(Value(context, "tradable_count", 0), "deck failure leaves relic count alone");
        }
    }

    private static void CheckScope()
    {
        var (run, player) = CreateRun();
        CheckOmitted(state => state["is_resolving"] = true, "resolving");
        CheckOmitted(state => state.Remove("is_resolving"), "missing resolving flag");
        CheckOmitted(state => Section(state, "map")["travel_enabled"] = false, "travel disabled");
        CheckOmitted(state => Section(state, "map").Remove("travel_enabled"), "missing travel flag");
        CheckOmitted(state => Section(state, "map")["next_options"] = new List<Row>(), "no next options");
        CheckOmitted(state => state["battle"] = new Row(), "battle");
        CheckOmitted(state => state["state_type"] = "event", "event");
        var nested = BuildState(player);
        var nestedMap = Section(nested, "map");
        nested.Remove("map");
        nested["state_type"] = "event";
        nested["event"] = new Row { ["map"] = nestedMap };
        AttachMapEventContext(nested, run, player);
        Check(!nestedMap.ContainsKey(MapEventContextKey), "Neow's embedded map");

        RunManager.Instance.IsChangingRooms = true;
        CheckOmitted(null, "room change");
        RunManager.Instance.IsChangingRooms = false;
        RunManager.Instance.NetService = new(NetGameType.Host);
        CheckOmitted(null, "multiplayer host with one remaining player");
        RunManager.Instance.NetService = new(NetGameType.Singleplayer);
        run.Players.Add(new Player());
        CheckOmitted(null, "multiple players");
        run.Players.RemoveAt(1);
        player.IsActiveForHooks = false;
        CheckOmitted(null, "inactive for hooks");
        player.IsActiveForHooks = true;
        run.GameMode = GameMode.Daily;
        CheckOmitted(null, "daily run");
        run.GameMode = GameMode.Standard;
        run.IsCustomGame = true;
        CheckOmitted(null, "custom run");
        run.IsCustomGame = false;

        CheckAllMissing(Observe(run, player, suppliedPlayer: new Player { RunState = run }), "local_player_mismatch");
        LocalContext.NetId = 999;
        CheckAllMissing(Observe(run, player), "local_player_mismatch");
        LocalContext.NetId = player.NetId;
        player.RunState = new RunState();
        CheckAllMissing(Observe(run, player), "local_player_mismatch");
        player.RunState = run;
        RunManager.Instance.Run = new RunState();
        CheckAllMissing(Observe(run, player), "run_mismatch");
        RunManager.Instance.Run = run;
        RunManager.Instance.NetService = null;
        CheckAllMissing(Observe(run, player), "session_unavailable");

        void CheckOmitted(Action<Row>? alter, string name)
        {
            var state = BuildState(player);
            alter?.Invoke(state);
            AttachMapEventContext(state, run, player);
            Check(!Section(state, "map").ContainsKey(MapEventContextKey), name);
        }

        static void CheckAllMissing(Row context, string reason)
        {
            Check(Reasons(context).Count == 16, "every unavailable path is identified");
            foreach (var key in Reasons(context).Keys)
                CheckMissing(context, key, reason);
        }
    }

    private static (RunState Run, Player Player) CreateRun()
    {
        var run = new RunState();
        var player = new Player { RunState = run };
        run.Players.Add(player);
        LocalContext.NetId = player.NetId;
        RunManager.Instance.Run = run;
        RunManager.Instance.IsChangingRooms = false;
        RunManager.Instance.NetService = new(NetGameType.Singleplayer);
        return (run, player);
    }

    private static void SetDeck(Player player, params CardModel[] cards)
    {
        player.Deck.Cards.Clear();
        foreach (var card in cards)
        {
            card.Owner = player;
            player.Deck.Cards.Add(card);
        }
    }

    private static Row BuildState(Player player) => new()
    {
        ["state_type"] = "map",
        ["is_resolving"] = false,
        ["map"] = new Row
        {
            ["travel_enabled"] = true,
            ["next_options"] = new List<Row> { new() { ["type"] = "Ancient" } },
            ["potion_reward_context"] = new Row { ["input_id"] = "map-potion/abc" },
            ["encounters_seen"] = new Row { ["event"] = new[] { "DARV" } }
        },
        ["player"] = new Row
        {
            ["deck_count"] = player.Deck.Cards.Count,
            ["deck"] = player.Deck.Cards.Select((card, index) => new Row { ["id"] = card.Id.Entry, ["index"] = index }).ToList()
        }
    };

    private static Row Observe(RunState run, Player player, Action<Row>? alter = null, Player? suppliedPlayer = null)
    {
        var state = BuildState(player);
        alter?.Invoke(state);
        AttachMapEventContext(state, run, suppliedPlayer ?? player);
        return Section(Section(state, "map"), MapEventContextKey);
    }

    private static Row Section(Row row, string key) => (Row)row[key]!;
    private static Dictionary<string, string> Reasons(Row row) => (Dictionary<string, string>)row["unavailable_reasons"]!;
    private static bool Value(Row row, string key, object? expected) =>
        row.TryGetValue(key, out var actual) && Equals(actual, expected);

    private static void CheckMissing(Row context, string path, string reason)
    {
        var parts = path.Split('.');
        var section = parts.Length == 1 ? context : Section(context, parts[0]);
        Check(Value(section, parts[^1], null) && Reasons(context).GetValueOrDefault(path) == reason, $"missing {path} ({reason})");
    }

    private static void CheckDeck(Row context, int removable, int transformable, int basic, int strike, int defend,
        bool spiral, bool perfectFit, bool soulsPower)
    {
        var deck = Section(context, "deck");
        Check(Value(deck, "removable_count", removable), "removable count");
        Check(Value(deck, "transformable_count", transformable), "transformable count");
        Check(Value(deck, "removable_basic_count", basic), "removable Basic count");
        Check(Value(deck, "strike_count", strike) && Value(deck, "defend_count", defend), "underlying tags counted separately");
        Check(Value(deck, "can_spiral", spiral), "Spiral eligibility");
        Check(Value(deck, "can_perfect_fit", perfectFit), "Perfect Fit eligibility");
        Check(Value(deck, "can_souls_power", soulsPower), "Soul's Power eligibility");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        _checks++;
    }
}
