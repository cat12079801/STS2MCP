using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static int _checks;
    private static readonly JsonSerializerOptions WireOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public static void Main()
    {
        CardModel[] cards =
        [
            new("STRIKE_IRONCLAD", CardType.Attack) { IsBasic = true, CanonicalTags = [CardTag.Strike], UpgradeLevel = 1 },
            new("STRIKE_IRONCLAD", CardType.Attack) { IsBasic = true, CanonicalTags = [CardTag.Strike], Eternal = true,
                Attached = new EnchantmentModel("MOMENTUM") },
            new("DEFEND_IRONCLAD", CardType.Skill) { IsBasic = true, CanonicalTags = [CardTag.Defend], Eternal = true },
            new("BASH", CardType.Attack) { IsBasic = true },
            new("QUEST", CardType.Quest),
            new("UNPLAYABLE_SKILL", CardType.Skill) { Unplayable = true }
        ];
        var player = new Player(new CardPile(cards));
        var playerState = PublishDeck(cards);
        var relics = new (RelicModel Relic, string[] ExtraKeys)[]
        {
            (new BeautifulBracelet(), ["can_enchant"]),
            (new ElectricShrymp(), ["can_enchant"]),
            (new NeowsTalisman(), ["tags"]),
            (new LeafyPoultice(), ["tags", "is_transformable"]),
            (new Astrolabe(), ["is_transformable"]),
            (new PandorasBox(), ["is_basic_strike_or_defend", "is_removable"]),
            (new PaelsTooth(), ["is_removable"])
        };

        foreach (var (relic, extraKeys) in relics)
        {
            var (option, snapshot, markdown) = Snapshot(relic, player, playerState);
            string name = relic.GetType().Name;
            var targets = option.GetProperty("deck_targets");
            var rows = targets.GetProperty("rows");
            var deck = snapshot.GetProperty("player").GetProperty("deck");
            Check(targets.GetProperty("known").GetBoolean() && !targets.GetProperty("unavailable_reasons").EnumerateObject().Any(),
                $"{name}: successful observation");
            Check(rows.GetArrayLength() == deck.GetArrayLength(), $"{name}: full deck");
            var keys = new[] { "deck_index", "card_id", "enchantment_id" }.Concat(extraKeys).ToHashSet();
            for (int i = 0; i < cards.Length; i++)
            {
                Check(keys.SetEquals(rows[i].EnumerateObject().Select(property => property.Name)), $"{name}: row keys at {i}");
                Check(rows[i].GetProperty("deck_index").GetInt32() == deck[i].GetProperty("index").GetInt32()
                    && rows[i].GetProperty("card_id").GetString() == deck[i].GetProperty("id").GetString(), $"{name}: deck join at {i}");
            }
            Check(rows[0].GetProperty("enchantment_id").ValueKind == JsonValueKind.Null
                && rows[1].GetProperty("enchantment_id").GetString() == "MOMENTUM", $"{name}: null and attached IDs survive JSON");
            Check(deck[0].GetProperty("upgrade_level").GetInt32() == 1
                && deck[1].GetProperty("upgrade_level").GetInt32() == 0, $"{name}: duplicate IDs have distinct positions and upgrades");
            Check(markdown.Contains($"Deck targets: {cards.Length} deck cards read"), $"{name}: Markdown shows observed count");
            Check(snapshot.GetRawText() == Snapshot(relic, player, playerState).Snapshot.GetRawText(), $"{name}: repeated read is stable");

            var emptyPlayer = new Player(new CardPile(Array.Empty<CardModel>()));
            ModelDb.FailLookup = true; // An empty deck needs no enchantment model lookup.
            var (empty, _, emptyMarkdown) = Snapshot(relic, emptyPlayer, PublishDeck([]));
            ModelDb.FailLookup = false;
            var emptyTargets = empty.GetProperty("deck_targets");
            Check(emptyTargets.GetProperty("known").GetBoolean() && emptyTargets.GetProperty("rows").GetArrayLength() == 0
                && !emptyTargets.GetProperty("unavailable_reasons").EnumerateObject().Any(), $"{name}: empty deck is known");
            Check(emptyMarkdown.Contains("Deck targets: 0 deck cards read"), $"{name}: Markdown distinguishes empty from failure");

            var (hidden, _, hiddenMarkdown) = Snapshot(relic, null, null, isPresentedAncient: false);
            Check(!hidden.TryGetProperty("deck_targets", out _) && hiddenMarkdown.Length == 0, $"{name}: not presented as an Ancient option");
        }

        JsonElement RowsFor(RelicModel relic)
            => Snapshot(relic, player, playerState).Option.GetProperty("deck_targets").GetProperty("rows");
        CheckBools(RowsFor(new BeautifulBracelet()), "can_enchant", [true, false, true, true, false, false]);
        CheckBools(RowsFor(new ElectricShrymp()), "can_enchant", [false, false, true, false, false, false]);
        Check(ModelDb.Enchantment<Swift>().Calls == cards.Length * 3
            && ModelDb.Enchantment<Imbued>().Calls == cards.Length * 3, "uses the respective canonical predicate once per row");
        foreach (var relic in new RelicModel[] { new NeowsTalisman(), new LeafyPoultice() })
        {
            var rows = RowsFor(relic);
            Check(rows[0].GetProperty("tags")[0].GetString() == "Strike" && rows[1].GetProperty("tags")[0].GetString() == "Strike"
                && rows[2].GetProperty("tags")[0].GetString() == "Defend" && rows[3].GetProperty("tags").GetArrayLength() == 0,
                "uses enum names, including duplicate strikes and a Basic non-strike");
        }
        CheckBools(RowsFor(new LeafyPoultice()), "is_transformable", [true, false, false, true, true, true]);
        CheckBools(RowsFor(new Astrolabe()), "is_transformable", [true, false, false, true, true, true]);
        CheckBools(RowsFor(new PandorasBox()), "is_basic_strike_or_defend", [true, true, true, false, false, false]);
        CheckBools(RowsFor(new PandorasBox()), "is_removable", [true, false, false, true, true, true]);
        CheckBools(RowsFor(new PaelsTooth()), "is_removable", [true, false, false, true, true, true]);

        var (other, _, otherMarkdown) = Snapshot(new OtherRelic(), null, null);
        Check(!other.TryGetProperty("deck_targets", out _) && otherMarkdown.Length == 0, "other Ancient relic is outside the contract");
        CheckFailure(Snapshot(new PandorasBox(), player, null), "player.deck");
        CheckFailure(Snapshot(new PandorasBox(), new Player(null), playerState), "player.deck");
        CheckFailure(Snapshot(new PandorasBox(), player, PublishDeck(cards[..^1])), "player.deck");
        var shuffled = cards.ToArray();
        (shuffled[2], shuffled[3]) = (shuffled[3], shuffled[2]);
        CheckFailure(Snapshot(new PandorasBox(), player, PublishDeck(shuffled)), "rows[2].card_id");
        var wrongPosition = PublishDeck(cards);
        ((List<Dictionary<string, object?>>)wrongPosition["deck"]!)[1]["index"] = 0;
        CheckFailure(Snapshot(new PaelsTooth(), player, wrongPosition), "rows[1].card_id");
        cards[1].FailRemovalRead = true;
        CheckFailure(Snapshot(new PaelsTooth(), player, playerState), "rows[1].is_removable");
        cards[1].FailRemovalRead = false;
        cards[1].FailEnchantmentRead = true;
        CheckFailure(Snapshot(new BeautifulBracelet(), player, playerState), "rows[1].enchantment_id");
        cards[1].FailEnchantmentRead = false;
        cards[1].FailTagsRead = true;
        CheckFailure(Snapshot(new LeafyPoultice(), player, playerState), "rows[1].tags");
        cards[1].FailTagsRead = false;
        ModelDb.FailLookup = true;
        CheckFailure(Snapshot(new ElectricShrymp(), player, playerState), "rows[0].can_enchant");
        ModelDb.FailLookup = false;
        Check(RowsFor(new BeautifulBracelet()).GetArrayLength() == cards.Length, "next read recovers independently");

        CheckAncientRemovalOffer<Darv>(new EmptyCage(), "Empty Cage", new Vakuu());
        CheckAncientRemovalOffer<Vakuu>(new PreservedFog(), "Preserved Fog", new Darv());
        CheckAncientRemovalOffer<Neow>(new PreciseScissors(), "Precise Scissors", new Darv());
        CheckAncientRemovalOffer<Neow>(new PrecariousShears(), "Precarious Shears", new Vakuu());
        CheckWiring();
        Console.WriteLine($"Ancient deck targets: {_checks} checks passed.");
        CheckEventBody();
        CheckNeowMap();
        CheckArchitectInput();
        CheckAncientDialogue();
        CheckAncientUpgradePreviews();
        Console.WriteLine("Event body contract checks passed (solo and multiplayer).");
        CheckEventEnchantmentOptions();
        CheckEventDeckOptions();
        CheckEventRandomInputs();
        CheckEventDeckEntryHooks();
        CheckEventCardRewardHooks();
        Console.WriteLine("Event random effect inputs contract checks passed.");
        CheckEventOptionKeys();
        CheckEventRelicOffers();
        CheckCrystalSphereStandardSolo();
        CheckHoverTipFormatting();
        Console.WriteLine("Event option keys and lethal verdict contract checks passed (solo and multiplayer).");
        Console.WriteLine("Event enchantment targets contract checks passed (solo and multiplayer).");
        Console.WriteLine($"AncientDeckTargetsContract: {_checks} checks passed");
    }

    private static void CheckAncientRemovalOffer<TEvent>(RelicModel relic, string name, AncientEventModel otherOwner)
        where TEvent : AncientEventModel, new()
    {
        CardModel[] cards =
        [
            new("STRIKE_IRONCLAD", CardType.Attack) { UpgradeLevel = 1 },
            new("STRIKE_IRONCLAD", CardType.Attack) { Attached = new EnchantmentModel("MOMENTUM") },
            new("CLUMSY", CardType.Curse),
            new("ASCENDERS_BANE", CardType.Curse) { Eternal = true }
        ];
        var run = new RunState();
        var player = new Player(new CardPile(cards)) { RunState = run };
        run.Players = [player];
        var canonical = new TEvent();
        var local = new TEvent { CanonicalInstance = canonical, Owner = player };
        var room = new EventRoom(canonical, local);
        run.CurrentRoom = room;
        var option = new EventOption(new(name), new("削除")) { Relic = relic };
        var button = new NEventOptionButton(option) { Event = local };
        var layout = new NAncientEventLayout();
        var ui = new NEventRoom { Layout = layout, Buttons = [button] };
        NEventRoom.Instance = ui;
        var playerState = PublishDeck(cards);

        (JsonElement Option, JsonElement Snapshot, string Markdown) Read(EventRoom? current = null)
        {
            BeginStateWarnings();
            var state = BuildEventState(current ?? room, run, player, playerState);
            EndStateWarnings(state);
            var markdown = new StringBuilder();
            FormatEventMarkdown(markdown, state);
            var snapshot = JsonSerializer.SerializeToElement(state, WireOptions);
            return (snapshot.GetProperty("options")[0], snapshot, markdown.ToString());
        }

        void Absent(string reason, EventRoom? current = null)
            => Check(!Read(current).Option.TryGetProperty("deck_targets", out _), reason);

        local.CurrentOptions = [option];
        var offered = Read();
        Check(offered.Option.TryGetProperty("deck_targets", out var targets),
            $"{name}: the available option publishes deck_targets");
        Check(targets.GetProperty("known").GetBoolean() && !targets.GetProperty("unavailable_reasons").EnumerateObject().Any(),
            $"{name} has a verified local deck");
        var rows = targets.GetProperty("rows");
        Check(rows.EnumerateArray().Select(row => row.GetProperty("deck_index").GetInt32()).SequenceEqual([0, 1, 2, 3])
            && rows.EnumerateArray().Select(row => row.GetProperty("card_id").GetString()).SequenceEqual(cards.Select(card => card.Id.Entry)),
            $"{name} joins every public deck position and ID");
        Check(rows[0].GetProperty("enchantment_id").ValueKind == JsonValueKind.Null
            && rows[1].GetProperty("enchantment_id").GetString() == "MOMENTUM", $"{name} includes the enchantment ID");
        CheckBools(rows, "is_removable", [true, true, true, false]);

        button.Visible = false;
        Absent($"hidden button has no {name} targets");
        button.Visible = true;
        button.IsEnabled = false;
        Absent($"disabled button has no {name} targets");
        button.IsEnabled = true;
        layout.Hitbox!.Visible = layout.Hitbox.IsEnabled = true;
        Absent($"dialogue has no {name} targets");
        layout.Hitbox.Visible = layout.Hitbox.IsEnabled = false;
        option.WasChosen = true;
        Absent($"used button has no {name} targets");
        option.WasChosen = false;
        foreach (var invalid in new[] { option with { IsLocked = true }, option with { IsProceed = true } })
        {
            local.CurrentOptions = [invalid];
            ui.Buttons = [new(invalid) { Event = local }];
            Absent($"locked and proceed options have no {name} targets");
        }
        ui.Buttons = [button];
        local.CurrentOptions = [option with { }];
        Absent($"a stale button has no {name} targets");
        local.CurrentOptions = [option];
        local.Owner = new Player(player.Deck) { NetId = 2, RunState = run };
        Absent($"another player's offer has no {name} targets");
        local.Owner = player;
        local.IsFinished = true;
        Absent($"the finished event has no {name} targets");
        local.IsFinished = false;
        RunManager.Instance.IsChangingRooms = true;
        Absent($"changing rooms has no {name} targets");
        RunManager.Instance.IsChangingRooms = false;
        run.GameMode = GameMode.Blitz;
        Absent($"Blitz has no {name} targets");
        run.GameMode = GameMode.Standard;
        var other = new AncientEventModel(new("OTHER"), new("別のエンシェント")) { Owner = player, CurrentOptions = [option] };
        var otherRoom = new EventRoom(other, other);
        run.CurrentRoom = otherRoom;
        button.Event = other;
        Absent($"another Ancient has no {name} targets", otherRoom);
        otherOwner.CanonicalInstance = otherOwner;
        otherOwner.Owner = player;
        otherOwner.CurrentOptions = [option];
        var swappedRoom = new EventRoom(otherOwner, otherOwner);
        run.CurrentRoom = swappedRoom;
        button.Event = otherOwner;
        Absent($"{name} offered by the other removal relic's Ancient has no targets", swappedRoom);
        run.CurrentRoom = room;
        button.Event = local;

        playerState = PublishDeck(cards[..^1]);
        CheckFailure(Read(), "player.deck", optionIndex: 0);
        playerState = PublishDeck(cards);
        var published = (List<Dictionary<string, object?>>)playerState["deck"]!;
        published[1]["index"] = 0;
        CheckFailure(Read(), "rows[1].card_id", optionIndex: 0);
        published[1]["index"] = 1;
        published[1]["id"] = "DEFEND_IRONCLAD";
        CheckFailure(Read(), "rows[1].card_id", optionIndex: 0);
        published[1]["id"] = cards[1].Id.Entry;
        cards[2].FailRemovalRead = true;
        CheckFailure(Read(), "rows[2].is_removable", optionIndex: 0);
        cards[2].FailRemovalRead = false;
        Check(offered.Snapshot.GetRawText() == Read().Snapshot.GetRawText(), $"{name} recovers after read errors");
        NEventRoom.Instance = null;
    }

    private static Dictionary<string, object?> PublishDeck(IReadOnlyList<CardModel> cards) => new()
    {
        ["deck"] = cards.Select((card, index) => new Dictionary<string, object?>
        {
            ["index"] = index, ["id"] = card.Id.Entry, ["upgrade_level"] = card.UpgradeLevel
        }).ToList()
    };

    private static (JsonElement Option, JsonElement Snapshot, string Markdown) Snapshot(RelicModel relic,
        Player? player, Dictionary<string, object?>? playerState, bool isPresentedAncient = true)
    {
        BeginStateWarnings();
        var option = new Dictionary<string, object?> { ["index"] = 2 };
        AttachAncientDeckTargets(option, isPresentedAncient, relic, player, playerState);
        var state = new Dictionary<string, object?> { ["option"] = option, ["player"] = playerState };
        EndStateWarnings(state);
        var markdown = new StringBuilder();
        FormatAncientDeckTargetsMarkdown(markdown, option);
        var snapshot = JsonSerializer.SerializeToElement(state, WireOptions);
        return (snapshot.GetProperty("option"), snapshot, markdown.ToString());
    }

    private static void CheckFailure((JsonElement Option, JsonElement Snapshot, string Markdown) result, string path, int optionIndex = 2)
    {
        var targets = result.Option.GetProperty("deck_targets");
        Check(!targets.GetProperty("known").GetBoolean() && targets.GetProperty("rows").GetArrayLength() == 0,
            $"{path}: a failure never publishes partial rows");
        Check(targets.GetProperty("unavailable_reasons").TryGetProperty(path, out var reason)
            && reason.GetString()!.StartsWith("InvalidOperationException"), $"{path}: reports the failing field");
        Check(result.Snapshot.GetProperty("warnings")[0].GetString()!.StartsWith($"event.options[{optionIndex}].deck_targets.{path}:"),
            $"{path}: warning identifies option and field");
        Check(result.Markdown.Contains($"Deck targets: unavailable ({path})"), $"{path}: Markdown reports the failure");
    }

    private static void CheckBools(JsonElement rows, string key, bool[] expected)
        => Check(rows.EnumerateArray().Select(row => row.GetProperty(key).GetBoolean()).SequenceEqual(expected), key);

    private static void CheckWiring()
    {
        string Source(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Sources", $"McpMod.{name}.cs"));
        string state = Source("StateBuilder");
        string multiplayer = Source("MultiplayerState");
        string markdown = Source("Formatting");
        string headless = Source("HeadlessRun");
        Check(state.Contains("FindAll<NEventOptionButton>(uiRoom)") && state.Contains("var opt = button.Option;")
            && state.Contains("if (opt.Relic is { } relic)")
            && state.Contains("AttachAncientDeckTargets(optData, isAncient && !inDialogue && !opt.WasChosen &&")
            && state.Contains("IsNodeVisible(button) && IsAncientDeckOfferInScope(index, button, eventRoom, runState, localPlayer)")
            && state.Contains("relic, localPlayer, playerState);"), "event reader follows only presented UI relics");
        const string publishedPlayer = "result.GetValueOrDefault(\"player\") as Dictionary<string, object?>);";
        Check(state.Contains("result[\"event\"] = BuildEventState(visibleEventRoom, runState, localPlayer,") && state.Contains(publishedPlayer)
            && multiplayer.Contains("result[\"event\"] = BuildMultiplayerEventState(visibleEventRoom, runState, localPlayer,")
            && multiplayer.Contains(publishedPlayer) && multiplayer.Contains("var state = BuildEventState(eventRoom, runState, localPlayer, playerState);"),
            "both event builders pass the published local player with the event");
        Check(headless.Contains("state[\"event\"] = BuildEventState((EventRoom)run.CurrentRoom!, run, player, playerState);")
            && state.Contains("HeadlessEventButtons(eventRoom)"), "headless reads the same event builder with the public deck");
        Check(markdown.Contains("FormatAncientDeckTargetsMarkdown(sb, opt);"), "event Markdown formats the option's observation");
    }

    private static void Check(bool condition, string message)
    {
        _checks++;
        if (!condition) throw new InvalidOperationException(message);
    }
}
