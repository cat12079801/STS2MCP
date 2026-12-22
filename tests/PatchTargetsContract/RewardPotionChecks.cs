using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Rewards;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

internal static class RewardPotionChecks
{
    internal static void Run(Type mod, Action<bool, string> check)
    {
        const string owner = "com.sts2mcp.rewardpotion";
        const BindingFlags privateInstance = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        check(mod.GetField("_rewardPotionHooksAvailable", BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) is true,
            "reward potion guards installed");
        var request = AccessTools.DeclaredMethod(typeof(ActionQueueSynchronizer), nameof(ActionQueueSynchronizer.RequestEnqueue),
            [typeof(GameAction)]);
        check(Harmony.GetPatchInfo(request)?.Prefixes.Any(p => p.owner == owner) == true,
            "dedicated use binds the real action at RequestEnqueue");
        check(typeof(ActionQueueSet).GetEvent(nameof(ActionQueueSet.ActionEnqueued))?.EventHandlerType == typeof(Action<GameAction>),
            "singleplayer enqueue fallback observes the original action");
        var execute = AccessTools.DeclaredMethod(typeof(GameAction), nameof(GameAction.Execute), Type.EmptyTypes);
        check(execute.ReturnType == typeof(Task) && Harmony.GetPatchInfo(execute)?.Postfixes.Any(p => p.owner == owner) == true,
            "preparation observes the GameAction execute task");
        foreach (var type in new[] { typeof(UsePotionAction), typeof(DiscardPotionGameAction) })
        {
            var body = type.GetMethod("ExecuteAction", privateInstance);
            var cancel = type.GetMethod("CancelAction", privateInstance);
            var bodyPatches = body == null ? null : Harmony.GetPatchInfo(body);
            check(body?.ReturnType == typeof(Task) && bodyPatches?.Prefixes.Any(p => p.owner == owner) == true
                && bodyPatches.Postfixes.Any(p => p.owner == owner), type.Name + " guards execution and observes its body task");
            check(cancel != null && Harmony.GetPatchInfo(cancel)?.Prefixes.Any(p => p.owner == owner) == true,
                type.Name + " cancellation avoids a fresh slot lookup for dedicated preparations");
        }

        check(typeof(NPotionHolder).GetField("_isUsable", privateInstance)?.FieldType == typeof(bool)
            && typeof(NPotionHolder).GetField("_disabledUntilPotionRemoved", privateInstance)?.FieldType == typeof(bool)
            && typeof(NRewardsScreen).GetField("_runState", privateInstance)?.FieldType == typeof(IRunState)
            && typeof(NRewardsScreen).GetField("_isTerminal", privateInstance)?.FieldType == typeof(bool),
            "potion holder flags and the rewards screen run and terminal flag match the live readers");
    }

