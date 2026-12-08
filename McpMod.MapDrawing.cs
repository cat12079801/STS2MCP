using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static Dictionary<string, object?> ExecuteDrawMapRoute(
        RunState runState, Dictionary<string, JsonElement> data)
    {
        foreach (string key in data.Keys)
        {
            if (key is not ("action" or "points" or "wait" or "wait_timeout_ms" or "include_state"))
                return Error($"Unsupported draw_map_route parameter '{key}'. Custom colors and drawing modes are not supported.");
        }

        if (!data.TryGetValue("points", out var points) || points.ValueKind != JsonValueKind.Array
            || points.GetArrayLength() < 2)
            return Error("'points' must be an array of at least two map coordinates");

        var coordinates = new MapCoord[points.GetArrayLength()];
        int index = 0;
        foreach (var point in points.EnumerateArray())
        {
            if (point.ValueKind != JsonValueKind.Object)
                return Error($"points[{index}] must be an object with 'col' and 'row'");

            int? col = ReadMapCoordinate(point, "col");
            int? row = ReadMapCoordinate(point, "row");
            if (!col.HasValue || !row.HasValue)
            {
                string position = $"({col?.ToString() ?? "?"},{row?.ToString() ?? "?"})";
                return Error($"points[{index}] {position}: 'col' and 'row' must both be JSON integers in the Int32 range");
            }
            coordinates[index++] = new MapCoord(col.Value, row.Value);
        }

        var screen = NMapScreen.Instance;
        if (screen == null || !IsLiveNode(screen) || !screen.IsInsideTree())
            return Error("Map screen is not open");
        bool visible = IsNodeVisible(screen);
        if (!screen.IsOpen)
            return Error(visible ? "Map screen is closing" : "Map screen is not open");
        if (!visible)
            return Error("Map screen is not visible");
        if (screen.IsTraveling || IsMapTravelActionPending())
            return Error("The map is already traveling to a node");

        var drawings = screen.Drawings;
        if (drawings == null || !IsLiveNode(drawings) || !drawings.IsInsideTree())
            return Error("Map drawings are not available");

        var drawingTransform = drawings.GetGlobalTransform();
        float determinant = drawingTransform.Determinant();
        if (!drawingTransform.IsFinite() || !float.IsFinite(determinant) || determinant == 0f)
            return Error("Map drawing transform cannot be inverted");
        var toDrawing = drawingTransform.AffineInverse();
        var pointIndex = BuildMapPointIndex(screen, runState.Map);
        var positions = new Vector2[coordinates.Length];
        for (int i = 0; i < coordinates.Length; i++)
        {
            var coord = coordinates[i];
            string? failure = ResolveMapPointCenter(pointIndex, coord, out var center);
            if (failure != null)
                return Error($"points[{i}] ({coord.col},{coord.row}): {failure}");

            // NMapDrawings applies the viewport's half scale internally, after receiving drawing-local coordinates.
            positions[i] = toDrawing * center;
            if (!positions[i].IsFinite())
                return Error($"points[{i}] ({coord.col},{coord.row}): drawing position is not finite");
        }

        if (drawings.IsLocalDrawing())
            return Error("A local drawing or eraser stroke is already in progress");

        try
        {
            bool started = false;
            try
            {
                drawings.BeginLineLocal(positions[0], DrawingMode.Drawing);
                started = true;
                for (int i = 1; i < positions.Length; i++)
                    drawings.UpdateCurrentLinePositionLocal(positions[i]);
            }
            finally
            {
                // BeginLineLocal can throw after BeginLine sets the current line.
                if (started || drawings.IsLocalDrawing())
                    drawings.StopLineLocal();
            }
        }
        catch (Exception ex)
        {
            return Error($"Could not finish drawing the map route: {ex.Message}");
        }

        return new Dictionary<string, object?> { ["status"] = "ok", ["point_count"] = positions.Length };
    }

    private static int? ReadMapCoordinate(JsonElement point, string name)
        => point.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt32(out int coordinate) ? coordinate : null;

    // Callers share this index only during the current main-thread call. A null entry marks an ambiguous coordinate.
    private static Dictionary<MapCoord, NMapPoint?> BuildMapPointIndex(NMapScreen screen, ActMap map)
    {
        var index = new Dictionary<MapCoord, NMapPoint?>();
        foreach (var node in FindAll<NMapPoint>(screen))
        {
            if (!IsLiveNode(node) || !node.IsInsideTree() || node.Point is not { } point
                || !ReferenceEquals(map.GetPoint(point.coord), point))
                continue;

            if (!index.TryAdd(point.coord, node))
                index[point.coord] = null;
        }
        return index;
    }

    private static string? ResolveMapPointCenter(
        IReadOnlyDictionary<MapCoord, NMapPoint?> index, MapCoord coord, out Vector2 center)
    {
        center = default;
        if (!index.TryGetValue(coord, out var node))
            return "no live map node at this coordinate in the current act";
        if (node == null)
            return "multiple live map nodes match this coordinate in the current act";

        // NMapScreen.GetLineEndpoint uses Position + PivotOffset in the node's parent coordinates.
        center = node.GetGlobalTransform() * node.PivotOffset;
        return center.IsFinite() ? null : "map node center is not finite";
    }
}
