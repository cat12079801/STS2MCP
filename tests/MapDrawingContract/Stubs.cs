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

namespace MegaCrit.Sts2.Core.Map
{
    internal readonly record struct MapCoord(int col, int row);
    internal sealed record MapPoint(MapCoord coord);

    internal sealed class ActMap
    {
        public Dictionary<MapCoord, MapPoint> Points { get; } = new();
        public MapPoint? GetPoint(MapCoord coord) => Points.GetValueOrDefault(coord);
    }
}

namespace MegaCrit.Sts2.Core.Runs
{
    internal sealed class RunState
    {
        public ActMap Map { get; } = new();
    }
}

namespace MegaCrit.Sts2.Core.Nodes.Screens.Map
{
    using MapDrawingContract;

    internal enum DrawingMode { Drawing, Erasing }

    internal sealed class NMapScreen : TestCanvasItem
    {
        public static NMapScreen? Instance { get; set; }
        public bool IsOpen { get; set; } = true;
        public bool IsTraveling { get; set; }
        public bool IsTravelEnabled { get; set; } = true;
        public NMapDrawings? Drawings { get; set; }
        public List<NMapPoint> Points { get; } = new();
        public int PointSearches { get; set; }
    }

    internal sealed class NMapPoint : TestCanvasItem
    {
        public MapPoint? Point { get; set; }
        public Vector2 PivotOffset { get; init; }
    }

    internal sealed class NMapDrawings : TestCanvasItem
    {
        private List<Vector2>? currentLine;
        public List<DrawCall> Calls { get; } = new();
        public List<List<Vector2>> Lines { get; } = new();
        public DrawingMode? ManualStroke { get; set; }
        public bool FailBeginAfterAddingLine { get; set; }
        public bool FailUpdate { get; set; }
        public bool FailStop { get; set; }

        public bool IsLocalDrawing() => ManualStroke.HasValue || currentLine != null;

        public void BeginLineLocal(Vector2 position, DrawingMode? mode)
        {
            Calls.Add(new("Begin", position, mode));
            currentLine = new() { position };
            Lines.Add(currentLine);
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
    }
}
