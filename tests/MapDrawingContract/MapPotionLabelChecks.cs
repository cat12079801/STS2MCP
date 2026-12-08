using System.Text.Json;
using Godot;
using System.Text.RegularExpressions;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private const string MonsterLabel = """{"col":0,"row":1,"min_pct":40,"max_pct":40}""";
    private const string BossLabel = """{"col":3,"row":16,"min_pct":30,"max_pct":50}""";

    private static void CheckMapPotionLabels()
    {
        CheckLabelReplacement();
        CheckLabelGuards();
        CheckLabelLifecycle();
        CheckLabelGeometry();
        CheckLabelWiring();
    }

    private static void CheckLabelReplacement()
    {
        var f = new MapFixture();
        var manualLine = new List<Vector2> { new(7, 10), new(19, 18) };
        f.Drawings.Lines.Add(manualLine);
        f.Drawings.ManualStroke = DrawingMode.Erasing;
        f.Screen.IsTravelEnabled = false;
        string input = Input(f);
        string route = $"{MonsterLabel},{BossLabel}";
        CheckLabelCount(Set(f, input, route), 2);
        CheckVisibleSet(f, "40%", "30–50%");
        var original = Current(f);

        CheckError(Set(f, input, $"{MonsterLabel},{{\"col\":4,\"row\":9,\"min_pct\":50,\"max_pct\":60}}"), "labels[1]", "no live");
        Check(ReferenceEquals(Current(f), original) && !original!.Disposed, "invalid second point leaves the current set intact");
        f.Boss.FailLabelLayout = true;
        CheckError(Set(f, input, route), "Could not set");
        Check(ReferenceEquals(Current(f), original), "failure preparing the second label leaves the old set current");
        CheckVisibleSet(f, "40%", "30–50%");
        f.Boss.FailLabelLayout = false;

        _failNextLabelActivation = true;
        CheckError(Set(f, input, BossLabel), "Could not set");
        Check(ReferenceEquals(Current(f), original) && !original!.Disposed, "failed activation restores the previous set");
        CheckVisibleSet(f, "40%", "30–50%");

        CheckLabelCount(Set(f, input, route), 2);
        CheckVisibleSet(f, "40%", "30–50%");
        Check(original!.Disposed, "a successful replay replaces one set with one equivalent set");

        f.Run.Players[0].PlayerOdds!.PotionReward!.CurrentValue = 0.5f;
        string newInput = Input(f);
        CheckLabelCount(Set(f, newInput, BossLabel), 1);
        var newer = Current(f);
        CheckError(Set(f, input, route), "input changed");
        CheckError(Set(f, input, ""), "input changed");
        Check(ReferenceEquals(Current(f), newer), "stale replacement and stale clear preserve the newer set");
        CheckVisibleSet(f, "30–50%");
        CheckLabelCount(Set(f, newInput, ""), 0);
        CheckLabelCount(Set(f, newInput, ""), 0);
        Check(Current(f) == null && newer!.Disposed, "empty input clears numbers and legend idempotently");
        Check(f.Drawings.Calls.Count == 0 && f.Drawings.Lines.Single() == manualLine
            && f.Drawings.ManualStroke == DrawingMode.Erasing, "labels do not use standard lines or the eraser");
    }

    private static void CheckLabelGuards()
    {
        var f = new MapFixture();
        string input = Input(f);
        CheckError(ExecuteLabelRequest(f, """{"expected_input":false,"labels":[]}"""), "expected_input");
        CheckError(ExecuteLabelRequest(f, """{"expected_input":"abc","labels":{}}"""), "'labels'");
        CheckError(ExecuteLabelRequest(f, """{"expected_input":"abc","labels":[],"mode":"erase"}"""), "Unsupported");

        foreach (string item in new[]
        {
            "null", "[]", """{"col":0,"row":1,"min_pct":"40","max_pct":40}""",
            """{"col":2147483648,"row":1,"min_pct":40,"max_pct":40}""",
            """{"col":0,"row":1.0,"min_pct":40,"max_pct":40}""",
            """{"col":0,"row":1,"min_pct":40e0,"max_pct":40}""",
            """{"col":0,"row":1,"min_pct":40}"""
        })
            CheckError(Set(f, input, item), "labels[0]", "integer");
        foreach (var (min, max) in new[] { (-1, 0), (90, 101), (50, 40) })
            CheckError(Set(f, input, $$"""{"col":0,"row":1,"min_pct":{{min}},"max_pct":{{max}}}"""), "percentages");
        CheckError(Set(f, input, $"{MonsterLabel},{MonsterLabel}"), "duplicate");
        CheckError(Set(f, input, """{"col":3,"row":0,"min_pct":40,"max_pct":40}"""), "known combat");

        f.Run.VisitedMapCoords.Add(f.Monster.Point.coord);
        CheckError(Set(f, Input(f), MonsterLabel), "visited");
        f.Run.VisitedMapCoords.Clear();
        f.Monster.Point.PointType = MapPointType.Unknown;
        CheckError(Set(f, Input(f), MonsterLabel), "known combat");
        f.Monster.Point.PointType = MapPointType.Elite;
        CheckLabelCount(Set(f, Input(f), MonsterLabel), 1);
        f.Monster.Point.PointType = MapPointType.Monster;
        f.Screen.Points.Add(new NMapPoint { Point = f.Monster.Point });
        CheckError(Set(f, input, MonsterLabel), "multiple live");
        f.Screen.Points.RemoveAt(f.Screen.Points.Count - 1);
        var originalTransform = f.Monster.Transform;
        f.Monster.Transform = Translation(0, float.NaN);
        CheckError(Set(f, input, MonsterLabel), "center is not finite");
        f.Monster.Transform = originalTransform;

        var extraBoss = new MapPoint(new(3, 17)) { PointType = MapPointType.Boss };
        f.Run.Map.SecondBossMapPoint = extraBoss;
        f.Screen.Points.Add(new NMapPoint { Point = extraBoss, Parent = f.Scroll });
        const string secondBoss = """{"col":3,"row":17,"min_pct":0,"max_pct":100}""";
        CheckLabelCount(Set(f, Input(f), secondBoss), 1);
        f.Run.CurrentActIndex = f.Run.Acts.Count - 1;
        CheckError(Set(f, Input(f), BossLabel), "final-act");
        CheckError(Set(f, Input(f), secondBoss), "final-act");
        f.Run.CurrentActIndex = 0;
        f.Run.GameMode = GameMode.Blitz;
        CheckError(Set(f, Input(f), MonsterLabel), "disabled");
        CheckLabelCount(Set(f, Input(f), ""), 0);
        f.Run.GameMode = GameMode.Standard;
        f.Run.Players[0].PlayerOdds = null;
        CheckError(Set(f, Input(f), MonsterLabel), "unavailable");
        CheckLabelCount(Set(f, Input(f), ""), 0);

        f.Screen.IsOpen = false;
        CheckError(Set(f, Input(f), ""), "not open");
        f.Screen.IsOpen = true;
        f.Screen.Visible = false;
        CheckError(Set(f, Input(f), ""), "visible");
        f.Screen.Visible = true;
        f.Screen.IsTraveling = true;
        CheckError(Set(f, Input(f), ""), "traveling");
        f.Screen.IsTraveling = false;
        travelPending = true;
        CheckError(Set(f, Input(f), ""), "traveling");
        travelPending = false;
        RunManager.Instance.IsChangingRooms = true;
        CheckError(Set(f, Input(f), ""), "traveling");
        RunManager.Instance.IsChangingRooms = false;
        f.Screen.SetMap(new ActMap());
        CheckError(Set(f, Input(f), ""), "current act map");
        NMapScreen.Instance = new NMapScreen(new RunState { Map = f.Run.Map });
        CheckError(Set(f, Input(f), ""), "current act map");
    }

    private static void CheckLabelLifecycle()
    {
        var f = new MapFixture();
        CheckLabelCount(Set(f, Input(f), MonsterLabel), 1);
        var first = Current(f);
        HideMapPotionLabels(f.Screen);
        f.Screen.IsOpen = false;
        CheckVisibleSet(f);
        f.Screen.IsOpen = true;
        RefreshMapPotionLabels(f.Screen);
        CheckVisibleSet(f, "40%");
        Check(ReferenceEquals(Current(f), first), "same-input reopening restores the existing set");

        // NCapstoneContainer.Open leaves the map open and processing (NMapScreen.OnCapstoneChanged only hides the backstop).
        NCapstoneContainer.Instance = new NCapstoneContainer { InUse = true };
        try
        {
            RefreshMapPotionLabels(f.Screen);
            CheckVisibleSet(f);
            Check(ReferenceEquals(Current(f), first) && !first!.Disposed, "a capstone over the map hides the set without discarding it");
            CheckError(Set(f, Input(f), MonsterLabel), "covered by a capstone");
            Check(ReferenceEquals(Current(f), first), "a request under a capstone leaves the current set");
            NCapstoneContainer.Instance.InUse = false;
            RefreshMapPotionLabels(f.Screen);
            CheckVisibleSet(f, "40%");
            Check(ReferenceEquals(Current(f), first), "closing the capstone restores the same set");
        }
        finally
        {
            NCapstoneContainer.Instance = null;
        }

        HideMapPotionLabels(f.Screen);
        f.Run.VisitedMapCoords.Add(f.Monster.Point.coord);
        RefreshMapPotionLabels(f.Screen);
        Check(Current(f) == null && first!.Disposed, "a visit while closed prevents any restoration");
        f.Run.VisitedMapCoords.Clear();

        CheckLabelCount(Set(f, Input(f), MonsterLabel), 1);
        f.Run.Players[0].PlayerOdds!.PotionReward!.CurrentValue = 0.3f;
        RefreshMapPotionLabels(f.Screen);
        CheckVisibleSet(f);
        Check(Current(f) == null, "an odds change invalidates labels while the map stays open");

        CheckLabelCount(Set(f, Input(f), MonsterLabel), 1);
        f.Run.Players[0].ForcePotion = true;
        RefreshMapPotionLabels(f.Screen);
        Check(Current(f) == null, "a force hook change invalidates labels while the map stays open");

        CheckLabelCount(Set(f, Input(f), MonsterLabel), 1);
        f.Monster.Live = false;
        RefreshMapPotionLabels(f.Screen);
        Check(Current(f) == null, "a freed point invalidates the whole set");
        f.Monster.Live = true;

        CheckLabelCount(Set(f, Input(f), MonsterLabel), 1);
        travelPending = true;
        RefreshMapPotionLabels(f.Screen);
        Check(Current(f) == null, "queued travel invalidates a set before the visit changes");
        travelPending = false;

        CheckLabelCount(Set(f, Input(f), MonsterLabel), 1);
        ForgetMapPotionLabels(f.Screen); // NMapScreen.SetMap / TravelToMapCoord prefix
        RefreshMapPotionLabels(f.Screen);
        CheckVisibleSet(f);
        CheckLabelCount(Set(f, Input(f), MonsterLabel), 1);
        f.Screen.ExitTree();
        CheckVisibleSet(f);
        Check(!MapPotionLabels.TryGetValue(f.Screen, out _), "tree exit releases the screen's display state");
    }

    private static void CheckLabelGeometry()
    {
        var bounds = new Rect2(0, 0, 300, 250);
        var pivot = new Vector2(5, 7);
        var pointSize = new Vector2(10, 14);
        var labelSize = new Vector2(40, 20);
        Check(MapPotionLabelPosition(Translation(50, 70), pivot, pointSize, labelSize, bounds) == new Vector2(68, 67),
            "the number starts to the right of the point and is vertically centered");
        Check(MapPotionLabelPosition(Translation(265, 70), pivot, pointSize, labelSize, bounds) == new Vector2(217, 67),
            "the number moves to the left at the right edge");
        var zoomAndScroll = new Transform2D(new Vector2(2, 0), new Vector2(0, 2), new Vector2(50, -100));
        Check(MapPotionLabelPosition(zoomAndScroll, pivot, pointSize, labelSize, bounds) == new Vector2(86, -106),
            "label position, gap and centering follow zoom and scroll");
    }

    private static void CheckLabelWiring()
    {
        string Source(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Sources", name));
        Check(Source("McpMod.Actions.cs").Contains("""if (action == "set_map_potion_labels")""")
            && Source("McpMod.Actions.cs").Contains("ExecuteSetMapPotionLabels(runState, data)")
            && !Source("McpMod.MultiplayerActions.cs").Contains("set_map_potion_labels"),
            "only the singleplayer endpoint dispatches the labels action");
        Check(Source("McpMod.StateBuilder.cs").Contains("AttachMapPotionRewardContext(state, runState)")
            && Source("McpMod.MultiplayerState.cs").Contains("includePotionRewardContext: false"),
            "the multiplayer map omits the new context");

        // The game's Label overlay cannot run here, so its draw order is checked from the source:
        // default ZIndex, the sibling right after NMapScreen's TheMap, and never a child of TheMap.
        string overlay = Source("McpMod.MapPotionLabelOverlay.cs");
        Check(!Regex.IsMatch(overlay, @"\b(ZIndex|ZAsRelative|TopLevel)\s*=") && !overlay.Contains("SetZIndex")
            && !overlay.Contains("CanvasLayer"),
            "the label root keeps the default draw layer");
        Check(overlay.Contains("private const string MapPotionLabelMapNode = \"TheMap\";")
            && overlay.Contains("var theMap = screen.GetNodeOrNull<Control>(MapPotionLabelMapNode)")
            && overlay.Contains("screen.AddChild(overlay._root);")
            && overlay.Contains("screen.MoveChild(overlay._root, theMap.GetIndex() + 1);")
            && !overlay.Contains("theMap.AddChild") && !overlay.Contains("theMap.MoveChild"),
            "the label root is the sibling right after TheMap, not its child");
        Check(Regex.Matches(overlay, @"\.AddChild\(").Count == 2 && overlay.Contains("_root.AddChild(label);"),
            "labels are added only under the root and the root only under the map screen");
    }

    private static string Input(MapFixture f) => ReadMapPotionRewardContext(f.Run).InputId!;

    private static Dictionary<string, object?> Set(MapFixture f, string input, string labels)
        => ExecuteLabelRequest(f, $$"""{"action":"set_map_potion_labels","expected_input":"{{input}}","labels":[{{labels}}]}""");

    private static Dictionary<string, object?> ExecuteLabelRequest(MapFixture f, string request)
        => ExecuteSetMapPotionLabels(f.Run, JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(request)!);

    private static void CheckLabelCount(Dictionary<string, object?> response, int count)
        => Check(Equals(response["status"], "ok") && Equals(response["label_count"], count),
            $"expected success with {count} labels, got {JsonSerializer.Serialize(response)}");

    private static MapPotionLabelOverlay? Current(MapFixture f)
        => MapPotionLabels.TryGetValue(f.Screen, out var display) ? display.Current : null;

    private static void CheckVisibleSet(MapFixture f, params string[] labels)
    {
        var visible = _testLabelOverlays.Where(s => s.Screen == f.Screen && s.Visible).ToArray();
        Check(labels.Length == 0 ? visible.Length == 0 : visible.Length == 1 && visible[0].Text.SequenceEqual(labels),
            $"expected a single visible set with {string.Join(", ", labels)}");
    }
}
