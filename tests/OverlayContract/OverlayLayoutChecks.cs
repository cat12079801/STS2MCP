using System.Text;
using STS2_MCP;

internal static class OverlayLayoutChecks
{
    internal static void Run(Action<bool, string> check)
    {
        var viewport = new OverlayBounds(0, 0, 1920, 1080);
        var area = OverlayLayout.PanelArea(viewport, right: 1910, top: 110);
        var waiting = new OverlayRows("waiting", TitleRows: 2, AvailableSteps: 4, TotalSteps: 6, CurrentRow: -1);
        check(area == new OverlayBounds(1630, 110, 1910, 1080), "1080p のパネル幅は 280px で右上に置く");
        check(OverlayLayout.PanelArea(viewport with { Right = 960 }, 950, 110).Left == 810,
            "パネルの幅はビューポートの横幅に比例する");

        var away = new OverlayBounds(1500, 62, area.Left, 145);
        float bottom = OverlayLayout.Above(area, away, area.Bottom);
        check(bottom == area.Bottom && OverlayLayout.Below(area, away) == area,
            "横に離れたインテントやボタンで配置を狭めない");
        var tall = away with { Right = area.Left + 1 };
        float tallBottom = OverlayLayout.Above(area, tall, bottom);
        check(tallBottom == 58 && OverlayLayout.Below(area, tall).Top == 149,
            "隣接だけなら無視し、横に重なれば上端と下端に余白を取る");
        var tallPlacement = OverlayLayout.Fit(area, buttonBottom: 900, tallBottom, waiting);
        check(tallPlacement.Top == area.Top && tallPlacement.Scale == 1 && tallPlacement.VisibleSteps == 4,
            "背の高い敵ではインテントとの重なりを許して表示を残す");

        var local = OverlayLayout.IntentBounds(64, 64);
        check(local == new OverlayBounds(-6, -23, 66, 69), "揺れとスプライトのはみ出しを固定の矩形で囲む");
        const float intentY = 300, sceneScale = 1.25f;
        var stableIntent = new OverlayBounds(1680, intentY + local.Top * sceneScale, 1770, intentY + local.Bottom * sceneScale);
        float stableBottom = OverlayLayout.Above(area, stableIntent, area.Bottom);
        foreach (float sin in new[] { -1f, 0f, 1f })
        {
            float spriteTop = intentY + (31 - 36 - (sin * 10 + 8)) * sceneScale;
            check(stableBottom + 4 <= spriteTop, "上下に揺れる全範囲を同じ下端で避ける");
        }
        check(stableBottom == 267.25f, "揺れの最上点を戦闘シーンの縮尺で変換する");

        var cramped = OverlayLayout.Fit(area, 900, area.Top + 175, waiting);
        check(cramped.VisibleSteps == 2 && cramped.OmittedSteps == 4,
            "狭いときは副見出し 2 行と省略行の分を見込み、入り切る手順を出す");
        check(cramped.Height * cramped.Scale <= 175.001f && cramped.Scale >= OverlayLayout.MinScale,
            "行を省略しても縮尺を 0.85 未満にしない");
        check(Math.Abs(cramped.Left + cramped.Width * cramped.Scale - area.Right) < 0.001f,
            "縮小しても画面上の横幅と右端を保つ");
        var shallow = area with { Bottom = area.Top + 40 };
        var shallowPlacement = OverlayLayout.Fit(shallow, shallow.Bottom, shallow.Bottom, waiting);
        check(shallowPlacement.Scale == 0.85f && shallowPlacement.VisibleSteps == 0 && shallowPlacement.OmittedSteps == 6,
            "画面の高さが足りなくても下限の縮尺で表示を残す");

        const string executingJson = """
            {"phase":"executing","phase_id":"exec","current_step":5,"steps":["一","二","三","四","五","六","七"]}
            """;
        var update = OverlayContract.Parse(Encoding.UTF8.GetBytes(executingJson), out _)!;
        var state = OverlayContract.Apply(null, update, 100)!;
        var display = OverlayContract.Describe(state, OverlayContract.GetTiming(state, 100));
        var rows = OverlayRows.FromDisplay(display);
        var executing = OverlayLayout.Fit(area, 900, area.Top + 100, rows);
        check(executing.VisibleSteps == 1 && executing.OmittedSteps == 6 &&
            display.Steps[executing.FirstStep] == new OverlayStep("六", "current"),
            "実行中の手を残し、画面で省いた手と API が省いた手を合わせて数える");
        check(display.Steps.Count == 4 && display.OmittedSteps == "…ほか 3 手",
            "画面で行を省略しても GET の手順と省略数は契約どおり");
        var later = OverlayContract.Describe(state, OverlayContract.GetTiming(state, 101));
        check(later.Heading != display.Heading && OverlayRows.FromDisplay(later) == rows,
            "見出しの秒数だけが変わっても配置の入力は同じ");
        var stale = OverlayContract.Describe(state, OverlayContract.GetTiming(state, 105));
        check(OverlayRows.FromDisplay(stale) != rows, "応答なしへの状態変化は配置に反映する");
    }
}
