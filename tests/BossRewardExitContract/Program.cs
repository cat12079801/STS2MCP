using System.Text.Json;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static readonly List<string> Warnings = [];
    private static bool IsNodeVisible(NRewardsScreen screen) => screen.Visible;
    private static void Warn(string path, Exception exception) => Warn(path, exception.Message);
    private static void Warn(string path, string message) => Warnings.Add($"{path}: {message}");

    public static void Main()
    {
        var first = new MapPoint(4, 17);
        var second = new MapPoint(4, 18);
        var map = new ActMap { BossMapPoint = first };
        var run = new RunState { Map = map, Point = first };
        var screen = new NRewardsScreen(run, true);

        JsonElement Read(NRewardsScreen? shown = null)
        {
            // Keep legacy fields present even when a read fails and can_proceed is false.
            var state = new Dictionary<string, object?> { ["items"] = Array.Empty<object>(), ["can_proceed"] = false };
            Warnings.Clear();
            AttachBossRewardExit(state, shown ?? screen, run);
            var wire = JsonSerializer.SerializeToElement(state);
            Check(wire.GetProperty("items").GetArrayLength() == 0 && !wire.GetProperty("can_proceed").GetBoolean(),
                "legacy rewards fields are preserved");
            return wire;
        }

        void CheckRoute(string route, NRewardsScreen? shown = null, string? reason = null)
        {
            var exit = Read(shown).GetProperty("boss_exit");
            Check(exit.GetProperty("route").GetString() == route, $"expected {route}, read {exit}");
            Check(exit.TryGetProperty("reason", out var actualReason) == (reason != null) &&
                (reason == null || actualReason.GetString() == reason), $"expected reason {reason}, read {exit}");
            Check(exit.TryGetProperty("next_boss", out var nextBoss) == (route == "second_boss_map"),
                $"unexpected next_boss presence for {exit}");
            if (route == "second_boss_map")
                Check(nextBoss.GetProperty("col").GetInt32() == second.coord.col &&
                    nextBoss.GetProperty("row").GetInt32() == second.coord.row, "the actual second boss coordinates");
        }

        CheckRoute("next_act_map");
        run.CurrentActIndex = 1;
        CheckRoute("next_act_map");
        run.CurrentActIndex = 2;
        CheckRoute("architect");
        map.SecondBossMapPoint = second;
        CheckRoute("second_boss_map");
        run.Point = second;
        CheckRoute("architect");
        run.CurrentActIndex = 1;
        CheckRoute("next_act_map");

        run.Point = new MapPoint(second.coord.col, second.coord.row);
        CheckRoute("other");
        run.Point = first;
        var manager = RunManager.Instance;
        manager.debugAfterCombatRewardsOverride = () => throw new Exception("GET invoked the debug override");
        CheckRoute("unknown", reason: "debug_override");
        run.FailPointRead = true;
        CheckRoute("other", new NRewardsScreen(run, false));
        manager.debugAfterCombatRewardsOverride = null;
        CheckRoute("unknown", reason: "boss_points_unreadable");
        Check(Warnings.Count == 1 && Warnings[0].StartsWith("rewards.boss_exit:"), "read failure reports a warning");
        run.FailPointRead = false;
        CheckRoute("second_boss_map");
        CheckRoute("unknown", new NRewardsScreen(new RunState(), true), "screen_run_mismatch");
        CheckRoute("unknown", new NRewardsScreen(null, true), "screen_run_unreadable");
        CheckRoute("unknown", new NRewardsScreen(run, true) { Visible = false }, "rewards_screen_not_visible");

        run.CurrentActIndex = -1;
        CheckRoute("unknown", reason: "invalid_act");
        run.CurrentActIndex = run.Acts.Count;
        CheckRoute("unknown", reason: "invalid_act");
        run.CurrentActIndex = 0;
        map.SecondBossMapPoint = first;
        CheckRoute("unknown", reason: "boss_points_overlap");
        map.SecondBossMapPoint = null;
        map.BossMapPoint = run.Point = null;
        CheckRoute("unknown", reason: "boss_points_unavailable");
        run.Map = new NullActMap { BossMapPoint = first };
        run.Point = first;
        CheckRoute("unknown", reason: "boss_points_unavailable");

        run.CurrentRoom = null;
        CheckRoute("unknown", reason: "boss_room_unconfirmed");
        run.CurrentRoom = new AbstractRoom(RoomType.Boss);
        CheckRoute("unknown", reason: "boss_room_unconfirmed");
        foreach (var type in new[] { RoomType.Monster, RoomType.Elite, RoomType.Event })
        {
            run.CurrentRoom = new CombatRoom(type);
            Check(!Read().TryGetProperty("boss_exit", out _), $"{type} omits boss_exit");
        }
        run.CurrentRoom = new CombatRoom(RoomType.Boss);
        foreach (var mode in new[] { GameMode.Blitz, GameMode.Daily })
        {
            run.GameMode = mode;
            Check(!Read().TryGetProperty("boss_exit", out _), $"{mode} omits boss_exit");
        }
        run.GameMode = GameMode.Standard;
        run.IsCustomGame = true;
        Check(!Read().TryGetProperty("boss_exit", out _), "custom run omits boss_exit");
        run.IsCustomGame = false;
        manager.NetService!.Type = NetGameType.Host;
        Check(!Read().TryGetProperty("boss_exit", out _), "a host with one player omits boss_exit");
        manager.NetService.Type = NetGameType.Singleplayer;
        run.Players = [1, 2];
        Check(!Read().TryGetProperty("boss_exit", out _), "a simulated multiplayer run omits boss_exit");
        run.Players = [1];
        manager.NetService = null;
        CheckRoute("unknown", reason: "solo_session_unavailable");

        var builder = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Sources", "StateBuilder.cs"));
        Check(builder.Contains("AttachBossRewardExit(state, rewardsScreen, runState);") &&
            builder.Contains("result[\"rewards\"] = BuildRewardsState(rewardsScreen, runState);"),
            "the public rewards builder passes through the current screen and run");
        Console.WriteLine("Boss reward exit contract passed.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
