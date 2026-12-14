using System;
using System.Collections.Generic;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static bool IsCurrentBattle(RunState run, CombatRoom room, ICombatState? combat)
        => CombatManager.Instance.IsInProgress && combat != null && ReferenceEquals(run.CurrentRoom, room)
            && ReferenceEquals(room.CombatState, combat) && ReferenceEquals(combat.RunState, run);

    private static void AttachBattlePotionRewardContext(Dictionary<string, object?> battle, RunState run,
        CombatRoom room, CombatState combat, Player? player)
    {
        // Both battle builders pass the combat snapshot they obtained from CombatManager.
        if (!IsCurrentBattle(run, room, combat))
            return;

        var missing = new Dictionary<string, string>();
        var standard = ReadPotionRewardProjection(run, player, missing);
        var final = ReadPotionRewardFinalAct(run, missing);

        RoomType? roomType = null;
        try
        {
            var type = room.RoomType;
            if (type is RoomType.Monster or RoomType.Elite or RoomType.Boss)
                roomType = type;
            else
                missing["room_type"] = "invalid_room_type";
        }
        catch (Exception)
        {
            missing["room_type"] = "room_type_unreadable";
        }

        bool? givesRewards = null;
        try { givesRewards = room.Encounter.ShouldGiveRewards; }
        catch (Exception) { missing["encounter_gives_rewards"] = "encounter_rewards_unreadable"; }

        object? position = null;
        try
        {
            if (run.CurrentMapCoord is { } coord)
                position = new { col = coord.col, row = coord.row };
            else
                missing["current_position"] = "map_coord_unavailable";
        }
        catch (Exception)
        {
            missing["current_position"] = "map_coord_unreadable";
        }

        var context = new Dictionary<string, object?>
        {
            ["standard_projection"] = standard,
            ["room_type"] = roomType?.ToString(),
            ["encounter_gives_rewards"] = givesRewards,
            ["is_final_act"] = final,
            ["standard_roll_on_win"] = ReadStandardPotionRollOnWin(standard, roomType, givesRewards, final, missing),
            ["forced"] = ReadForcedPotionReward(run, player, standard, roomType, missing, "forced"),
            ["current_position"] = position,
            ["run_instance_id"] = BuildPotionRewardRunInstanceId(run)
        };
        if (missing.Count > 0)
            context["unavailable_reasons"] = missing;
        battle[PotionRewardContextKey] = context;
    }

    private static void AttachLocalPlayerState(Dictionary<string, object?> result, RunState run, Player? player)
    {
        var screen = result.GetValueOrDefault("state_type") as string;
        bool hasCurrentBattle = result.GetValueOrDefault("battle") is Dictionary<string, object?> battle
            && battle.ContainsKey(PotionRewardContextKey);
        bool observesOdds = ShouldAttachPotionRewardBaseOdds(screen, hasCurrentBattle);
        if (player == null)
        {
            Warn(observesOdds ? $"player.{PotionRewardBaseOddsKey}" : "player", "local_player_unavailable");
            return;
        }

        Dictionary<string, object?> state;
        try
        {
            state = BuildPlayerState(player, screen, result.GetValueOrDefault("hand_select") as Dictionary<string, object?>);
        }
        catch (Exception ex)
        {
            Warn("player", ex);
            if (observesOdds)
                Warn($"player.{PotionRewardBaseOddsKey}", "player_state_unavailable");
            return;
        }

        AttachPotionRewardBaseOdds(state, player, screen, hasCurrentBattle);
        result["player"] = state;
        AttachRestOrShopDeckFields(result, run, player);
    }

    private static bool? ReadStandardPotionRollOnWin(bool? standard, RoomType? room, bool? givesRewards,
        bool? final, Dictionary<string, string> missing)
    {
        if (standard == true && (givesRewards == false || (room == RoomType.Boss && final == true)))
            return false;

        string? reason = (standard, room, givesRewards, final) switch
        {
            (false, _, _, _) => "standard_projection_disabled",
            (null, _, _, _) => "standard_projection_unavailable",
            (_, null, _, _) => "room_type_unavailable",
            (_, _, null, _) => "encounter_rewards_unavailable",
            (_, RoomType.Boss, _, null) => "act_unavailable",
            _ => null
        };
        if (reason == null)
            return true;
        missing["standard_roll_on_win"] = reason;
        return null;
    }
}