    internal static void CheckReplacedSlot(Type mod, Action<bool, string> check, Player player, List<PotionModel?> belt)
    {
        const BindingFlags statics = BindingFlags.NonPublic | BindingFlags.Static;
        const BindingFlags nested = BindingFlags.NonPublic;
        var requestType = mod.Assembly.GetType("STS2_MCP.Rewards.RewardPotionRequest")!;
        var slotType = mod.GetNestedType("RewardPotionSlot", nested)!;
        var preparationType = mod.GetNestedType("RewardPotionPreparation", nested)!;
        var queuedProperty = typeof(PotionModel).GetProperty(nameof(PotionModel.IsQueued))!;
        var original = ModelDb.Potion<BloodPotion>().ToMutable();
        var replacement = ModelDb.Potion<BloodPotion>().ToMutable();
        original.Owner = player;
        replacement.Owner = player;
        var previous = belt[0];
        try
        {
            belt[0] = original;
            queuedProperty.SetValue(original, true);
            queuedProperty.SetValue(replacement, true);
            var request = Activator.CreateInstance(requestType,
                ["use", "input", "reward", "rev", "FRUIT_JUICE", 0, "BLOOD_POTION", "player:17", null]);
            var slot = Activator.CreateInstance(slotType, [original, null, true, null, null, null]);

            object Bind(UsePotionAction action)
            {
                // The preparation is already stale. The execution prefix must stop before touching native UI.
                var preparation = Activator.CreateInstance(preparationType, [request, null, slot])!;
                mod.GetMethod("BindRewardPotionAction", statics)!.Invoke(null, [action, preparation]);
                return preparation;
            }

            var use = new UsePotionAction(player, 0, null, player.NetId, false);
            var expired = Bind(use);
            belt[0] = replacement;
            var execute = AccessTools.DeclaredMethod(typeof(UsePotionAction), "ExecuteAction");
            var body = (Task)execute.Invoke(use, null)!;
            check(body.IsCompletedSuccessfully && !original.IsQueued && replacement.IsQueued
                && ReferenceEquals(belt[0], replacement)
                && Equals(preparationType.GetProperty("Stage", BindingFlags.Instance | nested)!.GetValue(expired), "failed"),
                "expired bound action skips execution and clears only the original bottle's reservation");

            queuedProperty.SetValue(original, true);
            var canceled = new UsePotionAction(player, 0, null, player.NetId, false);
            Bind(canceled);
            var cancel = AccessTools.DeclaredMethod(typeof(UsePotionAction), "CancelAction");
            cancel.Invoke(canceled, null);
            check(!original.IsQueued && replacement.IsQueued && ReferenceEquals(belt[0], replacement),
                "bound cancellation does not cancel the replacement bottle with the same ID");
            cancel.Invoke(new UsePotionAction(player, 0, null, player.NetId, false), null);
            check(!replacement.IsQueued, "legacy unbound cancellation retains the game's slot behavior");

            var stampType = mod.Assembly.GetType("STS2_MCP.Rewards.RewardPotionInputStamp")!;
            var inputType = mod.GetNestedType("RewardPotionInput", nested)!;
            var room = new object();
            var screen = new object();
            var other = ModelDb.Potion<FruitJuice>().ToMutable();
            object Stamp(params object[] potions) => Activator.CreateInstance(stampType,
                [player.RunState, room, player, screen, "list", Array.Empty<object>(), "decision", potions])!;
            var input = Activator.CreateInstance(inputType,
                [null, player.RunState, player, true, 2, null, null, null, null, Stamp(original, other), null]);
            var refill = Activator.CreateInstance(preparationType, [request, input, slot]);
            var complete = preparationType.GetMethod("TryComplete", BindingFlags.Instance | nested)!;
            var describe = preparationType.GetMethod("Describe", BindingFlags.Instance | nested)!;
            check(complete.Invoke(refill, [Stamp(replacement, ModelDb.Potion<FruitJuice>().ToMutable())]) is false,
                "a refill with a same-ID substitution in another slot cannot complete");
            check(complete.Invoke(refill, [Stamp(replacement, other)]) is true
                && describe.Invoke(refill, null) is Dictionary<string, object?> result
                && Equals(result["stage"], "completed") && Equals(result["result"], "refilled")
                && result["input_id"] == null,
                "same-ID replacement of just the prepared bottle completes as refilled without a claim token");
        }
        finally { belt[0] = previous; }
    }

    private static NPotionHolder? _testHolder;

    private static bool SupplyTestHolder(ref NPotionHolder __result)
    {
        __result = _testHolder!;
        return false;
    }

