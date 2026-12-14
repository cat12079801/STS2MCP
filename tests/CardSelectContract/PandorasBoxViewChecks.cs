using System.Text;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Debug;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.GameOverScreen;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void RunPandorasBoxViewChecks()
    {
        int initialChecks = Checks;
        var container = new NCapstoneContainer();
        NCapstoneContainer.Instance = container;
        NRun.Instance = new() { GlobalUi = new() };
        var active = ActiveScreenContext.Instance;

        var player = new Player { NetId = 1925 };
        var run = new RunState { Players = [player] };
        var original = new CardModel("ORIGINAL") { Owner = player };
        var first = new ValueEqualCard("DUPLICATE") { Owner = player };
        var second = new ValueEqualCard("DUPLICATE") { Owner = player };
        var upgraded = new CardModel("UPGRADED") { Owner = player, CurrentUpgradeLevel = 2, MaxUpgradeLevel = 3 };
        player.Deck = new(PileType.Deck) { Cards = [first, original, upgraded, second] };
        CardModel[] shown = [second, upgraded, first];

        var grid = new TestSelectScreen(new NCardGrid(new[] { original })) { Confirm = new NConfirmButton() };
        grid.SetPrefs(1, 1);
        grid.Confirm.OnReleased = () => NOverlayStack.Instance!.Top = null;
        var eventButton = new NClickableControl();
        object lowerScreen = eventButton;

        NSimpleCardsViewScreen Open()
        {
            var screen = new NSimpleCardsViewScreen(shown);
            screen.Confirm.OnReleased = () =>
            {
                screen.Visible = false;
                screen.Live = false;
                container.CurrentCapstoneScreen = null;
                active.Screen = lowerScreen;
                if (ReferenceEquals(lowerScreen, grid))
                    grid.Visible = true;
            };
            container.CurrentCapstoneScreen = screen;
            active.Screen = screen;
            return screen;
        }

        Dictionary<string, object?> Observe(NSimpleCardsViewScreen screen,
            Dictionary<string, object?>? published = null)
        {
            var state = BuildCapstoneOrGridState(run, player);
            state["player"] = published ?? BuildPlayerState(player, "overlay", null);
            state["is_resolving"] = false;
            AttachPandorasBoxView(state, screen, player);
            return state;
        }

        static Dictionary<string, object?> Overlay(Dictionary<string, object?> state) =>
            (Dictionary<string, object?>)state["overlay"]!;
        static Dictionary<string, object?> Box(Dictionary<string, object?> state) =>
            (Dictionary<string, object?>)Overlay(state)["pandoras_box"]!;
        static bool Ok(Dictionary<string, object?> response) => response["status"] is "ok";

        Dictionary<string, object?> Dispatch(string action, object? expected = null)
        {
            if (GetGameplayActionBlockingError(action) is { } blocked)
                return blocked;
            if (action == "close_pandoras_box")
                return ExecuteClosePandorasBox(player, expected == null ? new() : new()
                {
                    ["expected_input_id"] = JsonSerializer.SerializeToElement(expected)
                });
            if (action == "select_card" && NOverlayStack.Instance?.Peek() is NCardGridSelectionScreen selection)
                return ExecuteSelectGridCard(selection, 0);
            if (action == "confirm_selection")
                return ExecuteConfirmSelection();
            eventButton.ForceClick();
            return new() { ["status"] = "ok" };
        }

        var view = Open();
        view.Grid.IsShowingUpgrades = true;
        view.Grid.Holders.Add((second, true)); // Only one holder, three displayed entries.
        var ready = Observe(view);
        var box = Box(ready);
        var id = (string)box["input_id"]!;
        var cards = (List<Dictionary<string, object?>>)box["cards"]!;
        Check(box["can_close"] is true && box["reason"] == null && box["player_id"] is "1925", "ready player and input");
        Check(cards.Select(row => (int)row["deck_index"]!).SequenceEqual(new[] { 3, 2, 0 }), "all displayed instances in display order and reference-matched to deck");
        Check(cards.Select(row => (string)row["id"]!).SequenceEqual(new[] { "DUPLICATE", "UPGRADED", "DUPLICATE" })
            && cards.Select(row => (int)row["upgrade_level"]!).SequenceEqual(new[] { 0, 2, 0 }), "upgrade preview keeps actual grades");
        Check(Equals(Box(Observe(view))["input_id"], id) && IsSettledState(ready), "same screen ID holds across reads and is settled");
        var markdown = new StringBuilder();
        FormatOverlayMarkdown(markdown, Overlay(ready));
        Check(markdown.ToString().Contains(id) && markdown.ToString().Contains("upgrade 2, deck index 2")
            && markdown.ToString().Split('\n').Count(line => line.StartsWith("- ")) == shown.Length, "Markdown displays all cards and actionable ID");

        foreach (string action in new[] { "choose_event_option", "advance_dialogue", "choose_rest_option", "proceed", "open_pause_menu" })
            Check(!Ok(Dispatch(action)) && eventButton.Clicks == 0 && view.Confirm.Clicks == 0, $"covered {action} fires no buttons");
        const string reread = "No buttons were pressed. Re-read state for the current input_id.";
        var mismatched = Dispatch("close_pandoras_box", id + " ");
        Check(!Ok(Dispatch("close_pandoras_box")) && !Ok(Dispatch("close_pandoras_box", 1))
            && !Ok(Dispatch("close_pandoras_box", " ")) && !Ok(mismatched)
            && mismatched["error"] is string mismatchError && mismatchError.Contains(reread)
            && view.Confirm.Clicks == 0, "invalid IDs are rejected and a mismatch directs the caller to re-read");

        active.Screen = new Control();
        var covered = Observe(view);
        Check(Box(covered)["can_close"] is false && Box(covered)["reason"] is "view_covered"
            && Equals(Box(covered)["input_id"], id) && !IsSettledState(covered)
            && StateFingerprint(ready) != StateFingerprint(covered), "inspection covers the same unsettled input");
        var unavailableClose = Dispatch("close_pandoras_box", id);
        Check(!Ok(unavailableClose) && unavailableClose["error"] is string unavailableError && unavailableError.Contains(reread)
            && !Ok(Dispatch("choose_event_option")) && view.Confirm.Clicks == 0 && eventButton.Clicks == 0,
            "detail blocks close, directs the caller to re-read and protects the event");
        active.Screen = view;
        OpenPandoraTestModal = new Control();
        Check(Box(Observe(view))["can_close"] is false && !Ok(Dispatch("close_pandoras_box", id)), "modal blocks close");
        OpenPandoraTestModal = null;
        NDevConsole.IsConsoleVisible = true;
        Check(Box(Observe(view))["can_close"] is false && !Ok(Dispatch("close_pandoras_box", id)), "visible console blocks close");
        NDevConsole.IsConsoleVisible = false;
        NHotkeyManager.Instance = new();
        NHotkeyManager.Instance.BlockingScreens.Add(new Control());
        Check(Box(Observe(view))["can_close"] is false && !Ok(Dispatch("close_pandoras_box", id)), "unknown registered input cover blocks close");
        NHotkeyManager.Instance = null;

        var gameOver = new NGameOverScreen();
        NOverlayStack.Instance!.Top = gameOver;
        Engine.Tree.FtueVisible = true;
        PandoraTestFtueButton = new();
        Check(!Ok(Dispatch("close_pandoras_box", id)) && view.Confirm.Clicks == 0, "FTUE blocks close");
        Check(Ok(ExecuteMenuSelect("advance")) && PandoraTestFtueButton.Clicks == 1
            && gameOver.MainMenu.Clicks == 0 && PandoraTestLowerMenu.Clicks == 0, "front FTUE menu works over covered game-over and lower menu");
        Engine.Tree.FtueVisible = false;
        Check(!Ok(ExecuteMenuSelect("main_menu")) && gameOver.MainMenu.Clicks == 0 && PandoraTestLowerMenu.Clicks == 0,
            "menu_select cannot reach the covered overlay or fall through");
        NRun.Instance.CoveredRoot = eventButton;
        var coveredPopupButton = new NClickableControl();
        eventButton.AddChild(coveredPopupButton);
        var upperPopupButton = new NClickableControl();
        PandoraTestPopupOptions = [("yes", coveredPopupButton), ("no", upperPopupButton)];
        Check(!Ok(ExecuteMenuSelect("yes")) && coveredPopupButton.Clicks == 0, "menu_select refuses even a visible popup control under the capstone");
        Check(Ok(ExecuteMenuSelect("no")) && upperPopupButton.Clicks == 1 && view.Confirm.Clicks == 0,
            "menu_select keeps the upper popup's input");
        PandoraTestPopupOptions = [];
        NOverlayStack.Instance.Top = null;

        view.SetInfo(new("other", "PANDORAS_BOX.infoText"));
        var unknown = Observe(view);
        Check(!Overlay(unknown).ContainsKey("pandoras_box") && Overlay(unknown)["reason"] is "unrecognized_view"
            && !Ok(Dispatch("close_pandoras_box", id)) && !Ok(Dispatch("choose_event_option"))
            && eventButton.Clicks == 0 && view.Confirm.Clicks == 0, "unknown localization origin protects the room without publishing input");
        view.SetInfo(new("relics", "PANDORAS_BOX.infoText"));

        foreach (var (change, restore) in new (Action, Action)[]
        {
            (() => view.Confirm.Visible = false, () => view.Confirm.Visible = true),
            (() => view.Confirm.IsEnabled = false, () => view.Confirm.IsEnabled = true),
            (() => view.Confirm.Live = false, () => view.Confirm.Live = true),
            (() => view.Confirm.Parent = null, () => view.Confirm.Parent = view),
            (() => view.Ready = false, () => view.Ready = true),
            (() => view.Processing = false, () => view.Processing = true),
            (() => view.Visible = false, () => view.Visible = true),
            (() => view.Live = false, () => view.Live = true)
        })
        {
            change();
            var blocked = Overlay(Observe(view));
            Check((blocked.GetValueOrDefault("pandoras_box") is not Dictionary<string, object?> overlayBox
                || overlayBox["can_close"] is false) && !Ok(Dispatch("close_pandoras_box", id))
                && view.Confirm.Clicks == 0, "unready, unowned, invisible, disabled or freed controls cannot release");
            restore();
        }

        foreach (var (change, restore, reason) in new (Action, Action, string)[]
        {
            (() => view.SetResults(null), () => view.SetResults(shown), "results_missing_or_empty"),
            (() => view.SetResults([]), () => view.SetResults(shown), "results_missing_or_empty"),
            (() => view.SetResults([null, upgraded, first]), () => view.SetResults(shown), "result_grid_mismatch"),
            (() => view.SetResults([first, upgraded, second]), () => view.SetResults(shown), "result_grid_mismatch"),
            (() => view.Grid.SetCards(shown[..^1]), () => view.Grid.SetCards(shown), "result_grid_mismatch"),
            (() => { view.Grid.SetCards(new[] { first, upgraded, first }); view.SetResults([first, upgraded, first]); },
                () => { view.Grid.SetCards(shown); view.SetResults(shown); }, "result_deck_mismatch"),
            (() => second.Owner = new Player(), () => second.Owner = player, "result_deck_mismatch"),
            (() => view.Grid.SetCards(new object()), () => view.Grid.SetCards(shown), "results_unreadable")
        })
        {
            change();
            var unavailable = Box(Observe(view));
            Check(unavailable["reason"] is string current && current == reason && unavailable["cards"] == null
                && unavailable["can_close"] is false && !Ok(Dispatch("close_pandoras_box", id))
                && view.Confirm.Clicks == 0, $"{reason} hides all rows and blocks close");
            restore();
        }

        foreach (string field in new[] { "index", "id", "upgrade_level", "deck_count" })
        {
            var published = BuildPlayerState(player, "overlay", null);
            if (field == "deck_count")
                published[field] = 3;
            else
                ((List<Dictionary<string, object?>>)published["deck"]!)[0][field] = "bad";
            var invalid = Box(Observe(view, published));
            Check(invalid["cards"] == null && invalid["can_close"] is false, $"published deck {field} must agree");
        }

        var closed = Dispatch("close_pandoras_box", id);
        Check(Ok(closed) && Equals(closed["input_id"], id) && view.Confirm.Clicks == 1
            && container.CurrentCapstoneScreen == null && eventButton.Clicks == 0, "only the observed confirm releases once");
        Check(!Ok(Dispatch("close_pandoras_box", id)) && view.Confirm.Clicks == 1, "duplicate close cannot press again");
        Check(Ok(Dispatch("choose_event_option")) && eventButton.Clicks == 1, "event can receive its normal input after close");

        var other = new NDeckViewScreen();
        container.CurrentCapstoneScreen = other;
        active.Screen = other;
        Check(!Ok(Dispatch("close_pandoras_box", id)) && ReferenceEquals(container.CurrentCapstoneScreen, other),
            "a different capstone is unaffected by close");

        lowerScreen = grid;
        NOverlayStack.Instance.Top = grid;
        grid.Visible = false;
        var deckViewState = BuildCapstoneOrGridState(run, player);
        Check(deckViewState.GetValueOrDefault("state_type") is "card_select" && !deckViewState.ContainsKey("overlay")
            && deckViewState.GetValueOrDefault("card_select") is Dictionary<string, object?> deckViewSelection
            && deckViewSelection["screen_visible"] is false && deckViewSelection["hidden_by"] is "capstone",
            "deck view preserves the underlying card_select state and marks it covered by a capstone");
        grid.Visible = true;
        view = Open();
        var newReady = Observe(view);
        var newId = (string)Box(newReady)["input_id"]!;
        Check(newId != id && StateFingerprint(newReady) != StateFingerprint(ready)
            && !Ok(Dispatch("close_pandoras_box", id)) && view.Confirm.Clicks == 0, "same contents in a new screen give a distinct input");
        Check(!Ok(Dispatch("select_card")) && !Ok(Dispatch("confirm_selection")) && !Ok(Dispatch("cancel_selection"))
            && grid.Calls == 0 && grid.Confirm.Clicks == 0 && eventButton.Clicks == 1,
            "even a visible grid with an enabled confirm cannot receive covered actions");
        grid.Visible = false;
        Check(Ok(Dispatch("close_pandoras_box", newId)) && view.Confirm.Clicks == 1 && grid.Visible
            && grid.Calls == 0 && grid.Confirm.Clicks == 0, "close restores the grid without answering it");
        Check(Ok(Dispatch("select_card")) && grid.Calls == 1 && Ok(Dispatch("confirm_selection"))
            && grid.Confirm.Clicks == 1 && NOverlayStack.Instance.Top == null, "restored grid accepts normal select and confirm");

        view = Open();
        view.Confirm.OnReleased = null;
        string stuckId = (string)Box(Observe(view))["input_id"]!;
        var stuck = Dispatch("close_pandoras_box", stuckId);
        Check(!Ok(stuck) && ((string)stuck["error"]!).Contains("exit could not be confirmed")
            && !Ok(Dispatch("close_pandoras_box", stuckId)) && view.Confirm.Clicks == 1
            && Box(Observe(view))["reason"] is "close_already_submitted", "failed exit consumes the release without falling through");

        view = Open();
        var closeOnRelease = view.Confirm.OnReleased!;
        view.Confirm.OnReleased = () =>
        {
            closeOnRelease();
            throw new InvalidOperationException("A listener failed after removing the screen");
        };
        Check(Ok(Dispatch("close_pandoras_box", Box(Observe(view))["input_id"])) && view.Confirm.Clicks == 1
            && container.CurrentCapstoneScreen == null, "exit is determined by the container even after a listener fails");

        var sources = Path.Combine(AppContext.BaseDirectory, "Sources");
        var actionSource = File.ReadAllText(Path.Combine(sources, "McpMod.Actions.cs"));
        var stateSource = File.ReadAllText(Path.Combine(sources, "McpMod.StateBuilder.cs"));
        int actionGuard = actionSource.IndexOf("GetGameplayActionBlockingError(action)", StringComparison.Ordinal);
        int actionRefusal = actionSource.IndexOf("return covered;", StringComparison.Ordinal);
        Check(actionGuard >= 0 && actionRefusal > actionGuard
            && actionRefusal < actionSource.IndexOf("return action switch", StringComparison.Ordinal)
            && actionSource.Contains("\"close_pandoras_box\" => ExecuteClosePandorasBox(player, data)"), "POST guards before dispatching the dedicated close");
        int capstone = stateSource.IndexOf("else if (currentCapstone is NSimpleCardsViewScreen)", StringComparison.Ordinal);
        Check(capstone > stateSource.IndexOf("else if (pauseState != null)", StringComparison.Ordinal)
            && capstone < stateSource.IndexOf("else if (topOverlay is NCardGridSelectionScreen", StringComparison.Ordinal)
            && stateSource.Contains("AttachPandorasBoxView(result, cardsView, localPlayer)"), "state places Pandora's Box between upper menus and the lower grid");
        Check(IsSettledState(new() { ["state_type"] = "overlay", ["overlay"] = new Dictionary<string, object?>
            { ["screen_type"] = "OtherOverlay" }, ["is_resolving"] = false }), "generic overlay wait is unchanged");

        NCapstoneContainer.Instance = null;
        NRun.Instance = null;
        active.Screen = null;
        Console.WriteLine($"PandorasBoxViewContract: {Checks - initialChecks} checks passed (included in CardSelectContract)");
    }
}
