using System;
using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Nodes.HoverTips;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Settings;

namespace STS2_MCP;

public static partial class McpMod
{
    private const string OverlaySettingsPath = "user://sts2_mcp_overlay.cfg";
    private const string OverlaySettingsLine = "CombatOverlay";
    private const string OverlaySettingsTitle = "Auto-Combat Overlay";
    private static bool _combatOverlayEnabled = true;
    private static NFastModeTickbox? _instantModeTickbox;
    private static NFastModeTickbox? _originalFastModeTickbox;

    private static void LoadOverlayPreference()
    {
        using var config = new ConfigFile();
        if (config.Load(OverlaySettingsPath) == Godot.Error.Ok)
        {
            var value = config.GetValue("overlay", "enabled", true);
            _combatOverlayEnabled = value.VariantType != Variant.Type.Bool || value.AsBool();
        }
    }

    private static void SetOverlayPreference(bool enabled)
    {
        _combatOverlayEnabled = enabled;
        using var config = new ConfigFile();
        config.SetValue("overlay", "enabled", enabled);
        var result = config.Save(OverlaySettingsPath);
        if (result != Godot.Error.Ok)
            GD.PrintErr($"[STS2 MCP] Combat overlay preference could not be saved: {result}");
    }

    private static bool IsInSettingsLine(Node node, string name)
    {
        var current = node;
        while (current != null)
        {
            if (current.Name == name) return true;
            current = current.GetParent();
        }
        return false;
    }

    private static T? FindChildOfType<T>(Node parent) where T : class
    {
        foreach (var child in parent.GetChildren())
        {
            if (child is T typed) return typed;
            if (child is Node childNode)
            {
                var found = FindChildOfType<T>(childNode);
                if (found != null) return found;
            }
        }
        return null;
    }

    private static void InjectModSettingsCheckboxes(NSettingsScreen settingsScreen)
    {
        _instantModeTickbox = null;
        _originalFastModeTickbox = null;

        var panel = settingsScreen.GetNode<NSettingsPanel>("%GeneralSettings");
        var content = panel.Content;
        var fastModeLine = content.GetNodeOrNull("FastMode");
        if (fastModeLine == null)
        {
            GD.PrintErr("[STS2 MCP] Could not find FastMode settings line");
            return;
        }

        _originalFastModeTickbox = FindChildOfType<NFastModeTickbox>(fastModeLine);

        int index = fastModeLine.GetIndex();
        var instantLine = AddSettingsLine(fastModeLine, index + 1, "InstantMode", "Instant Mode");
        _instantModeTickbox = FindChildOfType<NFastModeTickbox>(instantLine);
        AddSettingsLine(fastModeLine, index + 2, OverlaySettingsLine, OverlaySettingsTitle);
        panel.Call(NSettingsPanel.MethodName.UpdateNavigation);
        panel.Call(NSettingsPanel.MethodName.RefreshSize);

        GD.Print("[STS2 MCP] Instant Mode and Auto-Combat Overlay checkboxes injected into settings");
    }

    private static Node AddSettingsLine(Node source, int index, string name, string text)
    {
        var line = source.Duplicate();
        line.Name = name;
        var content = source.GetParent();
        content.AddChild(line);
        content.MoveChild(line, index);
        var label = line.GetNodeOrNull<MegaRichTextLabel>("Label");
        if (label != null) label.Text = text;
        return line;
    }

    // --- Harmony Patches ---

    [HarmonyPatch(typeof(NSettingsScreen), "_Ready")]
    static class SettingsScreenReadyPatch
    {
        static void Postfix(NSettingsScreen __instance)
        {
            try { InjectModSettingsCheckboxes(__instance); }
            catch (Exception ex) { GD.PrintErr($"[STS2 MCP] Settings UI injection failed: {ex}"); }
        }
    }

