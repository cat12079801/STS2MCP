using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void AttachBossRewardExit(Dictionary<string, object?> state, NRewardsScreen screen, RunState run)
    {
        string read = "run_mode";
        try
        {
            if (run.GameMode != GameMode.Standard || run.IsCustomGame)
                return;

            read = "current_room";
            var room = run.CurrentRoom;
            var roomType = room?.RoomType;
            if (roomType is { } type && type != RoomType.Boss && type != RoomType.Unassigned && Enum.IsDefined(type))
                return;

            read = "solo_session";
            var manager = RunManager.Instance;
            int playerCount = run.Players.Count;
            var net = manager.NetService;
            if (playerCount > 1 || (net != null && net.Type != NetGameType.Singleplayer))
                return;
            if (playerCount != 1 || net == null)
            {
                Unknown("solo_session_unavailable");
                return;
            }

            if (roomType != RoomType.Boss || room is not CombatRoom)
            {
                Unknown("boss_room_unconfirmed");
                return;
            }

            // The caller selects the current rewards overlay with the map closed.
            read = "rewards_screen";
            if (!IsNodeVisible(screen))
            {
                Unknown("rewards_screen_not_visible");
                return;
            }
            read = "screen_run";
            var screenRun = ReadDeclaredStateField<IRunState>(screen, typeof(NRewardsScreen), "_runState");
            if (!ReferenceEquals(screenRun, run))
            {
                Unknown("screen_run_mismatch");
                return;
            }

            read = "terminal_flag";
            if (!ReadDeclaredStateField<bool>(screen, typeof(NRewardsScreen), "_isTerminal"))
            {
                SetRoute("other");
                return;
            }

            // NRewardsScreen.OnProceedButtonPressed checks this before either boss branch.
            if (manager.debugAfterCombatRewardsOverride != null)
            {
                Unknown("debug_override");
                return;
            }

            read = "act";
            int actIndex = screenRun.CurrentActIndex;
            int actCount = screenRun.Acts.Count;
            if (actIndex < 0 || actIndex >= actCount)
            {
                Unknown("invalid_act");
                return;
            }

            read = "boss_points";
            var map = screenRun.Map;
            if (map is null or NullActMap)
            {
                Unknown("boss_points_unavailable");
                return;
            }
            var firstBoss = map.BossMapPoint;
            var secondBoss = map.SecondBossMapPoint;
            var current = screenRun.CurrentMapPoint;
            if (firstBoss == null || current == null)
            {
                Unknown("boss_points_unavailable");
                return;
            }
            if (secondBoss != null && secondBoss.coord.Equals(firstBoss.coord))
            {
                Unknown("boss_points_overlap");
                return;
            }

            // Match the game's map-point identity comparison and first-boss priority.
            if (secondBoss != null && ReferenceEquals(current, firstBoss))
            {
                state["boss_exit"] = new Dictionary<string, object?>
                {
                    ["route"] = "second_boss_map",
                    ["next_boss"] = new Dictionary<string, object?>
                    {
                        ["col"] = secondBoss.coord.col,
                        ["row"] = secondBoss.coord.row
                    }
                };
            }
            else if (ReferenceEquals(current, secondBoss ?? firstBoss))
            {
                SetRoute(actIndex == actCount - 1 ? "architect" : "next_act_map");
            }
            else
            {
                SetRoute("other");
            }
        }
        catch (Exception ex)
        {
            Unknown($"{read}_unreadable");
            Warn("rewards.boss_exit", ex);
        }

        void SetRoute(string route)
            => state["boss_exit"] = new Dictionary<string, object?> { ["route"] = route };

        void Unknown(string reason)
            => state["boss_exit"] = new Dictionary<string, object?> { ["route"] = "unknown", ["reason"] = reason };
    }
}
