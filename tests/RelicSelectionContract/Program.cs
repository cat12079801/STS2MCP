using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Relics;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    public static void Main()
    {
        int checks = 0;
        void Check(bool condition, string message)
        {
            checks++;
            if (!condition) throw new Exception(message);
        }

        var player = new Player();
        var run = new RunState(player);
        var a = new RelicModel("Strawberry");
        var b = new RelicModel("Pear");
        var aHolder = new NRelicBasicHolder { Relic = new(a) };
        var bHolder = new NRelicBasicHolder { Relic = new(b) };
        var row = new Control();
        row.Children.AddRange([aHolder, bHolder]);
        var skip = new NClickableControl();
        var screen = new NChooseARelicSelection();
        screen.Named["RelicRow"] = row;
        screen.Named["SkipButton"] = skip;
        screen.Children.AddRange([row, skip]);

        OpenCardSelection Track(string selector = "FromChooseARelicScreen", Player? chooser = null,
            object? combat = null, object?[]? candidates = null)
        {
            var record = OpenCardSelections.Add(selector, new object(), chooser ?? player, combat, candidates: candidates ?? [a, b]);
            record.SelectionTask = new TaskCompletionSource().Task;
            return record;
        }
        void Close(OpenCardSelection record) => OpenCardSelections.Complete(record, record.SelectionTask);
        var active = Track();

        RelicSelectionInput Read() => ReadRelicSelection(screen);
        OpenCardSelection? Match(RelicSelectionInput input) => MatchRelicSelection(input, input.Shown, player, _liveCombat);
        Dictionary<string, object?> Click(int? index) => SubmitRelicSelection(screen, run, index);
        void RefusesBoth(string reason)
        {
            int presses = aHolder.Presses + bHolder.Presses + skip.Presses;
            var pick = Click(1);
            var pass = Click(null);
            Check(Equals(pick["status"], "error") && pick["error"]!.ToString()!.Contains(reason),
                "select rejects " + reason);
            Check(Equals(pass["status"], "error") && pass["error"]!.ToString()!.Contains(reason),
                "skip rejects " + reason);
            Check(aHolder.Presses + bHolder.Presses + skip.Presses == presses, "no dispatch for " + reason);
        }

        var input = Read();
        Check(ReferenceEquals(Match(input), active) && input.CandidatesComplete && input.CandidatesReason == null,
            "ordered references match the pending command");
        Check(input.VisibleHolders.Select(entry => entry.Index).SequenceEqual([0, 1]), "legacy physical indices");
        Check(Equals(Click(1)["status"], "ok") && aHolder.Presses == 0 && bHolder.Presses == 1, "click uses the matching holder");
        Check(Equals(Click(2)["status"], "error") && bHolder.Presses == 1, "out of range does not dispatch");
        Check(input.CanSkip == true && Equals(Click(null)["status"], "ok") && skip.Presses == 1, "visible enabled skip dispatches");

        var missing = new NRelicBasicHolder();
        row.Children.Insert(1, missing);
        input = Read();
        Check(input.VisibleHolders.Select(entry => entry.Index).SequenceEqual([0, 2]), "missing model leaves a physical gap");
        Check(Match(input) == null && !input.CandidatesComplete, "matching never skips the missing model");
        RefusesBoth("holder 1 has no model");
        row.Children.Remove(missing);

        bHolder.Visible = false;
        Check(Read().VisibleHolders.Count == 1, "hidden model is absent from the public candidate rows");
        RefusesBoth("not visible");
        bHolder.Visible = true;
        bHolder.IsEnabled = false;
        RefusesBoth("disabled");
        bHolder.IsEnabled = true;
        screen.Complete = true;
        RefusesBoth("already submitted");
        screen.Complete = false;

        bHolder.Relic = new(new RelicModel("Pear"));
        RefusesBoth("no pending relic selection");
        bHolder.Relic = new(b);
        row.Children.Reverse();
        RefusesBoth("ordered holders");
        row.Children.Reverse();
        var second = Track();
        RefusesBoth("multiple pending relic selections");
        Close(second);
        _liveCombat = new object();
        RefusesBoth("no pending relic selection");
        _liveCombat = null;
        _decisionContextTrackingError = "test unavailable";
        RefusesBoth("tracking unavailable");
        _decisionContextTrackingError = null;
        Close(active);
        var wrongPlayer = Track(chooser: new Player());
        var wrongSelector = Track(selector: "FromChooseABundleScreen");
        RefusesBoth("no pending relic selection");
        Close(wrongPlayer);
        Close(wrongSelector);

        var completed = Track();
        // Leave the record in Open to model the window before its completion callback removes it.
        completed.SelectionTask = Task.CompletedTask;
        var (matched, reason) = OpenCardSelections.MatchRelic(player, combat: null, [a, b]);
        Check(OpenCardSelections.Count == 1 && matched == null && reason?.Contains("no pending relic selection") == true,
            "a completed task still in Open cannot match ordered relic holders");
        Close(completed);

        active = Track();
        skip.Visible = false;
        Check(Read().CanSkip == false && Equals(Click(null)["status"], "error") && skip.Presses == 1, "hidden skip is not clicked");
        skip.Visible = true;
        skip.IsEnabled = false;
        Check(Read().CanSkip == false && Equals(Click(null)["status"], "error") && skip.Presses == 1, "disabled skip is not clicked");
        screen.Named.Remove("SkipButton");
        Check(Read().CanSkip == null && Equals(Click(null)["status"], "error") && skip.Presses == 1, "missing skip is unknown");
        Check(Equals(Click(0)["status"], "ok") && aHolder.Presses == 1, "selection can proceed independently of skip");
        Close(active);
        Console.WriteLine($"RelicSelectionContract: {checks} checks passed");
    }
}
