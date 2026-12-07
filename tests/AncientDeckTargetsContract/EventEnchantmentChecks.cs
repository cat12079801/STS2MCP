using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Enchantments;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void CheckEventEnchantmentOptions()
    {
        foreach (bool multiplayer in new[] { false, true })
        {
            CardModel[] cards =
            [
                new("STRIKE", CardType.Attack) { IsBasic = true, CanonicalTags = [CardTag.Strike], UpgradeLevel = 1 },
                new("STRIKE", CardType.Attack) { IsBasic = true, CanonicalTags = [CardTag.Strike] },
                new("DEFEND", CardType.Skill) { IsBasic = true, CanonicalTags = [CardTag.Defend] },
                new("BASH", CardType.Attack),
                new("UNPLAYABLE", CardType.Skill) { IsBasic = true, CanonicalTags = [CardTag.Defend], Unplayable = true },
                new("CURSE", CardType.Curse),
                new("QUEST", CardType.Quest),
                new("STATUS", CardType.Status)
            ];
            var run = new RunState();
            var player = new Player(new CardPile(cards)) { RunState = run };
            var ui = new NEventRoom();
            NEventRoom.Instance = ui;
            var whirlpool = new SpiralingWhirlpool();
            var scriptorium = new WaterloggedScriptorium();
            var local = new EventModel(whirlpool.Id, whirlpool.Title);
            var room = new EventRoom(whirlpool, local);

            EventOption Option(EventModel model, string name, bool locked = false, string page = "INITIAL")
                => new(new("選択肢"), new("説明"))
                { TextKey = $"{model.Id.Entry}.pages.{page}.options.{name}", IsLocked = locked };

            void Show(EventModel canonical, params EventOption[] options)
            {
                local = new EventModel(canonical.Id, canonical.Title) { CanonicalInstance = canonical, Owner = player };
                room = new EventRoom(canonical, local);
                run.CurrentRoom = room;
                local.CurrentOptions = options.Where(opt => !opt.IsProceed).ToArray();
                ui.Buttons = options.Select(opt => new NEventOptionButton(opt) { Event = local }).ToArray();
            }

            (JsonElement Options, JsonElement State, string Markdown) Read(
                Action<Dictionary<string, object?>>? alterDeck = null)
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
                FormatEventMarkdown(markdown, evt);
                var json = JsonSerializer.SerializeToElement(state, WireOptions);
                return (json.GetProperty("event").GetProperty("options"), json, markdown.ToString());
            }

            var observe = Option(whirlpool, "OBSERVE");
            var drink = Option(whirlpool, "DRINK");
            Show(whirlpool, observe, drink);
            int spiralCalls = ModelDb.Enchantment<Spiral>().Calls;
            var before = Read();
            CheckKey(before.Options[0], observe);
            CheckKey(before.Options[1], drink);
            Check(!before.Options[1].TryGetProperty("enchantment_targets", out _), "DRINK has no targets");
            CheckTargets(before.Options[0], before.State, "SPIRAL", [0, 1, 2]);
            Check(ModelDb.Enchantment<Spiral>().Calls == spiralCalls + cards.Length, "Spiral reads the game's predicate per card");
            Check(before.Markdown.Contains($"`{observe.TextKey}`") && before.Markdown.Contains(
                "`SPIRAL` targets: [0] `STRIKE`, [1] `STRIKE`, [2] `DEFEND`"), "Markdown has keys and distinct deck positions");
            Check(before.State.GetRawText() == Read().State.GetRawText() && cards.All(card => card.Attached == null),
                "repeated reads leave the deck and option state unchanged");

            var wrongOwner = new Player(player.Deck) { RunState = run };
            local.Owner = wrongOwner;
            CheckFailure(Read(), 0, "owner", "SPIRAL", hasKey: false);
            local.Owner = player;
            run.CurrentRoom = new EventRoom(whirlpool, local);
            CheckFailure(Read(), 0, "event_room", "SPIRAL", hasKey: false);
            run.CurrentRoom = room;
            RunManager.Instance.IsChangingRooms = true;
            CheckFailure(Read(), 0, "event_room", "SPIRAL", hasKey: false);
            RunManager.Instance.IsChangingRooms = false;
            room.LocalEvent = new EventModel(whirlpool.Id, whirlpool.Title) { CanonicalInstance = new SpiralingWhirlpool() };
            CheckFailure(Read(), 0, "local_event", "SPIRAL", hasKey: false);
            room.LocalEvent = new EventModel(whirlpool.Id, whirlpool.Title)
                { CanonicalInstance = whirlpool, Owner = player, CurrentOptions = [observe, drink] };
            CheckFailure(Read(), 0, "button.event", "SPIRAL", hasKey: false);
            room.LocalEvent = local;
            local.CurrentOptions = [observe with { }, drink];
            CheckFailure(Read(), 0, "current_options", "SPIRAL", hasKey: false);
            local.CurrentOptions = [drink, observe];
            CheckFailure(Read(), 0, "current_options", "SPIRAL", hasKey: false);
            local.CurrentOptions = [observe, drink];
            drink.WasChosen = true;
            CheckFailure(Read(), 0, "current_options", "SPIRAL", hasKey: false);
            drink.WasChosen = false;
            room.FailLocalRead = true;
            CheckFailure(Read(), 0, "local_event", "SPIRAL", hasKey: false);
            room.FailLocalRead = false;

            room.LocalEvent = new EventModel(whirlpool.Id, whirlpool.Title) { CanonicalInstance = whirlpool, Owner = player };
            ui.Buttons[0].Event = room.LocalEvent;
            CheckFailure(Read(), 0, "current_options", "SPIRAL", hasKey: false);
            Check(!room.LocalEvent.HasInitializedOptions, "uninitialized option list stays uninitialized");
            room.LocalEvent = local;
            ui.Buttons[0].Event = local;

            CheckFailure(Read(deck => deck.Remove("deck")), 0, "player.deck", "SPIRAL");
            static List<Dictionary<string, object?>> Deck(Dictionary<string, object?> playerState)
                => (List<Dictionary<string, object?>>)playerState["deck"]!;
            CheckFailure(Read(deck => Deck(deck).RemoveAt(cards.Length - 1)), 0, "player.deck", "SPIRAL");
            spiralCalls = ModelDb.Enchantment<Spiral>().Calls;
            CheckFailure(Read(deck => Deck(deck)[^1]["id"] = "OTHER"), 0, "player.deck[7].id", "SPIRAL");
            CheckFailure(Read(deck => Deck(deck)[0]["index"] = false), 0, "player.deck[0].index", "SPIRAL");
            Check(ModelDb.Enchantment<Spiral>().Calls == spiralCalls, "the whole deck is matched before the first predicate call");
            ModelDb.FailLookup = true;
            CheckFailure(Read(), 0, "enchantment_id", null);
            ModelDb.FailLookup = false;
            foreach (var card in cards.Take(3))
                card.Attached = new Spiral();
            var empty = Read();
            CheckTargets(empty.Options[0], empty.State, "SPIRAL", []);
            Check(empty.Markdown.Contains("`SPIRAL` targets: 0 eligible cards"), "known empty set has its own Markdown display");
            foreach (var card in cards.Skip(1).Take(2))
                card.Attached = null;

            var ink = Option(scriptorium, "BLOODY_INK");
            var quill = Option(scriptorium, "TENTACLE_QUILL");
            var sponge = Option(scriptorium, "PRICKLY_SPONGE");
            Show(scriptorium, ink, quill, sponge);
            var scroll = Read();
            CheckKey(scroll.Options[0], ink);
            CheckKey(scroll.Options[1], quill);
            CheckKey(scroll.Options[2], sponge);
            Check(!scroll.Options[0].TryGetProperty("enchantment_targets", out _), "BLOODY_INK has no targets");
            CheckTargets(scroll.Options[1], scroll.State, "STEADY", [1, 2, 3]);
            CheckTargets(scroll.Options[2], scroll.State, "STEADY", [1, 2, 3]);
            cards[3].EnchantmentReadFailuresRemaining = 1;
            var partial = Read();
            CheckFailure(partial, 1, "player.deck[3].can_enchant", "STEADY");
            CheckTargets(partial.Options[2], partial.State, "STEADY", [1, 2, 3]);
            CheckTargets(Read().Options[1], scroll.State, "STEADY", [1, 2, 3]);

            var lockedQuill = Option(scriptorium, "TENTACLE_QUILL_LOCKED", locked: true);
            var lockedSponge = Option(scriptorium, "PRICKLY_SPONGE_LOCKED", locked: true);
            Show(scriptorium, ink, lockedQuill, lockedSponge);
            ui.Buttons[1].IsEnabled = false;
            var locked = Read();
            CheckKey(locked.Options[1], lockedQuill);
            CheckKey(locked.Options[2], lockedSponge);
            Check(locked.Options.EnumerateArray().All(row => !row.TryGetProperty("enchantment_targets", out _)),
                "locked keys carry no targets");
            for (int index = 0; index < 2; index++)
            {
                Show(whirlpool, observe, drink);
                if (index == 0)
                    ui.Buttons[0].Visible = false;
                else
                    ui.Buttons[0].IsEnabled = false;
                CheckNoObservation(Read().Options[0]);
            }

            Show(whirlpool, new EventOption(new("続ける"), new(""), IsProceed: true));
            CheckNoObservation(Read().Options[0]);
            Show(whirlpool, Option(whirlpool, "OBSERVE", page: "OTHER"));
            CheckNoObservation(Read().Options[0]);
            Show(new EventModel(new("OTHER"), new("別イベント")), observe);
            CheckNoObservation(Read().Options[0]);
            Show(whirlpool, observe, drink);
            run.GameMode = GameMode.Blitz;
            var blitz = Read();
            foreach (var row in blitz.Options.EnumerateArray())
                CheckNoObservation(row);
            NEventRoom.Instance = null;
        }

        static void CheckKey(JsonElement row, EventOption opt)
            => Check(row.GetProperty("text_key").GetString() == opt.TextKey, $"complete key for {opt.TextKey}");

        static void CheckNoObservation(JsonElement row)
            => Check(!row.TryGetProperty("text_key", out _) && !row.TryGetProperty("enchantment_targets", out _),
                "unpresented or unrelated options add no fields");

        static void CheckTargets(JsonElement option, JsonElement state, string id, int[] expected)
        {
            var targets = option.GetProperty("enchantment_targets");
            Check(targets.GetProperty("known").GetBoolean() && targets.GetProperty("enchantment_id").GetString() == id
                && !targets.GetProperty("unavailable_reasons").EnumerateObject().Any(), $"known {id} candidates");
            var deck = state.GetProperty("player").GetProperty("deck");
            var rows = targets.GetProperty("rows").EnumerateArray().ToArray();
            Check(rows.Select(row => row.GetProperty("deck_index").GetInt32()).SequenceEqual(expected), $"{id} target indices");
            for (int i = 0; i < rows.Length; i++)
                Check(rows[i].EnumerateObject().Count() == 2
                    && rows[i].GetProperty("card_id").GetString() == deck[expected[i]].GetProperty("id").GetString(),
                    $"{id} row maps to the same response's deck");
        }

        static void CheckFailure((JsonElement Options, JsonElement State, string Markdown) read,
            int optionIndex, string path, string? id, bool hasKey = true)
        {
            var option = read.Options[optionIndex];
            Check(option.TryGetProperty("text_key", out _) == hasKey, "key requires a matched current button");
            var targets = option.GetProperty("enchantment_targets");
            Check(!targets.GetProperty("known").GetBoolean() && targets.GetProperty("rows").GetArrayLength() == 0
                && targets.GetProperty("enchantment_id").GetString() == id, $"{path} supplies no partial rows");
            Check(targets.GetProperty("unavailable_reasons").GetProperty(path).GetString()!
                .StartsWith("InvalidOperationException:"), $"{path} reason");
            Check(read.State.GetProperty("warnings").EnumerateArray().Any(w => w.GetString()!
                .StartsWith($"event.options[{optionIndex}].enchantment_targets.{path}:")), $"{path} warning");
            Check(read.Markdown.Contains($"targets: unavailable ({path})"), $"{path} Markdown");
        }
    }
}
