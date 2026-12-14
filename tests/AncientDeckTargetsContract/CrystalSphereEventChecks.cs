using System.Text;
using System.Text.Json;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void CheckCrystalSphereStandardSolo()
    {
        var run = new RunState();
        var player = new Player(new CardPile([])) { RunState = run };
        var other = new Player(new CardPile([])) { RunState = run };
        run.Players = [player];
        var canonical = new CrystalSphere();
        var local = new CrystalSphere() { CanonicalInstance = canonical, Owner = player, Description = new("占い") };
        var room = new EventRoom(canonical, local);
        run.CurrentRoom = room;
        var uncover = new EventOption(new("占う"), new("67ゴールドを支払う。3回占う。"))
        { TextKey = "CRYSTAL_SPHERE.pages.INITIAL.options.UNCOVER_FUTURE" };
        var payment = new EventOption(new("後払い"), new("負債を1枚獲得。6回占う。"))
        { TextKey = "CRYSTAL_SPHERE.pages.INITIAL.options.PAYMENT_PLAN" };
        var uncoverButton = new NEventOptionButton(uncover) { Event = local };
        var paymentButton = new NEventOptionButton(payment) { Event = local };
        local.CurrentOptions = [uncover, payment];
        var ui = new NEventRoom { Buttons = [uncoverButton, paymentButton] };
        NEventRoom.Instance = ui;
        ActiveScreenContext.Instance.Current = ui;
        var manager = RunManager.Instance;

        (JsonElement Event, JsonElement State, string Markdown) Read(bool multiplayer = false, bool hasPlayer = true)
        {
            BeginStateWarnings();
            var live = multiplayer ? BuildMultiplayerEventState(run.CurrentRoom!, run, hasPlayer ? player : null, null)
                : BuildEventState(run.CurrentRoom!, run, hasPlayer ? player : null, null);
            var state = new Dictionary<string, object?> { ["event"] = live };
            EndStateWarnings(state);
            var markdown = new StringBuilder();
            FormatEventMarkdown(markdown, live);
            return (JsonSerializer.SerializeToElement(live, WireOptions),
                JsonSerializer.SerializeToElement(state, WireOptions), markdown.ToString());
        }

        void CheckVerdict(bool expected, string name, bool multiplayer = false)
        {
            var result = Read(multiplayer);
            Check(result.Event.GetProperty("standard_solo").GetBoolean() == expected, name);
            Check(result.Markdown.Contains($"Standard solo: {(expected ? "true" : "false")}", StringComparison.Ordinal),
                $"{name} uses the same verdict in Markdown");
            Check(!result.State.TryGetProperty("warnings", out _), $"{name} has no read warning");
        }

        void CheckUnavailable(string path, bool hasPlayer = true)
        {
            var result = Read(hasPlayer: hasPlayer);
            Check(!result.Event.TryGetProperty("standard_solo", out _) && !result.Markdown.Contains("Standard solo:"),
                $"unreadable {path} omits the verdict");
            Check(result.State.GetProperty("warnings").EnumerateArray().Any(warning =>
                    warning.GetString()!.StartsWith($"event.standard_solo.{path}: ", StringComparison.Ordinal)),
                $"unreadable {path} leaves a reason");
        }

        void CheckOmitted(string name)
        {
            var result = Read();
            Check(!result.Event.TryGetProperty("standard_solo", out _) && !result.Markdown.Contains("Standard solo:")
                && !result.State.TryGetProperty("warnings", out _), $"{name} retains the original output shape");
        }

        CheckVerdict(true, "standard singleplayer");
        var options = Read().Event.GetProperty("options");
        Check(options[0].GetProperty("text_key").GetString() == uncover.TextKey
            && options[1].GetProperty("text_key").GetString() == payment.TextKey
            && options[0].GetProperty("description").GetString() == uncover.Description.Text
            && options[1].GetProperty("description").GetString() == payment.Description.Text
            && options[0].EnumerateObject().Count() == 9 && options[1].EnumerateObject().Count() == 9,
            "initial rows preserve the original keys and resolved descriptions without adding any price field");
        Check(uncoverButton.Clicks == 0 && paymentButton.Clicks == 0 && !uncover.WasChosen && !payment.WasChosen,
            "repeated GETs leave both buttons and options untouched");

        run.IsCustomGame = true;
        CheckVerdict(false, "custom Standard with no modifiers");
        run.IsCustomGame = false;
        run.Modifiers = [new OtherRelic()];
        CheckVerdict(false, "Standard with a modifier and no custom flag");
        run.Modifiers = [];
        foreach (var mode in new[] { GameMode.Daily, GameMode.Dread, GameMode.Blitz })
        {
            run.GameMode = mode;
            CheckVerdict(false, $"{mode} mode");
        }
        Check(!Read().Event.GetProperty("options")[0].TryGetProperty("text_key", out _),
            "Blitz retains its original option rows");
        run.GameMode = GameMode.Standard;
        run.Players = [player, other];
        CheckVerdict(false, "two players with singleplayer network type");
        run.Players = [other];
        CheckVerdict(false, "sole run player does not match the event owner");
        run.Players = [player];
        foreach (var type in new[] { NetGameType.Host, NetGameType.Client, NetGameType.Replay, NetGameType.None })
        {
            manager.NetService.Type = type;
            CheckVerdict(false, $"{type} connection with one player", multiplayer: type is NetGameType.Host or NetGameType.Client);
        }
        manager.NetService.Type = NetGameType.Singleplayer;

        var service = manager.NetService;
        manager.NetService = null!;
        CheckUnavailable("net_service");
        manager.NetService = service;
        run.Modifiers = null!;
        CheckUnavailable("run.modifiers");
        run.Modifiers = [];
        CheckUnavailable("owner", hasPlayer: false);
        local.Owner = other;
        CheckUnavailable("owner");
        local.Owner = player;
        room.FailLocalRead = true;
        CheckUnavailable("local_event");
        room.FailLocalRead = false;
        var pending = new CrystalSphere() { CanonicalInstance = canonical, Owner = player };
        room.LocalEvent = pending;
        uncoverButton.Event = paymentButton.Event = pending;
        CheckUnavailable("current_options");
        Check(!pending.HasInitializedOptions, "a failed GET does not initialize the model option list");
        room.LocalEvent = local;
        uncoverButton.Event = paymentButton.Event = local;
        CheckVerdict(true, "recovered initial page");

        paymentButton.Visible = false;
        CheckOmitted("hidden row");
        paymentButton.Visible = true;
        paymentButton.IsEnabled = false;
        CheckOmitted("disabled row");
        paymentButton.IsEnabled = true;
        ActiveScreenContext.Instance.Current = null;
        CheckOmitted("covered event with buttons still visible");
        ActiveScreenContext.Instance.Current = ui;
        payment.WasChosen = true;
        CheckOmitted("choice in progress");
        payment.WasChosen = false;
        ui.Buttons = [uncoverButton];
        CheckOmitted("partial page");
        var duplicate = payment with { TextKey = uncover.TextKey };
        local.CurrentOptions = [uncover, duplicate];
        ui.Buttons = [uncoverButton, new NEventOptionButton(duplicate) { Event = local }];
        CheckOmitted("duplicate key");
        local.CurrentOptions = [uncover, payment];
        ui.Buttons = [uncoverButton, paymentButton];
        manager.IsChangingRooms = true;
        CheckOmitted("room transition");
        manager.IsChangingRooms = false;

        var next = uncover with { TextKey = "CRYSTAL_SPHERE.pages.NEXT.options.NEXT" };
        local.CurrentOptions = [next, payment];
        ui.Buttons = [new NEventOptionButton(next) { Event = local }, paymentButton];
        CheckOmitted("a matched two-row page with a different choice key");

        void CheckBasePage(string id, string name, bool proceed)
        {
            var current = run.CurrentRoom!.LocalMutableEvent;
            var row = current.CurrentOptions[0];
            var result = Read();
            var baseOption = new Dictionary<string, object?>
            {
                ["index"] = 0, ["title"] = "進む", ["description"] = "次へ", ["is_locked"] = false,
                ["is_proceed"] = proceed, ["was_chosen"] = false, ["will_kill_player"] = null,
                ["keywords"] = Array.Empty<object>()
            };
            if (!proceed)
                baseOption["text_key"] = row.TextKey;
            var baseJson = JsonSerializer.SerializeToElement(new { @event = new
            {
                event_id = id, event_name = name, is_ancient = false, in_dialogue = false, body = "次のページ",
                options = new[] { baseOption }
            } }, WireOptions);
            Check(JsonElement.DeepEquals(result.State, baseJson), $"{id} has the complete base JSON shape and values");
            var tag = proceed ? " (PROCEED)" : "";
            var keyLine = proceed ? "" : $"  - Option key: `{row.TextKey}`\n";
            Check(result.Markdown == $"## Event: {name}\n\n### Options\n- [0] **進む**{tag} - 次へ\n{keyLine}\n",
                $"{id} Markdown matches base");
            var action = ExecuteChooseEventOption(new() { ["index"] = JsonSerializer.SerializeToElement(0) });
            Check(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(action, WireOptions),
                    JsonSerializer.SerializeToElement(new { status = "ok", message = "Choosing event option: 進む" }))
                && ui.Buttons[0].Clicks == 1, $"{id} keeps the existing response and clicks the same button once");
        }

        var proceed = new EventOption(new("進む"), new("次へ"), IsProceed: true);
        local.Description = new("次のページ");
        local.IsFinished = true;
        local.CurrentOptions = [proceed];
        ui.Buttons = [new NEventOptionButton(proceed) { Event = local }];
        CheckBasePage("CRYSTAL_SPHERE", "水晶玉", proceed: true);

        // The same initial keys alone must not authorize a different game class.
        var otherCanonical = new EventModel(canonical.Id, new("別イベント"));
        var otherLocal = new EventModel(otherCanonical.Id, otherCanonical.Title)
        { CanonicalInstance = otherCanonical, Owner = player, CurrentOptions = [uncover, payment] };
        run.CurrentRoom = new EventRoom(otherCanonical, otherLocal);
        uncoverButton.Event = paymentButton.Event = otherLocal;
        ui.Buttons = [uncoverButton, paymentButton];
        CheckOmitted("another event class with identical initial keys");
        var realOther = new EventModel(new("OTHER"), new("別イベント"));
        var otherPage = proceed with { IsProceed = false, TextKey = "OTHER.pages.INITIAL.options.NEXT" };
        var realOtherLocal = new EventModel(realOther.Id, realOther.Title)
        { CanonicalInstance = realOther, Owner = player, CurrentOptions = [otherPage], Description = new("次のページ") };
        run.CurrentRoom = new EventRoom(realOther, realOtherLocal);
        ui.Buttons = [new NEventOptionButton(otherPage) { Event = realOtherLocal }];
        CheckBasePage("OTHER", "別イベント", proceed: false);
        ActiveScreenContext.Instance.Current = null;
        NEventRoom.Instance = null;
    }
}
