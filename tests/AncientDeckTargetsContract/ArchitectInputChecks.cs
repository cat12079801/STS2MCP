using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void CheckArchitectInput()
    {
        var run = new RunState();
        var player = new Player(new CardPile([])) { RunState = run };
        run.Players = [player];
        var canonical = new EventModel(new("THE_ARCHITECT"), new("アーキテクト"));
        var local = new EventModel(canonical.Id, canonical.Title) { CanonicalInstance = canonical, Owner = player };
        var room = new EventRoom(canonical, local);
        run.CurrentRoom = room;
        var option = new EventOption(new("進む"), new(""));
        var button = new NEventOptionButton(option) { Event = local };
        var layout = new NEventLayout { OptionButtons = [button] };
        var ui = new NEventRoom { Buttons = [button], Layout = layout };
        NEventRoom.Instance = ui;

        JsonElement ReadOption(EventRoom? current = null)
        {
            BeginStateWarnings();
            var state = BuildEventState(current ?? room, run, player, null);
            EndStateWarnings(state);
            return JsonSerializer.SerializeToElement(state, WireOptions).GetProperty("options")[0];
        }
        void CheckReady(bool expected, string context)
        {
            var row = ReadOption();
            Check(row.GetProperty("input_ready").GetBoolean() == expected, context);
            Check(row.GetProperty("index").GetInt32() == 0 && !row.GetProperty("is_proceed").GetBoolean(),
                "Architect retains index and is_proceed");
        }

        CheckReady(false, "an uninitialized option list is unready");
        Check(!local.HasInitializedOptions, "the GET must not initialize CurrentOptions");
        local.CurrentOptions = [option];
        CheckReady(true, "the enabled, visible current option is ready even with is_proceed=false and no body");

        (Action<bool> Set, string Name)[] failures =
        [
            (value => button.Visible = !value, "hidden button"),
            (value => button.IsEnabled = !value, "disabled button"),
            (value => option.WasChosen = value, "already chosen"),
            (value => layout.OptionButtons = value ? [button with { }] : [button], "same values on a different layout button"),
            (value => ui.Layout = value ? null : layout, "missing layout"),
            (value => button.SetIndex(value ? 1 : 0), "wrong release index"),
            (value => button.Event = value ? new EventModel(canonical.Id, canonical.Title) : local, "stale button event"),
            (value => room.LocalEvent = value ? new EventModel(canonical.Id, canonical.Title) : local, "wrong local instance"),
            (value => local.Owner = value ? new Player(player.Deck) { RunState = run } : player, "wrong event owner"),
            (value => local.CurrentOptions = value ? [option with { }] : [option], "different option with the same values"),
            (value => room.FailLocalRead = value, "unreadable local event"),
            (value => RunManager.Instance.IsChangingRooms = value, "room transition"),
            (value => run.CurrentRoom = value ? null : room, "room no longer current"),
            (value => local.IsFinished = value, "finished event")
        ];
        foreach (var (set, name) in failures)
        {
            set(true);
            CheckReady(false, name);
            set(false);
            CheckReady(true, $"fresh observation after {name}");
        }

        var locked = option with { IsLocked = true };
        var lockedButton = new NEventOptionButton(locked) { Event = local };
        local.CurrentOptions = [locked];
        layout.OptionButtons = ui.Buttons = [lockedButton];
        CheckReady(false, "even a visible enabled button for a locked option is unready");

        // A new page can replace the option and button without changing the public index.
        var lastOption = new EventOption(new("終える"), new(""));
        var lastButton = new NEventOptionButton(lastOption) { Event = local };
        local.CurrentOptions = [lastOption];
        layout.OptionButtons = ui.Buttons = [lastButton];
        CheckReady(true, "the last Architect choice is also ready with is_proceed=false");

        run.GameMode = GameMode.Blitz;
        Check(!ReadOption().TryGetProperty("input_ready", out _), "Blitz omits input_ready");
        run.GameMode = GameMode.Standard;
        RunManager.Instance.NetService.Type = NetGameType.Host;
        Check(!ReadOption().TryGetProperty("input_ready", out _), "multiplayer omits input_ready");
        RunManager.Instance.NetService.Type = NetGameType.Singleplayer;
        var other = new EventModel(new("OTHER"), new("その他"));
        Check(!ReadOption(new EventRoom(other, local)).TryGetProperty("input_ready", out _),
            "other events retain their original wire shape");
        NEventRoom.Instance = null;
    }
}
