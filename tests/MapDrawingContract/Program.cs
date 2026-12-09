using System.Text.Json;
using Godot;
using MapDrawingContract;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;

STS2_MCP.McpMod.RunMapDrawingContract();

namespace STS2_MCP
{
    public static partial class McpMod
    {
        private const string FirstTwo = """{"col":3,"row":0},{"col":0,"row":1}""";
        private const string FirstRoute = """{"action":"draw_map_route","points":[{"col":3,"row":0},{"col":0,"row":1},{"col":3,"row":16}]}""";
        private static int checks;

        public static void RunMapDrawingContract()
        {
            CheckRoutes();
            CheckInvalidInput();
            CheckUnavailableMap();
            CheckGameExceptions();
            CheckDispatch();
            CheckMapPotionNotes();
            Console.WriteLine($"Map drawing contract passed ({checks} checks)");
        }

        private static void CheckRoutes()
        {
            var fixture = new MapFixture();
            var handDrawn = new List<Vector2> { new(4, 8), new(6, 10) };
            fixture.Drawings.Lines.Add(handDrawn);

            var pointIndex = BuildMapPointIndex(fixture.Screen, fixture.Run.Map);
            Check(ResolveMapPointCenter(pointIndex, fixture.Start.Point!.coord, out var center) == null
                && center == new Vector2(125, 77), "global center follows the game's Position + PivotOffset");
            fixture.Screen.PointSearches = 0;

            var first = fixture.Draw(FirstRoute);
            Check(Equals(first["status"], "ok") && Equals(first["point_count"], 3), "first route counts all three input points");
            Check(fixture.Drawings.Calls.SequenceEqual(new DrawCall[]
            {
                new("Begin", new Vector2(50, 30), DrawingMode.Drawing),
                new("Update", new Vector2(65, 40)),
                new("Update", new Vector2(90, 55)),
                new("Stop")
            }), "standard calls use drawing-local points in order, including scaled and off-screen points");
            Check(fixture.Screen.PointSearches == 1, "only one screen traversal per request");
            var firstLine = fixture.Drawings.Lines[1];

            fixture.Scroll.Transform = Translation(180, -650);
            fixture.Screen.IsTravelEnabled = false;
            var second = fixture.Draw("""
                {"action":"draw_map_route","points":[{"col":3,"row":16},{"col":3,"row":0}],
                 "wait":true,"wait_timeout_ms":1000,"include_state":false}
                """);
            Check(Equals(second["status"], "ok") && Equals(second["point_count"], 2),
                "the second route draws on a map opened for reading and accepts the shared wait parameters");
            Check(fixture.Drawings.Calls.Skip(4).SequenceEqual(new DrawCall[]
            {
                new("Begin", new Vector2(90, 55), DrawingMode.Drawing),
                new("Update", new Vector2(50, 30)),
                new("Stop")
            }), "scrolling the common parent leaves drawing-local coordinates unchanged");
            Check(fixture.Screen.PointSearches == 2, "a second request builds its own index");
            Check(fixture.Drawings.Lines.Count == 3
                && ReferenceEquals(fixture.Drawings.Lines[0], handDrawn)
                && handDrawn.SequenceEqual(new Vector2[] { new(4, 8), new(6, 10) })
                && ReferenceEquals(fixture.Drawings.Lines[1], firstLine)
                && firstLine.SequenceEqual(new Vector2[] { new(50, 30), new(65, 40), new(90, 55) }),
                "two begins and two stops append two lines and preserve the manual and first strokes");

            var revisited = fixture.Draw($$"""{"points":[{{FirstTwo}},{"col":3,"row":0}]}""");
            Check(Equals(revisited["point_count"], 3)
                && fixture.Drawings.Calls[^2] == new DrawCall("Update", new Vector2(50, 30)),
                "input order includes revisits");
        }

