using System.Globalization;
using System.Text.Json;
using Godot;
using MapDrawingContract;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    // MapFixture: the drawing surface is scaled by 2 and moved by (25,17). The monster (0,1) has its global center at
    // (100,30) + (50,60) + (5,7) = (155,97), so its drawing-local center is ((155-25)/2, (97-17)/2) = (65,40); its width
    // of 10 global pixels is 5 drawing pixels. Pen 4 and eraser 20 drawing pixels wide.
    private static void CheckMapPotionNotes()
    {
        CheckNoteGlyphs();
        CheckNoteDraw();
        CheckNoteSide();
        CheckNoteErase();
        CheckNoteGuards();
        CheckNoteGameExceptions();
        CheckNoteWiring();
    }

    // Independent copy of the seven-segment table: strokes as corner names, TL(0,0) TR(16,0) ML(0,15) MR(16,15)
    // BL(0,30) BR(16,30).
    private static readonly string[][] ExpectedDigits =
    {
        new[] { "TL TR BR BL TL" }, new[] { "TR BR" }, new[] { "TL TR MR ML BL BR" },
        new[] { "TL TR BR BL", "ML MR" }, new[] { "TL ML MR", "TR BR" }, new[] { "TR TL ML MR BR BL" },
        new[] { "TR TL BL BR MR ML" }, new[] { "TL TR BR" }, new[] { "TL TR BR BL TL", "ML MR" },
        new[] { "MR ML TL TR BR BL" }
    };

    private static readonly Vector2[][] ExpectedPercent =
    {
        new Vector2[] { new(0, 30), new(20, 0) },
        new Vector2[] { new(0, 0), new(7, 0), new(7, 7), new(0, 7), new(0, 0) },
        new Vector2[] { new(13, 23), new(20, 23), new(20, 30), new(13, 30), new(13, 23) }
    };

    private static Vector2 Corner(string name) => name switch
    {
        "TL" => new(0, 0), "TR" => new(16, 0), "ML" => new(0, 15),
        "MR" => new(16, 15), "BL" => new(0, 30), "BR" => new(16, 30),
        _ => throw new ArgumentException(name)
    };

    private static List<Vector2[]> ExpectedNote(int pct, Vector2 origin)
    {
        var strokes = new List<Vector2[]>();
        float x = 0;
        foreach (char c in pct.ToString(CultureInfo.InvariantCulture))
        {
            foreach (string stroke in ExpectedDigits[c - '0'])
                strokes.Add(stroke.Split(' ').Select(n => origin + new Vector2(x, 0) + Corner(n)).ToArray());
            x += 28;
        }
        foreach (var stroke in ExpectedPercent)
            strokes.Add(stroke.Select(p => origin + new Vector2(x, 0) + p).ToArray());
        return strokes;
    }

    private static void CheckNoteGlyphs()
    {
        for (int pct = 0; pct <= 100; pct++)
        {
            var strokes = MapPotionNoteGlyphs.Strokes(pct);
            var expected = ExpectedNote(pct, Vector2.Zero);
            string text = pct.ToString(CultureInfo.InvariantCulture);
            float width = 28 * text.Length + 20;
            Check(strokes.Count == expected.Count && strokes.Zip(expected).All(p => p.First.SequenceEqual(p.Second)),
                $"{pct}%: seven-segment strokes match the table");
            Check(MapPotionNoteGlyphs.Width(pct) == width
                && strokes.SelectMany(s => s).All(p => p.X >= 0 && p.X <= width && p.Y >= 0 && p.Y <= 30),
                $"{pct}%: box width {width} and every point inside the box");
        }
        Check(MapPotionNoteGlyphs.Strokes(40).Count == 6 && MapPotionNoteGlyphs.Width(40) == 76,
            "40% is 6 strokes, 76 wide");
        Check(MapPotionNoteGlyphs.Strokes(100).Count == 6 && MapPotionNoteGlyphs.Width(100) == 104,
            "100% is 6 strokes (1, 0, 0 and three for %), 104 wide");
    }

    private static void CheckNoteDraw()
    {
        var f = new MapFixture();
        var manual = new List<Vector2> { new(4, 8), new(6, 10) };
        f.Drawings.Lines.Add(manual);
        f.Screen.IsTravelEnabled = false;
        var response = DrawNote(f, 0, 1, 40);
        CheckNoteDrawn(response, 0, 1, 40, "right", 6, new Rect2(75.5f, 25, 76, 30));
        CheckStrokeCalls(f.Drawings.Calls, ExpectedNote(40, new Vector2(75.5f, 25)), DrawingMode.Drawing);
        Check(f.Drawings.Lines.Count == 7 && ReferenceEquals(f.Drawings.Lines[0], manual)
            && manual.SequenceEqual(new Vector2[] { new(4, 8), new(6, 10) }) && f.Drawings.EraserLines.Count == 0,
            "the note appends six pen strokes and keeps the manual stroke");

        // Boss (3,16): scale 0.75 around the pivot; center (205,127) global, (90,55) drawing; half width 10*0.75/2/2.
        var boss = DrawNote(new MapFixture(), 3, 16, 40);
        CheckNoteDrawn(boss, 3, 16, 40, "right", 6, new Rect2(90 + 1.875f + 8, 40, 76, 30));

        // Scrolling the common parent moves the node and the drawing surface together.
        var scrolled = new MapFixture();
        scrolled.Scroll.Transform = Translation(180, -650);
        CheckNoteDrawn(DrawNote(scrolled, 0, 1, 40), 0, 1, 40, "right", 6, new Rect2(75.5f, 25, 76, 30));

        // Shared wait parameters are accepted.
        var waited = new MapFixture();
        var input = Input(waited);
        CheckNoteDrawn(NoteRequest(waited, $$"""
            {"action":"draw_map_potion_note","expected_input":"{{input}}","col":0,"row":1,"pct":7,
             "wait":true,"wait_timeout_ms":1000,"include_state":false}
            """, erase: false), 0, 1, 7, "right", 4, new Rect2(75.5f, 25, 48, 30));
    }

    private static void CheckNoteSide()
    {
        // Monster moved to the drawing-local center (300,200): right box x = 300 + 2.5 + 8 = 310.5, left box
        // x = 300 - 2.5 - 8 - 76 = 213.5; the boxes grow by 4 + 2 (sweep) + 10 (eraser) + 2 (pen) for crossings.
        var right = new Rect2(310.5f, 185, 76, 30);
        var left = new Rect2(213.5f, 185, 76, 30);
        List<Vector2> Vertical(float x) => new() { new(x, 100), new(x, 300) };

        foreach (var (name, lines, eraser, expected) in new (string, float[], float[], string)[]
        {
            ("no other strokes", Array.Empty<float>(), Array.Empty<float>(), "right"),
            ("a stroke across the right box", new[] { 350f }, Array.Empty<float>(), "left"),
            ("fewer strokes on the right", new[] { 350f, 250f, 240f }, Array.Empty<float>(), "right"),
            ("fewer strokes on the left", new[] { 350f, 360f, 250f }, Array.Empty<float>(), "left"),
            ("a tie", new[] { 350f, 250f }, Array.Empty<float>(), "right"),
            ("an eraser stroke on the right", Array.Empty<float>(), new[] { 350f }, "right"),
            ("a stroke just outside the right area", new[] { 405f }, Array.Empty<float>(), "right"),
            ("a stroke touching the right area with the pen", new[] { 404f }, Array.Empty<float>(), "left")
        })
        {
            var f = new MapFixture();
            PlaceMonster(f, new Vector2(300, 200));
            foreach (float x in lines)
                f.Drawings.Lines.Add(Vertical(x));
            foreach (float x in eraser)
            {
                var line = Vertical(x);
                f.Drawings.Lines.Add(line);
                f.Drawings.EraserLines.Add(line);
            }
            CheckNoteDrawn(DrawNote(f, 0, 1, 40), 0, 1, 40, expected, 6, expected == "right" ? right : left);
            Check(f.Drawings.Calls[0] == new DrawCall("Begin", (expected == "right" ? right : left).Position, DrawingMode.Drawing),
                $"{name}: the first stroke starts at the chosen box");
        }

        var edge = new MapFixture();
        PlaceMonster(edge, new Vector2(300, 200));
        edge.Drawings.Size = new Vector2(380, 1000);
        edge.Drawings.Lines.Add(Vertical(250));
        CheckNoteDrawn(DrawNote(edge, 0, 1, 40), 0, 1, 40, "left", 6, left);

        var neither = new MapFixture();
        neither.Drawings.Size = new Vector2(100, 1000);
        RejectNote(neither, DrawJson(neither, 0, 1, 40), "(0,1)", "does not fit");
    }

    private static void CheckNoteErase()
    {
        var f = new MapFixture();
        f.Drawings.EmulateBeginJitter = true;
        CheckNoteDrawn(DrawNote(f, 0, 1, 40), 0, 1, 40, "right", 6, new Rect2(75.5f, 25, 76, 30));
        // A route drawn after the note, from the start (50,30) to the monster (65,40), crosses the erased area.
        var routed = f.Draw("""{"points":[{"col":3,"row":0},{"col":0,"row":1}]}""");
        Check(Equals(routed["status"], "ok"), "route after the note");
        var route = f.Drawings.Lines[^1];
        Check(route.SequenceEqual(new Vector2[] { new(50, 30), new(50, 31), new(65, 40) }), "the route has BeginLine's extra point");
        var far = new List<Vector2> { new(500, 500), new(600, 600) };
        f.Drawings.Lines.Add(far);
        int before = f.Drawings.Calls.Count;

        var erased = EraseNote(f, 0, 1, 40, "right");
        CheckNoteErased(erased, 6, 1, new Rect2(75.5f, 25, 76, 30));
        // Sweep: box grown by 4 + 2 = (69.5,19)-(157.5,61); rows every 20 * 0.75 = 15, the last one clamped.
        var calls = f.Drawings.Calls.Skip(before).ToList();
        var sweep = new Vector2[]
        {
            new(69.5f, 19), new(157.5f, 19), new(157.5f, 34), new(69.5f, 34),
            new(69.5f, 49), new(157.5f, 49), new(157.5f, 61), new(69.5f, 61)
        };
        CheckStrokeCalls(calls.Take(sweep.Length + 1).ToList(), new List<Vector2[]> { sweep }, DrawingMode.Erasing);
        CheckStrokeCalls(calls.Skip(sweep.Length + 1).ToList(),
            new List<Vector2[]> { new Vector2[] { new(50, 30), new(65, 40) } }, DrawingMode.Drawing);
        var copy = f.Drawings.Lines[^1];
        Check(f.Drawings.EraserLines.Contains(f.Drawings.Lines[^2]) && copy.SequenceEqual(route)
            && ReferenceEquals(f.Drawings.Lines[6], route) && route.Count == 3,
            "one eraser stroke, then an identical copy of the crossing route; the original stays");

        // Erasing again: the note and the original route lie under the first eraser and stay erased; only the copy
        // drawn after that eraser is redrawn.
        int lines = f.Drawings.Lines.Count;
        before = f.Drawings.Calls.Count;
        CheckNoteErased(EraseNote(f, 0, 1, 40, "right"), 0, 1, new Rect2(75.5f, 25, 76, 30));
        Check(f.Drawings.Lines.Count == lines + 2 && f.Drawings.Lines[^1].SequenceEqual(route),
            "erasing again adds one eraser stroke and one copy of the visible route");
        CheckStrokeCalls(f.Drawings.Calls.Skip(before + sweep.Length + 1).ToList(),
            new List<Vector2[]> { new Vector2[] { new(50, 30), new(65, 40) } }, DrawingMode.Drawing);

        CheckNoteResurrection();
        CheckNotePartlyErasedLine();

        // A small stroke wholly inside the box cannot be told apart from the note and is erased with it.
        var inside = new MapFixture();
        inside.Drawings.Lines.Add(new List<Vector2> { new(80, 30), new(85, 35) });
        CheckNoteErased(EraseNote(inside, 0, 1, 40, "right"), 1, 0, new Rect2(75.5f, 25, 76, 30));

        // At the wider box's right edge (151.5), matching allows 2 px of pen half-width and 2 px of slack.
        var matchEdge = new MapFixture();
        matchEdge.Drawings.Lines.Add(new List<Vector2> { new(155.5f, 30), new(155.5f, 35) });
        var outsideMatch = new List<Vector2> { new(156, 30), new(156, 35) };
        matchEdge.Drawings.Lines.Add(outsideMatch);
        CheckNoteErased(EraseNote(matchEdge, 0, 1, 40, "right"), 1, 1, new Rect2(75.5f, 25, 76, 30));
        Check(matchEdge.Drawings.Lines[^1].SequenceEqual(outsideMatch),
            "the stroke just outside the match bounds is redrawn");

        // Visited and non-combat nodes can be erased around; nothing there is fine.
        var start = new MapFixture();
        start.Run.VisitedMapCoords.Add(start.Start.Point.coord);
        CheckNoteErased(EraseNote(start, 3, 0, 40, "right"), 0, 0, new Rect2(50 + 2.5f + 8, 15, 76, 30));
        CheckNoteErased(EraseNote(start, 0, 1, 100, "left"), 0, 0, new Rect2(65 - 2.5f - 8 - 104, 25, 104, 30));
        Check(start.Drawings.EraserLines.Count == 2, "each erase is one eraser stroke");
        // The base odds may have changed: erasing takes no input ID.
        RejectNote(start, """{"action":"erase_map_potion_note","col":0,"row":1,"pct":40,"side":"right","expected_input":"x"}""",
            "Unsupported erase_map_potion_note parameter 'expected_input'");

        var invalid = new MapFixture();
        foreach (var (json, message) in new[]
        {
            ("""{"col":0,"row":1,"pct":40}""", "'side'"),
            ("""{"col":0,"row":1,"pct":40,"side":"up"}""", "'side'"),
            ("""{"col":0,"row":1,"pct":40,"side":1}""", "'side'"),
            ("""{"col":0,"row":1,"pct":101,"side":"right"}""", "'pct'"),
            ("""{"col":0,"row":1,"side":"right"}""", "'pct'"),
            ("""{"col":0,"pct":40,"side":"right"}""", "'col' and 'row'"),
            ("""{"col":9,"row":9,"pct":40,"side":"right"}""", "no live map node")
        })
            RejectNote(invalid, json.Replace("{\"col", "{\"action\":\"erase_map_potion_note\",\"col"), message);
    }

    // An erased note or a line erased earlier stays erased when a later note's erase area reaches it.
    private static void CheckNoteResurrection()
    {
        // Monster at the drawing-local (300,200): the right box of 100% is (310.5,185)-(414.5,215), of 40% (310.5,185)-(386.5,215).
        var f = new MapFixture();
        f.Drawings.EmulateBeginJitter = true;
        PlaceMonster(f, new Vector2(300, 200));
        CheckNoteDrawn(DrawNote(f, 0, 1, 100), 0, 1, 100, "right", 6, new Rect2(310.5f, 185, 104, 30));
        CheckNoteErased(EraseNote(f, 0, 1, 100, "right"), 6, 0, new Rect2(310.5f, 185, 104, 30));
        // Strokes on the left keep the next note on the right (seven there against the six erased 100% strokes,
        // which the side choice still counts).
        for (int i = 0; i < 7; i++)
            f.Drawings.Lines.Add(new List<Vector2> { new(230 + i * 5, 100), new(230 + i * 5, 300) });
        CheckNoteDrawn(DrawNote(f, 0, 1, 40), 0, 1, 40, "right", 6, new Rect2(310.5f, 185, 76, 30));
        int before = f.Drawings.Calls.Count;
        CheckNoteErased(EraseNote(f, 0, 1, 40, "right"), 6, 0, new Rect2(310.5f, 185, 76, 30));
        Check(f.Drawings.Calls.Skip(before).All(c => c.Method != "Begin" || c.Mode == DrawingMode.Erasing),
            "the erased 100% is not redrawn after the 40% is erased");

        // A route loaded from a save: its second point is quantized, so it is not BeginLine's exact (0,1) offset and
        // its redrawn copy has a different point list. Only the copy after the latest eraser is redrawn each time.
        var g = new MapFixture();
        g.Drawings.EmulateBeginJitter = true;
        PlaceMonster(g, new Vector2(300, 200));
        var loaded = new List<Vector2> { new(250, 200), new(250, 200.9f), new(420, 200) };
        g.Drawings.Lines.Add(loaded);
        CheckNoteDrawn(DrawNote(g, 0, 1, 100), 0, 1, 100, "right", 6, new Rect2(310.5f, 185, 104, 30));
        CheckNoteErased(EraseNote(g, 0, 1, 100, "right"), 6, 1, new Rect2(310.5f, 185, 104, 30));
        var copy = g.Drawings.Lines[^1];
        Check(copy.SequenceEqual(new Vector2[] { new(250, 200), new(250, 201), new(250, 200.9f), new(420, 200) }),
            "the copy of a loaded route keeps its points after BeginLine's own second point");
        for (int i = 0; i < 7; i++)
            g.Drawings.Lines.Add(new List<Vector2> { new(230 + i * 5, 100), new(230 + i * 5, 300) });
        CheckNoteDrawn(DrawNote(g, 0, 1, 40), 0, 1, 40, "right", 6, new Rect2(310.5f, 185, 76, 30));
        for (int round = 0; round < 2; round++)
        {
            int lines = g.Drawings.Lines.Count;
            before = g.Drawings.Calls.Count;
            CheckNoteErased(EraseNote(g, 0, 1, 40, "right"), round == 0 ? 6 : 0, 1, new Rect2(310.5f, 185, 76, 30));
            var redrawn = g.Drawings.Calls.Skip(before).Where(c => c.Method == "Begin" && c.Mode == DrawingMode.Drawing).ToList();
            Check(redrawn.Count == 1 && redrawn[0].Position == new Vector2(250, 200) && g.Drawings.Lines.Count == lines + 2,
                $"erase {round + 1} of the 40%: only the latest copy of the route is redrawn");
        }
        Check(ReferenceEquals(g.Drawings.Lines[0], loaded) && loaded.Count == 3, "the loaded route itself is left as it was");
    }

    // A line crossing the right box whose far end a player erased is still visible across the box: the side choice
    // counts it and writes on the free left side, so erasing the note does not cut the line.
    private static void CheckNotePartlyErasedLine()
    {
        var f = new MapFixture();
        PlaceMonster(f, new Vector2(300, 200));
        var route = new List<Vector2> { new(340, 100), new(340, 600) };
        f.Drawings.Lines.Add(route);
        var eraser = new List<Vector2> { new(330, 580), new(350, 580) };
        f.Drawings.Lines.Add(eraser);
        f.Drawings.EraserLines.Add(eraser);
        CheckNoteDrawn(DrawNote(f, 0, 1, 40), 0, 1, 40, "left", 6, new Rect2(213.5f, 185, 76, 30));
        CheckNoteErased(EraseNote(f, 0, 1, 40, "left"), 6, 0, new Rect2(213.5f, 185, 76, 30));
        Check(ReferenceEquals(f.Drawings.Lines[0], route) && route.Count == 2,
            "the partly erased line is left untouched");
    }

    private static void CheckNoteGuards()
    {
        var f = new MapFixture();
        string input = Input(f);
        foreach (var (json, message) in new[]
        {
            ("""{"col":0,"row":1,"pct":40}""", "expected_input"),
            ($$"""{"expected_input":"{{input}}","col":0,"row":1}""", "'pct'"),
            ($$"""{"expected_input":"{{input}}","col":0,"row":1,"pct":"40"}""", "'pct'"),
            ($$"""{"expected_input":"{{input}}","col":0,"row":1,"pct":40.0}""", "'pct'"),
            ($$"""{"expected_input":"{{input}}","col":0,"row":1,"pct":-1}""", "'pct'"),
            ($$"""{"expected_input":"{{input}}","col":0,"row":1,"pct":101}""", "'pct'"),
            ($$"""{"expected_input":"{{input}}","col":0,"row":1.0,"pct":40}""", "'col' and 'row'"),
            ($$"""{"expected_input":"{{input}}","col":2147483648,"row":1,"pct":40}""", "'col' and 'row'"),
            ($$"""{"expected_input":"{{input}}","col":0,"row":1,"pct":40,"side":"left"}""", "Unsupported"),
            ($$"""{"expected_input":"{{input}}","col":0,"row":1,"pct":40,"labels":[]}""", "Unsupported"),
            ($$"""{"expected_input":"{{input}}","col":3,"row":0,"pct":40}""", "not a known combat"),
            ($$"""{"expected_input":"{{input}}","col":9,"row":9,"pct":40}""", "no live map node")
        })
            RejectNote(f, json.Replace("{\"", "{\"action\":\"draw_map_potion_note\",\""), message);

        f.Run.Players[0].PlayerOdds!.PotionReward!.CurrentValue = 0.5f;
        RejectNote(f, DrawJson(f, 0, 1, 40, input), "input changed");
        f.Run.VisitedMapCoords.Add(f.Monster.Point.coord);
        RejectNote(f, DrawJson(f, 0, 1, 40), "visited");
        f.Run.VisitedMapCoords.Clear();
        f.Monster.Point.PointType = MapPointType.Unknown;
        RejectNote(f, DrawJson(f, 0, 1, 40), "not a known combat");
        f.Monster.Point.PointType = MapPointType.Elite;
        CheckNoteDrawn(DrawNote(f, 0, 1, 50), 0, 1, 50, "right", 5, new Rect2(75.5f, 25, 76, 30));
        f.Monster.Point.PointType = MapPointType.Monster;

        var final = new MapFixture();
        final.Run.CurrentActIndex = final.Run.Acts.Count - 1;
        RejectNote(final, DrawJson(final, 3, 16, 40), "final-act");
        CheckNoteDrawn(DrawNote(final, 0, 1, 40), 0, 1, 40, "right", 6, new Rect2(75.5f, 25, 76, 30));

        var blitz = new MapFixture();
        blitz.Run.GameMode = GameMode.Blitz;
        RejectNote(blitz, DrawJson(blitz, 0, 1, 40), "disabled");
        var noOdds = new MapFixture();
        noOdds.Run.Players[0].PlayerOdds = null;
        RejectNote(noOdds, DrawJson(noOdds, 0, 1, 40), "unavailable");

        // forced_by_room: 100 is required when forced and allowed when not.
        var forced = new MapFixture();
        forced.Run.Players[0].ForcePotion = true;
        RejectNote(forced, DrawJson(forced, 0, 1, 50), "(0,1)", "forced", "100");
        CheckNoteDrawn(DrawNote(forced, 0, 1, 100), 0, 1, 100, "right", 6, new Rect2(75.5f, 25, 104, 30));
        CheckStrokeCalls(forced.Drawings.Calls, ExpectedNote(100, new Vector2(75.5f, 25)), DrawingMode.Drawing);
        var normal = new MapFixture();
        CheckNoteDrawn(DrawNote(normal, 0, 1, 100), 0, 1, 100, "right", 6, new Rect2(75.5f, 25, 104, 30));

        foreach (bool erase in new[] { false, true })
        {
            RejectNoteScreen(erase, f => NMapScreen.Instance = null, "not open");
            RejectNoteScreen(erase, f => f.Screen.Live = false, "not open");
            RejectNoteScreen(erase, f => { f.Screen.IsOpen = false; f.Screen.Visible = false; }, "not open");
            RejectNoteScreen(erase, f => f.Screen.IsOpen = false, "closing");
            RejectNoteScreen(erase, f => f.Screen.Visible = false, "not visible");
            RejectNoteScreen(erase, f => NCapstoneContainer.Instance = new NCapstoneContainer { InUse = true }, "capstone");
            RejectNoteScreen(erase, f => f.Screen.IsTraveling = true, "traveling");
            RejectNoteScreen(erase, f => travelPending = true, "traveling");
            RejectNoteScreen(erase, f => RunManager.Instance.IsChangingRooms = true, "traveling");
            RejectNoteScreen(erase, f => f.Screen.SetMap(new ActMap()), "current act map");
            RejectNoteScreen(erase, f => f.Drawings.Live = false, "drawings are not available");
            RejectNoteScreen(erase, f => f.Drawings.Transform = default, "cannot be inverted");
            RejectNoteScreen(erase, f => f.Drawings.ManualStroke = DrawingMode.Erasing, "stroke is already in progress");
            RejectNoteScreen(erase, f => f.Drawings.FailWidths = true, "line width unavailable");
            RejectNoteScreen(erase, f => f.Drawings.DrawWidth = 0, "line width unavailable");
            RejectNoteScreen(erase, f => f.Drawings.EraseWidth = float.NaN, "line width unavailable");
            RejectNoteScreen(erase, f => f.Monster.Live = false, "no live map node");
            RejectNoteScreen(erase, f => f.Monster.Point = new MapPoint(f.Monster.Point.coord) { PointType = MapPointType.Monster },
                "current act");
        }
        NCapstoneContainer.Instance = null;
        RunManager.Instance.IsChangingRooms = false;
        travelPending = false;
    }

    private static void CheckNoteGameExceptions()
    {
        var update = new MapFixture();
        update.Drawings.FailUpdate = true;
        var failed = DrawNote(update, 0, 1, 40);
        CheckError(failed, "Could not finish drawing", "update failed");
        Check(Equals(failed["stroke_count"], 0) && update.Drawings.Calls.Select(c => c.Method)
                .SequenceEqual(new[] { "Begin", "Update", "Stop" }) && !update.Drawings.IsLocalDrawing(),
            "a failed update ends the stroke and reports no finished strokes");

        var begin = new MapFixture();
        begin.Drawings.FailBeginNumber = 3;
        failed = DrawNote(begin, 0, 1, 40);
        CheckError(failed, "Could not finish drawing", "begin failed");
        Check(Equals(failed["stroke_count"], 2) && begin.Drawings.Lines.Count == 2 && !begin.Drawings.IsLocalDrawing(),
            "strokes drawn before the failure stay and are counted");

        var sweep = new MapFixture();
        sweep.Drawings.FailUpdate = true;
        failed = EraseNote(sweep, 0, 1, 40, "right");
        CheckError(failed, "Could not finish erasing");
        Check(Equals(failed["redrawn_stroke_count"], 0) && sweep.Drawings.Calls[^1].Method == "Stop"
            && !sweep.Drawings.IsLocalDrawing(), "a failed eraser stroke is ended");

        var redraw = new MapFixture();
        redraw.Drawings.Lines.Add(new List<Vector2> { new(60, 0), new(60, 100) });
        redraw.Drawings.Lines.Add(new List<Vector2> { new(150, 0), new(150, 100) });
        redraw.Drawings.FailBeginNumber = 3;
        failed = EraseNote(redraw, 0, 1, 40, "right");
        CheckError(failed, "Could not finish redrawing");
        Check(Equals(failed["redrawn_stroke_count"], 1) && redraw.Drawings.EraserLines.Count == 1,
            "a failed redraw reports the strokes redrawn so far and keeps the eraser stroke");
    }

    private static void CheckNoteWiring()
    {
        string Source(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Sources", name));
        string actions = Source("McpMod.Actions.cs");
        string multiplayer = Source("McpMod.MultiplayerActions.cs");
        Check(actions.Contains(""" "draw_map_potion_note" => ExecuteDrawMapPotionNote(runState, data),""")
            && actions.Contains(""" "erase_map_potion_note" => ExecuteEraseMapPotionNote(runState, data),""")
            && !multiplayer.Contains("map_potion_note"),
            "only the singleplayer endpoint dispatches the note actions, after the shared gameplay blocking check");
        Check(actions.Contains(""" "set_map_potion_labels" => Error("set_map_potion_labels was removed in schema 2.25.0; use draw_map_potion_note / erase_map_potion_note"),""")
            && !actions.Contains("ExecuteSetMapPotionLabels"),
            "the removed labels action answers with a fixed error");
        Check(Source("McpMod.StateBuilder.cs").Contains("AttachMapPotionRewardContext(state, runState)")
            && Source("McpMod.MultiplayerState.cs").Contains("includePotionRewardContext: false"),
            "the multiplayer map omits the potion reward context");

        // The note uses only the game's pen and eraser: no labels, overlays or nodes of the MOD's own.
        foreach (string name in new[] { "McpMod.MapPotionNote.cs", "McpMod.MapPotionNoteScene.cs" })
        {
            string source = Source(name);
            Check(!source.Contains("AddChild") && !source.Contains("new Label") && !source.Contains("HarmonyPatch")
                && !source.Contains("CanvasLayer") && !source.Contains("MoveChild"),
                $"{name} adds no nodes or patches of its own");
        }
    }

    private static void PlaceMonster(MapFixture f, Vector2 drawingCenter)
    {
        // Drawing-local p is global 2p + (25,17); the monster's parent is at (100,30) and its pivot is (5,7).
        var global = drawingCenter * 2 + new Vector2(25, 17);
        f.Monster.Transform = Translation(global.X - 105, global.Y - 37);
    }

    private static string Input(MapFixture f) => ReadMapPotionRewardContext(f.Run).InputId!;

    private static string DrawJson(MapFixture f, int col, int row, int pct, string? input = null)
        => $$"""{"action":"draw_map_potion_note","expected_input":"{{input ?? Input(f)}}","col":{{col}},"row":{{row}},"pct":{{pct}}}""";

    private static Dictionary<string, object?> DrawNote(MapFixture f, int col, int row, int pct)
        => NoteRequest(f, DrawJson(f, col, row, pct), erase: false);

    private static Dictionary<string, object?> EraseNote(MapFixture f, int col, int row, int pct, string side)
        => NoteRequest(f, $$"""{"action":"erase_map_potion_note","col":{{col}},"row":{{row}},"pct":{{pct}},"side":"{{side}}"}""",
            erase: true);

    private static Dictionary<string, object?> NoteRequest(MapFixture f, string json, bool erase)
    {
        var data = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;
        return erase ? ExecuteEraseMapPotionNote(f.Run, data) : ExecuteDrawMapPotionNote(f.Run, data);
    }

    private static void RejectNote(MapFixture f, string json, params string[] fragments)
    {
        int calls = f.Drawings.Calls.Count, lines = f.Drawings.Lines.Count;
        bool erase = json.Contains("erase_map_potion_note");
        CheckError(NoteRequest(f, json, erase), fragments);
        Check(f.Drawings.Calls.Count == calls && f.Drawings.Lines.Count == lines, $"no strokes for {json}");
    }

    private static void RejectNoteScreen(bool erase, Action<MapFixture> setup, string message)
    {
        var f = new MapFixture();
        string json = erase ? """{"action":"erase_map_potion_note","col":0,"row":1,"pct":40,"side":"right"}"""
            : DrawJson(f, 0, 1, 40);
        setup(f);
        RejectNote(f, json, message);
        NCapstoneContainer.Instance = null;
        RunManager.Instance.IsChangingRooms = false;
        travelPending = false;
    }

    private static void CheckNoteDrawn(Dictionary<string, object?> response, int col, int row, int pct,
        string side, int strokes, Rect2 box)
    {
        Check(Equals(response["status"], "ok") && Equals(response["col"], col) && Equals(response["row"], row)
            && Equals(response["pct"], pct) && Equals(response["side"], side) && Equals(response["stroke_count"], strokes)
            && BoxEquals(response["box"], box),
            $"expected {pct}% at ({col},{row}) on the {side} in {box} with {strokes} strokes, got {JsonSerializer.Serialize(response)}");
    }

    private static void CheckNoteErased(Dictionary<string, object?> response, int erased, int redrawn, Rect2 box)
        => Check(Equals(response["status"], "ok") && Equals(response["erased_stroke_count"], erased)
            && Equals(response["redrawn_stroke_count"], redrawn) && BoxEquals(response["box"], box),
            $"expected {erased} erased and {redrawn} redrawn in {box}, got {JsonSerializer.Serialize(response)}");

    private static bool BoxEquals(object? value, Rect2 box)
        => value is Dictionary<string, object?> b && Equals(b["x"], (double)box.Position.X)
            && Equals(b["y"], (double)box.Position.Y) && Equals(b["w"], (double)box.Size.X)
            && Equals(b["h"], (double)box.Size.Y);

    private static void CheckStrokeCalls(List<DrawCall> calls, List<Vector2[]> strokes, DrawingMode mode)
    {
        var expected = new List<DrawCall>();
        foreach (var stroke in strokes)
        {
            expected.Add(new("Begin", stroke[0], mode));
            expected.AddRange(stroke.Skip(1).Select(p => new DrawCall("Update", p)));
            expected.Add(new("Stop"));
        }
        Check(calls.SequenceEqual(expected),
            $"expected calls {string.Join(" ", expected)}, got {string.Join(" ", calls)}");
    }
}
