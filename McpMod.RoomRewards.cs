using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

/// <summary>Reward lists opened by an event or a rest site (RewardsCmd.OfferCustom). They close by themselves and
/// leave the player in that room, unlike the terminal list of a fight, which leads to the map.</summary>
public static partial class McpMod
{
    /// <summary>Decided once, when the list opens. Room is null when closing the list does not return to a covered room.</summary>
    private sealed record RoomRewardOrigin(IRunState Run, AbstractRoom? Room);
    private sealed record ClosedRoomRewards(IRunState Run, Dictionary<string, object?> Description);

    // The key is the NRewardsScreen, or the RewardsSet when the game runs without screens.
    private static readonly ConditionalWeakTable<object, RoomRewardOrigin> RoomRewardOrigins = new();
    private static readonly ConditionalWeakTable<AbstractRoom, ClosedRoomRewards> ClosedRewardsByRoom = new();
    private static readonly ConditionalWeakTable<AbstractRoom, string> RewardRoomIds = new();

    private static string GetRewardRoomId(AbstractRoom room) =>
        RewardRoomIds.GetValue(room, static _ => Guid.NewGuid().ToString("N"));

    private static void BindRoomRewardOrigin(NRewardsScreen rewards, IRunState? run)
    {
        // Runs inside NOverlayStack.Push, after the list was added. Another reward list below means a relic taken
        // from that list opened this one, so closing it returns to a list. Other screens may still be below: a
        // selection screen completes its task, which can open this list, before it removes itself.
        bool returns = run != null
            && GetLiveOverlayOrder() is { } overlays && ReferenceEquals(overlays[^1], rewards)
            && !overlays.SkipLast(1).Any(overlay => overlay is NRewardsScreen or NCrystalSphereScreen)
            && ReferenceEquals(ReadDeclaredStateField<IRunState>(rewards, typeof(NRewardsScreen), "_runState"), run)
            && !ReadDeclaredStateField<bool>(rewards, typeof(NRewardsScreen), "_isTerminal");
        BindRoomRewardOrigin(rewards, run, returns);
    }

    private static void BindRoomRewardOrigin(object list, IRunState? run, bool returns)
    {
        if (run?.CurrentRoom is not { } room) return;
        // The fake merchant is an event room with its own state type, and the sphere has its own reward contract.
        bool covered = room is RestSiteRoom or EventRoom { CanonicalEvent: not (CrystalSphere or FakeMerchant) };
        bool bound = returns && covered && !RunManager.Instance.IsChangingRooms
            && IsStandardSoloRoomInput(run) && LocalContext.GetMe(run) != null;
        RoomRewardOrigins.AddOrUpdate(list, new(run, bound ? room : null));
        ClosedRewardsByRoom.Remove(room); // It would no longer describe the last list of this visit.
    }

    private static AbstractRoom? GetRoomRewardRoom(object list, IRunState? run) =>
        run != null && RoomRewardOrigins.TryGetValue(list, out var origin) && ReferenceEquals(origin.Run, run)
            && origin.Room is { } room && ReferenceEquals(run.CurrentRoom, room) && !RunManager.Instance.IsChangingRooms
            ? room : null;

    private static void AttachRoomRewardReturn(Dictionary<string, object?> state, object? list, IRunState? run)
    {
        if (list == null || !_rewardSession.IsScreen(list) || _rewardSession.SessionId is not { } sessionId
            || GetRoomRewardRoom(list, run) is not { } room)
            return;

        state["return_room"] = new Dictionary<string, object?>
        {
            ["kind"] = room is EventRoom ? "event" : "rest_site",
            ["room_id"] = GetRewardRoomId(room),
            ["event_id"] = (room as EventRoom)?.CanonicalEvent.Id.Entry,
            ["session_id"] = sessionId
        };
    }

    private static NRewardsScreen? FindDirectRewardList(NCardRewardSelectionScreen cards, Rewards.RewardSession.Entry? parent)
        => parent != null && _rewardSession.Contains(parent) && GetLiveOverlayOrder() is { Count: >= 2 } overlays
            && ReferenceEquals(overlays[^1], cards) ? overlays[^2] as NRewardsScreen : null;

    private static void SaveClosedRoomRewards(object list, IRunState? run)
    {
        if (_rewardSession.SessionId is not { } sessionId || GetRoomRewardRoom(list, run) is not { } room) return;

        ClosedRewardsByRoom.AddOrUpdate(room, new(run!, new()
        {
            ["room_id"] = GetRewardRoomId(room),
            ["session_id"] = sessionId,
            ["selection_history"] = _rewardSession.SnapshotCompleted()
        }));
    }

    private static void AttachClosedRoomRewards(Dictionary<string, object?> state, AbstractRoom room, IRunState run)
    {
        if (ClosedRewardsByRoom.TryGetValue(room, out var closed) && ReferenceEquals(closed.Run, run))
            state["closed_rewards"] = closed.Description;
    }

    // ------------------------------------------------------------------ without screens

    /// <summary>Called before the set becomes the current reward session.</summary>
    private static void BindHeadlessRoomRewards(object set, IRunState run, bool terminal)
    {
        if (RoomRewardOrigins.TryGetValue(set, out _)) return;
        // A reward of the previous list that is still resolving opened this one.
        bool nested = _rewardSession.Entries.Any(entry => entry.Resolving);
        BindRoomRewardOrigin(set, run, returns: !terminal && !nested);
    }

    /// <summary>The host calls this whenever no reward list is open.</summary>
    public static void HeadlessRewardsClose()
    {
        if (_rewardSession.Screen is { } list) SaveClosedRoomRewards(list, RunManager.Instance.DebugOnlyGetState());
        ClearRewardPotionState();
        _rewardSession.Clear();
    }
}