        private static void CheckInvalidInput()
        {
            var fixture = new MapFixture();
            foreach (string request in new[]
            {
                "{}", """{"points":null}""", """{"points":"[]"}""", """{"points":{}}""",
                """{"points":[]}""", """{"points":[{"col":3,"row":0}]}"""
            })
                Reject(fixture, request, "at least two");

            foreach (string point in new[]
            {
                """{"row":0}""", """{"col":null,"row":0}""", """{"col":"3","row":0}""",
                """{"col":3.0,"row":0}""", """{"col":3e0,"row":0}""", """{"col":true,"row":0}""",
                """{"col":2147483648,"row":0}""", """{"col":-2147483649,"row":0}"""
            })
                Reject(fixture, WithLastPoint(point), "points[2] (?,0)", "JSON integers");
            Reject(fixture, WithLastPoint("""{"col":3}"""), "points[2] (3,?)", "JSON integers");
            Reject(fixture, WithLastPoint("null"), "points[2]", "object");
            Reject(fixture, WithLastPoint("""{"col":-1,"row":200}"""), "points[2] (-1,200)", "current act");
            foreach (string option in new[] { """ "color":null """, """ "mode":"erasing" """, """ "erase":true """ })
                Reject(fixture, $$"""{"points":[{{FirstTwo}}],{{option}}}""", "Unsupported", "colors and drawing modes");

            const string boss = """{"col":3,"row":16}""";
            var wrongAct = new MapFixture();
            wrongAct.Boss.Point = new MapPoint(wrongAct.Boss.Point!.coord);
            Reject(wrongAct, FirstRoute, "points[2] (3,16)", "current act");
            var missing = new MapFixture();
            missing.Boss.Live = false;
            Reject(missing, FirstRoute, "points[2] (3,16)", "no live map node");
            var duplicate = new MapFixture();
            duplicate.Screen.Points.Add(new NMapPoint { Point = duplicate.Boss.Point });
            Reject(duplicate, FirstRoute, "points[2] (3,16)", "multiple live map nodes");
            var nonfinite = new MapFixture();
            nonfinite.Boss.Transform = Translation(float.NaN, 0);
            Reject(nonfinite, WithLastPoint(boss), "points[2] (3,16)", "center is not finite");
            var overflow = new MapFixture();
            overflow.Drawings.Transform = new Transform2D(new Vector2(0.5f, 0), new Vector2(0, 1), Vector2.Zero);
            overflow.Boss.Transform = Translation(float.MaxValue, 0);
            Reject(overflow, FirstRoute, "points[2] (3,16)", "drawing position is not finite");
        }

        private static void CheckUnavailableMap()
        {
            RejectScreen(f => NMapScreen.Instance = null, "not open");
            RejectScreen(f => f.Screen.Live = false, "not open");
            RejectScreen(f => f.Screen.InTree = false, "not open");
            RejectScreen(f => { f.Screen.IsOpen = false; f.Screen.Visible = false; }, "not open");
            RejectScreen(f => f.Screen.IsOpen = false, "closing");
            RejectScreen(f => f.Screen.Visible = false, "not visible");
            RejectScreen(f => f.Screen.IsTraveling = true, "traveling");
            RejectScreen(f => travelPending = true, "traveling");
            RejectScreen(f => f.Drawings.Live = false, "drawings are not available");
            RejectScreen(f => f.Drawings.InTree = false, "drawings are not available");
            RejectScreen(f => f.Drawings.Transform = default, "cannot be inverted");
            RejectScreen(f => f.Drawings.Transform = Translation(0, float.PositiveInfinity), "cannot be inverted");

            foreach (var mode in new[] { DrawingMode.Drawing, DrawingMode.Erasing })
            {
                var fixture = new MapFixture();
                fixture.Drawings.ManualStroke = mode;
                Reject(fixture, FirstRoute, "stroke is already in progress");
                Check(fixture.Drawings.ManualStroke == mode, "the active manual stroke remains in progress");
            }
        }

        private static void CheckGameExceptions()
        {
            foreach (var (setup, message, calls) in
                new (Action<NMapDrawings>, string, string[])[]
                {
                    (d => d.FailBeginAfterAddingLine = true, "begin failed", new[] { "Begin", "Stop" }),
                    (d => d.FailUpdate = true, "update failed", new[] { "Begin", "Update", "Stop" }),
                    (d => d.FailStop = true, "stop failed", new[] { "Begin", "Update", "Update", "Stop" })
                })
            {
                var fixture = new MapFixture();
                setup(fixture.Drawings);
                CheckError(fixture.Draw(FirstRoute), message);
                Check(fixture.Drawings.Calls.Select(c => c.Method).SequenceEqual(calls)
                    && !fixture.Drawings.IsLocalDrawing() && fixture.Drawings.Lines.Count == 1,
                    $"standard stroke ends once and its added line remains after {message}");
            }
        }

