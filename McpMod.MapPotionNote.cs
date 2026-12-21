using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

// Writes and erases a potion-reward percentage next to a map node with the game's own map pen and eraser
// (NMapDrawings.BeginLineLocal / UpdateCurrentLinePositionLocal / StopLineLocal), the same strokes a player can draw.
// The MOD adds no labels, legends or overlays of its own: the strokes are ordinary map drawings that the game saves,
// reloads and clears like any other.
public static partial class McpMod
{
    // A stroke of the local map drawing in NMapDrawings-local coordinates (the SubViewport points times two).
    private readonly record struct MapNoteStroke(Vector2[] Points, bool IsEraser);

    // Seven-segment glyphs in drawing-local pixels. NMapDrawings halves positions internally for its half-resolution
    // SubViewport, so these sizes scale with the map like the node icons, independent of window size and scrolling.
    private static class MapPotionNoteGlyphs
    {
        public const float DigitWidth = 16f;
        public const float Height = 30f;
        public const float Middle = 15f;
        public const float PercentWidth = 20f;
        public const float Spacing = 12f;
        // Horizontal gap between the node's edge and the box.
        public const float NodeGap = 8f;
        // Extra space the eraser sweeps around the box, beyond the pen's half width.
        public const float EraseMargin = 4f;
        // Row spacing of the eraser sweep relative to the eraser's full width (rows overlap).
        public const float EraseRowSpacing = 0.75f;
        // Slack for point drift at the edge of the laid-out box. BeginLine adds a point 1 px below
        // the first, and saving quantizes points (about 1.4 px horizontally).
        public const float StrokeMatchSlack = 2f;

        private static readonly Vector2 TL = new(0, 0), TR = new(DigitWidth, 0),
            ML = new(0, Middle), MR = new(DigitWidth, Middle),
            BL = new(0, Height), BR = new(DigitWidth, Height);

        private static readonly Vector2[][][] Digits =
        {
            new[] { new[] { TL, TR, BR, BL, TL } },                     // 0
            new[] { new[] { TR, BR } },                                 // 1
            new[] { new[] { TL, TR, MR, ML, BL, BR } },                 // 2
            new[] { new[] { TL, TR, BR, BL }, new[] { ML, MR } },       // 3
            new[] { new[] { TL, ML, MR }, new[] { TR, BR } },           // 4
            new[] { new[] { TR, TL, ML, MR, BR, BL } },                 // 5
            new[] { new[] { TR, TL, BL, BR, MR, ML } },                 // 6
            new[] { new[] { TL, TR, BR } },                             // 7
            new[] { new[] { TL, TR, BR, BL, TL }, new[] { ML, MR } },   // 8
            new[] { new[] { MR, ML, TL, TR, BR, BL } },                 // 9
        };

        private static readonly Vector2[][] Percent =
        {
            new[] { new Vector2(0, 30), new Vector2(20, 0) },
            new[] { new Vector2(0, 0), new Vector2(7, 0), new Vector2(7, 7), new Vector2(0, 7), new Vector2(0, 0) },
            new[] { new Vector2(13, 23), new Vector2(20, 23), new Vector2(20, 30), new Vector2(13, 30), new Vector2(13, 23) },
        };

        public static float Width(int pct)
        {
            int digits = pct.ToString(CultureInfo.InvariantCulture).Length;
            return digits * (DigitWidth + Spacing) + PercentWidth;
        }

        // Strokes of "<pct>%" in box-local coordinates, left to right.
        public static List<Vector2[]> Strokes(int pct)
        {
            var strokes = new List<Vector2[]>();
            float x = 0;
            foreach (char c in pct.ToString(CultureInfo.InvariantCulture))
            {
                foreach (var stroke in Digits[c - '0'])
                    strokes.Add(Offset(stroke, x));
                x += DigitWidth + Spacing;
            }
            foreach (var stroke in Percent)
                strokes.Add(Offset(stroke, x));
            return strokes;
        }

        private static Vector2[] Offset(Vector2[] stroke, float x)
            => stroke.Select(p => new Vector2(p.X + x, p.Y)).ToArray();
    }

    private sealed record MapNoteSurface(NMapScreen Screen, NMapDrawings Drawings, Transform2D ToDrawing,
        Dictionary<MapCoord, NMapPoint?> Index);

    private sealed record MapNoteGeometry(Rect2 Box, Rect2 Sweep, Rect2 Erase, Rect2 Match, float DrawHalfWidth,
        float EraseWidth);