    [HarmonyPatch(typeof(NFastModeTickbox), nameof(NFastModeTickbox.SetFromSettings))]
    static class FastModeSetFromSettingsPatch
    {
        static bool Prefix(NFastModeTickbox __instance)
        {
            if (IsInSettingsLine(__instance, OverlaySettingsLine))
            {
                __instance.IsTicked = _combatOverlayEnabled;
                return false;
            }
            if (!IsInSettingsLine(__instance, "InstantMode")) return true;
            __instance.IsTicked = SaveManager.Instance.PrefsSave.FastMode == FastModeType.Instant;
            return false;
        }
    }

    [HarmonyPatch(typeof(NFastModeTickbox), "OnTick")]
    static class FastModeOnTickPatch
    {
        static bool Prefix(NFastModeTickbox __instance)
        {
            if (IsInSettingsLine(__instance, OverlaySettingsLine))
            {
                SetOverlayPreference(true);
                return false;
            }
            if (!IsInSettingsLine(__instance, "InstantMode")) return true;
            // Instant Mode turned on
            SaveManager.Instance.PrefsSave.FastMode = FastModeType.Instant;
            // Ensure the original Fast Mode checkbox also shows ticked
            if (_originalFastModeTickbox != null && !_originalFastModeTickbox.IsTicked)
                _originalFastModeTickbox.IsTicked = true;
            return false;
        }
    }

    [HarmonyPatch(typeof(NFastModeTickbox), "OnUntick")]
    static class FastModeOnUntickPatch
    {
        static bool Prefix(NFastModeTickbox __instance)
        {
            if (IsInSettingsLine(__instance, OverlaySettingsLine))
            {
                SetOverlayPreference(false);
                return false;
            }
            if (!IsInSettingsLine(__instance, "InstantMode")) return true;
            // Instant Mode turned off - fall back to Fast
            SaveManager.Instance.PrefsSave.FastMode = FastModeType.Fast;
            return false;
        }

        static void Postfix(NFastModeTickbox __instance)
        {
            // Only for the ORIGINAL Fast Mode tickbox being unticked (→ Normal)
            if (IsInSettingsLine(__instance, "InstantMode") || IsInSettingsLine(__instance, OverlaySettingsLine)) return;
            if (_instantModeTickbox != null && _instantModeTickbox.IsTicked)
                _instantModeTickbox.IsTicked = false;
        }
    }

    [HarmonyPatch(typeof(NFastModeHoverTip), "_Ready")]
    static class ModSettingsHoverTipPatch
    {
        static void Postfix(NFastModeHoverTip __instance)
        {
            bool isOverlay = IsInSettingsLine(__instance, OverlaySettingsLine);
            if (!isOverlay && !IsInSettingsLine(__instance, "InstantMode")) return;

            // Build a HoverTip with custom strings via reflection
            // (HoverTip is a record struct; Title/Description have private setters)
            object boxed = (object)default(HoverTip);
            var ht = typeof(HoverTip);
            ht.GetProperty("Id")!.SetValue(boxed, isOverlay ? "sts2mcp_combat_overlay" : "sts2mcp_instant_mode");
            ht.GetProperty("Title")!.GetSetMethod(true)!
                .Invoke(boxed, [isOverlay ? OverlaySettingsTitle : "Instant Mode"]);
            string description = isOverlay
                ? "Show auto-combat status and suggested moves in the upper-right corner during combat."
                : "This option is added by the STS2MCP mod.\n" +
                    "When enabled, most in-game animations will become instant.\n" +
                    "Can reduce token usage as get-state calls will no longer receive an intermediate state.";
            ht.GetProperty("Description")!.GetSetMethod(true)!
                .Invoke(boxed, [description]);

            // Replace the _hoverTip field set by the original _Ready
            typeof(NFastModeHoverTip)
                .GetField("_hoverTip", BindingFlags.NonPublic | BindingFlags.Instance)
                ?.SetValue(__instance, (IHoverTip)boxed);
        }
    }
}
