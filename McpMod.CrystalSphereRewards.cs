using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Nodes.Screens;
using MegaCrit.Sts2.Core.Nodes.Screens.CardSelection;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private sealed record CrystalSphereRewardOrigin(NCrystalSphereScreen Sphere, IRunState Run);
    private sealed record ClosedCrystalSphereRewards(IRunState Run, Dictionary<string, object?> Description);

    private static readonly ConditionalWeakTable<NRewardsScreen, CrystalSphereRewardOrigin> CrystalSphereRewardOrigins = new();
    private static readonly ConditionalWeakTable<NCrystalSphereScreen, ClosedCrystalSphereRewards> ClosedSphereRewards = new();

    private static IReadOnlyList<IOverlayScreen>? GetLiveOverlayOrder()
    {
        var stack = NOverlayStack.Instance;
        if (stack == null || GetInstanceFieldValue(stack, "_overlays") is not IReadOnlyList<IOverlayScreen> overlays
            || overlays.Count == 0 || !ReferenceEquals(overlays[^1], stack.Peek()))
            return null;
        return overlays;
    }

    private static NCrystalSphereScreen? FindDirectCrystalSphereParent(NRewardsScreen rewards)
    {
        var overlays = GetLiveOverlayOrder();
        if (overlays == null) return null;
        for (int i = 1; i < overlays.Count; i++)
            if (ReferenceEquals(overlays[i], rewards))
                return overlays[i - 1] as NCrystalSphereScreen;
        return null;
    }

    private static void BindCrystalSphereRewardOrigin(NRewardsScreen rewards, IRunState? run)
    {
        // AfterOverlayOpened runs inside Push, after the reward has been added to _overlays.
        // The initial binding prevents a reward from acquiring a different parent after a pop.
        CrystalSphereRewardOrigins.Remove(rewards);
        if (run == null || !SupportsCrystalSphereInputMatch(run) || FindDirectCrystalSphereParent(rewards) is not { } sphere
            || GetCrystalSphereMinigame(sphere) is not { DivinationCount: 0 } model
            || !ReferenceEquals(model.Owner, LocalContext.GetMe(run)))
            return;

        CrystalSphereRewardOrigins.AddOrUpdate(rewards, new(sphere, run));
        ClosedSphereRewards.Remove(sphere);
    }

    private static CrystalSphereRewardOrigin? GetCrystalSphereRewardOrigin(NRewardsScreen rewards, IRunState? run)
        => CrystalSphereRewardOrigins.TryGetValue(rewards, out var origin) && ReferenceEquals(origin.Run, run)
            && ReferenceEquals(FindDirectCrystalSphereParent(rewards), origin.Sphere) ? origin : null;

    private static string? GetCrystalSphereRewardSessionId(NRewardsScreen rewards)
        => _rewardSession.IsScreen(rewards)
            && GetCrystalSphereRewardOrigin(rewards, RunManager.Instance.DebugOnlyGetState()) != null
            ? _rewardSession.SessionId : null;

    private static string? GetCrystalSphereCardRewardSessionId(NCardRewardSelectionScreen cards, Rewards.RewardSession.Entry? parent)
    {
        var overlays = GetLiveOverlayOrder();
        if (parent == null || !_rewardSession.Contains(parent) || overlays == null || overlays.Count < 2
            || !ReferenceEquals(overlays[^1], cards) || overlays[^2] is not NRewardsScreen rewards)
            return null;
        return GetCrystalSphereRewardSessionId(rewards);
    }

    private static void AddCrystalSphereRewardState(Dictionary<string, object?> state, NRewardsScreen rewards, IRunState run)
    {
        if (!_rewardSession.IsScreen(rewards) || _rewardSession.SessionId is not { } sessionId
            || GetCrystalSphereRewardOrigin(rewards, run) is not { } origin)
            return;

        var board = ReadCrystalSphereModel(origin.Sphere, out _);
        AddCrystalSphereBoard(board, GetCrystalSphereCells(origin.Sphere));
        state["reward_session_id"] = sessionId;
        state["crystal_sphere_origin"] = board;
    }

    private static void SaveClosedCrystalSphereRewards(NRewardsScreen rewards, IRunState? run)
    {
        if (_rewardSession.SessionId is not { } sessionId
            || GetCrystalSphereRewardOrigin(rewards, run) is not { } origin)
            return;

        ClosedSphereRewards.AddOrUpdate(origin.Sphere, new(origin.Run, new()
        {
            ["reward_session_id"] = sessionId,
            ["selection_history"] = _rewardSession.SnapshotCompleted()
        }));
    }

    private static Dictionary<string, object?>? GetClosedCrystalSphereRewards(NCrystalSphereScreen sphere, IRunState run)
        => ClosedSphereRewards.TryGetValue(sphere, out var closed) && ReferenceEquals(closed.Run, run)
            ? closed.Description : null;

    private static NProceedButton? FindCrystalSphereRewardProceedButton(NRewardsScreen rewards)
    {
        if (IsMapScreenOpenOrVisible() || GetOpenModalNode() != null || !ActiveScreenContext.Instance.IsCurrent(rewards)
            || _rewardSession.Entries.Any(entry => entry.Resolving))
            return null;
        var button = FindFirst<NProceedButton>(rewards);
        return IsControlVisibleOrActionable(button) ? button : null;
    }

    private static Dictionary<string, object?>? TryProceedFromCrystalSphereRewards(Dictionary<string, JsonElement> data)
    {
        bool guarded = data.TryGetValue("expected_reward_session_id", out var expected);
        var rewards = NOverlayStack.Instance?.Peek() as NRewardsScreen;
        if (!guarded && (rewards == null || GetCrystalSphereRewardOrigin(rewards, RunManager.Instance.DebugOnlyGetState()) == null))
            return null;
        var sessionId = rewards == null ? null : GetCrystalSphereRewardSessionId(rewards);
        if (guarded && (expected.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(expected.GetString())))
            return Error("expected_reward_session_id must be a non-empty string");
        if (sessionId == null || (guarded && sessionId != expected.GetString()))
            return Error("Crystal Sphere reward session changed or is unavailable; read current state before acting");
        var button = FindCrystalSphereRewardProceedButton(rewards!);
        if (button == null)
            return Error("Crystal Sphere reward proceed button is not available");

        button.ForceClick();
        return new Dictionary<string, object?>
        {
            ["status"] = "ok", ["message"] = "Proceeding from rewards", ["reward_session_id"] = sessionId
        };
    }
}