    private static Dictionary<string, object?> ExecuteDrawMapPotionNote(
        RunState run, Dictionary<string, JsonElement> data)
    {
        foreach (string key in data.Keys)
        {
            if (key is not ("action" or "expected_input" or "col" or "row" or "pct"
                or "wait" or "wait_timeout_ms" or "include_state"))
                return Error($"Unsupported draw_map_potion_note parameter '{key}'");
        }
        if (!data.TryGetValue("expected_input", out var expected) || expected.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(expected.GetString()))
            return Error("'expected_input' must be a nonempty input ID string");
        string? parseFailure = ReadMapNoteTarget(data, out var coord, out int pct);
        if (parseFailure != null)
            return Error(parseFailure);

        MapNoteSurface surface;
        MapNoteGeometry geometry;
        bool right;
        try
        {
            string? failure = OpenMapNoteSurface(run, out var opened);
            if (failure != null)
                return Error(failure);
            surface = opened!;

            var context = ReadMapPotionRewardContext(run);
            if (context.InputId == null || !string.Equals(context.InputId, expected.GetString(), StringComparison.Ordinal))
                return Error("Map potion label input changed or is unavailable");
            if (!context.CanLabel)
                return Error("Potion reward projection is disabled or unavailable");

            string prefix = $"({coord.col},{coord.row})";
            if (run.VisitedMapCoords.Contains(coord))
                return Error($"{prefix}: visited coordinate");
            failure = ResolveMapNoteAnchor(surface, coord, out var center, out float halfWidth, out var node);
            if (failure != null)
                return Error($"{prefix}: {failure}");
            var type = node.Point.PointType;
            if (type is not (MapPointType.Monster or MapPointType.Elite or MapPointType.Boss))
                return Error($"{prefix}: not a known combat map point");
            if (type == MapPointType.Boss && context.IsFinalAct == true)
                return Error($"{prefix}: final-act bosses have no standard potion reward roll");
            bool forced = type switch
            {
                MapPointType.Monster => context.Monster == true,
                MapPointType.Elite => context.Elite == true,
                _ => context.Boss == true
            };
            if (forced && pct != 100)
                return Error($"{prefix}: the potion reward is forced for this room type, so pct must be 100");

            failure = ReadMapNoteWidths(surface.Drawings, out float drawWidth, out float eraseWidth);
            if (failure != null)
                return Error(failure);
            var strokes = EnumerateMapNoteStrokes(surface.Drawings);
            var bounds = new Rect2(Vector2.Zero, surface.Drawings.Size);
            float width = MapPotionNoteGlyphs.Width(pct);
            var rightGeometry = MapNoteLayout(center, halfWidth, width, true, drawWidth, eraseWidth);
            var leftGeometry = MapNoteLayout(center, halfWidth, width, false, drawWidth, eraseWidth);
            bool rightFits = FitsMapNote(bounds, rightGeometry.Box);
            bool leftFits = FitsMapNote(bounds, leftGeometry.Box);
            if (!rightFits && !leftFits)
                return Error($"{prefix}: the note does not fit on the map drawing surface on either side");
            int rightHits = rightFits ? CountMapNoteCrossings(strokes, rightGeometry) : int.MaxValue;
            int leftHits = leftFits ? CountMapNoteCrossings(strokes, leftGeometry) : int.MaxValue;
            right = rightHits <= leftHits;
            geometry = right ? rightGeometry : leftGeometry;
        }
        catch (Exception ex)
        {
            return Error($"Could not read the map drawing state: {ex.GetType().Name}: {ex.Message}");
        }

        var glyphs = MapPotionNoteGlyphs.Strokes(pct);
        int drawn = 0;
        try
        {
            foreach (var stroke in glyphs)
            {
                DrawMapNoteStroke(surface.Drawings, stroke.Select(p => geometry.Box.Position + p), DrawingMode.Drawing);
                drawn++;
            }
        }
        catch (Exception ex)
        {
            var error = Error($"Could not finish drawing the map potion note: {ex.Message}");
            error["stroke_count"] = drawn;
            return error;
        }

        return new Dictionary<string, object?>
        {
            ["status"] = "ok",
            ["col"] = coord.col,
            ["row"] = coord.row,
            ["pct"] = pct,
            ["side"] = right ? "right" : "left",
            ["stroke_count"] = drawn,
            ["box"] = MapNoteBoxJson(geometry.Box)
        };
    }

