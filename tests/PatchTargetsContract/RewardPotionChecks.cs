using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Nodes.Potions;
using MegaCrit.Sts2.Core.Nodes.Screens;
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
            && typeof(NRewardsScreen).GetField("_runState", privateInstance)?.FieldType == typeof(IRunState),
            "potion holder flags and the rewards screen run match the live readers");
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
        }
        finally { belt[0] = previous; }
    }
}
