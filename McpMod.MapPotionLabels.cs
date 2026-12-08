using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private readonly record struct MapPotionLabelSpec(MapCoord Coord, int MinPct, int MaxPct)
    {
        public string Text => MinPct == MaxPct ? FormattableString.Invariant($"{MinPct}%")
            : FormattableString.Invariant($"{MinPct}–{MaxPct}%");
    }

    private sealed class MapPotionLabelDisplay
    {
        public MapPotionLabelOverlay? Current { get; set; }
    }

    private static readonly ConditionalWeakTable<NMapScreen, MapPotionLabelDisplay> MapPotionLabels = new();

    private static Dictionary<string, object?> ExecuteSetMapPotionLabels(
        RunState run, Dictionary<string, JsonElement> data)
    {
        foreach (string key in data.Keys)
        {
            if (key is not ("action" or "expected_input" or "labels" or "wait" or "wait_timeout_ms" or "include_state"))
                return Error($"Unsupported set_map_potion_labels parameter '{key}'");
        }
        if (!data.TryGetValue("expected_input", out var expected) || expected.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(expected.GetString()))
            return Error("'expected_input' must be a nonempty input ID string");
        if (!data.TryGetValue("labels", out var labels) || labels.ValueKind != JsonValueKind.Array)
            return Error("'labels' must be an array");

        try
        {
            var screen = NMapScreen.Instance;
            if (screen == null || !IsLiveNode(screen) || !screen.IsInsideTree() || !screen.IsOpen || !IsNodeVisible(screen))
                return Error("Map screen is not open and visible");
            if (IsMapPotionScreenCovered())
                return Error("Map screen is covered by a capstone screen");
            if (IsMapPotionTraveling(screen))
                return Error("The map is already traveling to a node");
            if (!MatchesMapPotionScreen(screen, run))
                return Error("Map screen does not contain the current act map");

            var context = ReadMapPotionRewardContext(run);
            if (context.InputId == null || !string.Equals(context.InputId, expected.GetString(), StringComparison.Ordinal))
                return Error("Map potion label input changed or is unavailable");

            if (labels.GetArrayLength() == 0)
            {
                ForgetMapPotionLabels(screen);
                return MapPotionLabelResult(0);
            }
            if (!context.CanLabel)
                return Error("Potion reward projection is disabled or unavailable");

            var index = BuildMapPointIndex(screen, run.Map);
            var seen = new HashSet<MapCoord>();
            var visited = new HashSet<MapCoord>(run.VisitedMapCoords);
            var specs = new List<(MapPotionLabelSpec Spec, NMapPoint Point)>();
            foreach (var label in labels.EnumerateArray())
            {
                int item = specs.Count;
                if (label.ValueKind != JsonValueKind.Object
                    || ReadMapCoordinate(label, "col") is not int col || ReadMapCoordinate(label, "row") is not int row
                    || ReadMapCoordinate(label, "min_pct") is not int min || ReadMapCoordinate(label, "max_pct") is not int max)
                    return Error($"labels[{item}] must have integer col, row, min_pct and max_pct fields");

                string prefix = $"labels[{item}] ({col},{row})";
                if (min < 0 || max > 100 || min > max)
                    return Error($"{prefix}: percentages must satisfy 0 <= min_pct <= max_pct <= 100");

                var coord = new MapCoord(col, row);
                if (!seen.Add(coord))
                    return Error($"{prefix}: duplicate coordinate");
                if (visited.Contains(coord))
                    return Error($"{prefix}: visited coordinate");
                string? failure = ResolveMapPointCenter(index, coord, out _);
                if (failure != null)
                    return Error($"{prefix}: {failure}");
                var point = index[coord]!;
                if (point.Point.PointType is not (MapPointType.Monster or MapPointType.Elite or MapPointType.Boss))
                    return Error($"{prefix}: not a known combat map point");
                if (point.Point.PointType == MapPointType.Boss && context.IsFinalAct == true)
                    return Error($"{prefix}: final-act bosses have no standard potion reward roll");

                specs.Add((new MapPotionLabelSpec(coord, min, max), point));
            }

            ReplaceMapPotionLabels(screen, context.InputId, specs);
            return MapPotionLabelResult(specs.Count);
        }
        catch (Exception)
        {
            return Error("Could not set map potion labels");
        }
    }

    private static Dictionary<string, object?> MapPotionLabelResult(int count)
        => new() { ["status"] = "ok", ["label_count"] = count };

    private static bool MatchesMapPotionScreen(NMapScreen screen, RunState run)
        => ReferenceEquals(ReadDeclaredStateField<RunState>(screen, typeof(NMapScreen), "_runState"), run)
            && ReferenceEquals(ReadDeclaredStateField<ActMap>(screen, typeof(NMapScreen), "_map"), run.Map);

    // A capstone screen (deck view, pause menu) opens over the map while it stays open and processing;
    // NMapScreen.OnCapstoneChanged only hides its backstop under the same condition.
    private static bool IsMapPotionScreenCovered() => NCapstoneContainer.Instance?.InUse == true;

    private static bool IsMapPotionTraveling(NMapScreen screen)
        => screen.IsTraveling || RunManager.Instance.IsChangingRooms || IsMapTravelActionPending();

    private static void ReplaceMapPotionLabels(NMapScreen screen, string inputId,
        List<(MapPotionLabelSpec Spec, NMapPoint Point)> specs)
    {
        var display = MapPotionLabels.GetValue(screen, TrackMapPotionLabelDisplay);
        var previous = display.Current;
        var candidate = MapPotionLabelOverlay.Prepare(screen, inputId, specs);
        try
        {
            previous?.SetVisible(false);
            candidate.SetVisible(true);
        }
        catch
        {
            candidate.Dispose();
            previous?.SetVisible(true);
            throw;
        }
        display.Current = candidate;
        previous?.Dispose();
    }

    private static MapPotionLabelDisplay TrackMapPotionLabelDisplay(NMapScreen screen)
    {
        screen.TreeExiting += OnExit;
        return new MapPotionLabelDisplay();

        void OnExit()
        {
            screen.TreeExiting -= OnExit;
            ForgetMapPotionLabels(screen);
            MapPotionLabels.Remove(screen);
        }
    }

    private static void HideMapPotionLabels(NMapScreen screen)
    {
        if (MapPotionLabels.TryGetValue(screen, out var display))
            display.Current?.SetVisible(false);
    }

    private static void ForgetMapPotionLabels(NMapScreen screen)
    {
        if (!MapPotionLabels.TryGetValue(screen, out var display) || display.Current is not { } current)
            return;
        display.Current = null;
        current.Dispose();
    }

    private static void RefreshMapPotionLabels(NMapScreen screen)
    {
        if (!MapPotionLabels.TryGetValue(screen, out var display) || display.Current is not { } current)
            return;

        try
        {
            if (!IsLiveNode(screen) || !screen.IsInsideTree())
            {
                ForgetMapPotionLabels(screen);
                return;
            }
            if (!screen.IsOpen || !IsNodeVisible(screen) || IsMapPotionScreenCovered())
            {
                current.SetVisible(false);
                return;
            }

            var manager = RunManager.Instance;
            var run = manager.IsInProgress ? manager.DebugOnlyGetState() : null;
            if (run != null && ReferenceEquals(screen, NMapScreen.Instance) && !IsMapPotionTraveling(screen)
                && MatchesMapPotionScreen(screen, run))
            {
                var context = ReadMapPotionRewardContext(run);
                if (context.CanLabel && context.InputId == current.InputId && current.TryLayout(screen))
                {
                    current.SetVisible(true);
                    return;
                }
            }
        }
        catch (Exception)
        {
            // Incompatible or disposed game UI must not interrupt the game's map lifecycle.
        }
        ForgetMapPotionLabels(screen);
    }

    // Work in viewport coordinates so the side choice accounts for the canvas transform and map zoom.
    private static Vector2 MapPotionLabelPosition(Transform2D pointToViewport, Vector2 pivot, Vector2 pointSize,
        Vector2 labelSize, Rect2 viewport)
    {
        var center = pointToViewport * pivot;
        float rightEdge = Mathf.Max(center.X, (pointToViewport * new Vector2(pointSize.X, pivot.Y)).X);
        float leftEdge = Mathf.Min(center.X, (pointToViewport * new Vector2(0, pivot.Y)).X);
        float gap = 8 * pointToViewport.X.Length();
        float width = labelSize.X * pointToViewport.X.Length();
        float right = rightEdge + gap;
        float left = leftEdge - gap - width;
        float rightOverflow = Mathf.Max(0, right + width - viewport.End.X);
        float leftOverflow = Mathf.Max(0, viewport.Position.X - left);
        float x = leftOverflow < rightOverflow ? left : right;
        return new Vector2(x, center.Y - labelSize.Y * pointToViewport.Y.Length() * 0.5f);
    }
}