    private static Dictionary<string, object?> ExecuteEraseMapPotionNote(
        RunState run, Dictionary<string, JsonElement> data)
    {
        foreach (string key in data.Keys)
        {
            if (key is not ("action" or "col" or "row" or "pct" or "side"
                or "wait" or "wait_timeout_ms" or "include_state"))
                return Error($"Unsupported erase_map_potion_note parameter '{key}'");
        }
        string? parseFailure = ReadMapNoteTarget(data, out var coord, out int pct);
        if (parseFailure != null)
            return Error(parseFailure);
        if (!data.TryGetValue("side", out var sideValue) || sideValue.ValueKind != JsonValueKind.String
            || sideValue.GetString() is not ("right" or "left"))
            return Error("'side' must be \"right\" or \"left\"");
        bool right = sideValue.GetString() == "right";

        MapNoteSurface surface;
        MapNoteGeometry geometry;
        List<Vector2[]> redraw;
        int erased;
        try
        {
            string? failure = OpenMapNoteSurface(run, out var opened);
            if (failure != null)
                return Error(failure);
            surface = opened!;
            // Any live node of the current act, visited or not: the note is usually beside the node just entered.
            failure = ResolveMapNoteAnchor(surface, coord, out var center, out float halfWidth, out _);
            if (failure != null)
                return Error($"({coord.col},{coord.row}): {failure}");
            failure = ReadMapNoteWidths(surface.Drawings, out float drawWidth, out float eraseWidth);
            if (failure != null)
                return Error(failure);

            geometry = MapNoteLayout(center, halfWidth, MapPotionNoteGlyphs.Width(pct), right, drawWidth, eraseWidth);
            (erased, redraw) = ClassifyMapNoteStrokes(EnumerateMapNoteStrokes(surface.Drawings), geometry);
        }
        catch (Exception ex)
        {
            return Error($"Could not read the map drawing state: {ex.GetType().Name}: {ex.Message}");
        }

        try
        {
            DrawMapNoteStroke(surface.Drawings, MapNoteSweep(geometry), DrawingMode.Erasing);
        }
        catch (Exception ex)
        {
            var error = Error($"Could not finish erasing the map potion note: {ex.Message}");
            error["redrawn_stroke_count"] = 0;
            return error;
        }

        // The eraser only subtracts from strokes drawn before it, so redrawing the crossing strokes after the
        // eraser restores them, as a player tracing over them again would.
        int redrawn = 0;
        try
        {
            foreach (var stroke in redraw)
            {
                DrawMapNoteStroke(surface.Drawings, MapNoteRedrawPoints(stroke), DrawingMode.Drawing);
                redrawn++;
            }
        }
        catch (Exception ex)
        {
            var error = Error($"Could not finish redrawing the strokes crossing the erased note: {ex.Message}");
            error["redrawn_stroke_count"] = redrawn;
            return error;
        }

        return new Dictionary<string, object?>
        {
            ["status"] = "ok",
            ["erased_stroke_count"] = erased,
            ["redrawn_stroke_count"] = redrawn,
            ["box"] = MapNoteBoxJson(geometry.Box)
        };
    }

    private static string? ReadMapNoteTarget(Dictionary<string, JsonElement> data, out MapCoord coord, out int pct)
    {
        coord = default;
        pct = 0;
        int? col = data.TryGetValue("col", out var c) ? ReadMapNoteInteger(c) : null;
        int? row = data.TryGetValue("row", out var r) ? ReadMapNoteInteger(r) : null;
        if (!col.HasValue || !row.HasValue)
            return "'col' and 'row' must both be JSON integers in the Int32 range";
        int? value = data.TryGetValue("pct", out var p) ? ReadMapNoteInteger(p) : null;
        if (value is not (>= 0 and <= 100))
            return "'pct' must be a JSON integer from 0 to 100";
        coord = new MapCoord(col.Value, row.Value);
        pct = value.Value;
        return null;
    }

