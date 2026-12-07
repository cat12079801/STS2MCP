#if RELIC_SELECT_VERIFICATION
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace STS2_MCP;

public static partial class McpMod
{
    private sealed record RelicSelectScenarioInvocation(string Case, Player Player, IReadOnlyList<RelicModel> Candidates);
    private static RelicSelectScenarioInvocation? _relicSelectInvocation;
    private static Task? _relicSelectScenarioTask;

    private static Dictionary<string, object?> StartRelicSelectScenario(
        RunState runState, Player player, Dictionary<string, JsonElement> data)
    {
        if (!_devConsoleEnabled) return Error("setup_relic_select requires dev_console_enabled");
        string? scenarioCase = TryReadStringParam(data, "case");
        string expectedScreen;
        switch (scenarioCase)
        {
            case "A": expectedScreen = "event"; break;
            case "B": expectedScreen = "rest_site"; break;
            default: return Error("setup_relic_select requires case A or B");
        }

        if (_relicSelectScenarioTask is { IsCompleted: false })
            return Error("A relic selection scenario is already running");
        if (_decisionContextTrackingError != null)
            return Error($"Relic selection tracking is unavailable: {_decisionContextTrackingError}");

        var run = RunManager.Instance;
        if (SaveManager.Instance.CurrentProfileId != 2 || !run.IsInProgress || run.IsChangingRooms
            || run.NetService.Type != NetGameType.Singleplayer || runState.Players.Count != 1
            || !ReferenceEquals(run.DebugOnlyGetState(), runState) || !ReferenceEquals(LocalContext.GetMe(runState), player))
            return Error("setup_relic_select requires the local player in a stable solo run on profile 2");

        // Use the same passive, in-frame guard as dev_console. The case supplies the expected parent.
        var guard = new ScenarioSetupGuardRequest(ScenarioSetupGuardVersion, expectedScreen);
        var current = ReadScenarioSetupGuardNow();
        if (ScenarioSetupGuardConsoleRejection(current, guard) is { } reason)
            return new() { ["status"] = "error", ["error"] = $"setup_relic_select refused by scenario_setup_guard: {reason}",
                ["guard_refused"] = true, [ScenarioSetupGuardKey] = current };
        if (!HasRelicSelectScenarioParentInput(expectedScreen, runState.CurrentRoom))
            return Error($"setup_relic_select requires live input on the parent {expectedScreen} screen");

        if (scenarioCase == "A" && player.Relics.Any(relic => relic is Strawberry or Pear))
            return Error("Case A requires both Strawberry and Pear to be unowned");
        if (scenarioCase == "B" && (player.Relics.Any(relic => relic is JeweledMask)
            || player.Deck.Cards.Any(card => card.Type == CardType.Power)))
            return Error("Case B requires an unowned Jeweled Mask and a deck with no Power cards");

        IReadOnlyList<RelicModel> candidates = scenarioCase == "A"
            ? new[] { ModelDb.Relic<Strawberry>().ToMutable(), ModelDb.Relic<Pear>().ToMutable() }
            : new[] { ModelDb.Relic<Circlet>().ToMutable(), ModelDb.Relic<JeweledMask>().ToMutable() };
        // Dispatch from the main thread. The scenario owns the wait; neither the HTTP request nor
        // the main-thread dispatcher waits for a decision that must be sent in a later request.
        _relicSelectScenarioTask = RunRelicSelectScenario(new(scenarioCase, player, candidates));
        if (_relicSelectScenarioTask.IsCompleted)
            return Error("The relic selection scenario did not suspend on an open screen; check the game log");
        return new() { ["status"] = "ok", ["message"] = "Relic selection scenario started", ["case"] = scenarioCase };
    }

    private static bool HasRelicSelectScenarioParentInput(string screen, AbstractRoom? room)
    {
        if (screen == "event")
            return NEventRoom.Instance is { } eventUi
                && FindFirst<NAncientEventLayout>(eventUi) is { } ancient
                && ancient.GetNodeOrNull<NClickableControl>("%DialogueHitbox") is { } dialogue
                && !IsPressable(dialogue)
                && FindAll<NEventOptionButton>(eventUi).Any(button =>
                IsNodeVisible(button) && button.IsEnabled && button.Option is { IsLocked: false, WasChosen: false, IsProceed: false });
        return room is RestSiteRoom rest && NRestSiteRoom.Instance is { } restUi
            && (IsPressable(restUi.ProceedButton) || rest.Options.Any(option =>
                option.IsEnabled && IsPressable(FindRestSiteButton(restUi, option))));

        static bool IsPressable(NClickableControl? button) => button is { IsEnabled: true } && IsNodeVisible(button);
    }

    private static async Task RunRelicSelectScenario(RelicSelectScenarioInvocation invocation)
    {
        try
        {
            Task<RelicModel?> selection;
            _relicSelectInvocation = invocation;
            try { selection = RelicSelectCmd.FromChooseARelicScreen(invocation.Player, invocation.Candidates); }
            finally { _relicSelectInvocation = null; }

            var result = await selection;
            if (result != null) await RelicCmd.Obtain(result, invocation.Player);
        }
        catch (OperationCanceledException) { GD.Print("[STS2 MCP] Relic selection scenario cancelled"); }
        catch (Exception ex) { GD.PrintErr($"[STS2 MCP] Relic selection scenario failed: {ex}"); }
    }

    // Bound to one synchronous selector entry, even if a second selector opens while ours awaits input.
    private static Dictionary<string, object?>? RelicSelectScenarioOpener(Player player, IReadOnlyList<RelicModel>? candidates)
        => _relicSelectInvocation is { } invocation && ReferenceEquals(invocation.Player, player)
            && ReferenceEquals(invocation.Candidates, candidates)
            ? new() { ["kind"] = "verification_scenario", ["case"] = invocation.Case, ["method"] = "setup_relic_select" }
            : null;
}
#endif
