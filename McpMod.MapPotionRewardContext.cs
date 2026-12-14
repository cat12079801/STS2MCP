using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private sealed record MapPotionRewardContext(
        bool? StandardProjection, bool? IsFinalAct, bool? Monster, bool? Elite, bool? Boss,
        float? BaseOdds, string? InputId, Dictionary<string, string> UnavailableReasons)
    {
        public bool CanLabel => StandardProjection == true && IsFinalAct.HasValue
            && Monster.HasValue && Elite.HasValue && Boss.HasValue && BaseOdds.HasValue;
    }

    private sealed record MapPotionRunIdentity(long Value);

    private static readonly long MapPotionIdentityEpoch = DateTime.UtcNow.Ticks;
    private static readonly ConditionalWeakTable<RunState, MapPotionRunIdentity> MapPotionRunIdentities = new();
    private static long _nextMapPotionRunIdentity;

    private static void AttachMapPotionRewardContext(Dictionary<string, object?> map, RunState run)
    {
        var context = ReadMapPotionRewardContext(run);
        var state = new Dictionary<string, object?>
        {
            ["standard_projection"] = context.StandardProjection,
            ["is_final_act"] = context.IsFinalAct,
            ["forced_by_room"] = new Dictionary<string, object?>
            {
                ["Monster"] = context.Monster,
                ["Elite"] = context.Elite,
                ["Boss"] = context.Boss
            },
            ["input_id"] = context.InputId,
            ["run_instance_id"] = BuildPotionRewardRunInstanceId(run)
        };
        if (context.UnavailableReasons.Count > 0)
            state["unavailable_reasons"] = context.UnavailableReasons;
        map[PotionRewardContextKey] = state;
    }

    private static MapPotionRewardContext ReadMapPotionRewardContext(RunState run)
    {
        var missing = new Dictionary<string, string>();
        var player = ReadLocalRunPlayer(run);
        var standard = ReadPotionRewardProjection(run, player, missing);
        var final = ReadPotionRewardFinalAct(run, missing);
        var context = new MapPotionRewardContext(standard, final,
            ReadForce(RoomType.Monster), ReadForce(RoomType.Elite), ReadForce(RoomType.Boss),
            null, null, missing);
        if (player != null)
        {
            try { context = context with { BaseOdds = ReadPotionRewardBaseOdds(player) }; }
            catch (Exception) { /* The existing player field reports its own unavailable reason. */ }
        }

        try { return context with { InputId = BuildMapPotionInputId(run, player, context) }; }
        catch (Exception)
        {
            missing["input_id"] = "map_input_unreadable";
            return context;
        }

        bool? ReadForce(RoomType room)
            => ReadForcedPotionReward(run, player, standard, room, missing, $"forced_by_room.{room}");
    }

    private static Player? ReadLocalRunPlayer(RunState run)
    {
        try
        {
            var player = LocalContext.GetMe(run);
            return player != null && ReferenceEquals(player.RunState, run) ? player : null;
        }
        catch (Exception)
        {
            // LocalContext.GetMe throws when the local identity is absent from the collection.
            return null;
        }
    }

    private static bool? ReadPotionRewardProjection(RunState run, Player? player, Dictionary<string, string> missing)
    {
        try
        {
            var standard = ReadStandardMapPotionProjection(run, player);
            if (!standard.HasValue)
                missing["standard_projection"] = "local_player_or_session_unavailable";
            return standard;
        }
        catch (Exception)
        {
            missing["standard_projection"] = "projection_unreadable";
            return null;
        }
    }

    private static bool? ReadPotionRewardFinalAct(RunState run, Dictionary<string, string> missing)
    {
        try
        {
            int act = run.CurrentActIndex;
            int actCount = run.Acts.Count;
            if (act >= 0 && act < actCount)
                return act == actCount - 1;
            missing["is_final_act"] = "invalid_act_index";
        }
        catch (Exception)
        {
            missing["is_final_act"] = "act_unreadable";
        }
        return null;
    }

    private static bool? ReadForcedPotionReward(RunState run, Player? player, bool? standard, RoomType? room,
        Dictionary<string, string> missing, string key)
    {
        if (standard != true || player == null)
        {
            missing[key] = standard == false ? "standard_projection_disabled" : "standard_projection_unavailable";
            return null;
        }
        if (!room.HasValue)
        {
            missing[key] = "room_type_unavailable";
            return null;
        }

        try { return Hook.ShouldForcePotionReward(run, player, room.Value); }
        catch (Exception)
        {
            missing[key] = "force_hook_unreadable";
            return null;
        }
    }

    private static long GetPotionRewardRunIdentity(RunState run)
        => MapPotionRunIdentities.GetValue(run, _ => new(++_nextMapPotionRunIdentity)).Value;

    private static string BuildPotionRewardRunInstanceId(RunState run)
        => $"potion-run/{MapPotionIdentityEpoch:x16}/{GetPotionRewardRunIdentity(run):x16}";

    private static bool? ReadStandardMapPotionProjection(RunState run, Player? player)
    {
        var mode = run.GameMode;
        if (!Enum.IsDefined(mode))
            throw new InvalidOperationException("Invalid game mode");
        if (mode != GameMode.Standard || run.IsCustomGame || run.Players.Count > 1)
            return false;
        var netType = RunManager.Instance.NetService?.Type;
        if (netType is { } session && !Enum.IsDefined(session))
            throw new InvalidOperationException("Invalid session type");
        if (netType.HasValue && netType != NetGameType.Singleplayer)
            return false;
        if (netType == null || player == null || run.Players.Count != 1
            || !ReferenceEquals(run.Players[0], player) || !ReferenceEquals(player.RunState, run))
            return null;

        // RewardsSet.TryGenerateTutorialRewards can substitute rewards in a first Ironclad run.
        return player.IsActiveForHooks && !(player.Character is Ironclad
            && player.UnlockState.NumberOfRuns == 0 && player.UnlockState.EpochUnlockCount() == 0);
    }

    private static string BuildMapPotionInputId(RunState run, Player? player, MapPotionRewardContext context)
    {
        var map = run.Map;
        if (map is null or NullActMap)
            throw new InvalidOperationException("Current act map is unavailable");

        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(MapPotionIdentityEpoch);
        writer.Write(GetPotionRewardRunIdentity(run));
        writer.Write(player != null);
        if (player != null)
            writer.Write(player.NetId);
        writer.Write(run.CurrentActIndex);
        writer.Write(run.VisitedMapCoords.Count);
        foreach (var visited in run.VisitedMapCoords)
            WriteCoord(visited); // CurrentMapCoord is the last coordinate, or absent when the list is empty.
        writer.Write(context.BaseOdds.HasValue);
        if (context.BaseOdds is float odds)
            writer.Write(odds);
        foreach (bool? flag in new[] { context.StandardProjection, context.IsFinalAct, context.Monster, context.Elite, context.Boss })
            writer.Write(flag switch { true => (byte)1, false => (byte)0, null => (byte)2 });

        WritePoint(map.StartingMapPoint);
        WritePoint(map.BossMapPoint);
        var secondBoss = map.SecondBossMapPoint;
        writer.Write(secondBoss != null);
        if (secondBoss != null)
            WritePoint(secondBoss);
        // ActMap.GetAllMapPoints iterates the grid by column then row.
        foreach (var point in map.GetAllMapPoints())
            WritePoint(point);

        return "map-potion/" + Convert.ToHexString(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)))
            .ToLowerInvariant();

        void WriteCoord(MapCoord coord)
        {
            writer.Write(coord.col);
            writer.Write(coord.row);
        }

        void WritePoint(MapPoint point)
        {
            WriteCoord(point.coord);
            writer.Write((int)point.PointType);
            writer.Write(point.Children.Count);
            foreach (var child in point.Children.OrderBy(p => p.coord.col).ThenBy(p => p.coord.row))
                WriteCoord(child.coord);
        }
    }
}
