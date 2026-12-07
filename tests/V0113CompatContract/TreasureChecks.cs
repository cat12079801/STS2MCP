using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.TreasureRoomRelic;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void CheckTreasure()
    {
        var room = new TreasureRoom();
        var run = new RunState { CurrentRoom = room, GameMode = GameMode.Blitz };
        var player = new Player(run);
        var other = new Player(run) { NetId = 2 };
        run.LocalPlayer = player;
        run.Players.AddRange([player, other]);
        var ui = new NTreasureRoom(room);
        var chest = ui.Chest!;
        var proceed = ui.ProceedButton;
        var collection = ui.Collection;
        var sync = RunManager.Instance.TreasureRoomRelicSynchronizer;
        var a = new RelicModel("PEAR");
        var b = new RelicModel("PEAR");
        sync.Relics = [a, b];
        sync.Rounds = 2;

        Dictionary<string, object?> Read() => BuildTreasureState(room, run);
        Dictionary<string, object?> ReadMp() => BuildMultiplayerTreasureState(room, run);
        static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value);
        static Dictionary<string, JsonElement> Guard(object? input) => new() { ["expected_treasure_input"] = Json(input) };
        static bool Ok(Dictionary<string, object?> result) => Equals(result["status"], "ok");
        Dictionary<string, object?> Open(Dictionary<string, JsonElement> data) => ExecuteTreasureAction(run, "open_treasure_chest", data);
        Dictionary<string, object?> Claim(int index, Dictionary<string, JsonElement> data)
        {
            data["index"] = Json(index);
            return ExecuteTreasureAction(run, "claim_treasure_relic", data);
        }
        static Dictionary<string, object?> GameState(Dictionary<string, object?> treasure)
            => new() { ["state_type"] = "treasure", ["treasure"] = treasure };
        string Markdown(Dictionary<string, object?> state, bool multiplayer = false)
        {
            var text = new StringBuilder();
            FormatTreasureMarkdown(text, state, multiplayer);
            return text.ToString();
        }

        NRun.Instance = new() { TreasureRoom = ui };
        ActiveScreenContext.Instance.Current = ui;
        Check(Equals(Read()["phase"], "loading") && !Ok(Open([])) && chest.Presses == 0,
            "visible chest is read-only until EnterInternal completes");
        room.CompleteEntry(run);
        RunManager.Instance.IsChangingRooms = true;
        Check(Equals(Read()["phase"], "loading") && !Ok(Open([])), "room change cannot open a chest");
        RunManager.Instance.IsChangingRooms = false;
        ui.Ready = false;
        Check(Read()["can_open"] is null && !Ok(Open([])), "unready node yields a missing observation");
        ui.Ready = true;
        NRun.Instance.TreasureRoom = new NTreasureRoom(new TreasureRoom());
        Check(Read()["room_id"] is null && !Ok(Open([])), "old scene for a different room cannot be clicked");
        NRun.Instance.TreasureRoom = ui;

        ActiveScreenContext.Instance.Current = new ShopNode();
        Check(Equals(Read()["phase"], "unknown") && !Ok(Open([])), "background room cannot open");
        ActiveScreenContext.Instance.Current = ui;
        NModalContainer.Instance!.OpenModal = new object();
        Check(!Ok(Open([])) && Read()["can_open"] is false, "modal blocks open even when the room is current");
        NModalContainer.Instance.OpenModal = null;
        FtueVisible = true;
        Check(!Ok(Open([])), "FTUE blocks open");
        FtueVisible = false;
        MapVisible = true;
        Check(!Ok(Open([])), "visible map blocks open");
        MapVisible = false;
        chest.VisibleInTree = false;
        Check(Read()["chest_visible"] is false && !Ok(Open([])), "effective visibility blocks open");
        chest.VisibleInTree = true;
        chest.IsEnabled = false;
        Check(Read()["chest_enabled"] is false && !Ok(Open([])), "disabled chest cannot open");
        chest.IsEnabled = true;
        ui.Chest = null;
        var missing = Read();
        Check(missing["chest_visible"] is null && missing["chest_enabled"] is null && missing["can_open"] is null
            && missing.ContainsKey("message") && !Ok(Open([])), "missing chest yields null with reason and zero clicks");
        ui.Chest = chest;

        int candidateReads = sync.CandidateReads;
        var closed = Read();
        var closedId = closed["input_id"];
        foreach (bool passive in new[] { false, true, false, true })
        {
            _passiveRead = passive;
            foreach (var state in new[] { Read(), ReadMp() })
                Check(Equals(state["input_id"], closedId) && state["can_open"] is true && Equals(state["phase"], "closed")
                    && state["empty_chest"] is null && !state.ContainsKey("relics") && !state.ContainsKey("bids"),
                    "ordinary/passive solo/multiplayer reads retain the closed input without pre-revealing any offer");
        }
        Check(sync.CandidateReads == candidateReads && chest.Presses == 0 && proceed.Presses == 0
            && player.Gold == 70, "GET never reads unopened candidates, presses buttons or grants gold");
        Check(Markdown(closed).Contains("treasure_open_chest()") && !Markdown(closed).Contains("PEAR")
            && Markdown(closed, true).Contains("mp_treasure_open_chest()"), "closed Markdown advertises explicit open");
        Check(!Ok(Open(Guard("stale"))) && !Ok(Open(Guard(1))) && !Ok(Open(Guard(null))) && chest.Presses == 0,
            "invalid or stale input cannot open");
        chest.OnPressed = () =>
        {
            chest.IsEnabled = false;
            player.Gold += 17;
        };
        var opened = Open(Guard(closedId));
        Check(Ok(opened) && Equals(opened["action"], "open_treasure_chest") && Equals(opened["input_id"], closedId)
            && chest.Presses == 1 && player.Gold == 87, "open acknowledges one click on the game's chest handler");
        var opening = Read();
        Check(IsSettledState(GameState(closed)) && !IsSettledState(GameState(opening))
            && StateFingerprint(GameState(closed)) != StateFingerprint(GameState(opening)),
            "the action wait observes opening as a state change but waits for the next input");
        Check(Equals(opening["phase"], "resolving") && !Ok(Open(Guard(closedId))) && !Ok(Open([])) && chest.Presses == 1,
            "both guarded and unguarded duplicate opens are rejected during animation");

        ui.CollectionOpen = true;
        var first = new NTreasureRoomRelicHolder { Index = 0, IsEnabled = true, Relic = new(a) };
        var second = new NTreasureRoomRelicHolder { Index = 1, IsEnabled = true, Relic = new(b) };
        collection.HoldersInUse.AddRange([second, first]);
        proceed.IsSkip = true;
        proceed.IsEnabled = true;
        collection.OpenedTicks = Godot.Time.Ticks - 200;
        void RejectOffer(string why)
        {
            var state = Read();
            Check(state["candidates_complete"] is not true && state["input_id"] is null && !state.ContainsKey("relics")
                && !Ok(Claim(1, [])) && !Ok(ExecuteProceed(player, Guard("stale")))
                && first.Presses == 0 && second.Presses == 0 && proceed.Presses == 0, why);
        }
        RejectOffer("the exact 200 ms boundary still suppresses selection");
        collection.OpenedTicks--;
        second.MouseFilter = Godot.Control.MouseFilterEnum.Ignore;
        RejectOffer("a mouse-suppressed holder invalidates the whole row");
        second.MouseFilter = Godot.Control.MouseFilterEnum.Stop;
        second.IsEnabled = false;
        RejectOffer("a disabled holder invalidates the whole row");
        second.IsEnabled = true;
        second.VisibleInTree = false;
        RejectOffer("a holder hidden by an ancestor invalidates the whole row");
        second.VisibleInTree = true;
        second.Index = 0;
        RejectOffer("duplicate indices invalidate the whole row");
        second.Index = 1;
        second.Relic = null;
        RejectOffer("a missing model does not shift any index");
        second.Relic = new(a);
        RejectOffer("another model with the same entry ID fails identity comparison");
        second.Relic = new(b);
        collection.HoldersInUse.Remove(first);
        RejectOffer("a partial holder list cannot be used");
        collection.HoldersInUse.Add(first);

        sync.FailCandidateRead = true;
        var failed = Read();
        Check(Equals(failed["phase"], "unknown") && failed["can_open"] is null && failed["candidates_complete"] is null
            && failed["input_id"] is null && failed.ContainsKey("unavailable_reasons") && !Ok(Claim(1, []))
            && second.Presses == 0, "read failure has null fields and a diagnostic, with no click");
        sync.FailCandidateRead = false;
        var offered = Read();
        var offeredId = offered["input_id"];
        var rows = (List<Dictionary<string, object?>>)offered["relics"]!;
        Check(Equals(offered["room_id"], closed["room_id"]) && !Equals(offeredId, closedId)
            && Equals(offered["phase"], "offered") && Equals(offered["game_mode"], "Blitz") && Equals(offered["pick_round"], 0)
            && offered["candidates_complete"] is true && offered["can_proceed"] is true && offered["proceed_is_skip"] is true
            && rows.Count == 2 && Equals(rows[0]["index"], 1) && Equals(rows[1]["index"], 0)
            && Equals(rows[0]["id"], rows[1]["id"]), "same-ID offers retain the actual holder order and indices alongside Skip");
        Check(Markdown(offered).Contains("skips the relic choice") && !Markdown(offered).Contains("proceed_to_map"),
            "the offered Markdown prioritizes the candidates");
        Check(!Ok(ExecuteProceed(player, Guard(offeredId))) && proceed.Presses == 0,
            "the current offer does not authorize guarded proceed on Skip");

        var rewards = new NRewardsScreen();
        var rewardsProceed = new NProceedButton { IsEnabled = true };
        rewards.Children.Add(rewardsProceed);
        NOverlayStack.Instance.Top = rewards;
        ActiveScreenContext.Instance.Current = rewards;
        Check(!Ok(ExecuteProceed(player, Guard(offeredId))) && rewardsProceed.Presses == 0 && proceed.Presses == 0,
            "guarded proceed cannot fall through to an extra rewards overlay");
        Check(Ok(ExecuteProceed(player, [])) && rewardsProceed.Presses == 1 && proceed.Presses == 0,
            "manual proceed still handles extra rewards first");
        NOverlayStack.Instance.Top = null;
        ActiveScreenContext.Instance.Current = ui;

        collection.HoldersInUse.Reverse();
        Check(!Ok(Claim(1, Guard(offeredId))) && second.Presses == 0, "holder reordering invalidates old input");
        collection.HoldersInUse.Reverse();
        player.NetId = 3;
        Check(!Ok(Claim(1, Guard(offeredId))) && second.Presses == 0, "another local player cannot use the old input");
        player.NetId = 1;
        second.OnPressed = () => sync.Votes[player.NetId] = new(true, second.Index);
        var accepted = Claim(1, Guard(offeredId));
        Check(Ok(accepted) && Equals(accepted["action"], "claim_treasure_relic") && Equals(accepted["input_id"], offeredId)
            && Equals(accepted["index"], rows[0]["index"]) && Equals(accepted["relic_id"], rows[0]["id"])
            && first.Presses == 0 && second.Presses == 1, "accepted claim echoes and presses the exact displayed holder");
        var bidState = ReadMp();
        var bids = (List<Dictionary<string, object?>>)bidState["bids"]!;
        Check(bidState["is_bidding_phase"] is true && bids[0]["voted"] is true && Equals(bids[0]["vote_relic_index"], 1)
            && bids[1]["voted"] is false && bidState["all_bid"] is false,
            "multiplayer exposes confirmed or predicted bid indices while choices are displayed");
        Check(Equals(Read()["phase"], "resolving") && !Ok(Claim(1, [])) && !Ok(Claim(1, Guard(offeredId)))
            && second.Presses == 1, "local vote locks claims before the game updates the holder");

        sync.Round = 1;
        sync.Relics = [a];
        sync.Votes.Clear();
        first.IsEnabled = false;
        Check(Equals(Read()["phase"], "resolving") && !Ok(Claim(0, [])), "awarding and rebinding block the next claim");
        collection.HoldersInUse.Remove(second);
        first.IsEnabled = true;
        var secondOffer = Read();
        var secondId = secondOffer["input_id"];
        Check(IsSettledState(GameState(secondOffer))
            && StateFingerprint(GameState(offered)) != StateFingerprint(GameState(secondOffer)),
            "a new offered round changes the fingerprint even when both phases are offered");
        Check(Equals(secondOffer["pick_round"], 1) && !Equals(secondId, offeredId)
            && !Ok(Claim(0, Guard(offeredId))), "new round has a distinct input with the remaining index");
        first.OnPressed = () => sync.Votes[player.NetId] = new(true, first.Index);
        Check(Ok(Claim(0, [])) && first.Presses == 1, "manual unguarded claim still uses the public index");

        sync.Relics = null;
        collection.Completion.SetResult();
        Check(Equals(Read()["phase"], "resolving") && !Ok(ExecuteProceed(player, [])),
            "completed task does not allow exit while relic collection remains open");
        ui.CollectionOpen = false;
        Check(Equals(Read()["phase"], "resolving") && !Ok(ExecuteProceed(player, [])),
            "completed task does not allow exit while button still says Skip");
        proceed.IsSkip = false;
        proceed.VisibleInTree = false;
        Check(Read()["can_proceed"] is true && !Ok(ExecuteProceed(player, [])),
            "a hidden proceed button may be enabled but cannot be clicked");
        proceed.VisibleInTree = true;
        var finished = Read();
        proceed.OnPressed = () => MapVisible = true;
        Check(Equals(finished["phase"], "finished") && finished["proceed_is_skip"] is false && finished["empty_chest"] is false
            && !finished.ContainsKey("relics") && !Ok(ExecuteProceed(player, Guard(offeredId))) && proceed.Presses == 0,
            "normal exit requires the finished input");
        var exit = ExecuteProceed(player, Guard(finished["input_id"]));
        Check(Ok(exit) && Equals(exit["action"], "proceed") && Equals(exit["input_id"], finished["input_id"])
            && !Ok(ExecuteProceed(player, Guard(finished["input_id"]))) && proceed.Presses == 1,
            "normal exit clicks once and invalidates its source as the map opens");
        MapVisible = false;
        run.CurrentRoom = new MerchantRoom();
        NOverlayStack.Instance.Top = rewards;
        Check(!Ok(ExecuteProceed(player, Guard(finished["input_id"]))) && rewardsProceed.Presses == 1,
            "the finished input cannot be used in another room");
        NOverlayStack.Instance.Top = null;

        var newRoom = new TreasureRoom();
        run.CurrentRoom = newRoom;
        newRoom.CompleteEntry(run);
        var newUi = new NTreasureRoom(newRoom);
        NRun.Instance.TreasureRoom = newUi;
        ActiveScreenContext.Instance.Current = newUi;
        Check(!Equals(BuildTreasureState(newRoom, run)["room_id"], closed["room_id"]) && !Ok(Open(Guard(closedId))),
            "another room scene gets a new room ID and rejects requests for the old one");
        newUi.Chest!.IsEnabled = false;
        newUi.CollectionOpen = true;
        newUi.Collection.Empty = true;
        var empty = BuildTreasureState(newRoom, run);
        Check(Equals(empty["phase"], "resolving") && empty["empty_chest"] is true && empty["input_id"] is null,
            "empty flag is visible during animation but does not authorize exit");
        newUi.Collection.Completion.SetResult();
        newUi.CollectionOpen = false;
        newUi.ProceedButton.IsEnabled = true;
        empty = BuildTreasureState(newRoom, run);
        Check(Equals(empty["phase"], "finished") && empty["empty_chest"] is true
            && !Ok(Claim(0, [])) && Ok(ExecuteProceed(player, Guard(empty["input_id"]))) && newUi.ProceedButton.Presses == 1,
            "confirmed empty chest proceeds without a claim");

        newUi = new NTreasureRoom(newRoom);
        NRun.Instance.TreasureRoom = newUi;
        ActiveScreenContext.Instance.Current = newUi;
        newUi.Chest!.IsEnabled = false;
        newUi.CollectionOpen = true;
        newUi.Collection.HoldersInUse.Add(first);
        newUi.ProceedButton.IsSkip = true;
        newUi.ProceedButton.IsEnabled = true;
        sync.Round = 0;
        sync.Votes.Clear();
        sync.Relics = [a];
        var skipState = BuildTreasureState(newRoom, run);
        Check(Equals(skipState["phase"], "offered") && !Ok(ExecuteProceed(player, Guard(skipState["input_id"])))
            && Ok(ExecuteProceed(player, [])) && newUi.ProceedButton.Presses == 1, "manual unguarded treasure Skip still works");
        newUi.Collection.Completion.SetCanceled();
        Check(Equals(BuildTreasureState(newRoom, run)["phase"], "unknown") && !Ok(ExecuteProceed(player, [])),
            "canceled picking is never a finished exit");

        var sources = Path.Combine(AppContext.BaseDirectory, "Sources");
        foreach (string name in new[] { "McpMod.Actions.cs", "McpMod.MultiplayerActions.cs" })
            Check(File.ReadAllText(Path.Combine(sources, name)).Contains(
                "\"open_treasure_chest\" or \"claim_treasure_relic\" => ExecuteTreasureAction(runState, action, data)"),
                name + " dispatches both treasure actions to the tested handler");
        Check(File.ReadAllText(Path.Combine(sources, "McpMod.StateBuilder.cs")).Contains(
            "result[\"treasure\"] = BuildTreasureState(treasureRoom, runState);"), "ordinary, passive and wait state use the tested treasure builder");
    }
}
