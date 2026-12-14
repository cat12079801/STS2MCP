#if ANCIENT_DIALOGUE_VERIFICATION
using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Ancients;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace STS2_MCP;

public static partial class McpMod
{
    private const int AncientDialogueVerificationVisits = 4;
    private const string AncientDialogueScenarioHarmonyId = "com.sts2mcp.ancient_dialogue_verification";

    private sealed record AncientDialogueScenario(RunState Run, Player Player, EventRoom Room)
    {
        public AncientEventModel? LocalEvent { get; set; }
        public NAncientEventLayout? Layout { get; set; }
        public Task? SetupLayoutTask { get; set; }
        public bool Consumed { get; set; }
    }

    private static AncientDialogueScenario? _ancientDialogueScenario;
    private static Task<bool>? _ancientDialogueScenarioTask;
    private static bool _ancientDialogueScenarioAvailable;

    private static void InstallAncientDialogueScenario()
    {
        var harmony = new Harmony(AncientDialogueScenarioHarmonyId);
        try
        {
            var getDialogues = AccessTools.DeclaredMethod(typeof(AncientDialogueSet), nameof(AncientDialogueSet.GetValidDialogues),
                new[] { typeof(ModelId), typeof(int), typeof(int), typeof(bool) })
                ?? throw new MissingMethodException(nameof(AncientDialogueSet.GetValidDialogues));
            var setupLayout = AccessTools.DeclaredMethod(typeof(NEventRoom), "SetupLayout", Type.EmptyTypes)
                ?? throw new MissingMethodException(typeof(NEventRoom).Name, "SetupLayout");
            harmony.Patch(getDialogues, prefix: new HarmonyMethod(typeof(McpMod), nameof(ApplyAncientDialogueScenario)));
            harmony.Patch(setupLayout,
                prefix: new HarmonyMethod(typeof(McpMod), nameof(BindAncientDialogueScenario)),
                postfix: new HarmonyMethod(typeof(McpMod), nameof(TrackAncientDialogueSetup)));
            _ancientDialogueScenarioAvailable = true;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[STS2 MCP] Ancient dialogue verification is unavailable: {ex}");
        }
    }

    private static Dictionary<string, object?> StartAncientDialogueScenario(
        RunState run, Player player, Dictionary<string, JsonElement> data)
    {
        if (!_devConsoleEnabled) return Error("setup_ancient_dialogue requires dev_console_enabled");
        if (!_ancientDialogueScenarioAvailable) return Error("Ancient dialogue verification patches are unavailable");
        if (_ancientDialogueScenarioTask is { IsCompleted: false })
            return Error("An ancient dialogue scenario is already entering a room");

        var manager = RunManager.Instance;
        if (!IsAncientDialogueScenarioRun(run, player) || manager.IsChangingRooms)
            return Error("setup_ancient_dialogue requires the local Ironclad in a stable standard solo run without modifiers on profile 2");

        string? eventId = TryReadStringParam(data, "event_id");
        AncientEventModel? ancient = (eventId, run.CurrentActIndex) switch
        {
            ("NEOW", 0) => ModelDb.Event<Neow>(),
            ("DARV", 1) => ModelDb.Event<Darv>(),
            ("TANX", 2) => ModelDb.Event<Tanx>(),
            ("VAKUU", 2) => ModelDb.Event<Vakuu>(),
            _ => null
        };
        if (ancient == null)
            return Error("setup_ancient_dialogue requires NEOW in act 1, DARV in act 2, or TANX/VAKUU in act 3");

        var current = ReadScenarioSetupGuardNow();
        if (current.GetValueOrDefault("allowed") is not true)
            return new() { ["status"] = "error", ["error"] = $"setup_ancient_dialogue refused by scenario_setup_guard: {current.GetValueOrDefault("reason")}",
                ["guard_refused"] = true, [ScenarioSetupGuardKey] = current };

        _ancientDialogueScenarioTask = EnterAncientDialogueScenario(new(run, player, new EventRoom(ancient)));
        if (_ancientDialogueScenarioTask.IsCompletedSuccessfully && !_ancientDialogueScenarioTask.Result)
            return Error("Ancient dialogue scenario failed; check the game log");
        return new()
        {
            ["status"] = "ok", ["message"] = "Ancient dialogue verification entry started", ["event_id"] = eventId,
            ["requested_char_visits"] = AncientDialogueVerificationVisits,
            ["requested_total_visits"] = AncientDialogueVerificationVisits
        };
    }

