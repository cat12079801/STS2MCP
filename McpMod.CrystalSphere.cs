using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Events.Custom.CrystalSphereEvent;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Events.Custom.CrystalSphere;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static readonly ConditionalWeakTable<NCrystalSphereScreen, string> CrystalSphereIds = new();
    private static readonly ConditionalWeakTable<CrystalSphereMinigame, List<Task>> CrystalSphereClicks = new();
    private static bool _crystalSphereTrackingAvailable;

    private sealed class CrystalSphereInput
    {
        internal Dictionary<string, NClickableControl> Tools { get; } = new();
        internal Dictionary<(int X, int Y), NCrystalSphereCell> Cells { get; } = new();
        internal NProceedButton? Proceed { get; set; }
    }

    private static void InstallCrystalSphereTracking()
    {
        var harmony = new Harmony("com.sts2mcp.crystal_sphere");
        try
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(CrystalSphereMinigame), nameof(CrystalSphereMinigame.CellClicked)),
                postfix: new HarmonyMethod(typeof(McpMod), nameof(TrackCrystalSphereClick)));
            _crystalSphereTrackingAvailable = true;
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[STS2 MCP] Crystal Sphere click tracking unavailable: {ex}");
        }
    }

    private static void TrackCrystalSphereClick(CrystalSphereMinigame __instance, Task __result)
    {
        // CellClicked decrements the count before the first await in ClearCell. Keep the
        // game's original task and wait for all outstanding clicks, including human input.
        if (__result.IsCompleted) return;
        var tasks = CrystalSphereClicks.GetOrCreateValue(__instance);
        tasks.RemoveAll(task => task.IsCompleted);
        tasks.Add(__result);
    }

    private static CrystalSphereMinigame? GetCrystalSphereMinigame(NCrystalSphereScreen screen)
        => GetInstanceFieldValue(screen, "_entity") as CrystalSphereMinigame;

    private static string GetCrystalSphereId(NCrystalSphereScreen screen)
        => CrystalSphereIds.GetValue(screen, _ => Guid.NewGuid().ToString("N"));

    private static bool SupportsCrystalSphereInputMatch(IRunState runState)
        => runState.GameMode == GameMode.Standard && runState.Players.Count == 1
            && RunManager.Instance.NetService.Type == NetGameType.Singleplayer && !CombatManager.Instance.IsInProgress;

    private static bool IsCrystalSphereForeground(NCrystalSphereScreen screen)
        => ReferenceEquals(NOverlayStack.Instance?.Peek(), screen) && IsNodeVisible(screen)
            && !IsMapScreenOpenOrVisible() && GetOpenModalNode() == null
            && ActiveScreenContext.Instance.IsCurrent(screen)
            && (Engine.GetMainLoop() is not SceneTree tree
                || (GetOpenRunSubmenu(tree.Root) == null && !IsAnyFtueVisible(tree.Root)));

    private static Dictionary<string, object?> BuildCrystalSphereState(NCrystalSphereScreen screen, RunState runState)
        => ObserveCrystalSphere(screen, runState, new CrystalSphereInput());

    private static Dictionary<string, object?> ObserveCrystalSphere(NCrystalSphereScreen screen,
        IRunState runState, CrystalSphereInput input)
    {
        var state = ReadCrystalSphereModel(screen, out var model);
        var cells = GetCrystalSphereCells(screen);
        var big = screen.GetNodeOrNull<NClickableControl>("%BigDivinationButton");
        var small = screen.GetNodeOrNull<NClickableControl>("%SmallDivinationButton");
        bool bigOutline = big?.GetNodeOrNull<Control>("%Outline")?.Visible == true;
        bool smallOutline = small?.GetNodeOrNull<Control>("%Outline")?.Visible == true;
        state["tool"] = bigOutline ? "big" : smallOutline ? "small" : "none";
        state["can_use_big_tool"] = big?.Visible == true;
        state["can_use_small_tool"] = small?.Visible == true;
        foreach (var (key, name) in new[]
        {
            ("instructions_title", "%InstructionsTitle"),
            ("instructions_description", "%InstructionsDescription"),
            ("divinations_left_text", "%DivinationsLeft")
        })
        {
            var text = screen.GetNodeOrNull<Control>(name)?.Get("text");
            if (text is { VariantType: not Variant.Type.Nil })
                state[key] = StripRichTextTags(text.Value.AsString());
        }

        Player? player = null;
        if (IsCrystalSphereForeground(screen))
        {
            string path = "local_player";
            try
            {
                player = LocalContext.GetMe(runState);
                state[CrystalSphereStandardSoloKey] = ReadCrystalSphereStandardSolo(runState, player, ref path);
            }
            catch (Exception ex)
            {
                Warn($"crystal_sphere.{CrystalSphereStandardSoloKey}.{path}", ex);
            }
        }
        bool resolving = model != null && (CrystalSphereClicks.TryGetValue(model, out var clicks)
            && clicks.Exists(task => !task.IsCompleted));
        bool acceptsInput = _crystalSphereTrackingAvailable && model != null && player != null
            && ReferenceEquals(model.Owner, player) && !CombatManager.Instance.IsInProgress
            && !RunManager.Instance.IsChangingRooms
            && !resolving && state["active_tool"] != null;
        if (acceptsInput && state["divinations_left"] is int count)
        {
            if (count > 0 && IsCompleteCrystalSphereBoard(cells, model!))
            {
                if (IsControlVisibleOrActionable(big)) input.Tools.Add("big", big!);
                if (IsControlVisibleOrActionable(small)) input.Tools.Add("small", small!);
                foreach (var cell in cells)
                    if (cell.Entity.IsHidden && IsControlVisibleOrActionable(cell))
                        input.Cells.Add((cell.Entity.X, cell.Entity.Y), cell);
            }
            else if (count == 0)
            {
                var proceed = screen.GetNodeOrNull<NProceedButton>("%ProceedButton");
                if (IsControlVisibleOrActionable(proceed)) input.Proceed = proceed;
            }
        }

        AddCrystalSphereBoard(state, cells, input);
        state["clickable_cells"] = input.Cells.Keys.Select(c => new Dictionary<string, object?>
        {
            ["x"] = c.X, ["y"] = c.Y
        }).ToList();
        state["enabled_tools"] = input.Tools.Keys.ToList();
        state["can_proceed"] = input.Proceed != null;
        state["closed_rewards"] = GetClosedCrystalSphereRewards(screen, runState);
        // Zero can precede both the reward overlay and the game's finished callback. When
        // tracking is unavailable, leave the input unknown instead of promising a transition.
        state["is_resolving"] = resolving || (acceptsInput && state["divinations_left"] is 0 && input.Proceed == null);
        state["input_id"] = null;
        if (input.Tools.Count == 0 && input.Cells.Count == 0 && input.Proceed == null)
            return state;

        try
        {
            if (!SupportsCrystalSphereInputMatch(runState))
                return state;

            var board = (List<Dictionary<string, object?>>)state["cells"]!;
            state["input_id"] = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                Sphere = state["sphere_id"], Player = player!.NetId, runState.CurrentActIndex, runState.TotalFloor,
                StandardSolo = state.GetValueOrDefault(CrystalSphereStandardSoloKey),
                Count = state["divinations_left"], Tool = state["active_tool"], Tools = state["enabled_tools"],
                Width = state["grid_width"], Height = state["grid_height"], Proceed = state["can_proceed"],
                Cells = board.Select(cell => new
                {
                    X = cell["x"], Y = cell["y"], Hidden = cell["is_hidden"], Clickable = cell["is_clickable"],
                    Item = cell.GetValueOrDefault("item_type"), Good = cell.GetValueOrDefault("is_good")
                }),
                Items = state["revealed_items"]
            })));
        }
        catch (Exception ex)
        {
            Warn("crystal_sphere.input_id", ex);
        }
        return state;
    }

    private static Dictionary<string, object?> ReadCrystalSphereModel(NCrystalSphereScreen screen, out CrystalSphereMinigame? model)
    {
        var state = new Dictionary<string, object?> { ["sphere_id"] = GetCrystalSphereId(screen) };
        Exception? modelError = null;
        CrystalSphereMinigame? observedModel = null;
        try { observedModel = GetCrystalSphereMinigame(screen); }
        catch (Exception ex) { modelError = ex; }
        model = observedModel;
        ReadInternalStateValue(state, "divinations_left",
            () => observedModel?.DivinationCount is int count && count >= 0 ? count
                : throw modelError ?? new InvalidOperationException("Crystal Sphere divination count is unavailable"), "crystal_sphere");
        ReadInternalStateValue(state, "active_tool", () => observedModel?.CrystalSphereTool switch
        {
            CrystalSphereMinigame.CrystalSphereToolType.Big => "big",
            CrystalSphereMinigame.CrystalSphereToolType.Small => "small",
            _ => throw modelError ?? new InvalidOperationException("Crystal Sphere has no known active tool")
        }, "crystal_sphere");
        return state;
    }

    private static List<NCrystalSphereCell> GetCrystalSphereCells(NCrystalSphereScreen screen)
        => FindAll<NCrystalSphereCell>(screen).OrderBy(c => c.Entity.Y).ThenBy(c => c.Entity.X).ToList();

    private static bool IsCompleteCrystalSphereBoard(List<NCrystalSphereCell> cells, CrystalSphereMinigame model)
    {
        var size = model.GridSize;
        return size.X > 0 && size.Y > 0 && cells.Count == size.X * size.Y
            && cells.All(c => c.Entity.X >= 0 && c.Entity.X < size.X && c.Entity.Y >= 0 && c.Entity.Y < size.Y)
            && cells.Select(c => (c.Entity.X, c.Entity.Y)).Distinct().Count() == cells.Count;
    }

    private static void AddCrystalSphereBoard(Dictionary<string, object?> state,
        List<NCrystalSphereCell> cells, CrystalSphereInput? input = null)
    {
        state["grid_width"] = cells.Count > 0 ? cells.Max(c => c.Entity.X) + 1 : 0;
        state["grid_height"] = cells.Count > 0 ? cells.Max(c => c.Entity.Y) + 1 : 0;
        state["cells"] = cells.Select(cell =>
        {
            var entity = cell.Entity;
            var row = new Dictionary<string, object?>
            {
                ["x"] = entity.X, ["y"] = entity.Y, ["is_hidden"] = entity.IsHidden
            };
            if (input != null)
            {
                row["is_clickable"] = input.Cells.ContainsKey((entity.X, entity.Y));
                row["is_highlighted"] = entity.IsHighlighted;
                row["is_hovered"] = entity.IsHovered;
            }
            if (!entity.IsHidden && entity.Item is { } item)
            {
                row["item_type"] = item.GetType().Name;
                row["is_good"] = item.IsGood;
            }
            return row;
        }).ToList();

        // NCrystalSphereScreen._Ready creates nodes for all items, even those under fog.
        // The only evidence for a visible rectangle is an already uncovered cell.
        state["revealed_items"] = cells.Where(c => !c.Entity.IsHidden).Select(c => c.Entity.Item)
            .OfType<CrystalSphereItem>()
            .Distinct().Select(item => new Dictionary<string, object?>
            {
                ["item_type"] = item.GetType().Name,
                ["x"] = item.Position.X, ["y"] = item.Position.Y,
                ["width"] = item.Size.X, ["height"] = item.Size.Y, ["is_good"] = item.IsGood
            }).ToList();
    }

    private static Dictionary<string, object?> ExecuteCrystalSphereAction(IRunState runState, string action,
        Dictionary<string, JsonElement> data)
    {
        bool guarded = data.TryGetValue("expected_crystal_sphere_input", out var expected);
        if (guarded && (expected.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(expected.GetString())))
            return Error("expected_crystal_sphere_input must be a non-empty string");
        if (NOverlayStack.Instance?.Peek() is not NCrystalSphereScreen screen)
            return Error("Crystal Sphere screen is not open");

        var input = new CrystalSphereInput();
        var state = ObserveCrystalSphere(screen, runState, input);
        string? inputId = state["input_id"] as string;
        if (guarded && (inputId == null || inputId != expected.GetString()))
            return Error("Crystal Sphere input changed; read current state before acting");

        var response = new Dictionary<string, object?>
        {
            ["status"] = "ok", ["action"] = action, ["input_id"] = inputId, ["sphere_id"] = state["sphere_id"]
        };
        switch (action)
        {
            case "crystal_sphere_set_tool":
                string? tool = TryReadStringParam(data, "tool");
                if (tool == null || !input.Tools.TryGetValue(tool, out var button))
                    return Error("Crystal Sphere tool is not available (expected enabled 'big' or 'small')");
                response["tool"] = tool;
                response["message"] = $"Setting Crystal Sphere tool to {tool}";
                button.ForceClick();
                break;
            case "crystal_sphere_click_cell":
                if (!data.TryGetValue("x", out var xValue) || xValue.ValueKind != JsonValueKind.Number
                    || !xValue.TryGetInt32(out int x) || !data.TryGetValue("y", out var yValue)
                    || yValue.ValueKind != JsonValueKind.Number || !yValue.TryGetInt32(out int y))
                    return Error("Crystal Sphere requires integer x and y coordinates");
                if (!input.Cells.TryGetValue((x, y), out var cell))
                    return Error($"Crystal Sphere cell ({x}, {y}) is not clickable");
                response["x"] = x;
                response["y"] = y;
                response["tool"] = state["active_tool"];
                response["message"] = $"Clicking Crystal Sphere cell ({x}, {y})";
                cell.EmitSignal(NClickableControl.SignalName.Released, cell);
                break;
            case "crystal_sphere_proceed":
                if (input.Proceed == null)
                    return Error("Crystal Sphere proceed button is not enabled");
                response["message"] = "Proceeding from Crystal Sphere";
                input.Proceed.ForceClick();
                break;
            default:
                return Error($"Unknown Crystal Sphere action: {action}");
        }
        return response;
    }
}
