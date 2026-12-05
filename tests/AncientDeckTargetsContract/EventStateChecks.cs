using System.Text.Json;
using MegaCrit.Sts2.Core.Events;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Events;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static void CheckEventBody()
    {
        foreach (bool multiplayer in new[] { false, true })
        {
            // メタデータの出典も検証できるよう、ダブルの ID・タイトル・型を区別する。
            var canonical = new EventModel(new("EVENT"), new("イベント名"));
            var local = new AncientEventModel(new("LOCAL"), new("ローカルの名前"));
            var room = new EventRoom(canonical, local);
            var uiRoom = new NEventRoom();
            NEventRoom.Instance = uiRoom;

            (JsonElement Event, JsonElement State) Read()
            {
                BeginStateWarnings();
                var evt = multiplayer ? BuildMultiplayerEventState(room, new RunState(), null, null)
                    : BuildEventState(room, null, null);
                var state = new Dictionary<string, object?> { ["event"] = evt };
                EndStateWarnings(state);
                var json = JsonSerializer.SerializeToElement(state, WireOptions);
                return (json.GetProperty("event"), json);
            }

            foreach (var (formatted, expected) in new[]
            {
                ("[b]初期ページ[/b]", "初期ページ"),
                ("中間ページ。展示品は[color=gold]バスタオル[/color]。", "中間ページ。展示品はバスタオル。"),
                ("終了ページ", "終了ページ")
            })
            {
                bool finished = expected == "終了ページ";
                local.Description = new LocString(formatted);
                uiRoom.Buttons = finished
                    ? [new(new EventOption(new("続ける"), new(""), IsProceed: true))]
                    : [new(new EventOption(new("後ろの候補"), new(""))), new(new EventOption(new("前の候補"), new("")))];

                var (evt, state) = Read();
                Check(canonical.Description is null && evt.GetProperty("body").GetString() == expected,
                    $"multiplayer={multiplayer}: local {expected}");
                Check(evt.GetProperty("event_id").GetString() == "EVENT"
                    && evt.GetProperty("event_name").GetString() == "イベント名"
                    && !evt.GetProperty("is_ancient").GetBoolean(), "canonical event metadata");
                Check(!state.TryGetProperty("warnings", out _), "available body needs no warning");
                var options = evt.GetProperty("options");
                Check(options.EnumerateArray().Select(option => option.GetProperty("index").GetInt32())
                    .SequenceEqual(finished ? new[] { 0 } : new[] { 0, 1 }), "indices follow UI buttons");
                Check(finished
                    ? options[0].GetProperty("title").GetString() == "続ける" && options[0].GetProperty("is_proceed").GetBoolean()
                    : options[0].GetProperty("title").GetString() == "後ろの候補"
                        && options[1].GetProperty("title").GetString() == "前の候補", "UI order and proceed");
            }

            room.FailLocalRead = true;
            CheckMissingBody(Read(), "InvalidOperationException");
            room.FailLocalRead = false;
            Check(Read().Event.GetProperty("body").GetString() == "終了ページ", "body read recovers after the getter throws");

            local.Description = null;
            CheckMissingBody(Read(), null);
            local.Description = new LocString("", FailFormatting: true);
            CheckMissingBody(Read(), "FormatException");
        }
        NEventRoom.Instance = null;
    }

    private static void CheckMissingBody((JsonElement Event, JsonElement State) read, string? exceptionType)
    {
        Check(read.Event.GetProperty("body").ValueKind == JsonValueKind.Null, "unavailable body stays null");
        Check(read.Event.GetProperty("options")[0].GetProperty("is_proceed").GetBoolean(), "unavailable body preserves proceed");
        Check(exceptionType is null
            ? !read.State.TryGetProperty("warnings", out _)
            : read.State.GetProperty("warnings")[0].GetString()!.StartsWith($"text in BuildEventState: {exceptionType}:"),
            "body exceptions use the state warning collector");
    }
}
