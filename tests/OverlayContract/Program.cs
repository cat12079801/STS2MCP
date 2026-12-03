using System.Text;
using System.Text.Json;
using STS2_MCP;

int checks = 0;

void Check(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
    checks++;
}

OverlayUpdate Parse(string json)
{
    var update = OverlayContract.Parse(Encoding.UTF8.GetBytes(json), out string error);
    Check(update != null && error == "", $"有効な入力を拒否した: {error}");
    return update!;
}

OverlayDisplay Display(OverlayState state, double now) =>
    OverlayContract.Describe(state, OverlayContract.GetTiming(state, now));

string[] invalid =
[
    "", "{", "[]", "null", "{}", """{"phase":true}""", """{"phase":"stale"}""",
    """{"phase":"waiting"}""", """{"phase":"waiting","phase_id":null}""",
    """{"phase":"waiting","phase_id":"  "}""",
    """{"phase":"waiting","phase_id":"\uD800"}""",
    """{"phase":"clear","phase":"searching"}""", """{"phase":"clear","extra":false}""",
    """{"phase":"clear","elapsed_s":"12"}""", """{"phase":"clear","elapsed_s":-0.1}""",
    """{"phase":"clear","elapsed_s":86401}""", """{"phase":"clear","elapsed_s":1e400}""",
    """{"phase":"clear","budget_s":1.2}""", """{"phase":"clear","budget_s":0}""",
    """{"phase":"clear","budget_s":86401}""", """{"phase":"clear","stale_after_s":0}""",
    """{"phase":"clear","stale_after_s":86401}""", """{"phase":"clear","stale_after_s":true}""",
    """{"phase":"clear","title":[]}""", """{"phase":"clear","title":"a\nb"}""",
    """{"phase":"clear","title":"a\u2028b"}""",
    """{"phase":"clear","steps":"手"}""", """{"phase":"clear","steps":["手",10]}""",
    """{"phase":"clear","steps":[""]}""", """{"phase":"clear","steps":["一","二","三","四",false]}""",
    """{"phase":"clear","steps":["手"],"current_step":1}""",
    """{"phase":"clear","steps":["手"],"current_step":-1}""",
    """{"phase":"clear","steps":["手"],"current_step":0.5}""",
    """{"phase":"clear","steps":[],"current_step":0}""",
    """{"phase":"executing","phase_id":"exec","steps":[]}""",
    JsonSerializer.Serialize(new { phase = "searching", phase_id = new string('x', 65) }),
    JsonSerializer.Serialize(new { phase = "clear", title = new string('x', 161) }),
    JsonSerializer.Serialize(new { phase = "clear", steps = new[] { new string('x', 161) } }),
    """{"phase":"clear"}""" + new string(' ', OverlayContract.MaxBodyBytes)
];
foreach (string json in invalid)
{
    Check(OverlayContract.Parse(Encoding.UTF8.GetBytes(json), out string error) == null && error.Length > 0,
        $"不正な入力を受理した: {json[..Math.Min(100, json.Length)]}");
}

string clearJson = """{"phase":"clear"}""";
Check(Parse(clearJson.PadRight(OverlayContract.MaxBodyBytes)).Phase == "clear", "本文上限ちょうどを受理する");
Parse(JsonSerializer.Serialize(new
{
    phase = "searching", phase_id = new string('x', 64), title = new string('文', 160),
    steps = new[] { new string('手', 160) }, elapsed_s = 86400, budget_s = 86400, stale_after_s = 86400
}));

var searching = Parse("""
    {"phase":"searching","phase_id":"search","elapsed_s":46.75,"budget_s":90,
     "steps":["[color=red]脳天割り+[/color] → <敵>","防御","ターン終了"],"stale_after_s":5}
    """);
var state = OverlayContract.Apply(null, searching, 100)!;
Check(Display(state, 100).ElapsedS == 46 && Display(state, 100.24).ElapsedS == 46, "秒数は小数点以下を切り捨てる");
var display = Display(state, 100.25);
Check(display.Phase == "searching" && display.Heading == "探索中 47 秒 / 90", "探索中の見出し");
Check(display.Title == "暫定の推奨" && display.Steps[0] == new OverlayStep(searching.Steps[0], "pending"),
    "探索中の推奨手は書式を含む文字列をそのまま返す");
