using System.Reflection;
using System.Text;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;
using static STS2_MCP.McpMod;

await CheckCrystalSphereContract();
await CheckRoomRewards();

namespace STS2_MCP
{
    public static partial class McpMod
    {
        private static void ClearRewardPotionState() { }
        private static void InvalidateCoveredRewardPotionState() { }
    }

    public static partial class McpMod
    {
        private sealed class Cover : IOverlayScreen;
        private static bool _map, _menu, _ftue, _modal;
        private static int _checks;
        private static readonly List<string> Warnings = [];

        // Test doubles stop at the Godot/HTTP boundary. The observers, action dispatch,
        // signal observers and reward session below all come from the linked MOD files.
        private static object? GetInstanceFieldValue(object value, string field) => value.GetType()
            .GetField(field, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(value);
        private static List<T> FindAll<T>(Node node) where T : Node
            => node.Children.SelectMany(child => (child is T typed ? new[] { typed } : []).Concat(FindAll<T>(child))).ToList();
        private static T? FindFirst<T>(Node node) where T : Node => FindAll<T>(node).FirstOrDefault();
        private static bool IsNodeVisible(Control? control)
            => control != null && control.Visible && (control.Parent is not Control parent || IsNodeVisible(parent));
        private static bool IsControlVisibleOrActionable(NClickableControl? control)
            => IsNodeVisible(control) && control!.IsEnabled;
        private static bool IsMapScreenOpenOrVisible() => _map;
        private static Node? GetOpenRunSubmenu(Node _) => _menu ? new Node() : null;
        private static Node? GetOpenModalNode() => _modal ? new Node() : null;
        private static bool IsAnyFtueVisible(Node _) => _ftue;
        private static string StripRichTextTags(string text) => text;
        private static Dictionary<string, object?> Error(string message) => new() { ["status"] = "error", ["message"] = message };
        private static string? TryReadStringParam(Dictionary<string, JsonElement> data, string key)
            => data.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        private static void Warn(string key, Exception exception) => Warn(key, exception.Message);
        private static void Warn(string key, string message) => Warnings.Add($"{key}: {message}");

        private static void Check(bool condition, string message)
        {
            _checks++;
            if (!condition) throw new Exception(message);
        }
        private static JsonElement Json(object? value) => JsonSerializer.SerializeToElement(value);
        private static bool Ok(Dictionary<string, object?>? response) => response?.GetValueOrDefault("status") is "ok";
        private static List<Dictionary<string, object?>> Rows(Dictionary<string, object?> state, string key)
            => (List<Dictionary<string, object?>>)state[key]!;
        private static Dictionary<string, object?> Object(Dictionary<string, object?> state, string key)
            => (Dictionary<string, object?>)state[key]!;
        private static Dictionary<string, JsonElement> Guard(object? id) => new() { ["expected_crystal_sphere_input"] = Json(id) };
        private static Dictionary<string, JsonElement> Target(int x, int y, object? id)
        {
            var data = Guard(id);
            data["x"] = Json(x);
            data["y"] = Json(y);
            return data;
        }

        private static void CheckStandardSolo(RunState run, NCrystalSphereScreen sphere)
        {
            Dictionary<string, object?> Read(bool? expected, string? unavailable = null)
            {
                Warnings.Clear();
                var state = BuildCrystalSphereState(sphere, run);
                var markdown = new StringBuilder();
                FormatCrystalSphereMarkdown(markdown, state);
                bool present = Json(state).TryGetProperty("standard_solo", out var value);
                Check(expected is bool verdict
                    ? present && value.ValueKind == (verdict ? JsonValueKind.True : JsonValueKind.False)
                        && markdown.ToString().Contains($"Standard solo: {(verdict ? "true" : "false")}")
                    : !present && !markdown.ToString().Contains("Standard solo:"),
                    $"JSON and Markdown agree on standard_solo ({expected}, {unavailable})");
                Check(unavailable == null ? Warnings.Count == 0 : Warnings.Any(w =>
                        w.StartsWith($"crystal_sphere.standard_solo.{unavailable}: ", StringComparison.Ordinal)),
                    $"standard_solo reports the read failure ({unavailable})");
                return state;
            }

            var standard = Read(true);
            var standardId = standard["input_id"];
            var big = sphere.GetNodeOrNull<NClickableControl>("%BigDivinationButton")!;
            Dictionary<string, object?> SetBig(object? id)
            {
                var data = Guard(id);
                data["tool"] = Json("big");
                return ExecuteCrystalSphereAction(run, "crystal_sphere_set_tool", data);
            }

            run.IsCustomGame = true;
            var custom = Read(false);
            var customId = custom["input_id"];
            Check(standardId is string && customId is string && !Equals(standardId, customId)
                && JsonElement.DeepEquals(Json(standard.Where(row => row.Key is not ("standard_solo" or "input_id")).ToDictionary()),
                    Json(custom.Where(row => row.Key is not ("standard_solo" or "input_id")).ToDictionary())),
                "the custom flag changes only the verdict and the input ID on the same board");
            const string stale = "Crystal Sphere input changed; read current state before acting";
            Check(SetBig(standardId)["message"] is stale && big.Presses == 0,
                "submission reobserves standard_solo and refuses a stale token before pressing");
            Check(Ok(SetBig(customId)) && big.Presses == 1,
                "a current token still allows the same action in custom Standard");

            run.IsCustomGame = false;
            run.Modifiers = [new object()];
            Check(Equals(Read(false)["input_id"], customId), "a modifier without the custom flag gives the same false verdict");
            run.Modifiers = null!;
            var unknownId = Read(null, "run.modifiers")["input_id"];
            Check(unknownId is string && !Equals(unknownId, standardId) && !Equals(unknownId, customId)
                && SetBig(standardId)["message"] is stale && SetBig(customId)["message"] is stale && big.Presses == 1,
                "the unknown verdict has its own input ID and rejects both prior tokens before pressing");
            Check(Ok(SetBig(unknownId)) && big.Presses == 2, "a fresh token preserves actions on the observed board");
            run.Modifiers = [];

            var players = run.Players;
            var readPlayer = LocalContext.ReadPlayer;
            LocalContext.ReadPlayer = _ => players[0];
            run.Players = [new(players[0].NetId)];
            Check(Read(false)["input_id"] is string, "a different sole player with the same NetId does not count as the local player");
            run.Players = [players[0], new(2)];
            Check(Read(false)["input_id"] == null, "multiple players do not gain matched inputs");
            run.Players = null!;
            Check(Read(null, "run.players")["input_id"] == null, "unavailable players leave matched input unknown");
            run.Players = players;
            LocalContext.ReadPlayer = _ => null;
            Check(Read(null, "local_player")["input_id"] == null, "missing local identity cannot authorize matched inputs");
            LocalContext.ReadPlayer = _ => throw new InvalidOperationException("Local player not found in player collection.");
            Check(Read(null, "local_player")["input_id"] == null && SetBig(standardId)["message"] is stale,
                "a failed local identity lookup returns an observable board and rejects the old token");
            LocalContext.ReadPlayer = readPlayer;

            var net = RunManager.Instance.NetService;
            RunManager.Instance.NetService = null!;
            Check(Read(null, "net_service")["input_id"] == null && SetBig(standardId)["message"] is stale,
                "an unavailable network type rejects the old token");
            RunManager.Instance.NetService = net;
            Check(Equals(Read(true)["input_id"], standardId), "restoring run conditions restores the original identity");
        }

        private static NCrystalSphereScreen CreateSphere(RunState run)
        {
            var screen = new NCrystalSphereScreen(new(run.Players[0]));
            for (int y = 1; y >= 0; y--)
                for (int x = 2; x >= 0; x--)
                    screen.Add(new NCrystalSphereCell(new(x, y, hidden: (x, y) != (0, 0))));
            var cells = FindAll<NCrystalSphereCell>(screen);
            var gold = new CrystalSphereGold(new(0, 0), new(2, 1));
            cells.Single(c => (c.Entity.X, c.Entity.Y) == (0, 0)).Entity.Item = gold;
            cells.Single(c => (c.Entity.X, c.Entity.Y) == (1, 0)).Entity.Item = gold;
            cells.Single(c => (c.Entity.X, c.Entity.Y) == (2, 1)).Entity.Item = new CrystalSphereCurse(new(1, 1), new(2, 1));
            screen.Add(new NClickableControl(), "%BigDivinationButton").Add(new Control(), "%Outline");
            screen.Add(new NClickableControl(), "%SmallDivinationButton").Add(new Control { Visible = false }, "%Outline");
            screen.Add(new Control { Text = "localized text" }, "%DivinationsLeft");
            screen.Add(new NProceedButton { Visible = false, IsEnabled = false }, "%ProceedButton");
            return screen;
        }

        internal static async Task CheckCrystalSphereContract()
        {
            var run = new RunState();
            RunManager.Instance.Run = run;
            var stack = NOverlayStack.Instance;
            var sphere = CreateSphere(run);
            stack.Push(sphere);
            var model = sphere.Model;
            var small = sphere.GetNodeOrNull<NClickableControl>("%SmallDivinationButton")!;
            var proceed = sphere.GetNodeOrNull<NProceedButton>("%ProceedButton")!;
            var cell = FindAll<NCrystalSphereCell>(sphere).Single(c => (c.Entity.X, c.Entity.Y) == (1, 0));
            var tail = FindAll<NCrystalSphereCell>(sphere).Single(c => (c.Entity.X, c.Entity.Y) == (2, 0));
            Dictionary<string, object?> Read() => BuildCrystalSphereState(sphere, run);
            Dictionary<string, object?> Act(string action, Dictionary<string, JsonElement> data)
                => ExecuteCrystalSphereAction(run, "crystal_sphere_" + action, data);

            Check(Read()["input_id"] == null, "unavailable click observer fails closed");
            // Production install is also checked with the real assemblies in PatchTargetsContract.
            InstallCrystalSphereTracking();
            InstallRewardTracking();
            CheckStandardSolo(run, sphere);
            var initial = Read();
            var firstId = initial["input_id"];
            var publicCells = Rows(initial, "cells");
            Check(firstId is string && initial["divinations_left"] is 2 && initial["active_tool"] is "big"
                && initial["divinations_left_text"] is "localized text", "typed read is independent of localized label");
            Check(publicCells.Count == 6 && publicCells[0]["is_hidden"] is false
                && publicCells[1]["is_hidden"] is true && !publicCells[1].ContainsKey("item_type")
                && Rows(initial, "revealed_items").Count == 1
                && Rows(initial, "revealed_items")[0]["width"] is 2, "canonical board and partial public rectangle");
            Check(Rows(initial, "clickable_cells").Count == 5 && !Json(initial).GetRawText().Contains("CrystalSphereCurse"),
                "hidden item getter must never run, including the hidden part of a public item");
            cell.Entity.IsHovered = cell.Entity.IsHighlighted = true;
            sphere.GetNodeOrNull<Control>("%DivinationsLeft")!.Text = "different label";
            Check(Equals(firstId, Read()["input_id"]) && small.Presses == 0 && cell.Presses == 0
                && model.DivinationCount == 2, "passive reads and cosmetic state do not change the input");

            var change = Guard(firstId);
            change["tool"] = Json("small");
            small.OnClick = () => model.CrystalSphereTool = CrystalSphereMinigame.CrystalSphereToolType.Small;
            small.IsEnabled = false;
            Check(Read()["can_use_small_tool"] is true && !((List<string>)Read()["enabled_tools"]!).Contains("small")
                && !Ok(Act("set_tool", new() { ["tool"] = Json("small") })), "visible disabled tool is unavailable");
            small.IsEnabled = true;
            Check(!Ok(Act("proceed", Guard(firstId))) && proceed.Presses == 0, "positive count blocks an early exit");
            var switched = Act("set_tool", change);
            var afterSwitch = Read();
            Check(Ok(switched) && switched["tool"] is "small" && Equals(switched["input_id"], firstId)
                && afterSwitch["tool"] is "big" && afterSwitch["active_tool"] is "small" && small.Presses == 1
                && !Equals(afterSwitch["input_id"], firstId) && afterSwitch["divinations_left"] is 2,
                "response echoes the target, then independent state confirms model tool and same count");
            Check(!Ok(Act("click_cell", Target(1, 0, firstId))) && !Ok(Act("click_cell", Guard(null))),
                "stale or malformed input token is rejected");

            var inputId = afterSwitch["input_id"];
            var click = Target(1, 0, inputId);
            foreach (var (block, covered) in new (Action<bool> Set, bool Covered)[]
            {
                (value => _map = value, true), (value => _menu = value, true),
                (value => _ftue = value, true), (value => _modal = value, true),
                (value => ActiveScreenContext.Instance.Blocked = value, true),
                (value => RunManager.Instance.IsChangingRooms = value, false),
                (value => CombatManager.Instance.IsInProgress = value, false)
            })
            {
                block(true);
                var blocked = Read();
                Check(covered ? !blocked.ContainsKey("standard_solo") : blocked["standard_solo"] is true,
                    "the verdict follows the foreground independently of input readiness");
                Check(!Ok(Act("click_cell", click)) && !Ok(Act("set_tool", new() { ["tool"] = Json("big") }))
                    && !Ok(Act("proceed", [])) && blocked["input_id"] == null, "common guard blocks all actions");
                block(false);
            }
            foreach (var otherMode in new Action<bool>[]
            {
                value => RunManager.Instance.NetService.Type = value ? NetGameType.Host : NetGameType.Singleplayer,
                value => run.GameMode = value ? GameMode.Blitz : GameMode.Standard
            })
            {
                otherMode(true);
                Check(Read()["standard_solo"] is false && Read()["input_id"] == null && !Ok(Act("click_cell", click))
                    && Ok(Act("set_tool", new() { ["tool"] = Json("small") })),
                    "matched inputs are scoped to standard solo and legacy unguarded controls still work");
                otherMode(false);
            }
            var overlay = new Cover();
            stack.Push(overlay);
            Check(Act("click_cell", click)["message"] is "Crystal Sphere screen is not open"
                && Rows(Read(), "clickable_cells").Count == 0 && !Read().ContainsKey("standard_solo"),
                "higher unrelated overlay blocks the sphere and omits the verdict");
            stack.Remove(overlay);
            Check(!Ok(Act("click_cell", Target(0, 0, inputId))) && !Ok(Act("click_cell", Target(9, 0, inputId))),
                "revealed or nonexistent center is rejected");
            var wrongType = Target(1, 0, inputId);
            wrongType["x"] = Json(true);
            Check(!Ok(Act("click_cell", wrongType)), "boolean is not a coordinate");
            cell.Visible = false;
            Check(!Ok(Act("click_cell", click)) && Rows(Read(), "clickable_cells").Count == 4, "invisible cell invalidates prior input");
            cell.Visible = true;
            run.TotalFloor++;
            Check(!Ok(Act("click_cell", click)), "prior floor's input does not authorize the current input");
            run.TotalFloor--;

            var waiting = new TaskCompletionSource();
            cell.OnClick = () =>
            {
                model.DivinationCount--;
                TrackCrystalSphereClick(model, waiting.Task);
            };
            var pressed = Act("click_cell", click);
            Check(Ok(pressed) && pressed["x"] is 1 && pressed["y"] is 0 && pressed["tool"] is "small"
                && cell.Presses == 1, "one release signal, with exact target and tool in response");
            Check(Read()["divinations_left"] is 1 && Read()["is_resolving"] is true && cell.Entity.IsHidden
                && !Ok(Act("click_cell", new() { ["x"] = Json(2), ["y"] = Json(0) })) && tail.Presses == 0,
                "count alone is insufficient, and an in-flight click blocks new input");
            cell.Entity.IsHidden = false;
            waiting.SetResult();
            Check(Read()["is_resolving"] is false && Rows(Read(), "clickable_cells").Count == 4
                && !Equals(Read()["input_id"], inputId), "next board is read after completion");

            tail.OnClick = () => { model.DivinationCount--; tail.Entity.IsHidden = false; };
            var last = Act("click_cell", Target(2, 0, Read()["input_id"]));
            Check(Ok(last) && Read()["divinations_left"] is 0 && Read()["can_proceed"] is false
                && Read()["is_resolving"] is true && Read()["input_id"] == null
                && !Ok(Act("set_tool", new() { ["tool"] = Json("big") })) && !Ok(Act("click_cell", click)),
                "zero during the final gap permits neither tool, cell nor exit");
            await CheckRewardPaths(run, sphere, proceed);

            proceed.IsEnabled = true;
            Check(!Ok(Act("proceed", [])), "enabled but invisible proceed is unavailable");
            proceed.Visible = true;
            proceed.OnClick = () => _map = true;
            var priorExitId = Read()["input_id"];
            run.IsCustomGame = true;
            Check(!Ok(Act("proceed", Guard(priorExitId))) && proceed.Presses == 0, "final proceed rejects a stale run verdict");
            run.IsCustomGame = false;
            var exit = Act("proceed", Guard(Read()["input_id"]));
            Check(Ok(exit) && exit["message"] is "Proceeding from Crystal Sphere" && proceed.Presses == 1
                && !Ok(Act("proceed", [])), "exit signals once even when the open map leaves the sphere on stack");
            _map = false;

            var newSphere = CreateSphere(run);
            stack.Clear();
            stack.Push(newSphere);
            Check(!Equals(BuildCrystalSphereState(newSphere, run)["sphere_id"], initial["sphere_id"])
                && BuildCrystalSphereState(newSphere, run)["closed_rewards"] == null
                && !Ok(Act("click_cell", click)), "regenerated sphere cannot inherit input or history");
            newSphere.Model.CrystalSphereTool = CrystalSphereMinigame.CrystalSphereToolType.None;
            var noTool = BuildCrystalSphereState(newSphere, run);
            Check(noTool["active_tool"] == null && noTool["input_id"] == null
                && noTool["unavailable_reasons"] is Dictionary<string, string> toolNotes && toolNotes.ContainsKey("active_tool"), "unknown tool fails closed");
            var missing = BuildCrystalSphereState(new NCrystalSphereScreen(null), run);
            Check(missing["divinations_left"] == null && missing["input_id"] == null
                && missing["unavailable_reasons"] is Dictionary<string, string> modelNotes && modelNotes.ContainsKey("divinations_left"),
                "missing model is unknown, not zero");

            var emptySphere = CreateSphere(run);
            var emptyProceed = emptySphere.GetNodeOrNull<NProceedButton>("%ProceedButton")!;
            emptySphere.Model.DivinationCount = 1;
            stack.Remove(newSphere);
            stack.Push(emptySphere);
            var lastCell = FindAll<NCrystalSphereCell>(emptySphere).Single(c => c.Entity.X == 2 && c.Entity.Y == 0);
            lastCell.OnClick = () =>
            {
                emptySphere.Model.DivinationCount--;
                lastCell.Entity.IsHidden = false;
                emptyProceed.Visible = emptyProceed.IsEnabled = true;
            };
            var emptyBefore = BuildCrystalSphereState(emptySphere, run);
            Check(Ok(Act("click_cell", Target(2, 0, emptyBefore["input_id"]))), "last click can complete without rewards");
            var emptyAfter = BuildCrystalSphereState(emptySphere, run);
            Check(emptyAfter["divinations_left"] is 0 && emptyAfter["closed_rewards"] == null
                && emptyAfter["can_proceed"] is true && Ok(Act("proceed", Guard(emptyAfter["input_id"]))),
                "independent final board exposes direct exit without a reward session");
            Console.WriteLine($"CrystalSphereContract: {_checks} checks passed");
        }

        private static async Task CheckRewardPaths(RunState run, NCrystalSphereScreen sphere, NProceedButton proceed)
        {
            var stack = NOverlayStack.Instance;
            NRewardsScreen Open()
            {
                var rewards = new NRewardsScreen();
                rewards.Add(new NRewardButton(new Reward()));
                rewards.Add(new NRewardButton(new CardReward()));
                rewards.Add(new NRewardButton(new Reward()));
                rewards.Add(new NProceedButton());
                RewardScreenReady(rewards);
                stack.Push(rewards);
                RewardScreenOpened(rewards);
                return rewards;
            }
            void Close(NRewardsScreen rewards)
            {
                RewardScreenClosed(rewards); // Remove invokes AfterOverlayClosed before deleting the stack entry.
                stack.Remove(rewards);
            }

            var unrelatedLayer = new Cover();
            stack.Push(unrelatedLayer);
            var unrelated = Open();
            stack.Remove(unrelatedLayer);
            var unknown = new Dictionary<string, object?>();
            AddCrystalSphereRewardState(unknown, unrelated, run);
            Close(unrelated);
            Check(unknown.Count == 0 && BuildCrystalSphereState(sphere, run)["closed_rewards"] == null,
                "an intervening overlay prevents attribution, even if removed after opening");

            var rewards = Open();
            var items = GetRewardButtons(rewards);
            var state = new Dictionary<string, object?>();
            AddCrystalSphereRewardState(state, rewards, run);
            var session = state["reward_session_id"];
            var origin = Object(state, "crystal_sphere_origin");
            var sphereState = BuildCrystalSphereState(sphere, run);
            Check(Equals(origin["sphere_id"], sphereState["sphere_id"]) && origin["divinations_left"] is 0
                && Rows(origin, "cells").Single(c => c["x"] is 2 && c["y"] is 0)["is_hidden"] is false
                && Rows(origin, "revealed_items").Count == 1, "independent rewards observation has the same final public board");
            Check(!origin.ContainsKey("clickable_cells") && !origin.ContainsKey("enabled_tools")
                && !origin.ContainsKey("can_proceed") && !origin.ContainsKey("standard_solo") && !sphereState.ContainsKey("standard_solo")
                && !Rows(origin, "cells")[0].ContainsKey("is_clickable"),
                "back board is observation only");
            Check(!Ok(ExecuteCrystalSphereAction(run, "crystal_sphere_proceed", [])) && proceed.Presses == 0,
                "reward overlay blocks the sphere's exit");

            var card = (CardReward)items[1].Reward!;
            RewardStarted(items[1]);
            var cardScreen = new NCardRewardSelectionScreen();
            card.SetScreen(cardScreen);
            stack.Push(cardScreen);
            Task<int?> skip = Task.FromResult<int?>(1);
            RewardChoiceTask(cardScreen, ref skip);
            await skip;
            var parent = GetCardRewardParent(cardScreen);
            Check(parent != null && Equals(GetCrystalSphereCardRewardSessionId(cardScreen, parent), session),
                "card selection binds through its observed parent, not just screen type");
            _map = true;
            RewardMapOpened();
            _map = false;
            Check(Equals(GetCrystalSphereCardRewardSessionId(cardScreen, parent), session),
                "temporary map view leaves the observed reward session intact");
            stack.Remove(cardScreen);
            RewardNotConsumed(rewards, items[1]);
            RewardCollected(rewards, items[0]);
            var directId = _rewardSession.Find(items[0].Reward!)!.Id;
            var unknownId = _rewardSession.Find(items[2].Reward!)!.Id;

            var wrong = new Dictionary<string, JsonElement> { ["expected_reward_session_id"] = Json("other") };
            var guard = new Dictionary<string, JsonElement> { ["expected_reward_session_id"] = Json(session) };
            var rewardProceed = FindFirst<NProceedButton>(rewards)!;
            rewardProceed.Visible = false;
            Check(!Ok(TryProceedFromCrystalSphereRewards(wrong)) && !Ok(TryProceedFromCrystalSphereRewards(guard))
                && rewardProceed.Presses == 0, "reward proceed rejects foreign session and hidden button");
            rewardProceed.Visible = rewardProceed.IsEnabled = true;
            var wrongResponse = TryProceedFromCrystalSphereRewards(wrong);
            Check(wrongResponse?.GetValueOrDefault("status") is "error" && rewardProceed.Presses == 0,
                "reward proceed rejects a foreign session even when the button is actionable");
            rewardProceed.OnClick = () => Close(rewards);
            var response = TryProceedFromCrystalSphereRewards(guard);
            var closed = Object(BuildCrystalSphereState(sphere, run), "closed_rewards");
            var history = Rows(closed, "selection_history");
            Check(Ok(response) && Equals(response!["reward_session_id"], session) && Equals(closed["reward_session_id"], session)
                && _rewardSession.SessionId == null && !_rewardSession.Entries.Any(),
                "proceed closes the list and leaves a detached snapshot for the same session");
            Check(history.Count == 2 && history.All(e => !Equals(e["reward_id"], unknownId))
                && history.Any(e => Equals(e["reward_id"], directId) && e["reward_consumed"] is true && e["last_selection"] is "direct")
                && history.Any(e => Equals(e["reward_id"], parent!.Id) && e["selection_state"] is "skipped"
                    && e["reward_consumed"] is false && e["last_selection"] is "skip" && e["last_option_id"] is "Skip"),
                "individual skip is preserved and whole-screen skip never implies consumption");

            var cardRewards = Open();
            var cardItem = GetRewardButtons(cardRewards)[1];
            var cardSession = GetCrystalSphereRewardSessionId(cardRewards);
            Check(cardSession != null && !Equals(cardSession, session)
                && BuildCrystalSphereState(sphere, run)["closed_rewards"] == null, "new reward screen gets an independent ID");
            RewardStarted(cardItem);
            var choice = new NCardRewardSelectionScreen();
            ((CardReward)cardItem.Reward!).SetScreen(choice);
            stack.Push(choice);
            Task<int?> selected = Task.FromResult<int?>(0);
            RewardChoiceTask(choice, ref selected);
            await selected;
            stack.Remove(choice);
            RewardCollected(cardRewards, cardItem);
            Close(cardRewards);
            var taken = Object(BuildCrystalSphereState(sphere, run), "closed_rewards");
            Check(Equals(cardSession, taken["reward_session_id"]) && Rows(taken, "selection_history").Single()["last_selection"] is "card",
                "last card selection is retained across automatic close");

            var exiting = Open();
            RewardCollected(exiting, GetRewardButtons(exiting)[0]);
            RewardRoomExited(exiting);
            Close(exiting);
            Check(BuildCrystalSphereState(sphere, run)["closed_rewards"] == null, "room exit does not attest reward-to-sphere return");
            var wrongRun = new RunState();
            var oldRunRewards = Open();
            RewardCollected(oldRunRewards, GetRewardButtons(oldRunRewards)[0]);
            RunManager.Instance.Run = wrongRun;
            Close(oldRunRewards);
            Check(BuildCrystalSphereState(sphere, wrongRun)["closed_rewards"] == null
                && BuildCrystalSphereState(sphere, run)["closed_rewards"] == null, "new run cannot preserve old reward observations");
            RunManager.Instance.Run = run;
        }
    }
}