    private static bool IsAncientDialogueScenarioRun(RunState run, Player player)
    {
        var manager = RunManager.Instance;
        return _devConsoleEnabled && SaveManager.Instance.CurrentProfileId == 2 && manager.IsInProgress &&
            !manager.HasRunEnded && !run.IsGameOver && ReferenceEquals(manager.DebugOnlyGetState(), run) &&
            run.GameMode == GameMode.Standard && !run.IsCustomGame && run.Modifiers.Count == 0 &&
            run.Players.Count == 1 && manager.NetService.Type == NetGameType.Singleplayer &&
            ReferenceEquals(LocalContext.GetMe(run), player) && ReferenceEquals(player.RunState, run) &&
            player.Character is Ironclad;
    }

    private static async Task<bool> EnterAncientDialogueScenario(AncientDialogueScenario invocation)
    {
        void ClearOnDeparture()
        {
            if (ReferenceEquals(_ancientDialogueScenario, invocation) &&
                (!IsAncientDialogueScenarioRun(invocation.Run, invocation.Player) ||
                    (invocation.Layout != null && !ReferenceEquals(invocation.Run.CurrentRoom, invocation.Room))))
                _ancientDialogueScenario = null;
        }

        SceneTree? tree = null;
        try
        {
            tree = (SceneTree)Engine.GetMainLoop();
            tree.ProcessFrame += ClearOnDeparture;
            _ancientDialogueScenario = invocation;
            // Use the game's room entry without the console command's map-history append or blessing override.
            NMapScreen.Instance?.Close(animateOut: false);
            await RunManager.Instance.EnterRoom(invocation.Room);
            if (invocation.SetupLayoutTask is not { } layoutTask)
                throw new InvalidOperationException("The requested room did not start its ancient layout.");
            await layoutTask;
            if (!invocation.Consumed)
                throw new InvalidOperationException("The requested layout did not consume the visit counts.");
            return true;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[STS2 MCP] Ancient dialogue verification entry failed: {ex}");
            return false;
        }
        finally
        {
            if (ReferenceEquals(_ancientDialogueScenario, invocation))
                _ancientDialogueScenario = null;
            if (tree != null)
                tree.ProcessFrame -= ClearOnDeparture;
        }
    }

    // Bind before SetupLayout calls Cmd.Wait, which can complete synchronously in Instant mode.
    private static void BindAncientDialogueScenario(NEventRoom __instance, EventModel ____event, out AncientDialogueScenario? __state)
    {
        __state = null;
        if (_ancientDialogueScenario is not { Layout: null } invocation ||
            !ReferenceEquals(invocation.Run.CurrentRoom, invocation.Room))
            return;
        try
        {
            var ancient = ____event as AncientEventModel;
            if (!IsAncientDialogueScenarioRun(invocation.Run, invocation.Player) ||
                ancient == null || invocation.Room.IsPreFinished ||
                !ReferenceEquals(ancient, invocation.Room.LocalMutableEvent) ||
                !ReferenceEquals(ancient.CanonicalInstance, invocation.Room.CanonicalEvent) ||
                !ReferenceEquals(ancient.Owner, invocation.Player) ||
                __instance.Layout is not NAncientEventLayout layout || !ReferenceEquals(ancient.Node, layout))
                return;

            invocation.LocalEvent = ancient;
            invocation.Layout = layout;
            __state = invocation;
        }
        catch (Exception ex)
        {
            _ancientDialogueScenario = null;
            GD.PrintErr($"[STS2 MCP] Ancient dialogue verification could not bind the layout: {ex}");
        }
    }

    private static void TrackAncientDialogueSetup(AncientDialogueScenario? __state, Task __result)
    {
        if (__state != null)
            __state.SetupLayoutTask = __result;
    }

    private static void ApplyAncientDialogueScenario(AncientDialogueSet __instance, ModelId characterId,
        ref int charVisits, ref int totalVisits)
    {
        if (_ancientDialogueScenario is not { } invocation ||
            characterId != invocation.Player.Character.Id)
            return;
        AncientEventModel? ancient = invocation.LocalEvent;
        var layout = invocation.Layout;
        if (ancient == null || layout == null)
            return;
        try
        {
            if (!IsAncientDialogueScenarioRun(invocation.Run, invocation.Player) ||
                !ReferenceEquals(invocation.Run.CurrentRoom, invocation.Room) ||
                !ReferenceEquals(invocation.Room.LocalMutableEvent, ancient) ||
                !ReferenceEquals(ancient.Owner, invocation.Player) || !ReferenceEquals(ancient.Node, layout) ||
                !ReferenceEquals(__instance, ancient.DialogueSet))
                return;

            _ancientDialogueScenario = null;
            invocation.Consumed = true;
            charVisits = AncientDialogueVerificationVisits;
            totalVisits = AncientDialogueVerificationVisits;
        }
        catch (Exception ex)
        {
            _ancientDialogueScenario = null;
            GD.PrintErr($"[STS2 MCP] Ancient dialogue verification could not apply the visit counts: {ex}");
        }
    }
}
#endif
