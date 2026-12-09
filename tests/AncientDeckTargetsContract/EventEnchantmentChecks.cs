using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Cards;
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
                local.SetDynamicVars(new() { ["PushVigorousAmount"] = new(8), ["Cards"] = new(2) });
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
            CheckFailure(Read(deck => deck["deck_count"] = cards.Length + 1), 0, "player.deck_count", "SPIRAL");
            spiralCalls = ModelDb.Enchantment<Spiral>().Calls;
            CheckFailure(Read(deck => Deck(deck)[^1]["id"] = "OTHER"), 0, "player.deck[7].id", "SPIRAL");
            CheckFailure(Read(deck => Deck(deck)[0]["index"] = false), 0, "player.deck[0].index", "SPIRAL");
            var last = cards[^1];
            CheckFailure(Read(_ => cards[^1] = new("REPLACEMENT", CardType.Skill)), 0, "player.deck[7].id", "SPIRAL");
            cards[^1] = last;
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
            CheckTargets(scroll.Options[2], scroll.State, "STEADY", [1, 2, 3], required: 2);
            Check(scroll.Markdown.Contains("Amount per card: 1 | Required cards: 2"), "sponge Markdown separates amount and count");
            cards[3].EnchantmentReadFailuresRemaining = 1;
            var partial = Read();
            CheckFailure(partial, 1, "player.deck[3].can_enchant", "STEADY");
            CheckTargets(partial.Options[2], partial.State, "STEADY", [1, 2, 3], required: 2);
            CheckTargets(Read().Options[1], scroll.State, "STEADY", [1, 2, 3]);

            var lockedQuill = Option(scriptorium, "TENTACLE_QUILL_LOCKED", locked: true);
            var lockedSponge = Option(scriptorium, "PRICKLY_SPONGE_LOCKED", locked: true);
            Show(scriptorium, ink, lockedQuill, lockedSponge);
            ui.Buttons[1].IsEnabled = false;
            var locked = Read();
            CheckKey(locked.Options[1], lockedQuill);
            CheckKey(locked.Options[2], lockedSponge);
            Check(locked.Options[1].GetProperty("is_locked").GetBoolean()
                && locked.Options[2].GetProperty("is_locked").GetBoolean()
                && locked.Options.EnumerateArray().All(row => !row.TryGetProperty("enchantment_targets", out _)),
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
            // Since schema 2.24.0 every matched row of a normal event carries its key, but
            // only the registered INITIAL rows carry enchantment targets.
            var otherPage = Option(whirlpool, "OBSERVE", page: "OTHER");
            Show(whirlpool, otherPage);
            CheckKeyOnly(Read().Options[0], otherPage);
            var unrelated = new EventModel(new("OTHER"), new("別イベント"));
            var unrelatedOption = Option(unrelated, "OBSERVE");
            Show(unrelated, unrelatedOption);
            CheckKeyOnly(Read().Options[0], unrelatedOption);
            Show(whirlpool, observe, drink);
            observe.WasChosen = true;
            CheckNoObservation(Read().Options[0]);
            observe.WasChosen = false;
            local.IsFinished = true;
            CheckNoObservation(Read().Options[0]);
            Show(whirlpool, observe, drink);
            run.GameMode = GameMode.Blitz;
            var blitz = Read();
            foreach (var row in blitz.Options.EnumerateArray())
                CheckNoObservation(row);
            run.GameMode = GameMode.Standard;

            CardModel[] mixed =
            [
                new("STRIKE", CardType.Attack) { UpgradeLevel = 1 },
                new("STRIKE", CardType.Attack),
                new("IRON_WAVE", CardType.Attack) { GainsBlock = true },
                new("DEFEND", CardType.Skill) { GainsBlock = true },
                new("SKILL_WITHOUT_BLOCK", CardType.Skill),
                new("POWER", CardType.Power),
                new("X_ATTACK", CardType.Attack) { CostsX = true, LocalExhaust = true },
                new("ENCHANTED", CardType.Skill) { GainsBlock = true, LocalExhaust = true, Attached = new Spiral() },
                new("UNPLAYABLE", CardType.Skill) { GainsBlock = true, LocalExhaust = true, Unplayable = true },
                new("LOCAL_EXHAUST", CardType.Skill) { LocalExhaust = true },
                new("EXTERNAL_EXHAUST", CardType.Skill) { ExternalExhaust = true },
                new("DECAY", CardType.Curse)
            ];
            player = new Player(new CardPile(mixed)) { RunState = run };
            var book = new SelfHelpBook();
            var back = Option(book, "READ_THE_BACK");
            var passage = Option(book, "READ_PASSAGE");
            var entire = Option(book, "READ_ENTIRE_BOOK");
            Show(book, back, passage, entire);
            var sharp = ModelDb.Enchantment<Sharp>();
            var nimble = ModelDb.Enchantment<Nimble>();
            var swift = ModelDb.Enchantment<Swift>();
            int[] bookCalls = [sharp.Calls, nimble.Calls, swift.Calls];
            var bookRead = Read();
            CheckKey(bookRead.Options[0], back);
            CheckKey(bookRead.Options[1], passage);
            CheckKey(bookRead.Options[2], entire);
            CheckTargets(bookRead.Options[0], bookRead.State, "SHARP", [0, 1, 2, 6], amount: 2);
            CheckTargets(bookRead.Options[1], bookRead.State, "NIMBLE", [3], amount: 2);
            CheckTargets(bookRead.Options[2], bookRead.State, "SWIFT", [5], amount: 2);
            Check(new[] { sharp.Calls, nimble.Calls, swift.Calls }.SequenceEqual(bookCalls.Select(c => c + mixed.Length)),
                "each book row applies its model's predicate to the actual deck");
            Check(bookRead.State.GetRawText() == Read().State.GetRawText()
                && !back.WasChosen && !passage.WasChosen && !entire.WasChosen
                && ReferenceEquals(player.Deck!.Cards, mixed) && mixed[7].Attached is Spiral,
                "book observations preserve the deck and choices");

            var stone = new StoneOfAllTime();
            CheckRow(stone, "PUSH", ModelDb.Enchantment<Vigorous>(), "VIGOROUS", [0, 1, 2, 6], amount: 8);
            local.SetDynamicVars(new() { ["PushVigorousAmount"] = new(13) });
            var changedStone = Read();
            CheckTargets(changedStone.Options[0], changedStone.State, "VIGOROUS", [0, 1, 2, 6], amount: 13);
            Check(changedStone.State.GetRawText() == Read().State.GetRawText() && player.HitPoints == 45
                && !ui.Buttons[0].Option.WasChosen && local.Rng.Next() == new Random(EventModel.RngSeed).Next(),
                "reading the stone preserves HP, options and RNG");
            room.LocalEvent = new EventModel(stone.Id, stone.Title)
                { CanonicalInstance = stone, Owner = player, CurrentOptions = [ui.Buttons[0].Option] };
            ui.Buttons[0].Event = room.LocalEvent;
            CheckFailure(Read(), 0, "enchantment_amount", "VIGOROUS");
            Check(!room.LocalEvent.HasInitializedVars, "observation does not initialize missing dynamic variables");

            CheckRow(new Symbiote(), "APPROACH", ModelDb.Enchantment<Corrupted>(), "CORRUPTED", [0, 1, 2, 6]);
            var seed = new SapphireSeed();
            CheckRow(seed, "PLANT", ModelDb.Enchantment<Sown>(), "SOWN", [0, 1, 2, 3, 4, 5, 6, 9, 10]);
            CheckRow(new WoodCarvings(), "SNAKE", ModelDb.Enchantment<Slither>(), "SLITHER", [0, 1, 2, 3, 4, 5, 9, 10]);
            CheckRow(new FieldOfManSizedHoles(), "ENTER_YOUR_HOLE", ModelDb.Enchantment<PerfectFit>(),
                "PERFECT_FIT", [0, 1, 2, 3, 4, 5, 6, 9, 10]);
            CheckRow(new GraveOfTheForgotten(), "CONFRONT", ModelDb.Enchantment<SoulsPower>(), "SOULS_POWER", [6, 9]);

            player = new Player(new CardPile([mixed[3], mixed[11]])) { RunState = run };
            var backLocked = Option(book, "READ_THE_BACK_LOCKED", locked: true);
            var entireLocked = Option(book, "READ_ENTIRE_BOOK_LOCKED", locked: true);
            Show(book, backLocked, passage, entireLocked);
            ui.Buttons[0].IsEnabled = ui.Buttons[2].IsEnabled = false;
            var bookLocked = Read();
            CheckKey(bookLocked.Options[0], backLocked);
            CheckKey(bookLocked.Options[2], entireLocked);
            Check(!bookLocked.Options[0].TryGetProperty("enchantment_targets", out _)
                && !bookLocked.Options[2].TryGetProperty("enchantment_targets", out _), "locked book rows only carry keys");
            CheckTargets(bookLocked.Options[1], bookLocked.State, "NIMBLE", [0], amount: 2);

            Show(scriptorium, sponge);
            local.SetDynamicVars(new() { ["Cards"] = new(3) });
            var changedSponge = Read();
            CheckTargets(changedSponge.Options[0], changedSponge.State, "STEADY", [0], required: 3);
            Check(changedSponge.State.GetRawText() == Read().State.GetRawText() && player.Gold == 120
                && !sponge.WasChosen && local.Rng.Next() == new Random(EventModel.RngSeed).Next(),
                "reading the sponge preserves gold, options and RNG");
            local.SetDynamicVars(new());
            CheckFailure(Read(), 0, "required_count", "STEADY", exceptionType: "KeyNotFoundException");

            player = new Player(new CardPile([mixed[11]])) { RunState = run };
            var noOptions = Option(book, "NO_OPTIONS");
            Show(book, noOptions);
            var noBookTargets = Read();
            Check(noBookTargets.Options.GetArrayLength() == 1, "empty book has one option");
            CheckKey(noBookTargets.Options[0], noOptions);
            Check(!noBookTargets.Options[0].TryGetProperty("enchantment_targets", out _), "NO_OPTIONS is non-enchanting");
            CheckRow(seed, "PLANT", ModelDb.Enchantment<Sown>(), "SOWN", []);

            void CheckRow(EventModel canonical, string key, EnchantmentModel model, string id, int[] indices, int amount = 1)
            {
                var option = Option(canonical, key);
                Show(canonical, option);
                int calls = model.Calls;
                var read = Read();
                CheckKey(read.Options[0], option);
                CheckTargets(read.Options[0], read.State, id, indices, amount);
                Check(model.Calls == calls + player.Deck!.Cards.Count, $"{id} invokes the model for each card");
            }

            NEventRoom.Instance = null;
        }

        static void CheckKey(JsonElement row, EventOption opt)
            => Check(row.GetProperty("text_key").GetString() == opt.TextKey, $"complete key for {opt.TextKey}");

        static void CheckKeyOnly(JsonElement row, EventOption opt)
            => Check(row.GetProperty("text_key").GetString() == opt.TextKey && !row.TryGetProperty("enchantment_targets", out _),
                $"matched row {opt.TextKey} has a key and no targets");

        static void CheckNoObservation(JsonElement row)
            => Check(!row.TryGetProperty("text_key", out _) && !row.TryGetProperty("enchantment_targets", out _),
                "unpresented or unrelated options add no fields");

        static void CheckTargets(JsonElement option, JsonElement state, string id, int[] expected,
            int amount = 1, int required = 1)
        {
            var targets = option.GetProperty("enchantment_targets");
            Check(targets.GetProperty("known").GetBoolean() && targets.GetProperty("enchantment_id").GetString() == id
                && !targets.GetProperty("unavailable_reasons").EnumerateObject().Any(), $"known {id} candidates");
            Check(targets.GetProperty("enchantment_amount").GetInt32() == amount
                && targets.GetProperty("required_count").GetInt32() == required, $"{id} amount and required count");
            var deck = state.GetProperty("player").GetProperty("deck");
            var rows = targets.GetProperty("rows").EnumerateArray().ToArray();
            Check(rows.Select(row => row.GetProperty("deck_index").GetInt32()).SequenceEqual(expected), $"{id} target indices");
            for (int i = 0; i < rows.Length; i++)
                Check(rows[i].EnumerateObject().Count() == 2
                    && rows[i].GetProperty("card_id").GetString() == deck[expected[i]].GetProperty("id").GetString(),
                    $"{id} row maps to the same response's deck");
        }

        static void CheckFailure((JsonElement Options, JsonElement State, string Markdown) read,
            int optionIndex, string path, string? id, bool hasKey = true, string exceptionType = "InvalidOperationException")
        {
            var option = read.Options[optionIndex];
            Check(option.TryGetProperty("text_key", out _) == hasKey, "key requires a matched current button");
            var targets = option.GetProperty("enchantment_targets");
            Check(!targets.GetProperty("known").GetBoolean() && targets.GetProperty("rows").GetArrayLength() == 0
                && targets.GetProperty("enchantment_id").GetString() == id, $"{path} supplies no partial rows");
            Check(targets.GetProperty("unavailable_reasons").GetProperty(path).GetString()!
                .StartsWith($"{exceptionType}:"), $"{path} reason");
            if (!hasKey || path is "enchantment_id" or "enchantment_amount")
                Check(targets.GetProperty("enchantment_amount").ValueKind == JsonValueKind.Null, $"{path} has unknown amount");
            if (!hasKey || path is "enchantment_id" or "enchantment_amount" or "required_count")
                Check(targets.GetProperty("required_count").ValueKind == JsonValueKind.Null, $"{path} has unknown count");
            Check(read.State.GetProperty("warnings").EnumerateArray().Any(w => w.GetString()!
                .StartsWith($"event.options[{optionIndex}].enchantment_targets.{path}:")), $"{path} warning");
            Check(read.Markdown.Contains($"targets: unavailable ({path})"), $"{path} Markdown");
        }
    }
}
