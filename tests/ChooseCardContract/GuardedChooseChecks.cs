using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP
{
    public static partial class McpMod
    {
        private static CombatAttempt? _guardedAttempt;
        private static string? _choiceSourceTrackingError;
        private static CombatAttempt? CaptureCombatAttempt(ICombatState? state, bool liveOnly = false) =>
            ReferenceEquals(state, _guardedAttempt?.Combat) && liveOnly ? _guardedAttempt : null;
        private static bool IsLiveCombatAttempt(CombatAttempt attempt) =>
            attempt.IsLive(true, CombatManager.Instance.State);
        private static (bool Visible, bool CanReveal) GetCardSelectVisibility(NChooseACardSelectionScreen screen) =>
            (screen.Visible, CanReveal: !screen.Visible);
        private static List<ChooseHolder> GetChooseCardHolders(NChooseACardSelectionScreen screen) => screen.Holders;
        private static ChooseSkip? GetChooseSkipButton(NChooseACardSelectionScreen screen) => screen.Skip;
        private static bool IsNodeVisible(ChooseSkip skip) => skip.Visible;
        private static Dictionary<string, object?> PressChooseCard(ChooseHolder holder)
        {
            holder.Clicks++;
            return new() { ["status"] = "ok" };
        }
        private static Dictionary<string, object?> SkipCardChoice(ChooseSkip skip)
        {
            skip.Clicks++;
            return new() { ["status"] = "ok" };
        }
        private static bool TryGetRegisteredCardUid(CardModel card, out string uid)
        {
            uid = Uids.GetValueOrDefault(card)!;
            return uid != null;
        }
        // The legacy UID comparison has its own coverage in ScenarioContract.
        private static string? ExpectedUidMismatch(string expectedUid, int index, string? actualUid) =>
            string.Equals(expectedUid, actualUid, StringComparison.Ordinal) ? null : $"UID mismatch at {index}";
        private static Dictionary<string, object?> Error(string message) => new()
            { ["status"] = "error", ["message"] = message };

        private static void CheckGuardedChooseActions()
        {
            var player = new Player();
            var run = new RunState { LocalPlayer = player };
            var combat = new CombatState { RunState = run };
            player.Creature.CombatState = combat;
            var firstAttempt = new CombatAttempt(combat, 1, "test");
            var attempt = new CombatAttempt(combat, 2, "test");
            _guardedAttempt = attempt;
            _choiceSourceTrackingError = null;
            var manager = CombatManager.Instance;
            var previousState = manager.State;
            bool previousProgress = manager.IsInProgress;
            manager.State = combat;
            manager.IsInProgress = true;
            OpenCardSelections.Clear();

            var candidate = new CardModel("DISCOVERY", player);
            var otherCard = new CardModel("DISCOVERY", player);
            var holder = new ChooseHolder(candidate);
            var otherHolder = new ChooseHolder(otherCard);
            var skip = new ChooseSkip();
            var choose = new NChooseACardSelectionScreen(1_000) { Holders = [holder, otherHolder], Skip = skip };
            ActiveScreenContext.Instance.Screen = choose;
            string uid = GetStableCardUid(candidate);
            Time.Ticks = 2_000;
            try
            {
                Check(ReadExpectedSelectionId([], out string? absent) == null && absent == null,
                    "選択 ID の省略を受け付ける");
                foreach (var bad in new[] { "null", "0", "\"\"", "\"   \"" })
                {
                    Check(ReadExpectedSelectionId(new() { ["expected_selection_id"] = JsonSerializer.Deserialize<JsonElement>(bad) },
                        out var parsed) != null && parsed == null, $"不正な選択 ID {bad} を拒否する");
                }

                string otherAttempt = Open(firstAttempt, new TaskCompletionSource().Task);
                string old = Open(attempt, Task.CompletedTask);
                string current = Open(attempt, new TaskCompletionSource().Task);
                foreach (string stale in new[] { old, otherAttempt, current + "/extra", current.ToUpperInvariant() })
                {
                    Reject(ExecuteGuardedChooseAction(choose, stale, 0, uid), "古い・別試行・部分一致・大文字違いの選択 ID");
                    Reject(ExecuteGuardedChooseAction(choose, stale), "古い・別試行・部分一致・大文字違いの skip ID");
                }
                Check(holder.Clicks == 0 && otherHolder.Clicks == 0 && skip.Clicks == 0,
                    "古い選択 ID の送信では選択・skip ともクリック数が 0");

                Reject(ExecuteGuardedChooseAction(choose, current, 0), "ID 付きなのに候補 UID がない");
                Reject(ExecuteGuardedChooseAction(choose, current, 1, uid), "候補 UID が未登録");
                Reject(ExecuteGuardedChooseAction(choose, current, 0, GetStableCardUid(otherCard)), "同名の別個体の UID");
                Reject(ExecuteGuardedChooseAction(choose, current, 2, uid), "候補 index が範囲外");
                Reject(ExecuteGuardedChooseAction(new object(), current, 0, uid), "別種 overlay での選択");
                Reject(ExecuteGuardedChooseAction(new object(), current), "別種 overlay での skip");
                choose.Visible = false;
                Reject(ExecuteGuardedChooseAction(choose, current, 0, uid), "隠れた choose での選択");
                Reject(ExecuteGuardedChooseAction(choose, current), "隠れた choose での skip");
                choose.Visible = true;
                ActiveScreenContext.Instance.Screen = new object();
                Reject(ExecuteGuardedChooseAction(choose, current), "別画面が前面にあるときは背面の choose で skip しない");
                ActiveScreenContext.Instance.Screen = choose;
                choose.Complete = true;
                Reject(ExecuteGuardedChooseAction(choose, current), "画面の選択が確定済み");
                choose.Complete = false;
                Time.Ticks = 1_350;
                Reject(ExecuteGuardedChooseAction(choose, current, 0, uid), "画面がまだ選択を受け付けない");
                Time.Ticks++;
                skip.IsEnabled = false;
                Reject(ExecuteGuardedChooseAction(choose, current), "skip ボタンが無効");
                skip.IsEnabled = true;
                skip.Visible = false;
                Reject(ExecuteGuardedChooseAction(choose, current), "skip ボタンが不可視");
                skip.Visible = true;
                Check(holder.Clicks == 0 && otherHolder.Clicks == 0 && skip.Clicks == 0,
                    "有効な送信の条件が欠けている間は押下しない");

                Check(Equals(ExecuteGuardedChooseAction(choose, current, 0, uid)["status"], "ok") && holder.Clicks == 1,
                    "同じ試行・選択 ID・候補 UID で一度だけ選ぶ");
                Reject(ExecuteGuardedChooseAction(choose, current, 0, uid), "同じ選択への再送");
                Reject(ExecuteGuardedChooseAction(choose, current), "選択済みの呼出しへの skip");
                Check(holder.Clicks == 1 && skip.Clicks == 0, "継続 Task が未完了でも選択・skip を重ねない");
                OpenCardSelections.Clear();
                string skippable = Open(attempt, new TaskCompletionSource().Task);
                Check(Equals(ExecuteGuardedChooseAction(choose, skippable)["status"], "ok") && skip.Clicks == 1,
                    "ID が一致する画面で有効な skip を一度押す");
                Reject(ExecuteGuardedChooseAction(choose, skippable), "同じ skip の再送");
                Check(skip.Clicks == 1, "継続 Task が未完了でも skip のクリック数は 1");
            }
            finally
            {
                OpenCardSelections.Clear();
                _guardedAttempt = null;
                ActiveScreenContext.Instance.Screen = null;
                manager.State = previousState;
                manager.IsInProgress = previousProgress;
            }

            string Open(CombatAttempt owner, Task task)
            {
                var record = OpenCardSelections.Add(OpenCardSelection.ChooseSelector, new object(), player, combat,
                    candidates: [candidate, otherCard], attempt: owner);
                record.SelectionTask = task;
                return (string)CombatAttempt.ChoiceIdentity(owner, record, "")["selection_id"]!;
            }

            static void Reject(Dictionary<string, object?> result, string message) =>
                Check(Equals(result["status"], "error") && !result.ContainsKey("revealed"), message);
        }
    }
}

namespace Godot
{
    internal static class Time
    {
        internal static ulong Ticks;
        public static ulong GetTicksMsec() => Ticks;
    }
}

namespace MegaCrit.Sts2.Core.Context
{
    internal static class LocalContext
    {
        internal static Player? GetMe(RunState run) => run.LocalPlayer;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.CardSelection
{
    internal sealed class NChooseACardSelectionScreen(ulong opened)
    {
        public ulong _openedTicks = opened;
        private bool _screenComplete;
        public bool Complete { get => _screenComplete; set => _screenComplete = value; }
        public bool Visible = true;
        public List<ChooseHolder> Holders = [];
        public ChooseSkip? Skip;
    }
    internal sealed class ChooseHolder(CardModel card)
    {
        public CardModel CardModel { get; } = card;
        public int Clicks;
    }
    internal sealed class ChooseSkip
    {
        public bool IsEnabled = true;
        public bool Visible = true;
        public int Clicks;
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext
{
    internal sealed class ActiveScreenContext
    {
        internal static ActiveScreenContext Instance { get; } = new();
        internal object? Screen;
        internal object? GetCurrentScreen() => Screen;
    }
}
