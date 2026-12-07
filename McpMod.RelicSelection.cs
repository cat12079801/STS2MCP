using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private sealed record RelicSelectionHolder(int Index, NRelicBasicHolder Holder, RelicModel Model);

    private sealed class RelicSelectionInput
    {
        internal readonly List<RelicSelectionHolder> VisibleHolders = new();
        internal IReadOnlyList<object?> Shown = Array.Empty<object?>();
        internal string? CandidatesReason;
        internal bool CandidatesComplete;
        internal NClickableControl? SkipButton;
        internal bool? CanSkip;
        internal string? SkipReason;
    }

    // NChooseARelicSelection._Ready adds one holder per argument directly to RelicRow.
    // Keep the original action's FindAll index independently of that row's order.
    private static RelicSelectionInput ReadRelicSelection(NChooseARelicSelection screen)
    {
        var input = new RelicSelectionInput();
        try
        {
            var holders = FindAll<NRelicBasicHolder>(screen);
            for (int index = 0; index < holders.Count; index++)
            {
                var holder = holders[index];
                if (!IsNodeVisible(holder))
                    input.CandidatesReason ??= $"relic holder {index} is not visible";
                else if (holder.Relic?.Model is not { } relic)
                    input.CandidatesReason ??= $"relic holder {index} has no model";
                else
                {
                    input.VisibleHolders.Add(new(index, holder, relic));
                    if (!holder.IsEnabled)
                        input.CandidatesReason ??= $"relic holder {index} is disabled";
                }
            }

            var row = screen.GetNodeOrNull<Control>("RelicRow");
            if (!IsNodeVisible(row) || row == null)
                input.CandidatesReason ??= "RelicRow is unavailable";
            else
            {
                var byHolder = input.VisibleHolders.ToDictionary(entry => entry.Holder);
                var rowHolders = row.GetChildren().OfType<NRelicBasicHolder>().ToList();
                if (rowHolders.Count == 0 || rowHolders.Count != holders.Count || !rowHolders.All(byHolder.ContainsKey))
                    input.CandidatesReason ??= "RelicRow does not contain all visible holders exactly once";
                else
                    input.Shown = rowHolders.Select(holder => (object?)byHolder[holder].Model).ToArray();
            }

            // SelectHolder / OnSkipButtonReleased set this before completing the result Task.
            if (ReadDeclaredStateField<bool>(screen, typeof(NChooseARelicSelection), "_screenComplete"))
                input.CandidatesReason ??= "relic selection already submitted";
        }
        catch (Exception ex) { input.CandidatesReason ??= $"relic holders unreadable: {ex.GetType().Name}: {ex.Message}"; }

        try
        {
            input.SkipButton = screen.GetNodeOrNull<NClickableControl>("SkipButton");
            if (input.SkipButton == null || !IsLiveNode(input.SkipButton))
                input.SkipReason = "SkipButton is unavailable";
            else
                input.CanSkip = IsNodeVisible(input.SkipButton) && input.SkipButton.IsEnabled;
        }
        catch (Exception ex) { input.SkipReason = $"SkipButton unreadable: {ex.GetType().Name}: {ex.Message}"; }
        return input;
    }

    // Both the state and the click re-check the same visible references against the pending command.
    private static OpenCardSelection? MatchRelicSelection(
        RelicSelectionInput input, IReadOnlyList<object?> shown, Player? local, object? combat)
    {
        if (input.CandidatesReason != null) return null;
        if (_decisionContextTrackingError != null)
        {
            input.CandidatesReason = $"decision context tracking unavailable: {_decisionContextTrackingError}";
            return null;
        }
        if (local == null)
        {
            input.CandidatesReason = "local chooser unavailable";
            return null;
        }
        var (record, reason) = OpenCardSelections.MatchRelic(local, combat, shown);
        input.CandidatesReason = reason;
        input.CandidatesComplete = record != null;
        return record;
    }

    private static Dictionary<string, object?> SubmitRelicSelection(
        NChooseARelicSelection screen, IRunState runState, int? index)
    {
        var input = ReadRelicSelection(screen);
        if (MatchRelicSelection(input, input.Shown, LocalContext.GetMe(runState), GetLiveCombatStateForSelection()) == null)
            return Error($"Relic selection candidates are incomplete: {input.CandidatesReason}");

        if (index is int i)
        {
            var entry = input.VisibleHolders.FirstOrDefault(holder => holder.Index == i);
            if (entry == null)
                return Error($"Relic index {i} out of range ({input.VisibleHolders.Count} relics available)");
            string name = SafeGetText(() => entry.Model.Title) ?? "unknown";
            entry.Holder.ForceClick();
            return new() { ["status"] = "ok", ["message"] = $"Selecting relic: {name}" };
        }

        if (input.CanSkip != true || input.SkipButton == null)
            return Error(input.SkipReason ?? "No skip option available");
        input.SkipButton.ForceClick();
        return new() { ["status"] = "ok", ["message"] = "Skipping relic selection" };
    }
}
