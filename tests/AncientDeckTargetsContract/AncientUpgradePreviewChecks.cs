using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.HoverTips;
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
    // sts2#2545: while an Ancient's blessings are offered, player.deck carries the same upgrade_preview as at a Smith.
    private static void CheckAncientUpgradePreviews()
    {
        int initialChecks = _checks;
        CardModel[] cards =
        [
            new("STRIKE_IRONCLAD", CardType.Attack) { IsBasic = true, UpgradeLevel = 1 },
            new("STRIKE_IRONCLAD", CardType.Attack) { IsBasic = true, Attached = new EnchantmentModel("MOMENTUM") },
            new("SEARING_BLOW", CardType.Attack) { UpgradeLevel = 1, MaxUpgradeLevel = 3, StarCost = "X" },
            new("ASCENDERS_BANE", CardType.Curse) { Eternal = true, MaxUpgradeLevel = 0 }
        ];
        var run = new RunState();
        var player = new Player(new CardPile(cards)) { RunState = run };
        run.Players = [player];
        foreach (var card in cards)
        {
            card.Owner = player;
            card.Pile = player.Deck;
        }
        var canonical = new AncientEventModel(new("NEOW"), new("ネオー"));
        var local = new AncientEventModel(new("NEOW"), new("ネオー")) { CanonicalInstance = canonical, Owner = player };
        var room = new EventRoom(canonical, local);
        run.CurrentRoom = room;
        var layout = new NAncientEventLayout();
        var ui = new NEventRoom { Layout = layout };
        NEventRoom.Instance = ui;

        void Offer(params EventOption[] options)
        {
            local.CurrentOptions = options;
            ui.Buttons = options.Select(option => new NEventOptionButton(option) { Event = local }).ToArray();
        }

        (JsonElement Event, JsonElement Deck, JsonElement State, string Markdown) Read(
            Action<Dictionary<string, object?>>? alterDeck = null, bool multiplayer = false)
        {
            BeginStateWarnings();
            var playerState = new Dictionary<string, object?>();
            AddDeckState(playerState, player, inCombat: false);
            alterDeck?.Invoke(playerState);
            var evt = multiplayer ? BuildMultiplayerEventState(room, run, player, playerState)
                : BuildEventState(room, run, player, playerState);
            var state = new Dictionary<string, object?> { ["event"] = evt, ["player"] = playerState };
            EndStateWarnings(state);
            var markdown = new StringBuilder();
            if (alterDeck == null) FormatMasterDeckMarkdown(markdown, playerState);
            var json = JsonSerializer.SerializeToElement(state, WireOptions);
            return (json.GetProperty("event"), json.GetProperty("player").GetProperty("deck"), json, markdown.ToString());
        }

        static bool HasPreview(JsonElement row) => row.TryGetProperty("upgrade_preview", out _);
        void Absent(string reason)
        {
            var read = Read();
            Check(!read.Deck.EnumerateArray().Any(HasPreview) && !read.Event.TryGetProperty("unavailable_reasons", out _),
                $"no upgrade_preview and no failure: {reason}");
        }

        // The blessing itself does not matter: OtherRelic has no deck_targets.
        var blessing = new EventOption(new("Other"), new("本文")) { Relic = new OtherRelic() };
        Offer(blessing);
        foreach (bool multiplayer in new[] { false, true })
        {
            var read = Read(multiplayer: multiplayer);
            Check(read.Deck.EnumerateArray().Select(HasPreview).SequenceEqual([false, true, true, false]),
                "every upgradable card has upgrade_preview; a card at its cap omits it");
            var preview = read.Deck[2].GetProperty("upgrade_preview");
            Check(preview.EnumerateObject().Select(pair => pair.Name).ToHashSet().SetEquals(
                new[] { "name", "cost", "star_cost", "description", "keywords" })
                && preview.GetProperty("description").GetString() == "Next level 2" && preview.GetProperty("star_cost").GetString() == "X"
                && read.Deck[1].GetProperty("upgrade_preview").GetProperty("star_cost").ValueKind == JsonValueKind.Null,
                "same keys as the other deck previews, one level up");
            Check(!read.Deck[1].TryGetProperty("tags", out _) && !read.Deck[1].TryGetProperty("is_removable", out _)
                && !read.Event.GetProperty("options")[0].TryGetProperty("deck_targets", out _)
                && !read.Event.TryGetProperty("unavailable_reasons", out _) && !read.State.TryGetProperty("warnings", out _),
                "only the preview is added, without warnings");
            if (!multiplayer) Check(read.Markdown.Contains("Next level 2"), "the deck Markdown shows the preview");
        }
        Check(cards[1].UpgradeLevel == 0 && cards[2].UpgradeLevel == 1 && cards.All(card => !card.TagsInitialized)
            && ReferenceEquals(cards[1].Owner, player) && cards[1].Attached!.Id.Entry == "MOMENTUM" && !blessing.WasChosen,
            "the live deck and the offer do not change");
        Check(Read().State.GetRawText() == Read().State.GetRawText(), "a repeated read is stable");

        foreach (var (path, fail) in new (string, Action<bool>)[]
        {
            ("upgrade_preview", value => cards[2].FailClone = value),
            ("upgrade_preview.description", value => cards[2].FailUpgradedDescription = value),
            ("upgrade_preview.cost", value => cards[2].FailUpgradedCost = value)
        })
        {
            fail(true);
            var read = Read();
            Check(read.Deck[2].GetProperty("upgrade_preview").ValueKind == JsonValueKind.Null
                && read.Deck[2].GetProperty("unavailable_reasons").TryGetProperty(path, out _)
                && read.State.GetProperty("warnings").EnumerateArray().Any(w => w.GetString()!.StartsWith($"player.deck[2].{path}:"))
                && read.Deck[1].GetProperty("upgrade_preview").ValueKind == JsonValueKind.Object,
                $"{path}: null with a reason on that row only");
            fail(false);
        }

        void DeckFailed((JsonElement Event, JsonElement Deck, JsonElement State, string Markdown) read, string path)
            => Check(!read.Deck.EnumerateArray().Any(HasPreview)
                && read.Event.GetProperty("unavailable_reasons").TryGetProperty(path, out _)
                && read.State.GetProperty("warnings").EnumerateArray().Any(w => w.GetString()!.StartsWith($"event.{path}:")),
                $"{path}: an unverified deck gets no preview and the event reports why");
        DeckFailed(Read(state => state["deck_count"] = 0), "player.deck_count");
        DeckFailed(Read(state => ((List<Dictionary<string, object?>>)state["deck"]!)[1]["id"] = "OTHER"), "player.deck[1].id");
        cards[1].Owner = new Player(player.Deck);
        DeckFailed(Read(), "player.deck[1].owner");
        cards[1].Owner = player;

        ui.Buttons[0].Visible = false;
        Absent("hidden button");
        ui.Buttons[0].Visible = true;
        ui.Buttons[0].IsEnabled = false;
        Absent("disabled button");
        ui.Buttons[0].IsEnabled = true;
        layout.Hitbox!.Visible = layout.Hitbox.IsEnabled = true;
        Absent("dialogue");
        layout.Hitbox.Visible = layout.Hitbox.IsEnabled = false;
        blessing.WasChosen = true;
        Absent("chosen blessing");
        blessing.WasChosen = false;
        RunManager.Instance.IsChangingRooms = true;
        Absent("changing rooms");
        RunManager.Instance.IsChangingRooms = false;
        run.GameMode = GameMode.Blitz;
        Absent("Blitz");
        run.GameMode = GameMode.Standard;
        Offer(blessing with { IsLocked = true });
        Absent("locked blessing");
        Offer(new EventOption(new("続ける"), new("本文")) { IsProceed = true });
        Absent("only the proceed option");
        Offer(blessing with { IsLocked = true }, blessing);
        Check(HasPreview(Read().Deck[1]), "one open blessing is enough");

        CheckOrobasRelicTips(Offer, () => Read().Event);
        NEventRoom.Instance = null;
        Console.WriteLine($"Ancient upgrade previews: {_checks - initialChecks} checks passed.");
    }

    // TouchOfOrobas.SetupForPlayer sets StarterRelic, then UpgradedRelic; each setter appends that relic's hover tips.
    private static void CheckOrobasRelicTips(Action<EventOption[]> offer, Func<JsonElement> read)
    {
        HoverTip Tip(string id, string name) => new($"relics.{id}", name, "本文", new OrobasTipRelic(id));
        offer([new EventOption(new("オロバスの指先"), new("本文"))
        {
            Relic = new OtherRelic(),
            HoverTips = [Tip("BURNING_BLOOD", "バーニングブラッド"), Tip("BLACK_BLOOD", "ブラックブラッド")]
        }]);
        Check(read().GetProperty("options")[0].GetProperty("keywords").EnumerateArray()
            .Select(row => row.GetProperty("relic_id").GetString()).SequenceEqual(["BURNING_BLOOD", "BLACK_BLOOD"]),
            "the shown tips name the replaced relic first and its replacement second");
    }
}
