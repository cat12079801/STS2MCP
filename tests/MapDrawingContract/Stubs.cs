using Godot;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;

namespace MapDrawingContract
{
    internal abstract class TestCanvasItem
    {
        public TestCanvasItem? Parent { get; set; }
        public Transform2D Transform { get; set; } = Transform2D.Identity;
        public bool Live { get; set; } = true;
        public bool InTree { get; set; } = true;
        public bool Visible { get; set; } = true;

        public bool IsInsideTree() => InTree && (Parent?.IsInsideTree() ?? true);
        public Transform2D GetGlobalTransform() => (Parent?.GetGlobalTransform() ?? Transform2D.Identity) * Transform;
    }

    internal sealed class TestContainer : TestCanvasItem;

    internal readonly record struct DrawCall(string Method, Vector2? Position = null, DrawingMode? Mode = null);
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.Map
{
    using MapDrawingContract;
    using MegaCrit.Sts2.Core.Runs;

    internal enum DrawingMode { Drawing, Erasing }

    internal sealed class NMapScreen : TestCanvasItem
    {
        private RunState _runState;
        private ActMap _map;

        public NMapScreen(RunState run)
        {
            _runState = run;
            _map = run.Map;
        }

        public static NMapScreen? Instance { get; set; }
        public event Action? TreeExiting;
        public bool IsOpen { get; set; } = true;
        public bool IsTraveling { get; set; }
        public bool IsTravelEnabled { get; set; } = true;
        public NMapDrawings? Drawings { get; set; }
        public List<NMapPoint> Points { get; } = new();
        public int PointSearches { get; set; }

        public void SetMap(ActMap map) => _map = map;

        public void ExitTree()
        {
            TreeExiting?.Invoke();
            InTree = false;
        }
    }

    internal sealed class NMapPoint : TestCanvasItem
    {
        public MapPoint Point { get; set; } = null!;
        public Vector2 PivotOffset { get; init; }
        public Vector2 Size { get; init; } = new(10, 14);
    }

    internal sealed class NMapDrawings : TestCanvasItem
    {
        private List<Vector2>? currentLine;
        public List<DrawCall> Calls { get; } = new();
        // Strokes in drawing-local coordinates, in child order (the game keeps them halved in its SubViewport).
        public List<List<Vector2>> Lines { get; } = new();
        public HashSet<List<Vector2>> EraserLines { get; } = new(ReferenceEqualityComparer.Instance);
        public DrawingMode? ManualStroke { get; set; }
        public bool FailBeginAfterAddingLine { get; set; }
        public bool FailUpdate { get; set; }
        public bool FailStop { get; set; }
        public int? FailBeginNumber { get; set; }
        public int BeginCount { get; private set; }
        // NMapDrawings.BeginLine adds a second point half a viewport pixel (one drawing pixel) below the first.
        public bool EmulateBeginJitter { get; set; }
        public Vector2 Size { get; set; } = new(1000, 1000);
        // Full widths in drawing-local units (twice the scenes' Line2D.Width).
        public float DrawWidth { get; set; } = 4;
        public float EraseWidth { get; set; } = 20;
        public bool FailWidths { get; set; }

        public bool IsLocalDrawing() => ManualStroke.HasValue || currentLine != null;

        public void BeginLineLocal(Vector2 position, DrawingMode? mode)
        {
            Calls.Add(new("Begin", position, mode));
            BeginCount++;
            if (FailBeginNumber == BeginCount)
                throw new InvalidOperationException("begin failed");
            currentLine = new() { position };
            if (EmulateBeginJitter)
                currentLine.Add(position + new Vector2(0, 1));
            Lines.Add(currentLine);
            if (mode == DrawingMode.Erasing)
                EraserLines.Add(currentLine);
            if (FailBeginAfterAddingLine)
                throw new InvalidOperationException("begin failed after adding the line");
        }

        public void UpdateCurrentLinePositionLocal(Vector2 position)
        {
            Calls.Add(new("Update", position));
            if (FailUpdate)
                throw new InvalidOperationException("update failed");
            currentLine!.Add(position);
        }

        public void StopLineLocal()
        {
            Calls.Add(new("Stop"));
            currentLine = null;
            ManualStroke = null;
            if (FailStop)
                throw new InvalidOperationException("stop failed");
        }
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.Capstones
{
    // NCapstoneContainer.Instance is NRun.Instance?.GlobalUi.CapstoneContainer; InUse is CurrentCapstoneScreen != null.
    internal sealed class NCapstoneContainer
    {
        public static NCapstoneContainer? Instance { get; set; }
        public bool InUse { get; set; }
    }
}

namespace STS2_MCP
{
    using MapDrawingContract;

    public static partial class McpMod
    {
        private static bool travelPending;
        private static bool IsMapTravelActionPending() => travelPending;
        internal static bool IsLiveNode(TestCanvasItem? node) => node?.Live == true;
        internal static bool IsNodeVisible(TestCanvasItem node) => node.Visible && node.IsInsideTree();

        internal static IEnumerable<T> FindAll<T>(NMapScreen screen) where T : TestCanvasItem
        {
            screen.PointSearches++;
            return screen.Points.OfType<T>();
        }

        private static Dictionary<string, object?> Error(string message)
            => new() { ["status"] = "error", ["error"] = message };

        // McpMod.MapPotionNoteScene.cs reads the game's scenes, which this executable cannot instantiate.
        private static List<MapNoteStroke> EnumerateMapNoteStrokes(NMapDrawings drawings)
            => drawings.Lines.Select(l => new MapNoteStroke(l.ToArray(), drawings.EraserLines.Contains(l))).ToList();

        private static (float Draw, float Erase) ReadMapNoteLineWidths(NMapDrawings drawings)
            => drawings.FailWidths ? throw new InvalidOperationException("scene unavailable")
                : (drawings.DrawWidth, drawings.EraseWidth);
    }
}
