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
        public bool FailLabelLayout { get; set; }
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

        private static readonly List<MapPotionLabelOverlay> _testLabelOverlays = new();
        private static bool _failNextLabelActivation;

        // The game's native Label cannot be instantiated by the standalone .NET executable.
        private sealed class MapPotionLabelOverlay(NMapScreen screen, string inputId) : IDisposable
        {
            private readonly List<NMapPoint> _points = new();

            public NMapScreen Screen { get; } = screen;
            public string InputId { get; } = inputId;
            public List<string> Text { get; } = new();
            public bool Visible { get; private set; }
            public bool Disposed { get; private set; }

            public static MapPotionLabelOverlay Prepare(NMapScreen screen, string inputId,
                List<(MapPotionLabelSpec Spec, NMapPoint Point)> specs)
            {
                var overlay = new MapPotionLabelOverlay(screen, inputId);
                _testLabelOverlays.Add(overlay);
                foreach (var (spec, point) in specs)
                {
                    if (point.FailLabelLayout)
                    {
                        overlay.Dispose();
                        throw new InvalidOperationException("simulated layout failure");
                    }
                    overlay._points.Add(point);
                    overlay.Text.Add(spec.Text);
                }
                return overlay;
            }

            public bool TryLayout(NMapScreen screen) => !Disposed && _points.All(p => p.Live && p.IsInsideTree());

            public void SetVisible(bool visible)
            {
                Visible = visible;
                if (_testLabelOverlays.Count(s => s.Screen == Screen && s.Visible) > 1)
                    throw new InvalidOperationException("multiple overlays visible during replacement");
                if (visible && _failNextLabelActivation)
                {
                    _failNextLabelActivation = false;
                    throw new InvalidOperationException("simulated activation failure");
                }
            }

            public void Dispose()
            {
                Visible = false;
                Disposed = true;
            }
        }
    }
}