Check(Display(state, 104.99).Phase == "searching", "期限の直前は探索中");
Check(Display(state, 105).Heading == "応答なし 0 秒", "期限に達すると応答なしの計時を始める");
display = Display(state, 113.9);
Check(display.Heading == "応答なし 8 秒" && display.Title == null && display.BudgetS == null,
    "応答なしの秒数は期限から数える");
Check(display.Steps.All(step => step.Style == "dimmed") && display.Steps[0].Text == searching.Steps[0],
    "応答なしでも最後の手順を薄く残す");

var refresh = Parse("""{"phase":"searching","phase_id":"search","elapsed_s":2,"steps":["新しい推奨"]}""");
var refreshed = OverlayContract.Apply(state, refresh, 108)!;
Check(Display(refreshed, 108).ElapsedS == 54 && Display(refreshed, 108).Phase == "searching",
    "同じ phase_id の再受信で計時を戻さず応答なしを解除する");
Check(Display(refreshed, 112.99).Phase == "searching" && Display(refreshed, 113).Phase == "stale",
    "応答なしの期限は最新の受信時刻から数える");
Check(Display(refreshed, 109).Heading == "探索中 55 秒" && Display(refreshed, 109).Steps[0].Text == "新しい推奨",
    "同じ phase_id で新しい手順を反映する");
var newerSample = OverlayContract.Apply(refreshed, refresh with { ElapsedS = 73.5 }, 110)!;
Check(Display(newerSample, 110.5).ElapsedS == 74, "送り手の秒数が進んでいれば最新の値に合わせる");

var executing = Parse("""
    {"phase":"executing","phase_id":"exec","elapsed_s":12,"current_step":1,"steps":["攻撃","防御","ターン終了"]}
    """);
state = OverlayContract.Apply(newerSample, executing, 200)!;
display = Display(state, 200);
Check(display.Heading == "実行中 2/3（12 秒）" && display.CurrentStep == 1 && display.StepCount == 3,
    "phase_id の切り替えで数え直し、見出しに 1 始まりの手順番号を表示する");
Check(display.Steps.Select(step => step.Style).SequenceEqual(new[] { "completed", "current", "pending" }),
    "実行済み、実行中、未実行の手を区別する");
var manySteps = Parse("""
    {"phase":"executing","phase_id":"exec","current_step":5,"steps":["一","二","三","四","五","六","七"]}
    """);
state = OverlayContract.Apply(state, manySteps, 201)!;
display = Display(state, 201);
Check(display.Steps.Select(step => step.Text).SequenceEqual(new[] { "三", "四", "五", "六" })
    && display.Steps[^1].Style == "current" && display.OmittedSteps == "…ほか 3 手" && display.StepCount == 7,
    "表示上限を超えた手をまとめ、現在の手を残す");
display = Display(state, 207);
Check(display.Steps.All(step => step.Style == "dimmed") && display.OmittedSteps == "…ほか 3 手"
    && display.CurrentStep == null, "応答なしでは直近の表示範囲を維持し、実行中の印を消す");
Check(Parse("""{"phase":"executing","phase_id":"exec","steps":["ターン終了"]}""").CurrentStep == 0,
    "実行中の current_step の既定値は先頭");

var waiting = Parse("""
    {"phase":"waiting","phase_id":"wait","elapsed_s":25,"title":"ポーションの判断〔端末で入力〕",
     "steps":["使う"],"stale_after_s":0.5}
    """);
state = OverlayContract.Apply(state, waiting, 300)!;
display = Display(state, 300.25);
Check(display.Heading == "判断待ち 25 秒" && display.Title == waiting.Title
    && display.Steps[0] == new OverlayStep("使う", "pending"), "判断待ちに判断の説明と推奨手を出す");
Check(Display(state, 300.5).Phase == "stale", "小数の応答期限を使う");

var samePhaseNewId = Parse("""{"phase":"waiting","phase_id":"next"}""");
state = OverlayContract.Apply(state, samePhaseNewId, 301)!;
display = Display(state, 301);
Check(display.Heading == "判断待ち 0 秒" && display.Title == "端末で入力" && display.Steps.Count == 0,
    "同じ phase でも phase_id が変われば省略時の 0 秒から数え直す");
Check(OverlayContract.Apply(state, Parse(clearJson), 302) == null, "clear で計時と内容を消す");

OverlayLayoutChecks.Run(Check);

Console.WriteLine($"OverlayContract: {checks} checks passed");
