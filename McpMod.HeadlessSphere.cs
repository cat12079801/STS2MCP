using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

/// <summary>The Crystal Sphere board from its model. NCrystalSphereScreen only mirrors it (ObserveCrystalSphere).</summary>
public static partial class McpMod
{
    private static Dictionary<string, object?>? _headlessSphereRewards;

    /// <summary>The same board, ID and closed rewards the live screen reports.</summary>
    public static void AttachHeadlessSphere(Dictionary<string, object?> result, RunState run, CrystalSphereMinigame model)
    {
        int count = model.DivinationCount;
        var state = HeadlessSphereBoard(model, input: count > 0);
        state["tool"] = state["active_tool"];
        state["can_use_big_tool"] = state["can_use_small_tool"] = count > 0;
        LocString Text(string key) => new("events", "CRYSTAL_SPHERE.minigame." + key);
        state["instructions_title"] = StripRichTextTags(Text("instructions.title").GetFormattedText());
        state["instructions_description"] = StripRichTextTags(Text("instructions.description").GetFormattedText());
        var left = Text("divinationsRemain");
        left.Add("Count", count);
        state["divinations_left_text"] = StripRichTextTags(left.GetFormattedText());
        string path = "local_player";
        var player = LocalContext.GetMe(run);
        state[CrystalSphereStandardSoloKey] = ReadCrystalSphereStandardSolo(run, player, ref path);
        state["clickable_cells"] = ((List<Dictionary<string, object?>>)state["cells"]!).Where(cell => cell["is_clickable"] is true)
            .Select(cell => new Dictionary<string, object?> { ["x"] = cell["x"], ["y"] = cell["y"] }).ToList();
        state["enabled_tools"] = count > 0 ? new List<string> { "big", "small" } : new List<string>();
        state["can_proceed"] = count == 0;
        state["closed_rewards"] = _headlessSphereRewards;
        state["is_resolving"] = false;
        var board = (List<Dictionary<string, object?>>)state["cells"]!;
        state["input_id"] = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Sphere = state["sphere_id"], Player = player!.NetId, run.CurrentActIndex, run.TotalFloor,
            StandardSolo = state[CrystalSphereStandardSoloKey],
            Count = state["divinations_left"], Tool = state["active_tool"], Tools = state["enabled_tools"],
            Width = state["grid_width"], Height = state["grid_height"], Proceed = state["can_proceed"],
            Cells = board.Select(cell => new
            {
                X = cell["x"], Y = cell["y"], Hidden = cell["is_hidden"], Clickable = cell["is_clickable"],
                Item = cell.GetValueOrDefault("item_type"), Good = cell.GetValueOrDefault("is_good")
            }),
            Items = state["revealed_items"]
        })));
        result["crystal_sphere"] = state;
    }

    private static Dictionary<string, object?> HeadlessSphereBoard(CrystalSphereMinigame model, bool? input)
    {
        var size = model.GridSize;
        var cells = Enumerable.Range(0, size.Y).SelectMany(y => Enumerable.Range(0, size.X).Select(x => model.cells[x, y])).ToList();
        return new()
        {
            ["sphere_id"] = HeadlessId(model),
            ["divinations_left"] = model.DivinationCount,
            ["active_tool"] = model.CrystalSphereTool == CrystalSphereMinigame.CrystalSphereToolType.Big ? "big" : "small",
            ["grid_width"] = size.X,
            ["grid_height"] = size.Y,
            ["cells"] = cells.Select(cell =>
            {
                var row = new Dictionary<string, object?> { ["x"] = cell.X, ["y"] = cell.Y, ["is_hidden"] = cell.IsHidden };
                if (input is { } open)
                {
                    row["is_clickable"] = open && cell.IsHidden;
                    row["is_highlighted"] = cell.IsHighlighted;
                    row["is_hovered"] = cell.IsHovered;
                }
                if (!cell.IsHidden && cell.Item is { } item)
                {
                    row["item_type"] = item.GetType().Name;
                    row["is_good"] = item.IsGood;
                }
                return row;
            }).ToList(),
            // Only an uncovered cell shows that an item is there.
            ["revealed_items"] = cells.Where(cell => !cell.IsHidden && cell.Item != null).Select(cell => cell.Item!).Distinct()
                .Select(item => new Dictionary<string, object?>
                {
                    ["item_type"] = item.GetType().Name,
                    ["x"] = item.Position.X, ["y"] = item.Position.Y,
                    ["width"] = item.Size.X, ["height"] = item.Size.Y, ["is_good"] = item.IsGood
                }).ToList()
        };
    }

    public static string? HeadlessSphereSession => _rewardSession.SessionId;

    public static void ResetHeadlessSphere() => _headlessSphereRewards = null;

    /// <summary>Marks rewards (or their card choice) opened by the sphere.</summary>
    public static void AttachHeadlessSphereRewards(Dictionary<string, object?> state, CrystalSphereMinigame model)
    {
        if (state.GetValueOrDefault("rewards") is Dictionary<string, object?> rewards)
        {
            rewards["reward_session_id"] = _rewardSession.SessionId;
            rewards["crystal_sphere_origin"] = HeadlessSphereBoard(model, input: null);
        }
        if (state.GetValueOrDefault("card_reward") is Dictionary<string, object?> cards)
            cards["reward_session_id"] = _rewardSession.SessionId;
    }

    /// <summary>Keeps what SaveClosedCrystalSphereRewards keeps when the sphere's rewards close.</summary>
    public static void SaveHeadlessSphereRewards()
    {
        if (_rewardSession.SessionId is { } id)
            _headlessSphereRewards = new() { ["reward_session_id"] = id, ["selection_history"] = _rewardSession.SnapshotCompleted() };
    }

    /// <summary>Checks one sphere input; the host performs it.</summary>
    public static Dictionary<string, object?> HeadlessSphereAction(CrystalSphereMinigame model, Dictionary<string, object?> section, string action,
        Dictionary<string, JsonElement> data)
    {
        if (data.TryGetValue("expected_crystal_sphere_input", out var expected) && expected.GetString() != section["input_id"] as string)
            return Error("Crystal Sphere input changed; read current state before acting");
        var response = new Dictionary<string, object?>
        {
            ["status"] = "ok", ["action"] = action, ["input_id"] = section["input_id"], ["sphere_id"] = section["sphere_id"]
        };
        switch (action)
        {
            case "crystal_sphere_set_tool":
                if (TryReadStringParam(data, "tool") is not ("big" or "small") || model.DivinationCount == 0)
                    return Error("Crystal Sphere tool is not available (expected enabled 'big' or 'small')");
                response["tool"] = TryReadStringParam(data, "tool");
                response["message"] = $"Setting Crystal Sphere tool to {response["tool"]}";
                break;
            case "crystal_sphere_click_cell":
                if (!data.TryGetValue("x", out var xValue) || !xValue.TryGetInt32(out int x)
                    || !data.TryGetValue("y", out var yValue) || !yValue.TryGetInt32(out int y))
                    return Error("Crystal Sphere requires integer x and y coordinates");
                if (model.DivinationCount == 0 || x < 0 || y < 0 || x >= model.GridSize.X || y >= model.GridSize.Y || !model.cells[x, y].IsHidden)
                    return Error($"Crystal Sphere cell ({x}, {y}) is not clickable");
                response["x"] = x;
                response["y"] = y;
                response["tool"] = section["active_tool"];
                response["message"] = $"Clicking Crystal Sphere cell ({x}, {y})";
                break;
            case "crystal_sphere_proceed":
                if (model.DivinationCount > 0) return Error("Crystal Sphere proceed button is not enabled");
                response["message"] = "Proceeding from Crystal Sphere";
                break;
            default:
                return Error($"Unknown Crystal Sphere action: {action}");
        }
        return response;
    }
}
