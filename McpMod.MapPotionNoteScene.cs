using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;

namespace STS2_MCP;

// Reads the game's map drawing scene for the potion note: the pen and eraser line widths and the existing strokes.
// Kept apart from McpMod.MapPotionNote.cs because the contract test cannot instantiate native Godot scenes.
public static partial class McpMod
{
    // NMapDrawings._Ready instantiates _lineEraseScene the same way to read the eraser material.
    // Line2D.Width is in the half-resolution SubViewport's units, so it doubles in drawing-local units.
    private static (float Draw, float Erase) ReadMapNoteLineWidths(NMapDrawings drawings)
    {
        float Read(string field)
        {
            var scene = ReadDeclaredStateField<PackedScene>(drawings, typeof(NMapDrawings), field);
            var line = scene.Instantiate<Line2D>(PackedScene.GenEditState.Disabled)
                ?? throw new InvalidOperationException($"NMapDrawings.{field} is not a Line2D scene");
            try
            {
                return line.Width * 2f;
            }
            finally
            {
                line.QueueFree();
            }
        }

        return (Read("_lineDrawScene"), Read("_lineEraseScene"));
    }

    // NMapDrawings.GetDrawingStateForPlayer adds one map_drawing Control per player with a "DrawViewport" SubViewport;
    // BeginLine adds each stroke there as a Line2D with its points halved. GetSerializableMapDrawings marks eraser
    // strokes by Material == _eraserMaterial. Singleplayer has only the local player's drawing.
    private static List<MapNoteStroke> EnumerateMapNoteStrokes(NMapDrawings drawings)
    {
        var eraser = ReadDeclaredStateField<Material>(drawings, typeof(NMapDrawings), "_eraserMaterial");
        var strokes = new List<MapNoteStroke>();
        foreach (var child in drawings.GetChildren())
        {
            if (child is not Control control || !IsLiveNode(control))
                continue;
            var viewport = control.GetNodeOrNull<SubViewport>("DrawViewport");
            if (viewport == null || !IsLiveNode(viewport))
                continue;
            foreach (var item in viewport.GetChildren())
            {
                // ClearAllLinesForPlayer queues strokes for deletion; they stay children until the frame ends.
                if (item is not Line2D line || !IsLiveNode(line))
                    continue;
                var source = line.Points;
                var points = new Vector2[source.Length];
                for (int i = 0; i < source.Length; i++)
                    points[i] = (line.Position + source[i]) * 2f;
                strokes.Add(new MapNoteStroke(points, line.Material == eraser));
            }
        }
        return strokes;
    }
}
