using System.Text;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void RunBundleSelectChecks()
    {
        int initialChecks = Checks;
        var deck = new CardPile(PileType.Deck) { Cards = [new("STRIKE"), new("DEFEND")] };
        var run = new RunState { Players = [new Player { Deck = deck }] };
        var screen = new NChooseABundleSelectionScreen();
        var parent = new Control();
        parent.AddChild(screen);
        var first = screen.AddBundle(new CardModel("A"), new CardModel("A"), new CardModel("B"));
        var second = screen.AddBundle(new CardModel("A"), new CardModel("A"), new CardModel("B"));
        var third = screen.AddBundle(new CardModel("C"));
        var firstHitbox = first.Hitbox!;
        var secondHitbox = second.Hitbox!;
        var thirdHitbox = third.Hitbox!;
        var active = ActiveScreenContext.Instance;
        var stack = NOverlayStack.Instance!;
        stack.Top = active.Screen = screen;
        first.Visible = false;
        thirdHitbox.IsEnabled = false;

        Dictionary<string, object?> State() => BuildBundleSelectState(screen, run);
        Dictionary<string, object?> Select(int index, string parameter = "index") =>
            ExecuteSelectBundle(new() { [parameter] = JsonSerializer.SerializeToElement(index) });
        string Markdown()
        {
            var output = new StringBuilder();
            FormatBundleSelectMarkdown(output, State());
            return output.ToString();
        }
        (int, int, int, int, int) Clicks() =>
            (firstHitbox.Clicks, secondHitbox.Clicks, thirdHitbox.Clicks, screen.Confirm.Clicks, screen.Cancel.Clicks);
        void CheckState(string label, bool visible, string? hiddenBy, int[] indices,
            bool preview = false, int? selected = null, bool confirm = false, bool cancel = false)
        {
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(State()));
            var state = doc.RootElement;
            Check(state.GetProperty("screen_visible").GetBoolean() == visible
                  && state.GetProperty("hidden_by").GetString() == hiddenBy
                  && !state.GetProperty("reveal_on_action").GetBoolean(), label + ": JSON visibility and cover");
            Check(state.GetProperty("selectable_indices").EnumerateArray().Select(i => i.GetInt32()).SequenceEqual(indices),
                label + ": available indices");
            var selectedField = state.GetProperty("selected_bundle_index");
            Check((selected.HasValue ? selectedField.GetInt32() == selected : selectedField.ValueKind == JsonValueKind.Null)
                  && state.GetProperty("preview_showing").GetBoolean() == preview, label + ": local preview and selected identity");
            Check(state.GetProperty("can_confirm").GetBoolean() == confirm
                  && state.GetProperty("can_cancel").GetBoolean() == cancel, label + ": effective preview controls");
        }
        void Reject(Func<Dictionary<string, object?>> execute, string label)
        {
            var before = Clicks();
            var result = execute();
            Check(Equals(result["status"], "error") && result["error"] is string error && error.Contains("re-read state"),
                label + ": error with fresh-state guidance");
            Check(Clicks() == before, label + ": zero clicks");
        }
        void RejectAll(string label)
        {
            Reject(() => Select(1), label + " select");
            Reject(ExecuteConfirmBundleSelection, label + " confirm");
            Reject(ExecuteCancelBundleSelection, label + " cancel");
        }
        void Success(Dictionary<string, object?> result, string message) =>
            Check(result.Count == 2 && Equals(result["status"], "ok") && Equals(result["message"], message),
                "compatible success response for " + message);

        CheckState("visible list", true, null, [1]);
        Check(State()["standard_solo"] is true, "standard solo run");
        run.IsCustomGame = true;
        Check(State()["standard_solo"] is false, "custom standard run");
        run.IsCustomGame = false;
        run.GameMode = GameMode.Blitz;
        Check(State()["standard_solo"] is false, "nonstandard solo run");
        run.GameMode = GameMode.Standard;
        run.Players = [new Player(), new Player()];
        Check(State()["standard_solo"] is false, "standard multiplayer run");
        run.Players = [];
        Check(State()["standard_solo"] is false, "standard run without a player");
        run.Players = [new Player { Deck = deck }];

        string initialBundles = JsonSerializer.Serialize(State()["bundles"]);
        Check(((List<Dictionary<string, object?>>)State()["bundles"]!).Select(row => (int)row["index"]!).SequenceEqual(new[] { 0, 1, 2 }),
            "hidden bundles retain their indices");
        Check(Markdown().Contains("Use `select_bundle(index)` with an index from [1]."),
            "Markdown offers the actual selectable index");
        foreach (int i in new[] { -1, 0, 2, 3 })
            Reject(() => Select(i), $"unavailable index {i}");
        Reject(() => ExecuteSelectBundle(new()), "missing index");

        parent.Visible = false;
        CheckState("hidden ancestor", false, "unknown", []);
        RejectAll("hidden ancestor");
        parent.Visible = true;
        screen.Row.Visible = false;
        CheckState("both phases hidden", false, "unknown", []);
        RejectAll("both phases hidden");
        screen.Row.Visible = true;
        foreach (var name in new[] { "%BundleRow", "%BundlePreviewContainer" })
        {
            var node = screen.Nodes[name];
            screen.Nodes.Remove(name);
            CheckState("missing " + name, false, "unknown", []);
            RejectAll("missing " + name);
            screen.Nodes[name] = node;
        }
        screen.SetPeek(null);
        CheckState("missing peek button", false, "unknown", []);
        RejectAll("missing peek button");
        screen.SetPeek(screen.Peek);
        second.Hitbox = null;
        CheckState("missing hitbox", true, null, []);
        Reject(() => Select(1), "missing hitbox");
        second.Hitbox = secondHitbox;
        secondHitbox.Visible = false;
        CheckState("enabled but hidden hitbox", true, null, []);
        Reject(() => Select(1), "enabled but hidden hitbox");
        secondHitbox.Visible = true;

        var map = new NMapScreen { IsOpen = true };
        NMapScreen.Instance = map;
        CheckState("map over list", false, "map", []);
        RejectAll("map over list");
        Check(map.Back.Clicks == 0 && map.IsOpen && !Markdown().Contains("`select_bundle(index)`"),
            "no map reveal and no select hint");
        NMapScreen.Instance = null;
        CheckState("list after map", true, null, [1]);

        screen.Peek.Targets = [screen.Row];
        screen.Peek.SetPeeking(true);
        CheckState("peek over list", false, "peek", []);
        RejectAll("peek over list");
        Check(screen.Peek.IsPeeking && screen.Peek.SetCalls == 1, "bundle requests never end peek");
        screen.Peek.SetPeeking(false);

        Success(Select(1, "bundle_index"), "Selecting bundle 1");
        Check(Clicks() == (0, 1, 0, 0, 0), "one press for the published index");
        CheckState("visible preview", true, null, [], true, 1, true, true);
        Check(JsonSerializer.Serialize(State()["bundles"]) == initialBundles, "preview preserves every published bundle");
        var cards = (List<Dictionary<string, object?>>)State()["preview_cards"]!;
        Check(cards.Select(card => card["id"]).SequenceEqual(new[] { "A", "A", "B" }), "all preview cards including duplicate");
        Check(Markdown().Contains("**Selected bundle:** [1]") && Markdown().Contains("`confirm_bundle_selection()`")
              && Markdown().Contains("`cancel_bundle_selection()`") && !Markdown().Contains("`select_bundle(index)`"),
            "preview Markdown matches available actions");
        Reject(() => Select(1), "second selection while previewing");

        foreach (var (description, hiddenBy, cover, uncover) in new (string, string, Action, Action)[]
        {
            ("map over preview", "map", () => NMapScreen.Instance = map, () => NMapScreen.Instance = null),
            ("capstone", "capstone", () => NCapstoneContainer.Instance = new() { InUse = true }, () => NCapstoneContainer.Instance = null),
            ("card details", "unknown", () => active.Screen = new CardDetails(), () => active.Screen = screen),
            ("modal", "unknown", () => active.Screen = new Modal(), () => active.Screen = screen),
            ("run submenu", "unknown", () => Engine.Tree.RunSubmenu = new(), () => Engine.Tree.RunSubmenu = null),
            ("FTUE", "unknown", () => Engine.Tree.FtueVisible = true, () => Engine.Tree.FtueVisible = false),
            ("different top overlay", "unknown", () => stack.Top = new object(), () => stack.Top = screen),
            ("hidden preview parent", "unknown", () => parent.Visible = false, () => parent.Visible = true)
        })
        {
            cover();
            CheckState(description, false, hiddenBy, [], true, 1);
            RejectAll(description);
            Check(!Markdown().Contains("`confirm_bundle_selection()`") && !Markdown().Contains("`cancel_bundle_selection()`"),
                description + ": hidden controls absent from Markdown");
            uncover();
            CheckState("after " + description, true, null, [], true, 1, true, true);
        }

        screen.Peek.Targets = [screen.Preview];
        screen.Peek.SetPeeking(true);
        CheckState("peek over preview", false, "peek", [], selected: 1);
        RejectAll("peek over preview");
        screen.Peek.SetPeeking(false);
        screen.Nodes.Remove("%Cards");
        CheckState("missing preview card container", false, "unknown", [], true, 1);
        RejectAll("missing preview card container");
        screen.Nodes["%Cards"] = screen.PreviewCards;

        screen.Confirm.Visible = false;
        screen.Nodes.Remove("%Cancel");
        CheckState("hidden confirm and missing cancel", true, null, [], true, 1);
        RejectAll("hidden confirm and missing cancel");
        screen.Nodes["%Cancel"] = screen.Cancel;
        CheckState("only cancel available", true, null, [], true, 1, cancel: true);
        Check(!Markdown().Contains("`confirm_bundle_selection()`") && Markdown().Contains("`cancel_bundle_selection()`"),
            "Markdown offers only cancel");
        screen.Confirm.Visible = true;
        screen.Cancel.IsEnabled = false;
        CheckState("only confirm available", true, null, [], true, 1, confirm: true);
        Reject(ExecuteCancelBundleSelection, "disabled cancel");
        screen.Cancel.IsEnabled = true;

        screen.SetSelection(new NCardBundle(second.Bundle));
        CheckState("matching cards on foreign node", true, null, [], true);
        RejectAll("matching cards on foreign node");
        screen.SetSelection(null);
        screen.Preview.Visible = true;
        screen.Row.Visible = false;
        screen.Confirm.IsEnabled = screen.Cancel.IsEnabled = true;
        CheckState("preview without selected reference", true, null, [], true);
        RejectAll("preview without selected reference");
        screen.SetSelection(second);

        Success(ExecuteCancelBundleSelection(), "Cancelling bundle selection");
        Check(Clicks() == (0, 1, 0, 0, 1), "cancel presses only cancel exactly once");
        CheckState("list restored by cancel", true, null, [1]);
        Check(((List<Dictionary<string, object?>>)State()["preview_cards"]!).Count == 0
              && RunDeckIsUnchanged(), "cancel clears preview and leaves deck unchanged");

        Success(Select(1), "Selecting bundle 1");
        Success(ExecuteConfirmBundleSelection(), "Confirming bundle selection");
        Check(Clicks() == (0, 2, 0, 1, 1), "confirm presses only confirm exactly once");
        CheckState("completed preview before closing", true, null, [], true, 1);
        RejectAll("completed preview before closing");
        screen.SetSelection(null);
        CheckState("completed list before closing", true, null, []);
        RejectAll("completed list before closing");
        screen.DropCompletionSource();
        CheckState("unreadable completion source", true, null, []);
        RejectAll("unreadable completion source");
        screen.Live = false;
        CheckState("freed screen", false, "unknown", []);
        RejectAll("freed screen");
        stack.Top = active.Screen = null;
        Console.WriteLine($"BundleSelectContract: {Checks - initialChecks} checks passed (included in CardSelectContract)");

        bool RunDeckIsUnchanged() => ReferenceEquals(run.Players.Single().Deck, deck)
            && deck.Cards.Select(card => card.Id.Entry).SequenceEqual(new[] { "STRIKE", "DEFEND" });
    }

    private sealed class CardDetails;
    private sealed class Modal;
}
