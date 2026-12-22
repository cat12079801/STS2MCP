using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using STS2_MCP;

/// <summary>The full belt of a headless reward list, on the real run, rewards and action queue. No UI node exists.</summary>
internal static class HeadlessRewardPotionChecks
{
    private const BindingFlags Statics = BindingFlags.NonPublic | BindingFlags.Static;

    // The game's logger asks native Godot for the first two when it starts, and a used potion logs a localized name.
    private static bool NoArguments(ref string[] __result) { __result = []; return false; }
    private static bool NoFeature(ref bool __result) { __result = false; return false; }
    private static bool TestName(ref string __result) { __result = "test"; return false; }

    internal static void Run(Type mod, Action<bool, string> check, Player player, RunState run)
    {
        const string owner = "com.sts2mcp.rewardpotion";
        var manager = RunManager.Instance;
        void Set(string name, object? value) => typeof(RunManager)
            .GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(manager, value);
        void Flag(string name, object? value) => mod.GetProperty(name, Statics)!.SetValue(null, value);
        void Install() => mod.GetMethod("InstallRewardPotionTracking", Statics)!.Invoke(null, null);
        var hidden = AccessTools.DeclaredMethod(typeof(NRewardsScreen), nameof(NRewardsScreen.AfterOverlayHidden));
        bool WatchesOverlay() => Harmony.GetPatchInfo(hidden)?.Prefixes.Any(patch => patch.owner == owner) == true;

        var game = new Harmony("test.headless_game");
        game.Patch(AccessTools.DeclaredMethod(typeof(Godot.OS), nameof(Godot.OS.GetCmdlineArgs)),
            prefix: new HarmonyMethod(typeof(HeadlessRewardPotionChecks), nameof(NoArguments)));
        game.Patch(AccessTools.DeclaredMethod(typeof(Godot.OS), nameof(Godot.OS.HasFeature)),
            prefix: new HarmonyMethod(typeof(HeadlessRewardPotionChecks), nameof(NoFeature)));
        game.Patch(AccessTools.PropertyGetter(typeof(Creature), nameof(Creature.LogName)),
            prefix: new HarmonyMethod(typeof(HeadlessRewardPotionChecks), nameof(TestName)));
        bool testMode = TestMode.IsOn;

        var names = new[] { "State", nameof(manager.NetService), nameof(manager.ActionQueueSet), nameof(manager.ActionExecutor),
            nameof(manager.ActionQueueSynchronizer) };
        var saved = names.Select(name => typeof(RunManager)
            .GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(manager)).ToArray();
        var netId = LocalContext.NetId;
        check(WatchesOverlay(), "the live install watches the covered rewards overlay");
        new Harmony(owner).UnpatchAll(owner);
        try
        {
            TestMode.IsOn = true; // As the host runs the game.
            LocalContext.NetId = player.NetId;
            // Its constructor reads the release info through Godot; the id and the type are constants.
            var net = (NetSingleplayerGameService)RuntimeHelpers.GetUninitializedObject(typeof(NetSingleplayerGameService));
            var queue = new ActionQueueSet(run.Players);
            Set("State", run);
            Set(nameof(manager.NetService), net);
            Set(nameof(manager.ActionQueueSet), queue);
            Set(nameof(manager.ActionExecutor), new ActionExecutor(queue));
            Set(nameof(manager.ActionQueueSynchronizer),
                new ActionQueueSynchronizer(run, queue, new RunLocationTargetedMessageBuffer(net), net));
            run.PushRoom(new RestSiteRoom());

            RewardsSet? foreground = null;
            bool sphere = false;
            Flag("_headlessCombat", true);
            Flag("_headlessRun", new HeadlessRunView
            {
                RewardInput = () => foreground is { } set ? (set, false, sphere) : null
            });
            Install();
            check(mod.GetField("_rewardPotionHooksAvailable", Statics)!.GetValue(null) is true && !WatchesOverlay(),
                "the headless install guards the actions and leaves the rewards overlay alone");
            CheckList();

            void CheckList()
            {
                PotionModel Held<T>(int slot) where T : PotionModel
                {
                    if (player.GetPotionAtSlotIndex(slot) is { } old) player.DiscardPotionInternal(old);
                    var potion = ModelDb.Potion<T>().ToMutable();
                    check(player.AddPotionInternal(potion, slot).success, "test belt slot " + slot);
                    return potion;
                }
                var held = new PotionModel[] { Held<BloodPotion>(0), Held<FirePotion>(1), Held<BlockPotion>(2) };
                var offered = ModelDb.Potion<FruitJuice>().ToMutable();
                var reward = new PotionReward(offered, player);
                var gold = new GoldReward(12, player);
                var set = new RewardsSet(player).WithCustomRewards([gold, reward]);
                foreground = set;

                JsonElement Read()
                {
                    var state = new Dictionary<string, object?>();
                    McpMod.AttachHeadlessRewards(state, set, run, terminal: false, sphere);
                    return JsonSerializer.SerializeToElement(state["rewards"]);
                }
                JsonElement Exchange(JsonElement rewards) => rewards.GetProperty("potion_exchange");
                string? Text(JsonElement row, string name) => row.GetProperty(name).GetString();
                static Dictionary<string, JsonElement> Data(params (string Key, object? Value)[] rows) =>
                    rows.ToDictionary(row => row.Key, row => JsonSerializer.SerializeToElement(row.Value));
                bool Refused(Dictionary<string, object?>? reply) => reply?.GetValueOrDefault("status") as string == "error";

                var list = Read();
                var exchange = Exchange(list);
                var input = Text(exchange, "input_id");
                check(input != null && Text(exchange, "reason") == null && exchange.GetProperty("capacity").GetInt32() == 3
                    && exchange.GetProperty("slots").EnumerateArray().Select((slot, index) => slot.GetProperty("slot").GetInt32() == index
                        && Text(slot, "id") == held[index].Id.Entry && slot.GetProperty("can_discard_now").GetBoolean()).All(ok => ok)
                    && Text(exchange.GetProperty("offers")[0], "potion_id") == "FRUIT_JUICE"
                    && exchange.GetProperty("offers")[0].GetProperty("would_procure").GetBoolean()
                    && !list.TryGetProperty("potion_preparation", out _) && !list.TryGetProperty("reward_session_id", out _),
                    "headless full belt: " + list);
                check(Text(Exchange(Read()), "input_id") == input, "re-reading the headless list keeps the input");

                // Not the list that takes input: no id is offered, and the old one is spent.
                foreground = null;
                check(Text(Exchange(Read()), "input_id") == null && Text(Exchange(Read()), "reason") == "covered",
                    "a covered headless list offers no potion input");
                foreground = set;
                manager.ActionExecutor.Pause();
                check(Text(Exchange(Read()), "reason") == "resolving", "a paused queue is still resolving");
                manager.ActionExecutor.Unpause();
                sphere = true;
                list = Read();
                check(Text(list, "reward_session_id") is { Length: > 0 } session && Text(Exchange(list), "input_id") is { } bound
                    && Refused(McpMod.HeadlessCheckRewardPotionProceed(Data(("expected_input_id", bound)), out _))
                    && McpMod.HeadlessCheckRewardPotionProceed(Data(("expected_input_id", bound),
                        ("expected_reward_session_id", session)), out var spent) == null && spent == bound,
                    "a list opened by the sphere requires its session: " + list);
                sphere = false;

                list = Read();
                input = Text(Exchange(list), "input_id");
                var rewardId = McpMod.HeadlessRewardId(reward)!;
                Dictionary<string, JsonElement> Prepare(string? id, int slot = 1, string potion = "FIRE_POTION") => Data(
                    ("action", "prepare_reward_potion"), ("mode", "discard"), ("expected_input_id", id), ("reward_id", rewardId),
                    ("screen_revision", Text(list, "screen_revision")), ("potion_id", "FRUIT_JUICE"), ("slot", slot),
                    ("expected_potion_id", potion));
                check(Refused(McpMod.HeadlessPrepareRewardPotion(run, Prepare("another"))), "an unknown headless input is refused");
                check(Refused(McpMod.HeadlessPrepareRewardPotion(run, Prepare(input, slot: 0))), "a different held potion is refused");
                check(player.PotionSlots.SequenceEqual(held) && !McpMod.HeadlessRewardPotionPending, "a refusal leaves the belt alone");
                check(Refused(McpMod.HeadlessCheckRewardPotionProceed(Data(("expected_input_id", "another")), out _)),
                    "an unknown input cannot leave the headless list");

                JsonElement? during = null;
                bool pending = false;
                void Observe(GameAction _) { during = Read(); pending = McpMod.HeadlessRewardPotionPending; }
                queue.ActionEnqueued += Observe;
                Dictionary<string, object?> reply;
                try { reply = McpMod.HeadlessPrepareRewardPotion(run, Prepare(input)); }
                finally { queue.ActionEnqueued -= Observe; }
                check(Equals(reply["status"], "ok") && Equals(reply["action_stage"], "submitted") && pending
                    && Text(during!.Value.GetProperty("potion_preparation"), "stage") == "pending"
                    && Text(Exchange(during.Value), "input_id") == null, "the discard goes through the real queue: " + during);

                list = Read();
                var preparation = list.GetProperty("potion_preparation");
                var claim = Text(preparation, "input_id");
                check(!McpMod.HeadlessRewardPotionPending && player.GetPotionAtSlotIndex(1) == null
                    && ReferenceEquals(player.GetPotionAtSlotIndex(0), held[0]) && ReferenceEquals(player.GetPotionAtSlotIndex(2), held[2])
                    && Text(preparation, "operation_id") == reply["operation_id"] as string
                    && Text(preparation, "stage") == "completed" && Text(preparation, "result") == "opened" && claim != null
                    && !list.TryGetProperty("potion_exchange", out _), "the discard opened only the requested slot: " + list);
                Dictionary<string, JsonElement> Claim(string? id) => Data(("reward_id", rewardId), ("expected_input_id", id));
                check(Refused(McpMod.HeadlessCheckPreparedPotionClaim(Claim(input), reward))
                    && Refused(McpMod.HeadlessCheckPreparedPotionClaim(Claim(claim), gold))
                    && McpMod.HeadlessCheckPreparedPotionClaim(Claim(claim), reward) == null,
                    "only the prepared reward can be claimed, with the new input");

                // Another claim drops the preparation.
                McpMod.HeadlessRewardBegin(gold);
                McpMod.HeadlessRewardComplete(gold, consumed: false);
                check(!Read().TryGetProperty("potion_preparation", out _)
                    && Refused(McpMod.HeadlessCheckPreparedPotionClaim(Claim(claim), reward)), "another claim drops the preparation");
                Held<FirePotion>(1);
                list = Read();
                var again = Prepare(Text(Exchange(list), "input_id"), slot: 0, potion: "BLOOD_POTION");
                again["mode"] = JsonSerializer.SerializeToElement("use");
                again["target"] = JsonSerializer.SerializeToElement($"player:{player.NetId}");
                int hp = player.Creature.CurrentHp;
                check(Equals(McpMod.HeadlessPrepareRewardPotion(run, again)["status"], "ok")
                    && player.GetPotionAtSlotIndex(0) == null && player.Creature.CurrentHp > hp
                    && Read().GetProperty("potion_preparation") is var used && Text(used, "stage") == "completed"
                    && Text(used, "mode") == "use" && Text(used, "result") == "opened", "drinking a held potion opens its slot: " + Read());

                Held<BloodPotion>(0);
                list = Read();
                check(Text(Exchange(list), "input_id") == null && Text(Exchange(list), "reason") == "preparation_failed",
                    "a belt changed after the preparation spends it: " + list);

                McpMod.HeadlessRewardsClose();
                list = Read();
                check(Text(Exchange(list), "input_id") != null && !list.TryGetProperty("potion_preparation", out _),
                    "closing the list drops its preparation: " + list);
            }
        }
        finally
        {
            McpMod.HeadlessRewardsClose();
            Flag("_headlessRun", null);
            Flag("_headlessCombat", false);
            for (int index = 0; index < names.Length; index++) Set(names[index], saved[index]);
            LocalContext.NetId = netId;
            TestMode.IsOn = testMode;
            game.UnpatchAll(game.Id);
            new Harmony(owner).UnpatchAll(owner);
            Install();
        }
        check(WatchesOverlay(), "the live install is restored");
    }
}
