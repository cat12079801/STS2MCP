using System.Text;
using System.Text.Json;
using Godot;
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
    private static void CheckAncientDialogue()
    {
        int checks = 0;
        void Expect(bool condition, string message)
        {
            checks++;
            Check(condition, message);
        }

        var run = new RunState();
        var player = new Player(new CardPile([])) { RunState = run };
        run.Players = [player];
        var canonical = new AncientEventModel(new("DARV"), new("ダルヴ"));
        var local = new AncientEventModel(canonical.Id, canonical.Title)
        {
            CanonicalInstance = canonical, Owner = player, Description = new("旧来の本文")
        };
        var room = new EventRoom(canonical, local);
        run.CurrentRoom = room;
        var option = new EventOption(new("祝福"), new(""));
        var locked = option with { IsLocked = true };
        local.CurrentOptions = [option, locked];
        var button = new NEventOptionButton(option) { Event = local };
        var lockedButton = new NEventOptionButton(locked) { Event = local };
        lockedButton.SetIndex(1);
        var layout = new NAncientEventLayout { OptionButtons = [button, lockedButton] };
        local.Node = layout;
        var ui = new NEventRoom { Buttons = [button, lockedButton], Layout = layout };
        NEventRoom.Instance = ui;

        Dictionary<string, object?> Capture(EventRoom? source = null)
        {
            BeginStateWarnings();
            var state = BuildEventState(source ?? room, run, player, null);
            EndStateWarnings(state);
            return state;
        }
        JsonElement Wire(Dictionary<string, object?> state) => JsonSerializer.SerializeToElement(state, WireOptions);
        JsonElement Read(EventRoom? source = null) => Wire(Capture(source));

        void ExpectAbsent(JsonElement state, bool inDialogue, string context)
        {
            Expect(!state.TryGetProperty("dialogue_line_index", out _), $"{context}: no line");
            Expect(state.GetProperty("options").EnumerateArray().All(row => !row.TryGetProperty("input_ready", out _)),
                $"{context}: original option fields");
            Expect(state.GetProperty("in_dialogue").GetBoolean() == inDialogue, $"{context}: legacy hitbox value");
        }

        void ExpectLine(JsonElement state, int index, bool inDialogue, bool firstReady)
        {
            Expect(state.GetProperty("dialogue_line_index").GetInt32() == index, $"line {index}: JSON integer");
            Expect(state.GetProperty("in_dialogue").GetBoolean() == inDialogue, $"line {index}: hitbox");
            var options = state.GetProperty("options");
            Expect(options[0].GetProperty("input_ready").GetBoolean() == firstReady, $"line {index}: current blessing");
            Expect(!options[1].GetProperty("input_ready").GetBoolean(), $"line {index}: locked blessing");
        }

        string Markdown(Dictionary<string, object?> state)
        {
            var output = new StringBuilder();
            FormatEventMarkdown(output, state);
            return output.ToString();
        }

        var hitbox = layout.Hitbox!;
        ExpectAbsent(Read(), false, "before SetupLayout");
        layout.SetDialogue(1);
        var singleLine = Read();
        ExpectAbsent(singleLine, false, "single line");
        Expect(ExecuteAdvanceDialogue()["status"] is "error" && hitbox.Clicks == 0, "single-line input rejects the click");

        layout.SetDialogue(3);
        hitbox.Released = () => layout.SetLine(hitbox.Clicks);
        var first = Capture();
        ExpectLine(Wire(first), 0, true, false);
        Expect(Markdown(first).Contains("Dialogue line index: 0") && Markdown(first).Contains("`advance_dialogue`") &&
            !Markdown(first).Contains("### Options"), "Markdown shows the line and click during dialogue");

        var response = ExecuteAdvanceDialogue();
        Expect(response["status"] is "ok" && response["message"] is "Advancing dialogue" && hitbox.Clicks == 1,
            "one argument-free request clicks the live hitbox once");
        ExpectLine(Read(), 1, true, false);
        Expect(ExecuteAdvanceDialogue()["status"] is "ok" && hitbox.Clicks == 2, "second request clicks once");
        var last = Capture();
        ExpectLine(Wire(last), 2, false, true);
        Expect(Markdown(last).Contains("Dialogue line index: 2") && Markdown(last).Contains("(INPUT UNAVAILABLE)"),
            "Markdown shows the last line and marks unavailable blessings");
        var lastJson = Wire(last).GetRawText();
        response = ExecuteAdvanceDialogue();
        Expect(response["status"] is "error" && response["error"] is "Dialogue hitbox not available - dialogue may have ended"
            && hitbox.Clicks == 2 && Read().GetRawText() == lastJson, "last-line rejection preserves the input");
        last.Remove("dialogue_line_index");
        foreach (var row in (List<Dictionary<string, object?>>)last["options"]!)
            row.Remove("input_ready");
        Expect(Wire(last).GetRawText() == singleLine.GetRawText(), "last line adds only the new fields to the single-line state");

        (Action<bool> Set, string Name)[] optionsUnavailable =
        [
            (value => button.Visible = !value, "hidden button"),
            (value => button.IsEnabled = !value, "disabled button"),
            (value => button.MouseFilter = value ? Control.MouseFilterEnum.Ignore : Control.MouseFilterEnum.Stop, "ignored pointer input"),
            (value => layout.OptionButtons = value ? [button with { }, lockedButton] : ui.Buttons, "different layout button"),
            (value => button.SetIndex(value ? 1 : 0), "wrong UI index"),
            (value => button.Event = value ? canonical : local, "different button event"),
            (value => local.CurrentOptions = value ? [option with { }, locked] : [option, locked], "different mutable option"),
            (value => option.WasChosen = value, "already chosen"),
            (value => locked.WasChosen = value, "another option already chosen")
        ];
        foreach (var (set, name) in optionsUnavailable)
        {
            set(true);
            Expect(!Read().GetProperty("options")[0].GetProperty("input_ready").GetBoolean(), name);
            set(false);
            Expect(Read().GetProperty("options")[0].GetProperty("input_ready").GetBoolean(), $"{name}: fresh read recovers");
        }

        layout.SetDialogue(0);
        var cleared = Read();
        ExpectAbsent(cleared, false, "after ClearDialogue");
        Expect(cleared.GetRawText() == singleLine.GetRawText(), "ClearDialogue restores the original JSON");
        var ordinary = new EventRoom(new EventModel(new("OTHER"), new("通常イベント")), local);
        ExpectAbsent(Read(ordinary), false, "ordinary event");
        Expect(!Read(ordinary).GetProperty("is_ancient").GetBoolean(), "ordinary event stays ordinary");

        layout.SetDialogue(3);
        var previousOwner = new Player(player.Deck) { RunState = run };
        (Action<bool> Set, string Name)[] staleLayouts =
        [
            (value => local.Owner = value ? previousOwner : player, "different owner"),
            (value => local.Node = value ? new NAncientEventLayout() : layout, "different local event node"),
            (value => ui.Layout = value ? new NAncientEventLayout() : layout, "different current layout"),
            (value => layout.AncestorsVisible = !value, "hidden layout"),
            (value => RunManager.Instance.IsChangingRooms = value, "changing rooms"),
            (value => run.CurrentRoom = value ? ordinary : room, "different current room")
        ];
        ui.DiscoveredAncientLayout = layout;
        foreach (var (set, name) in staleLayouts)
        {
            set(true);
            ExpectAbsent(Read(), true, name);
            set(false);
        }
        ExpectLine(Read(), 0, true, false);

        void ExpectReadingFailure(bool inDialogue, string context)
        {
            var state = Read();
            ExpectAbsent(state, inDialogue, context);
            Expect(state.GetProperty("warnings").EnumerateArray()
                .Any(warning => warning.GetString()!.StartsWith("event.dialogue_line_index:")), $"{context}: warning");
        }

        hitbox.IsEnabled = false;
        ExpectReadingFailure(false, "hitbox conflicts with a non-final line");
        layout.SetLine(2);
        hitbox.Visible = true;
        ExpectReadingFailure(false, "hitbox only half disabled");
        layout.SetLine(-1);
        ExpectReadingFailure(true, "negative current line");
        layout.SetLine(3);
        ExpectReadingFailure(false, "past the last line");
        layout.BreakDialogueRead();
        ExpectReadingFailure(false, "declared field cannot be read");
        layout.SetDialogue(3);
        ExpectLine(Read(), 0, true, false);
        NEventRoom.Instance = null;
        Expect(ExecuteAdvanceDialogue()["error"] is "Event room is not open", "no event room preserves the original refusal");
        Console.WriteLine($"Ancient dialogue: {checks} contract checks passed.");
    }
}