    private static int? ReadMapNoteInteger(JsonElement value)
        => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number) ? number : null;

    // The same screen checks as the other map drawing operations, plus the current run and act.
    private static string? OpenMapNoteSurface(RunState run, out MapNoteSurface? surface)
    {
        surface = null;
        var screen = NMapScreen.Instance;
        if (screen == null || !IsLiveNode(screen) || !screen.IsInsideTree())
            return "Map screen is not open";
        bool visible = IsNodeVisible(screen);
        if (!screen.IsOpen)
            return visible ? "Map screen is closing" : "Map screen is not open";
        if (!visible)
            return "Map screen is not visible";
        if (IsMapPotionScreenCovered())
            return "Map screen is covered by a capstone screen";
        if (IsMapPotionTraveling(screen))
            return "The map is already traveling to a node";
        if (!MatchesMapPotionScreen(screen, run))
            return "Map screen does not contain the current act map";

        var drawings = screen.Drawings;
        if (drawings == null || !IsLiveNode(drawings) || !drawings.IsInsideTree())
            return "Map drawings are not available";
        var drawingTransform = drawings.GetGlobalTransform();
        float determinant = drawingTransform.Determinant();
        if (!drawingTransform.IsFinite() || !float.IsFinite(determinant) || determinant == 0f)
            return "Map drawing transform cannot be inverted";
        if (drawings.IsLocalDrawing())
            return "A local drawing or eraser stroke is already in progress";

        surface = new MapNoteSurface(screen, drawings, drawingTransform.AffineInverse(), BuildMapPointIndex(screen, run.Map));
        return null;
    }

    private static bool MatchesMapPotionScreen(NMapScreen screen, RunState run)
        => ReferenceEquals(ReadDeclaredStateField<RunState>(screen, typeof(NMapScreen), "_runState"), run)
            && ReferenceEquals(ReadDeclaredStateField<ActMap>(screen, typeof(NMapScreen), "_map"), run.Map);

    // A capstone screen (deck view, pause menu) opens over the map while it stays open and processing;
    // NMapScreen.OnCapstoneChanged only hides its backstop under the same condition.
    private static bool IsMapPotionScreenCovered() => NCapstoneContainer.Instance?.InUse == true;

    private static bool IsMapPotionTraveling(NMapScreen screen)
        => screen.IsTraveling || RunManager.Instance.IsChangingRooms || IsMapTravelActionPending();

    // The node's center (NMapScreen.GetLineEndpoint: Position + PivotOffset) and half its displayed width,
    // both in drawing-local coordinates.
    private static string? ResolveMapNoteAnchor(MapNoteSurface surface, MapCoord coord,
        out Vector2 center, out float halfWidth, out NMapPoint node)
    {
        center = default;
        halfWidth = 0;
        node = null!;
        string? failure = ResolveMapPointCenter(surface.Index, coord, out var global);
        if (failure != null)
            return failure;
        node = surface.Index[coord]!;
        center = surface.ToDrawing * global;
        var nodeToDrawing = surface.ToDrawing * node.GetGlobalTransform();
        halfWidth = nodeToDrawing.X.Length() * node.Size.X * 0.5f;
        if (!center.IsFinite() || !float.IsFinite(halfWidth) || halfWidth < 0)
            return "drawing position is not finite";
        return null;
    }

    private static string? ReadMapNoteWidths(NMapDrawings drawings, out float drawWidth, out float eraseWidth)
    {
        drawWidth = eraseWidth = 0;
        try
        {
            (drawWidth, eraseWidth) = ReadMapNoteLineWidths(drawings);
        }
        catch (Exception)
        {
            return "Map drawing line width unavailable";
        }
        return float.IsFinite(drawWidth) && drawWidth > 0 && float.IsFinite(eraseWidth) && eraseWidth > 0
            ? null : "Map drawing line width unavailable";
    }

    // drawWidth and eraseWidth are full line widths in drawing-local units.
    private static MapNoteGeometry MapNoteLayout(Vector2 center, float halfWidth, float width, bool right,
        float drawWidth, float eraseWidth)
    {
        float gap = MapPotionNoteGlyphs.NodeGap;
        float x = right ? center.X + halfWidth + gap : center.X - halfWidth - gap - width;
        var box = new Rect2(x, center.Y - MapPotionNoteGlyphs.Middle, width, MapPotionNoteGlyphs.Height);
        float drawHalf = drawWidth * 0.5f;
        // The eraser's center line sweeps the box grown by the pen's half width and a margin; the eraser itself
        // reaches half its own width beyond that.
        var sweep = box.Grow(MapPotionNoteGlyphs.EraseMargin + drawHalf);
        var erase = sweep.Grow(eraseWidth * 0.5f);
        var match = box.Grow(drawHalf + MapPotionNoteGlyphs.StrokeMatchSlack);
        return new MapNoteGeometry(box, sweep, erase, match, drawHalf, eraseWidth);
    }

    private static bool FitsMapNote(Rect2 bounds, Rect2 box)
        => box.Position.IsFinite() && box.End.IsFinite() && bounds.Encloses(box);

    private static int CountMapNoteCrossings(List<MapNoteStroke> strokes, MapNoteGeometry geometry)
    {
        // Every pen stroke counts, erased or not: a line a player erased only in part is still visible here,
        // and avoiding an old erased note only moves the new one.
        var area = geometry.Erase.Grow(geometry.DrawHalfWidth);
        return strokes.Count(s => !s.IsEraser && CrossesMapNoteArea(s.Points, area));
    }

    // (a) strokes lying wholly in the box are the note's and are erased; (b) other strokes crossing the erased area
    // are redrawn after the eraser, once per distinct point sequence, in their original order; (c) the rest is untouched.
    // Only strokes no later eraser stroke reaches count: an earlier note or a line a player erased stays erased.
    private static (int Erased, List<Vector2[]> Redraw) ClassifyMapNoteStrokes(
        List<MapNoteStroke> strokes, MapNoteGeometry geometry)
    {
        int erased = 0;
        var redraw = new List<Vector2[]>();
        foreach (var points in LiveMapNoteStrokes(strokes, geometry))
        {
            if (points.All(p => geometry.Match.HasPoint(p) || OnMapNoteEdge(geometry.Match, p)))
                erased++;
            else if (!redraw.Any(r => r.AsSpan().SequenceEqual(points)))
                redraw.Add(points);
        }
        return (erased, redraw);
    }

    // Pen strokes crossing the erase area (which contains the box the note's strokes match), in child order, that no
    // later eraser stroke comes within the eraser's and the pen's half widths of.
    // NMapDrawings' eraser is a subtractive Line2D in the same SubViewport: it only takes from strokes drawn before it.
    // A stroke an eraser touched was erased (wholly or in part) by a player or an earlier erase_map_potion_note,
    // whose redrawn copies come after that eraser and stay live, so dropping the touched originals restores nothing
    // that was erased and redraws each visible line once.
    private static List<Vector2[]> LiveMapNoteStrokes(List<MapNoteStroke> strokes, MapNoteGeometry geometry)
    {
        float reach = geometry.EraseWidth * 0.5f + geometry.DrawHalfWidth;
        var area = geometry.Erase.Grow(geometry.DrawHalfWidth);
        var live = new List<Vector2[]>();
        for (int i = 0; i < strokes.Count; i++)
        {
            var stroke = strokes[i];
            // Narrow to the area first: only these strokes are counted or redrawn.
            if (stroke.IsEraser || stroke.Points.Length == 0 || !CrossesMapNoteArea(stroke.Points, area))
                continue;
            bool erased = false;
            for (int j = i + 1; j < strokes.Count && !erased; j++)
                erased = strokes[j].IsEraser && strokes[j].Points.Length > 0
                    && PolylinesWithin(stroke.Points, strokes[j].Points, reach);
            if (!erased)
                live.Add(stroke.Points);
        }
        return live;
    }

    private static bool PolylinesWithin(Vector2[] a, Vector2[] b, float distance)
    {
        var boundsA = PointBounds(a).Grow(distance);
        if (!boundsA.Intersects(PointBounds(b), includeBorders: true))
            return false;
        for (int i = 0; i < Math.Max(1, a.Length - 1); i++)
        {
            var a0 = a[i];
            var a1 = a[Math.Min(i + 1, a.Length - 1)];
            for (int j = 0; j < Math.Max(1, b.Length - 1); j++)
            {
                if (SegmentDistance(a0, a1, b[j], b[Math.Min(j + 1, b.Length - 1)]) <= distance)
                    return true;
            }
        }
        return false;
    }

    private static Rect2 PointBounds(Vector2[] points)
    {
        var rect = new Rect2(points[0], Vector2.Zero);
        foreach (var p in points)
            rect = rect.Expand(p);
        return rect;
    }

    private static float SegmentDistance(Vector2 a0, Vector2 a1, Vector2 b0, Vector2 b1)
    {
        if (SegmentsIntersect(a0, a1, b0, b1))
            return 0;
        return Math.Min(Math.Min(PointSegmentDistance(a0, b0, b1), PointSegmentDistance(a1, b0, b1)),
            Math.Min(PointSegmentDistance(b0, a0, a1), PointSegmentDistance(b1, a0, a1)));
    }

    private static float PointSegmentDistance(Vector2 p, Vector2 a, Vector2 b)
    {
        var d = b - a;
        float length = d.LengthSquared();
        float t = length == 0 ? 0 : Math.Clamp((p - a).Dot(d) / length, 0f, 1f);
        return p.DistanceTo(a + d * t);
    }

    private static bool SegmentsIntersect(Vector2 a0, Vector2 a1, Vector2 b0, Vector2 b1)
    {
        float d1 = (a1 - a0).Cross(b0 - a0), d2 = (a1 - a0).Cross(b1 - a0);
        float d3 = (b1 - b0).Cross(a0 - b0), d4 = (b1 - b0).Cross(a1 - b0);
        return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
    }

    // Rect2.HasPoint excludes the right and bottom edges.
    private static bool OnMapNoteEdge(Rect2 rect, Vector2 p)
        => p.X >= rect.Position.X && p.X <= rect.End.X && p.Y >= rect.Position.Y && p.Y <= rect.End.Y;

    private static bool CrossesMapNoteArea(Vector2[] points, Rect2 area)
    {
        if (points.Length == 1)
            return OnMapNoteEdge(area, points[0]);
        for (int i = 1; i < points.Length; i++)
        {
            if (SegmentCrossesRect(points[i - 1], points[i], area))
                return true;
        }
        return false;
    }

    // Liang–Barsky clipping of the segment against the closed rectangle.
    private static bool SegmentCrossesRect(Vector2 a, Vector2 b, Rect2 rect)
    {
        float t0 = 0, t1 = 1;
        var d = b - a;
        bool Clip(float p, float q)
        {
            if (p == 0)
                return q >= 0;
            float t = q / p;
            if (p < 0)
            {
                if (t > t1) return false;
                if (t > t0) t0 = t;
            }
            else
            {
                if (t < t0) return false;
                if (t < t1) t1 = t;
            }
            return true;
        }
        return Clip(-d.X, a.X - rect.Position.X) && Clip(d.X, rect.End.X - a.X)
            && Clip(-d.Y, a.Y - rect.Position.Y) && Clip(d.Y, rect.End.Y - a.Y);
    }

    // One eraser stroke zigzagging across the sweep rectangle, top to bottom, with overlapping rows.
    private static List<Vector2> MapNoteSweep(MapNoteGeometry geometry)
    {
        var sweep = geometry.Sweep;
        float step = geometry.EraseWidth * MapPotionNoteGlyphs.EraseRowSpacing;
        var points = new List<Vector2> { sweep.Position, new(sweep.End.X, sweep.Position.Y) };
        bool atRight = true;
        float y = sweep.Position.Y;
        while (y < sweep.End.Y)
        {
            y = Math.Min(y + step, sweep.End.Y);
            float x = atRight ? sweep.End.X : sweep.Position.X;
            points.Add(new Vector2(x, y));
            atRight = !atRight;
            points.Add(new Vector2(atRight ? sweep.End.X : sweep.Position.X, y));
        }
        return points;
    }

    // NMapDrawings.BeginLine adds a second point half a viewport pixel (one drawing pixel) below the first.
    // Skip it when it is exactly that point, so a redrawn stroke has the same points as the original.
    private static IEnumerable<Vector2> MapNoteRedrawPoints(Vector2[] stroke)
    {
        for (int i = 0; i < stroke.Length; i++)
        {
            if (i == 1 && stroke[1] == stroke[0] + new Vector2(0, 1))
                continue;
            yield return stroke[i];
        }
    }

    private static void DrawMapNoteStroke(NMapDrawings drawings, IEnumerable<Vector2> points, DrawingMode mode)
    {
        bool started = false;
        try
        {
            foreach (var point in points)
            {
                if (!started)
                {
                    drawings.BeginLineLocal(point, mode);
                    started = true;
                }
                else
                {
                    drawings.UpdateCurrentLinePositionLocal(point);
                }
            }
        }
        finally
        {
            // BeginLineLocal can throw after BeginLine sets the current line.
            if (started || drawings.IsLocalDrawing())
                drawings.StopLineLocal();
        }
    }

    private static Dictionary<string, object?> MapNoteBoxJson(Rect2 box) => new()
    {
        ["x"] = (double)box.Position.X,
        ["y"] = (double)box.Position.Y,
        ["w"] = (double)box.Size.X,
        ["h"] = (double)box.Size.Y
    };
}
