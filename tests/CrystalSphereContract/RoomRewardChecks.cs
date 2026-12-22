using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP
{
    // Lists opened by an event or a rest site: rewards.return_room, card_reward.return_room and the room's closed_rewards.
    public static partial class McpMod
    {
        internal static async Task CheckRoomRewards()
        {
            int before = _checks;
            var stack = NOverlayStack.Instance;
            stack.Clear();
            _map = false;
            var run = new RunState();
            RunManager.Instance.Run = run;
            RunManager.Instance.IsChangingRooms = false;
            LocalContext.ReadPlayer = current => current.Players.FirstOrDefault();

            NRewardsScreen Open(bool terminal = false, int rewards = 2, IRunState? screenRun = null)
            {
                var list = new NRewardsScreen(screenRun, terminal);
                for (int i = 0; i < rewards; i++) list.Add(new NRewardButton(i == 1 ? new CardReward() : new Reward()));
                list.Add(new NProceedButton());
                RewardScreenReady(list);
                stack.Push(list);
                RewardScreenOpened(list);
                return list;
            }
            void Close(NRewardsScreen list)
            {
                RewardScreenClosed(list);
                stack.Remove(list);
            }
            Dictionary<string, object?>? Return(NRewardsScreen list)
            {
                GetRewardButtons(list);
                var state = new Dictionary<string, object?>();
                AttachRoomRewardReturn(state, list, RunManager.Instance.Run);
                return state.GetValueOrDefault("return_room") as Dictionary<string, object?>;
            }
            Dictionary<string, object?>? Closed(AbstractRoom room, IRunState? reader = null)
            {
                var state = new Dictionary<string, object?>();
                AttachClosedRoomRewards(state, room, reader ?? run);
                Check(state.Count == 0 || state.Keys.Single() == "closed_rewards", "only closed_rewards is added to the room");
                return state.GetValueOrDefault("closed_rewards") as Dictionary<string, object?>;
            }
            void Unbound(string why, NRewardsScreen list, AbstractRoom room)
            {
                bool bound = Return(list) != null;
                RewardCollected(list, GetRewardButtons(list)[0]);
                Close(list);
                Check(!bound && Closed(room) == null, why);
            }

            // Last reward taken directly: the list closes by itself.
            var well = new EventRoom(new EventModel("WELLSPRING"));
            run.CurrentRoom = well;
            Check(Closed(well) == null, "a room without a closed list omits closed_rewards");
            var single = Open(rewards: 1);
            var back = Return(single)!;
            Check(back["kind"] is "event" && back["event_id"] is "WELLSPRING" && back["room_id"] is string { Length: > 0 }
                && Equals(back["session_id"], _rewardSession.SessionId) && back.Count == 4, "an event list names the room it returns to");
            Check(Equals(Return(single)!["room_id"], back["room_id"]) && Equals(Return(single)!["session_id"], back["session_id"]),
                "repeated reads keep both IDs");
            var sphereMarks = new Dictionary<string, object?>();
            AddCrystalSphereRewardState(sphereMarks, single, run);
            Check(sphereMarks.Count == 0 && GetCrystalSphereRewardSessionId(single) == null, "an event list has no Crystal Sphere fields");
            var button = GetRewardButtons(single)[0];
            var directId = _rewardSession.Find(button.Reward!)!.Id;
            RewardStarted(button);
            RewardCollected(single, button);
            Close(single);
            var closed = Closed(well)!;
            var row = Rows(closed, "selection_history").Single();
            Check(Equals(closed["room_id"], back["room_id"]) && Equals(closed["session_id"], back["session_id"]) && closed.Count == 3
                && Equals(row["reward_id"], directId) && row["selection_state"] is "claimed" && row["reward_consumed"] is true
                && row["last_selection"] is "direct" && row["last_option_id"] == null,
                "the reward that closes the list is kept with the same room and session");
            Check(_rewardSession.SessionId == null, "the closed list is no longer the current session");

            // Another visit to the same event.
            var again = new EventRoom(new EventModel("WELLSPRING"));
            run.CurrentRoom = again;
            Check(Closed(again) == null, "another visit does not read the closed list");
            var other = Open();
            Check(!Equals(Return(other)!["room_id"], back["room_id"]) && !Equals(Return(other)!["session_id"], back["session_id"]),
                "another visit has its own IDs");
            Close(other);
            Check(Rows(Closed(again)!, "selection_history").Count == 0, "proceeding with nothing taken leaves an empty history");

            // A rest site: a skipped card, a map view over the list, then proceed.
            var rest = new RestSiteRoom();
            run.CurrentRoom = rest;
            var healed = Open(rewards: 3);
            var restBack = Return(healed)!;
            Check(restBack["kind"] is "rest_site" && restBack.ContainsKey("event_id") && restBack["event_id"] == null,
                "a rest site list has a null event ID");
            var items = GetRewardButtons(healed);
            var cardId = _rewardSession.Find(items[1].Reward!)!.Id;
            RewardStarted(items[1]);
            var cards = new NCardRewardSelectionScreen();
            ((CardReward)items[1].Reward!).SetScreen(cards);
            stack.Push(cards);
            Task<int?> skip = Task.FromResult<int?>(1);
            RewardChoiceTask(cards, ref skip);
            Dictionary<string, object?>? CardReturn()
            {
                var state = new Dictionary<string, object?>();
                AttachRoomRewardReturn(state, FindDirectRewardList(cards, GetCardRewardParent(cards)), run);
                return state.GetValueOrDefault("return_room") as Dictionary<string, object?>;
            }
            Check(CardReturn() is { } cardBack && cardBack.OrderBy(pair => pair.Key).SequenceEqual(restBack.OrderBy(pair => pair.Key)),
                "the card selection carries its list's return room");
            var cover = new Cover();
            stack.Push(cover);
            Check(CardReturn() == null, "a covered card selection is not matched");
            stack.Remove(cover);
            await skip;
            _map = true;
            RewardMapOpened();
            _map = false;
            Check(Equals(CardReturn()?["session_id"], restBack["session_id"]), "a temporary map view keeps the session");
            stack.Remove(cards);
            RewardNotConsumed(healed, items[1]);
            RewardStarted(items[0]);
            RewardCollected(healed, items[0]);
            Close(healed);
            var history = Rows(Closed(rest)!, "selection_history");
            Check(history.Count == 2 && history.Any(entry => Equals(entry["reward_id"], cardId) && entry["selection_state"] is "skipped"
                    && entry["reward_consumed"] is false && entry["last_selection"] is "skip" && entry["last_option_id"] is "Skip")
                && history.Count(entry => entry["selection_state"] is "claimed") == 1,
                "proceeding keeps the skipped card and leaves out the reward nobody touched");

            // The next list in the same visit replaces the result; a card closes it.
            var next = Open(rewards: 2);
            Check(Closed(rest) == null && Equals(Return(next)!["room_id"], restBack["room_id"])
                && !Equals(Return(next)!["session_id"], restBack["session_id"]), "a new list in the same visit drops the old result");
            var pick = GetRewardButtons(next)[1];
            RewardStarted(pick);
            var choice = new NCardRewardSelectionScreen();
            ((CardReward)pick.Reward!).SetScreen(choice);
            stack.Push(choice);
            Task<int?> taken = Task.FromResult<int?>(0);
            RewardChoiceTask(choice, ref taken);
            await taken;
            stack.Remove(choice);
            RewardCollected(next, pick);
            Close(next);
            Check(Rows(Closed(rest)!, "selection_history").Single() is { } card && card["last_selection"] is "card"
                && card["reward_consumed"] is true, "the last card selection is kept");

            // Not a return to the room.
            Unbound("a terminal list is not bound and drops the older result", Open(terminal: true), rest);
            Unbound("a list of another run is not bound", Open(screenRun: new RunState()), rest);
            var combat = new CombatRoom();
            run.CurrentRoom = combat;
            Unbound("a fight's list is not bound", Open(terminal: true), combat);
            Unbound("a fight's custom list is not bound", Open(), combat);
            var shop = new MerchantRoom();
            run.CurrentRoom = shop;
            Unbound("a shop's list is not bound", Open(), shop);
            var fake = new EventRoom(new FakeMerchant());
            run.CurrentRoom = fake;
            Unbound("the fake merchant's list is not bound", Open(), fake);
            var sphereEvent = new EventRoom(new CrystalSphere());
            run.CurrentRoom = sphereEvent;
            Unbound("a Crystal Sphere event's list is not bound", Open(), sphereEvent);
            var sphere = CreateSphere(run);
            sphere.Model.DivinationCount = 0;
            stack.Push(sphere);
            var sphereList = Open();
            Check(Return(sphereList) == null && GetCrystalSphereRewardSessionId(sphereList) != null, "a sphere's list keeps only the sphere contract");
            Close(sphereList);
            Check(Closed(sphereEvent) == null && BuildCrystalSphereState(sphere, run)["closed_rewards"] != null,
                "a sphere's list is kept on the sphere, not on the room");
            stack.Remove(sphere);

            run.CurrentRoom = rest;
            run.GameMode = GameMode.Blitz;
            Unbound("Blitz is not bound", Open(), rest);
            run.GameMode = GameMode.Standard;
            run.IsCustomGame = true;
            Unbound("a custom run is not bound", Open(), rest);
            run.IsCustomGame = false;
            RunManager.Instance.NetService.Type = NetGameType.Host;
            Unbound("a multiplayer host is not bound", Open(), rest);
            RunManager.Instance.NetService.Type = NetGameType.Singleplayer;
            LocalContext.ReadPlayer = _ => null;
            Unbound("an unknown local player is not bound", Open(), rest);
            LocalContext.ReadPlayer = current => current.Players.FirstOrDefault();
            RunManager.Instance.IsChangingRooms = true;
            Unbound("a list opened during a room change is not bound", Open(), rest);
            RunManager.Instance.IsChangingRooms = false;

            // A relic taken from the list opens another one.
            var outer = Open(rewards: 1);
            var relic = GetRewardButtons(outer)[0];
            RewardStarted(relic);
            var inner = Open(rewards: 1);
            Unbound("a list opened from another list does not return to the room", inner, rest);
            RewardCollected(outer, relic);
            Close(outer);
            Check(Closed(rest) == null, "the outer list whose session was replaced does not claim a result");
            // A selection screen completes its task before it removes itself.
            var selection = new Cover();
            stack.Push(selection);
            var late = Open();
            stack.Remove(selection);
            Check(Return(late) != null, "a selection screen that is about to close does not hide the return room");

            // Leaving the room, or the run, with the list open.
            RewardCollected(late, GetRewardButtons(late)[0]);
            RewardRoomExited(late);
            Close(late);
            Check(Closed(rest) == null, "leaving the room keeps nothing");
            var changing = Open();
            RunManager.Instance.IsChangingRooms = true;
            Check(Return(changing) == null, "no return room is shown during a room change");
            Close(changing);
            RunManager.Instance.IsChangingRooms = false;
            Check(Closed(rest) == null, "a list removed by a room change keeps nothing");
            var moved = Open();
            run.CurrentRoom = combat;
            Check(Return(moved) == null, "the return room is the current room");
            Close(moved);
            run.CurrentRoom = rest;
            Check(Closed(rest) == null, "a list closed in another room keeps nothing");
            var old = Open();
            RunManager.Instance.Run = new RunState { CurrentRoom = rest };
            Close(old);
            RunManager.Instance.Run = run;
            Check(Closed(rest) == null, "a list closed in another run keeps nothing");
            Close(Open());
            Check(Closed(rest) != null && Closed(rest, new RunState()) == null, "another run does not read the result");

            // The host without screens keys lists by their RewardsSet.
            void HeadlessOpen(object set, bool terminal, params object[] rewards)
            {
                BindHeadlessRoomRewards(set, run, terminal);
                _rewardSession.Open(set, run);
                foreach (var reward in rewards) _rewardSession.Register(reward, fresh: true);
                _rewardSession.Sync(rewards);
            }
            Dictionary<string, object?>? HeadlessReturn(object set)
            {
                var state = new Dictionary<string, object?>();
                AttachRoomRewardReturn(state, set, run);
                return state.GetValueOrDefault("return_room") as Dictionary<string, object?>;
            }
            object potions = new(), first = new(), second = new();
            run.CurrentRoom = well;
            HeadlessOpen(potions, false, first, second);
            var headless = HeadlessReturn(potions)!;
            Check(Equals(headless["room_id"], back["room_id"]) && headless["event_id"] is "WELLSPRING" && Closed(well) == null,
                "the host without screens binds the same room");
            _rewardSession.Begin(_rewardSession.Find(first)!);
            _rewardSession.Complete(_rewardSession.Find(first)!, consumed: true);
            HeadlessOpen(potions, false, first, second);
            Check(HeadlessReturn(potions)!.SequenceEqual(headless), "reading the list again keeps its return room");
            HeadlessRewardsClose();
            HeadlessRewardsClose();
            Check(Equals(Closed(well)!["session_id"], headless["session_id"])
                && Rows(Closed(well)!, "selection_history").Single()["last_selection"] is "direct", "the host's close keeps the result once");
            object fight = new();
            HeadlessOpen(fight, true, first);
            Check(HeadlessReturn(fight) == null, "a terminal set is not bound");
            HeadlessRewardsClose();
            object parent = new(), child = new();
            HeadlessOpen(parent, false, first);
            _rewardSession.Begin(_rewardSession.Find(first)!);
            HeadlessOpen(child, false, second);
            Check(HeadlessReturn(child) == null, "a set opened while another reward resolves is not bound");
            HeadlessOpen(parent, false, first);
            HeadlessOpen(child, false, second);
            Check(HeadlessReturn(child) == null, "the answer for a set does not change later");
            HeadlessRewardsClose();
            Check(Closed(well) == null, "an unbound set leaves no result");

            // The builders add the fields; no reward_session_id may mark these lists as the sphere's.
            string Source(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Sources", name));
            var builder = Source("McpMod.StateBuilder.cs");
            Check(builder.Contains("AttachRoomRewardReturn(state, rewardsScreen, runState);")
                && builder.Contains("AttachRoomRewardReturn(state, FindDirectRewardList(cardScreen, parent), ")
                && builder.Contains("AttachClosedRoomRewards(state, eventRoom, runState);")
                && builder.Contains("AttachClosedRoomRewards(state, restSiteRoom, runState);"), "the live and shared builders are wired");
            var host = Source("McpMod.HeadlessRun.cs");
            Check(host.IndexOf("BindHeadlessRoomRewards(set, run, terminal);", StringComparison.Ordinal) is > 0 and var bind
                && bind < host.IndexOf("        HeadlessRewardsOpen(set);", StringComparison.Ordinal)
                && host.Contains("AttachRoomRewardReturn(section, set, run);")
                && host.Contains("AttachRoomRewardReturn(section, _rewardSession.Screen, "), "the builders without screens are wired");
            Console.WriteLine($"RoomRewards: {_checks - before} checks passed");
        }
    }
}
