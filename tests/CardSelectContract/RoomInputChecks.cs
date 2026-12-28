using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.RestSite;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Debug;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static Dictionary<string, object?> BuildMapState(RunState run, bool includePotionRewardContext)
        => throw new InvalidOperationException("Map reads are outside the room input contract.");

    private static void RunRoomInputChecks()
    {
        int initialChecks = Checks;
        var player = new Player { NetId = 1 };
        var run = new RunState { Players = [player] };
        LocalContext.NetId = player.NetId;
        player.RunState = run;
        var manager = RunManager.Instance;
        manager.Run = run;
        var runUi = new NRun { GlobalUi = new() };
        NRun.Instance = runUi;
        var capstones = new NCapstoneContainer();
        NCapstoneContainer.Instance = capstones;
        var active = ActiveScreenContext.Instance;
        NMapScreen.Instance = new();
        NOverlayStack.Instance!.Top = null;
        var card = new CardModel("RESULT") { Owner = player };
        player.Deck = new(PileType.Deck) { Cards = [card] };
        var rowZero = new Dictionary<string, JsonElement> { ["index"] = Element(0) };
        var smithById = new Dictionary<string, JsonElement> { ["option_id"] = Element("smith") };

        static JsonElement Element(object value) => JsonSerializer.SerializeToElement(value);
        static bool Ok(Dictionary<string, object?> response) => response["status"] is "ok";
        static Dictionary<string, object?> Field(Dictionary<string, object?> state, string key) =>
            (Dictionary<string, object?>)state[key]!;
        static int[] Indices(Dictionary<string, object?> input) => (int[])input["option_indices"]!;
        static bool Unavailable(Dictionary<string, object?> input, string reason, bool? foreground) =>
            Equals(input["foreground"], foreground) && Equals(input["reason"], reason) && Indices(input).Length == 0
            && input["can_advance_dialogue"] is false && input["can_proceed"] is false;

        Dictionary<string, object?> Read()
        {
            var state = BuildCapstoneOrGridState(run, player);
            if (!state.ContainsKey("state_type"))
            {
                if (run.CurrentRoom is EventRoom room)
                {
                    state["state_type"] = "event";
                    state["event"] = BuildEventState(room, run, player, null);
                }
                else if (run.CurrentRoom is RestSiteRoom rest)
                {
                    state["state_type"] = "rest_site";
                    state["rest_site"] = BuildRestSiteState(rest, run);
                }
            }
            if (capstones.CurrentCapstoneScreen is NSimpleCardsViewScreen box && state["state_type"] is "overlay")
            {
                state["player"] = BuildPlayerState(player, "overlay", null);
                AttachPandorasBoxView(state, box, player);
            }
            return state;
        }

        Dictionary<string, object?> Input(string kind) => Field(Field(Read(), kind), "room_input");
        Dictionary<string, object?> Close(string id) =>
            ExecuteClosePandorasBox(player, new() { ["expected_input_id"] = Element(id) });

        NSimpleCardsViewScreen OpenBox(Control roomUi)
        {
            var box = new NSimpleCardsViewScreen([card]);
            capstones.CurrentCapstoneScreen = active.Screen = box;
            box.Confirm.OnReleased = () =>
            {
                capstones.CurrentCapstoneScreen = null;
                active.Screen = roomUi;
            };
            return box;
        }

        var canonical = new Darv();
        var darv = new Darv { CanonicalInstance = canonical, Owner = player };
        var eventRoom = new EventRoom(canonical, darv);
        run.CurrentRoom = eventRoom;
        var eventUi = new NEventRoom(darv);
        runUi.EventRoom = eventUi;
        active.Screen = eventUi;
        var blessing = new EventOption("Pandora's Box");
        var choice = new NEventOptionButton(darv, blessing, 0);
        eventUi.Layout.Options.AddChild(choice);
        Check(Unavailable(Input("event"), "no_input", true) && !darv.OptionsInitialized && choice.Clicks == 0,
            "GET observes an uninitialized option list without initializing it or clicking");
        darv.SetOptions(blessing);
        eventUi.Layout.SetDialogue(3, 0);
        var hitbox = eventUi.Layout.Hitbox;
        hitbox.OnReleased = () => eventUi.Layout.SetDialogue(3, 2);
        var dialogueState = Read();
        var dialogue = Field(Field(dialogueState, "event"), "room_input");
        string darvId = (string)dialogue["room_id"]!;
        Check(darvId.Length > 0 && Equals(Input("event")["room_id"], darvId) && dialogue["foreground"] is true
            && dialogue["can_advance_dialogue"] is true && Indices(dialogue).Length == 0 && IsSettledState(dialogueState),
            "DARV has a stable visit ID and only the actual dialogue hitbox is available");
        var deckView = new NDeckViewScreen();
        capstones.CurrentCapstoneScreen = active.Screen = deckView;
        Check(Unavailable(Input("event"), "capstone", false) && !Ok(ExecuteAdvanceDialogue())
            && !Ok(ExecuteChooseEventOption(rowZero)) && hitbox.Clicks == 0 && choice.Clicks == 0
            && ReferenceEquals(capstones.CurrentCapstoneScreen, deckView), "deck opened after GET blocks both DARV controls");
        capstones.CurrentCapstoneScreen = null;
        active.Screen = eventUi;
        Check(Ok(ExecuteAdvanceDialogue()) && !Ok(ExecuteAdvanceDialogue()) && hitbox.Clicks == 1,
            "only the live dialogue hitbox fires, once");
        var blessingState = Read();
        Check(Indices(Input("event")).SequenceEqual([0]) && IsSettledState(blessingState)
            && StateFingerprint(blessingState) != StateFingerprint(dialogueState), "last dialogue line exposes the real blessing");

        var wrongIndex = new NEventOptionButton(darv, blessing, 1);
        eventUi.Layout.Options.Children.Clear();
        eventUi.Layout.Options.AddChild(wrongIndex);
        Check(Indices(Input("event")).Length == 0 && !Ok(ExecuteChooseEventOption(rowZero)) && wrongIndex.Clicks == 0,
            "a button's OnRelease index must equal its published index");
        eventUi.Layout.Options.Children.Clear();
        eventUi.Layout.Options.AddChild(choice);

        choice.MouseFilter = Control.MouseFilterEnum.Ignore;
        Check(Unavailable(Input("event"), "no_input", true) && !Ok(ExecuteChooseEventOption(rowZero)) && choice.Clicks == 0,
            "DARV option still opening cannot be clicked");
        choice.MouseFilter = Control.MouseFilterEnum.Stop;
        choice.Option = new EventOption(blessing.Title);
        Check(Indices(Input("event")).Length == 0 && !Ok(ExecuteChooseEventOption(rowZero)) && choice.Clicks == 0,
            "same title with a stale option object is rejected");
        choice.Option = blessing;
        var proceedOption = new EventOption("Proceed") { IsProceed = true };
        var proceed = new NEventOptionButton(darv, proceedOption, 0);
        choice.OnReleased = () =>
        {
            blessing.WasChosen = true;
            darv.IsFinished = true;
            eventUi.Layout.Options.Children.Clear();
            eventUi.Layout.Options.AddChild(proceed);
        };
        Check(Ok(ExecuteChooseEventOption(rowZero)) && choice.Clicks == 1 && proceed.Clicks == 0,
            "DARV dispatch presses the currently published blessing exactly once");
        var finished = Read();
        Check(Indices(Input("event")).SequenceEqual([0]) && Input("event")["can_proceed"] is false
            && StateFingerprint(finished) != StateFingerprint(blessingState), "DARV proceed is an option and changes the wait fingerprint");
        var box = OpenBox(eventUi);
        var boxState = Field(Field(Read(), "overlay"), "pandoras_box");
        var returnRoom = Field(boxState, "return_room");
        string inputId = (string)boxState["input_id"]!;
        Check(returnRoom["kind"] is "darv" && Equals(returnRoom["room_id"], darvId)
            && GetGameplayActionBlockingError("choose_event_option") != null && proceed.Clicks == 0,
            "box records the DARV visit and blocks the underlying request at dispatch");

        NGame.Instance = new() { InspectCardScreen = new() };
        active.Screen = NGame.Instance.InspectCardScreen;
        Check(!Ok(Close(inputId)) && box.Confirm.Clicks == 0
            && Unavailable(Field(BuildEventState(eventRoom, run, player, null), "room_input"), "inspect", false),
            "card inspection covers both the box close and lower DARV controls");
        active.Screen = box;
        Check(Equals(Close(inputId)["input_id"], inputId) && box.Confirm.Clicks == 1, "box close confirms the same input once");
        capstones.CurrentCapstoneScreen = active.Screen = deckView;
        var coveredDarv = Read();
        Check(coveredDarv["state_type"] is "event" && Equals(Input("event")["room_id"], darvId)
            && Unavailable(Input("event"), "capstone", false) && !IsSettledState(coveredDarv)
            && StateFingerprint(coveredDarv) != StateFingerprint(finished), "D2 keeps DARV as an unsettled lower event");
        WaitState = coveredDarv;
        var wait = new Dictionary<string, object?>();
        AppendSettleResult(wait, StateFingerprint(coveredDarv), timeoutMs: 100, includeState: true);
        Check(wait["settled"] is false && wait["changed"] is false
            && Field(Field(Field(wait, "state"), "event"), "room_input")["reason"] is "capstone",
            "no-change polling returns the covered room and never marks it settled");
        var markdown = new System.Text.StringBuilder();
        FormatRoomInputMarkdown(markdown, Field(coveredDarv, "event"));
        Check(markdown.ToString().Contains(darvId) && markdown.ToString().Contains("covered")
            && markdown.ToString().Contains("capstone") && !markdown.ToString().Contains("Available option indices"),
            "Markdown exposes the covered visit and reason with no actionable indices");
        Check(!Ok(Close(inputId)) && !Ok(ExecuteChooseEventOption(rowZero)) && proceed.Clicks == 0
            && ReferenceEquals(capstones.CurrentCapstoneScreen, deckView), "D2 rejects stale close and covered proceed");
        capstones.CurrentCapstoneScreen = null;
        active.Screen = eventUi;
        proceed.OnReleased = () => NMapScreen.Instance!.IsOpen = true;
        Check(Ok(ExecuteChooseEventOption(rowZero)) && !Ok(ExecuteChooseEventOption(rowZero)) && proceed.Clicks == 1,
            "DARV proceed fires once before the map takes input");
        NMapScreen.Instance!.IsOpen = false;
        runUi.EventRoom = new NEventRoom(darv);
        active.Screen = runUi.EventRoom;
        Check(Input("event")["room_id"] is string regenerated && regenerated != darvId, "a regenerated scene gets a new visit ID");
        runUi.EventRoom = eventUi;
        active.Screen = eventUi;
        Check(Unavailable(Input("event"), "room_unreadable", null) && Input("event")["room_id"] == null,
            "stale DARV node cannot claim the current visit");

        var heal = new RestSiteOption("HEAL", player);
        var smith = new RestSiteOption("SMITH", player);
        var restRoom = new RestSiteRoom { Options = [heal, smith] };
        var restUi = new NRestSiteRoom(restRoom);
        var smithButton = new NRestSiteButton(smith);
        restUi.AddChild(smithButton);
        run.CurrentRoom = restRoom;
        runUi.EventRoom = null;
        runUi.RestSiteRoom = restUi;
        active.Screen = restUi;
        var restState = Read();
        string restId = (string)Input("rest_site")["room_id"]!;
        var restRows = (List<Dictionary<string, object?>>)Field(restState, "rest_site")["options"]!;
        Check(restId != darvId && Indices(Input("rest_site")).SequenceEqual([1])
            && restRows[1]["id"] is "SMITH" && restRows[0]["has_button"] is false && IsSettledState(restState),
            "rest choice uses the model index and ID even when SMITH is the first UI button");
        Check(!Ok(ExecuteChooseRestOption(player, new(smithById) { ["index"] = Element(0) })) && smithButton.Clicks == 0,
            "conflicting rest option index and ID fire no controls");
        restRoom.Options = [heal, smith, smith];
        Check(Indices(Input("rest_site")).SequenceEqual([1])
            && !Ok(ExecuteChooseRestOption(player, new() { ["index"] = Element(2) })) && smithButton.Clicks == 0,
            "rest release uses the first matching index even when an option is duplicated");
        restRoom.Options = [heal, smith];

        var restBox = OpenBox(restUi);
        var restBoxState = Field(Field(Read(), "overlay"), "pandoras_box");
        var restReturn = Field(restBoxState, "return_room");
        var restInputId = (string)restBoxState["input_id"]!;
        Check(restReturn["kind"] is "rest_site" && Equals(restReturn["room_id"], restId)
            && GetGameplayActionBlockingError("choose_rest_option") != null && !Ok(ExecuteChooseRestOption(player, smithById))
            && smithButton.Clicks == 0, "rest box records the same room and blocks SMITH");
        Check(Ok(Close(restInputId)) && restBox.Confirm.Clicks == 1, "rest box closes once");

        capstones.CurrentCapstoneScreen = active.Screen = deckView;
        restUi.ProceedButton.IsEnabled = true;
        var coveredRest = Read();
        Check(coveredRest["state_type"] is "rest_site" && Field(coveredRest, "rest_site")["can_proceed"] is true
            && Equals(Input("rest_site")["room_id"], restId) && Unavailable(Input("rest_site"), "capstone", false)
            && !IsSettledState(coveredRest), "D2 keeps the rest site and masks both live controls under the deck");
        Check(!Ok(Close(restInputId)) && !Ok(ExecuteChooseRestOption(player, smithById)) && !Ok(ExecuteProceed(player, []))
            && smithButton.Clicks == 0 && restUi.ProceedButton.Clicks == 0
            && ReferenceEquals(capstones.CurrentCapstoneScreen, deckView), "D2 neither dismisses the deck nor clicks through it");

        var rewards = new NRewardsScreen();
        var rewardProceed = new NProceedButton();
        rewards.AddChild(rewardProceed);
        capstones.CurrentCapstoneScreen = null;
        NOverlayStack.Instance!.Top = active.Screen = rewards;
        Check(Unavailable(Input("rest_site"), "overlay", false) && Ok(ExecuteProceed(player, []))
            && rewardProceed.Clicks == 1 && restUi.ProceedButton.Clicks == 0, "proceed retains the existing rewards route above a room");
        NOverlayStack.Instance.Top = null;
        active.Screen = restUi;
        restUi.ProceedButton.IsEnabled = false;
        foreach (var (update, reset) in new (Action Apply, Action Reset)[]
        {
            (() => smithButton.Unclickable = true, () => smithButton.Unclickable = false),
            (() => smithButton.IsEnabled = false, () => smithButton.IsEnabled = true),
            (() => smithButton.MouseFilter = Control.MouseFilterEnum.Ignore, () => smithButton.MouseFilter = Control.MouseFilterEnum.Stop),
            (() => smithButton.Processing = false, () => smithButton.Processing = true),
            (() => smithButton.Visible = false, () => smithButton.Visible = true),
            (() => smithButton.Option = smith with { }, () => smithButton.Option = smith),
            (() => smith.IsEnabled = false, () => smith.IsEnabled = true)
        })
        {
            update();
            Check(Unavailable(Input("rest_site"), "no_input", true) && !Ok(ExecuteChooseRestOption(player, smithById))
                && smithButton.Clicks == 0, "unavailable or stale SMITH produces no published index and no release");
            reset();
        }

        foreach (var (reason, apply, reset) in new (string, Action, Action)[]
        {
            ("modal", () => OpenPandoraTestModal = new Control(), () => OpenPandoraTestModal = null),
            ("ftue", () => Engine.Tree.FtueVisible = true, () => Engine.Tree.FtueVisible = false),
            ("console", () => NDevConsole.IsConsoleVisible = true, () => NDevConsole.IsConsoleVisible = false),
            ("run_submenu", () => Engine.Tree.RunSubmenu = new Control(), () => Engine.Tree.RunSubmenu = null),
            ("map", () => NMapScreen.Instance!.IsOpen = true, () => NMapScreen.Instance!.IsOpen = false),
            ("hotkey_block", () => NHotkeyManager.Instance = new(), () => NHotkeyManager.Instance = null)
        })
        {
            apply();
            NHotkeyManager.Instance?.BlockingScreens.Add(new Control());
            Check(Unavailable(Input("rest_site"), reason, false) && !Ok(ExecuteChooseRestOption(player, smithById))
                && smithButton.Clicks == 0, $"{reason} blocks the underlying input");
            reset();
        }
        NHotkeyManager.Instance = new();
        NHotkeyManager.Instance.BlockingScreens.Add(new Control { Live = false });
        NHotkeyManager.Instance.BlockingScreens.Add(new Control { InTree = false });
        NHotkeyManager.Instance.BlockingScreens.Add(new Control { Visible = false });
        Check(Indices(Input("rest_site")).SequenceEqual([1]) && NHotkeyManager.Instance.BlockingScreens.Count == 3,
            "GET ignores inactive hotkey covers without pruning the game-owned list");
        NHotkeyManager.Instance = null;

        manager.IsChangingRooms = true;
        Check(Unavailable(Input("rest_site"), "room_changing", null) && !Ok(ExecuteChooseRestOption(player, smithById))
            && smithButton.Clicks == 0, "room change refuses rest input");
        manager.IsChangingRooms = false;
        runUi.RestSiteRoom = new NRestSiteRoom(new RestSiteRoom());
        active.Screen = runUi.RestSiteRoom;
        Check(Unavailable(Input("rest_site"), "room_unreadable", null) && Input("rest_site")["room_id"] == null,
            "a rest site node for another model cannot identify this visit");
        runUi.RestSiteRoom = restUi;
        active.Screen = restUi;
        smithButton.OnReleased = () => smithButton.IsEnabled = false;
        var selected = ExecuteChooseRestOption(player, smithById);
        Check(Ok(selected) && selected["index"] is 1 && selected["option_id"] is "SMITH"
            && !Ok(ExecuteChooseRestOption(player, smithById)) && smithButton.Clicks == 1, "SMITH fires once and retains its response shape");
        restUi.ProceedButton.IsEnabled = true;
        var exit = Read();
        Check(Input("rest_site")["can_proceed"] is true && IsSettledState(exit)
            && StateFingerprint(exit) != StateFingerprint(restState), "rest site can settle on its actual ProceedButton");
        restUi.ProceedButton.OnReleased = restUi.MarkExiting;
        Check(Ok(ExecuteProceed(player, [])) && !Ok(ExecuteProceed(player, [])) && restUi.ProceedButton.Clicks == 1
            && Unavailable(Input("rest_site"), "room_changing", null), "exiting rest site rejects a second proceed");

        manager.NetService!.Type = NetGameType.Host;
        Check(!Field(Read(), "rest_site").ContainsKey("room_input") && Ok(ExecuteProceed(player, []))
            && restUi.ProceedButton.Clicks == 2, "multiplayer rest site retains the legacy state and dispatch");
        manager.NetService.Type = NetGameType.Singleplayer;
        run.IsCustomGame = true;
        Check(!Field(Read(), "rest_site").ContainsKey("room_input") && ReadPandorasBoxReturnRoom(player) == null,
            "custom games retain the legacy state and have no return-room identity");
        run.IsCustomGame = false;

        var normalEvent = new EventModel(new("OTHER"), new("Other Event"));
        run.CurrentRoom = new EventRoom(normalEvent, normalEvent);
        runUi.RestSiteRoom = null;
        var normalUi = new NEventRoom(normalEvent);
        runUi.EventRoom = normalUi;
        var legacyButton = new NEventOptionButton(normalEvent, new EventOption("Other"), 0);
        normalUi.Layout.Options.AddChild(legacyButton);
        foreach (Control capstone in new Control[] { deckView, new NCardPileScreen() })
        {
            capstones.CurrentCapstoneScreen = active.Screen = capstone;
            Check(Read()["state_type"] is "event" && !Field(Read(), "event").ContainsKey("room_input")
                && GetGameplayActionBlockingError("choose_event_option") == null && Ok(ExecuteChooseEventOption(rowZero))
                && !Ok(Close(restInputId)) && ReferenceEquals(capstones.CurrentCapstoneScreen, capstone),
                "base routing and actions remain in effect for an unrelated event under deck or combat pile view");
        }
        Check(legacyButton.Clicks == 2, "unrelated events use the same legacy button for each request");

        capstones.CurrentCapstoneScreen = null;
        active.Screen = null;
        NGame.Instance = null;
        NRun.Instance = null;
        NMapScreen.Instance = null;
        manager.Run = null;
        Console.WriteLine($"Room input: {Checks - initialChecks} checks passed");
    }
}