    internal static void CheckSlotReservations(Type mod, Action<bool, string> check, Player player, List<PotionModel?> belt)
    {
        const BindingFlags statics = BindingFlags.NonPublic | BindingFlags.Static;
        const BindingFlags fields = BindingFlags.NonPublic | BindingFlags.Instance;
        var requestType = mod.Assembly.GetType("STS2_MCP.Rewards.RewardPotionRequest")!;
        var preparationType = mod.GetNestedType("RewardPotionPreparation", BindingFlags.NonPublic)!;
        var readSlot = mod.GetMethod("ReadRewardPotionSlot", statics)!;
        var potion = ModelDb.Potion<FruitJuice>().ToMutable();
        potion.Owner = player;

        // Provide the managed holder for a real belt slot without initializing Godot's scene.
        var holder = (NPotionHolder)RuntimeHelpers.GetUninitializedObject(typeof(NPotionHolder));
        var node = (NPotion)RuntimeHelpers.GetUninitializedObject(typeof(NPotion));
        GC.SuppressFinalize(holder);
        GC.SuppressFinalize(node);
        typeof(NPotion).GetField("_model", fields)!.SetValue(node, potion);
        typeof(NPotionHolder).GetProperty(nameof(NPotionHolder.Potion))!.SetValue(holder, node);
        var usable = typeof(NPotionHolder).GetField("_isUsable", fields)!;
        var disabled = typeof(NPotionHolder).GetField("_disabledUntilPotionRemoved", fields)!;
        var queued = typeof(PotionModel).GetProperty(nameof(PotionModel.IsQueued))!;
        usable.SetValue(holder, true);

        var harmony = new Harmony("sts2mcp.contract.reward_potion_holder");
        var previous = belt[0];
        try
        {
            belt[0] = potion;
            _testHolder = holder;
            harmony.Patch(mod.GetMethod("GetPotionHolder", statics),
                prefix: new HarmonyMethod(typeof(RewardPotionChecks), nameof(SupplyTestHolder)));
            object Read(object? executing) => readSlot.Invoke(null, [player, 0, potion, executing])!;
            JsonElement Decision(object slot) => JsonSerializer.SerializeToElement(slot.GetType().GetProperty("Decision")!.GetValue(slot));
            var observed = Read(null);
            var before = Decision(observed);
            check(before.ValueKind == JsonValueKind.Object && before.GetProperty("CanUse").GetBoolean()
                && before.GetProperty("CanDiscard").GetBoolean(), "unreserved reward slot allows use and discard");

            foreach (string mode in new[] { "use", "discard" })
            {
                string? target = mode == "use" ? $"player:{player.NetId}" : null;
                var request = Activator.CreateInstance(requestType,
                    [mode, "input", "reward", "rev", "BLOOD_POTION", 0, "FRUIT_JUICE", target, null]);
                var executing = Activator.CreateInstance(preparationType, [request, null, observed]);
                queued.SetValue(potion, mode == "use");
                disabled.SetValue(holder, mode == "discard");
                check(!Decision(Read(null)).GetProperty("CanDiscard").GetBoolean()
                    && !Decision(Read(null)).GetProperty("CanUse").GetBoolean(),
                    mode + " reservation still blocks an ordinary slot read");
                check(Decision(Read(executing)).GetRawText() == before.GetRawText(),
                    mode + " execution normalizes its own reservation to the observed decision");
                usable.SetValue(holder, false);
                check(!Decision(Read(executing)).GetProperty("CanDiscard").GetBoolean(),
                    mode + " execution still observes an unrelated holder flag");
                usable.SetValue(holder, true);
            }
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
            _testHolder = null;
            belt[0] = previous;
        }
    }

    internal static void CheckMissingOfferEntry(Type mod, Action<bool, string> check, Player player)
    {
        var potion = ModelDb.Potion<FruitJuice>().ToMutable();
        var button = (NRewardButton)RuntimeHelpers.GetUninitializedObject(typeof(NRewardButton));
        GC.SuppressFinalize(button);
        typeof(NRewardButton).GetProperty(nameof(NRewardButton.Reward))!.SetValue(button, new PotionReward(potion, player));
        var offer = mod.GetMethod("ReadRewardPotionOffer", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [player, button])!;
        var row = (Dictionary<string, object?>)offer.GetType().GetMethod("Describe", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(offer, null)!;
        check(row["reward_id"] == null && Equals(row["potion_id"], potion.Id.Entry)
            && row["would_procure"] == null && Equals(row["reason"], "unobserved:reward_entry"),
            "an unregistered reward still produces an unobserved potion offer");
    }
}
