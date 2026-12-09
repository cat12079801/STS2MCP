using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    // schema 2.24.0: option keys on every normal event's matched rows and will_kill_player on every row.
    private static void CheckEventOptionKeys()
    {
        foreach (bool multiplayer in new[] { false, true })
        {
            var run = new RunState();
            var player = new Player(new CardPile([])) { RunState = run };
            run.Players = [player];
            var ui = new NEventRoom();
            NEventRoom.Instance = ui;
            var baths = new EventModel(new("ABYSSAL_BATHS"), new("深淵の浴場"));
            EventModel local = baths;
            var room = new EventRoom(baths, local);

            EventOption Option(EventModel model, string key, Func<Player, bool>? kill = null, bool locked = false)
                => new(new("選択肢"), new("説明")) { TextKey = $"{model.Id.Entry}.pages.{key}", WillKillPlayer = kill, IsLocked = locked };

            void Show(EventModel canonical, params EventOption[] options)
            {
                local = new EventModel(canonical.Id, canonical.Title) { CanonicalInstance = canonical, Owner = player };
                room = new EventRoom(canonical, local);
                run.CurrentRoom = room;
                local.CurrentOptions = options.Where(option => !option.IsProceed).ToArray();
                ui.Buttons = options.Select(option => new NEventOptionButton(option) { Event = local }).ToArray();
            }

            (JsonElement Options, JsonElement State, string Markdown) Read(bool withPlayer = true)
            {
                BeginStateWarnings();
                var reading = withPlayer ? player : null;
                var evt = multiplayer ? BuildMultiplayerEventState(room, run, reading, null)
                    : BuildEventState(room, run, reading, null);
                var state = new Dictionary<string, object?> { ["event"] = evt };
                EndStateWarnings(state);
                var markdown = new StringBuilder();
                FormatEventMarkdown(markdown, evt);
                var json = JsonSerializer.SerializeToElement(state, WireOptions);
                return (json.GetProperty("event").GetProperty("options"), json, markdown.ToString());
            }

            static bool HasKey(JsonElement row, string key) => row.TryGetProperty("text_key", out var value) && value.GetString() == key;
            static bool NoKey(JsonElement row) => !row.TryGetProperty("text_key", out _);
            static bool Lethal(JsonElement row, bool? expected) => row.TryGetProperty("will_kill_player", out var value)
                && (expected == null ? value.ValueKind == JsonValueKind.Null : value.ValueKind != JsonValueKind.Null && value.GetBoolean() == expected);
            static bool Warned(JsonElement state, string prefix) => state.TryGetProperty("warnings", out var warnings)
                && warnings.EnumerateArray().Any(warning => warning.GetString()!.StartsWith(prefix, StringComparison.Ordinal));

            // Damage 23 at HP 45 is survivable; the exit row has no predicate.
            int calls = 0;
            var linger = Option(baths, "IMMERSE.options.LINGER", p => { calls++; return p.HitPoints <= 23; });
            var exit = Option(baths, "IMMERSE.options.EXIT_BATHS");
            Show(baths, linger, exit);
            var page = Read();
            Check(HasKey(page.Options[0], "ABYSSAL_BATHS.pages.IMMERSE.options.LINGER")
                && HasKey(page.Options[1], "ABYSSAL_BATHS.pages.IMMERSE.options.EXIT_BATHS"),
                $"multiplayer={multiplayer}: an unregistered event's later page has full keys");
            Check(Lethal(page.Options[0], false) && Lethal(page.Options[1], null) && !page.State.TryGetProperty("warnings", out _)
                && calls == 1 && !page.Markdown.Contains("(LETHAL)") && page.Markdown.Contains("`ABYSSAL_BATHS.pages.IMMERSE.options.LINGER`"),
                "survivable predicate is false, missing predicate is null, and the key appears in Markdown");
            Check(!page.Options[0].TryGetProperty("random_effect_inputs", out _) && !page.Options[0].TryGetProperty("deck_effect_targets", out _)
                && !page.Options[0].TryGetProperty("enchantment_targets", out _), "unregistered rows carry only the key");

            player.HitPoints = 23;
            var lethal = Read();
            Check(Lethal(lethal.Options[0], true) && lethal.Markdown.Contains("(LETHAL)"), "the predicate uses the local player's current state");
            player.HitPoints = 45;

            var doubleDown = Option(baths, "REJECT.options.DOUBLE_DOWN", _ => true);
            Show(baths, doubleDown);
            Check(Lethal(Read().Options[0], true), "an always-lethal predicate is true at full HP");

            var broken = Option(baths, "IMMERSE.options.LINGER", _ => throw new InvalidOperationException("述語の失敗"));
            Show(baths, broken, exit);
            var failed = Read();
            Check(!failed.Options[0].TryGetProperty("will_kill_player", out _) && Lethal(failed.Options[1], null)
                && Warned(failed.State, "event.options[0].will_kill_player: InvalidOperationException")
                && HasKey(failed.Options[0], broken.TextKey), "a throwing predicate omits only its field and warns");

            Show(baths, linger, exit);
            var noPlayer = Read(withPlayer: false);
            Check(!noPlayer.Options[0].TryGetProperty("will_kill_player", out _) && Lethal(noPlayer.Options[1], null)
                && Warned(noPlayer.State, "event.options[0].will_kill_player:") && NoKey(noPlayer.Options[0]) && NoKey(noPlayer.Options[1])
                && Warned(noPlayer.State, "event.options[0].text_key.owner:"), "without the local player there is no key and no verdict");

            var locked = Option(baths, "INITIAL.options.LOCKED", locked: true);
            Show(baths, locked, exit);
            ui.Buttons[0].IsEnabled = false;
            var lockedRead = Read();
            Check(NoKey(lockedRead.Options[0]) && HasKey(lockedRead.Options[1], exit.TextKey),
                "locked rows of events without deck effects keep the previous rule");

            Show(baths, new EventOption(new("続ける"), new(""), IsProceed: true));
            var proceed = Read();
            Check(NoKey(proceed.Options[0]) && Lethal(proceed.Options[0], null), "proceed has no key and a null verdict");

            var foreign = Option(new EventModel(new("OTHER_EVENT"), new("別")), "INITIAL.options.LEAVE");
            Show(baths, foreign);
            Check(NoKey(Read().Options[0]), "a key of another event is not published");

            Show(baths, linger, exit);
            linger.WasChosen = true;
            var chosen = Read();
            Check(chosen.Options.EnumerateArray().All(NoKey) && !chosen.State.TryGetProperty("warnings", out _),
                "a chosen page publishes no keys and no warnings");
            linger.WasChosen = false;

            local.CurrentOptions = [linger with { }, exit];
            var stale = Read();
            Check(NoKey(stale.Options[0]) && HasKey(stale.Options[1], exit.TextKey)
                && Warned(stale.State, "event.options[0].text_key.current_options:"), "a stale button has no trusted key");
            local.CurrentOptions = [linger, exit];

            RunManager.Instance.IsChangingRooms = true;
            Check(Read().Options.EnumerateArray().All(NoKey), "no keys while changing rooms");
            RunManager.Instance.IsChangingRooms = false;
            run.GameMode = GameMode.Blitz;
            var blitz = Read();
            Check(blitz.Options.EnumerateArray().All(NoKey) && Lethal(blitz.Options[0], false), "Blitz omits keys but keeps the UI verdict");
            run.GameMode = GameMode.Standard;

            var ancient = new AncientEventModel(new("NEOW"), new("ネオー"));
            var relicOption = Option(ancient, "INITIAL.options.RELIC");
            Show(ancient, relicOption);
            var ancientRead = Read();
            Check(NoKey(ancientRead.Options[0]) && Lethal(ancientRead.Options[0], null), "Ancients keep their relic-option contract");

            Show(baths, linger, exit);
            Check(Read().Options.GetRawText() == page.Options.GetRawText() && !local.HasInitializedVars
                && local.CurrentOptions.All(option => !option.WasChosen), "the read recovers and leaves the event untouched");
            NEventRoom.Instance = null;
        }
    }
}