        private static void CheckDispatch()
        {
            string sources = Path.Combine(AppContext.BaseDirectory, "Sources");
            string actions = File.ReadAllText(Path.Combine(sources, "McpMod.Actions.cs"));
            string multiplayer = File.ReadAllText(Path.Combine(sources, "McpMod.MultiplayerActions.cs"));
            Check(actions.Contains(""" "draw_map_route" => ExecuteDrawMapRoute(runState, data),"""),
                "singleplayer dispatch passes the current run");
            Check(!multiplayer.Contains("draw_map_route") && !multiplayer.Contains("ExecuteDrawMapRoute"),
                "multiplayer does not dispatch map drawing");
        }

        private static string WithLastPoint(string last) => $$"""{"points":[{{FirstTwo}},{{last}}]}""";

        private static void RejectScreen(Action<MapFixture> setup, string message)
        {
            var fixture = new MapFixture();
            setup(fixture);
            Reject(fixture, FirstRoute, message);
        }

        private static void Reject(MapFixture fixture, string request, params string[] fragments)
        {
            CheckError(fixture.Draw(request), fragments);
            Check(fixture.Drawings.Calls.Count == 0 && fixture.Drawings.Lines.Count == 0,
                $"no begin, update or stop for {request}");
        }

        private static void CheckError(Dictionary<string, object?> result, params string[] fragments)
        {
            Check(Equals(result["status"], "error") && result["error"] is string error
                && fragments.All(fragment => error.Contains(fragment, StringComparison.Ordinal)),
                $"expected an error containing {string.Join(", ", fragments)}, got {JsonSerializer.Serialize(result)}");
        }

        private static void Check(bool condition, string message)
        {
            checks++;
            if (!condition) throw new Exception(message);
        }

        private static Transform2D Translation(float x, float y) => new(0, new Vector2(x, y));

        private sealed class MapFixture
        {
            public RunState Run { get; }
            public NMapScreen Screen { get; }
            public TestContainer Scroll { get; }
            public NMapDrawings Drawings { get; }
            public NMapPoint Start { get; }
            public NMapPoint Monster { get; }
            public NMapPoint Boss { get; }

            public MapFixture()
            {
                (Run, _) = CreateMapPotionRun();
                Screen = new NMapScreen(Run);
                NMapScreen.Instance = Screen;
                travelPending = false;
                MegaCrit.Sts2.Core.Nodes.Screens.Capstones.NCapstoneContainer.Instance = null;
                Scroll = new TestContainer { Parent = Screen };
                Drawings = new NMapDrawings
                {
                    Parent = Scroll,
                    Transform = new Transform2D(new Vector2(2, 0), new Vector2(0, 2), new Vector2(25, 17))
                };
                Screen.Drawings = Drawings;
                var points = new TestContainer { Parent = Scroll, Transform = Translation(100, 30) };
                Start = AddPoint(points, new(new(3, 0)) { PointType = MapPointType.Ancient }, new(20, 40));
                Monster = AddPoint(points, new(new(0, 1)) { PointType = MapPointType.Monster }, new(50, 60));
                Boss = AddPoint(points, new(new(3, 16)) { PointType = MapPointType.Boss }, new(100, 90), 0.75f);
                Run.Map.StartingMapPoint = Start.Point;
                Run.Map.Points.Add(Monster.Point.coord, Monster.Point);
                Run.Map.BossMapPoint = Boss.Point;
                Boss.Visible = false;
            }

            public Dictionary<string, object?> Draw(string json)
                => ExecuteDrawMapRoute(Run, JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!);

            private NMapPoint AddPoint(TestCanvasItem parent, MapPoint point, Vector2 position, float scale = 1)
            {
                var pivot = new Vector2(5, 7);
                // Control's local transform scales around PivotOffset rather than its top-left corner.
                var node = new NMapPoint
                {
                    Point = point, Parent = parent, PivotOffset = pivot,
                    Transform = new Transform2D(
                        new Vector2(scale, 0), new Vector2(0, scale), position + pivot - scale * pivot)
                };
                Screen.Points.Add(node);
                return node;
            }
        }
    }
}
