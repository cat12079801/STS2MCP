using System;
using System.Collections.Generic;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization.Fonts;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;

namespace STS2_MCP;

public static partial class McpMod
{
    private const string MapPotionLabelMapNode = "TheMap";

    private sealed class MapPotionLabelOverlay : IDisposable
    {
        private readonly Control _root = new()
        {
            Visible = false,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            FocusMode = Control.FocusModeEnum.None
        };
        private readonly List<(Label Label, NMapPoint Point)> _labels = new();
        private Label _legend = null!;

        private MapPotionLabelOverlay(string inputId) => InputId = inputId;

        public string InputId { get; }

        public static MapPotionLabelOverlay Prepare(NMapScreen screen, string inputId,
            List<(MapPotionLabelSpec Spec, NMapPoint Point)> specs)
        {
            var overlay = new MapPotionLabelOverlay(inputId);
            try
            {
                var font = FontManager.GetSubstituteFont("jpn", FontType.Bold);
                foreach (var (spec, point) in specs)
                    overlay._labels.Add((overlay.AddLabel(spec.Text, 24, font), point));
                overlay._legend = overlay.AddLabel("ポーション報酬・通常率\n？マスとイベント戦は予測の対象外", 18, font);
                overlay._legend.HorizontalAlignment = HorizontalAlignment.Center;
                // Draw right above the map contents (NMapScreen._Ready: GetNode<Control>("TheMap")) with the default
                // ZIndex, so the screen's own legend, back button and drawing tools, and the later global UI
                // (top bar, hover tips, capstone screens), stay in front. Not a child of TheMap: the share
                // button captures that node (NMapScreen._shareButton.Initialize(this, _mapContainer, ...)).
                var theMap = screen.GetNodeOrNull<Control>(MapPotionLabelMapNode)
                    ?? throw new InvalidOperationException("NMapScreen has no TheMap node");
                screen.AddChild(overlay._root);
                screen.MoveChild(overlay._root, theMap.GetIndex() + 1);
                if (!overlay.TryLayout(screen))
                    throw new InvalidOperationException("Map potion label positions are unavailable");
                return overlay;
            }
            catch
            {
                overlay.Dispose();
                throw;
            }
        }

        private Label AddLabel(string text, int fontSize, Font? font)
        {
            var label = new Label();
            _root.AddChild(label);
            label.Text = text;
            label.MouseFilter = Control.MouseFilterEnum.Ignore;
            label.FocusMode = Control.FocusModeEnum.None;
            if (font != null)
                label.AddThemeFontOverride("font", font);
            label.AddThemeFontSizeOverride("font_size", fontSize);
            label.AddThemeColorOverride("font_color", new Color(1f, 0.96f, 0.78f));
            label.AddThemeColorOverride("font_outline_color", new Color(0.10f, 0.07f, 0.05f));
            label.AddThemeConstantOverride("outline_size", 6);
            return label;
        }

        public bool TryLayout(NMapScreen screen)
        {
            if (!IsLiveNode(_root) || !_root.IsInsideTree() || !IsLiveNode(_legend))
                return false;
            var rootToViewport = _root.GetGlobalTransformWithCanvas();
            float determinant = rootToViewport.Determinant();
            if (!rootToViewport.IsFinite() || !float.IsFinite(determinant) || determinant == 0f)
                return false;
            var toRoot = rootToViewport.AffineInverse();
            var viewport = _root.GetViewportRect();

            foreach (var (label, point) in _labels)
            {
                if (!IsLiveNode(label) || !IsLiveNode(point) || !point.IsInsideTree() || !screen.IsAncestorOf(point))
                    return false;
                var pointToViewport = point.GetGlobalTransformWithCanvas();
                var pointToRoot = toRoot * pointToViewport;
                var scale = new Vector2(pointToRoot.X.Length(), pointToRoot.Y.Length());
                var size = label.GetMinimumSize();
                var position = toRoot * MapPotionLabelPosition(pointToViewport, point.PivotOffset, point.Size, size, viewport);
                if (!position.IsFinite() || !scale.IsFinite() || scale.X <= 0f || scale.Y <= 0f)
                    return false;
                label.Size = size;
                label.Scale = scale;
                label.Position = position;
            }

            _legend.Size = _legend.GetMinimumSize();
            _legend.Position = toRoot * new Vector2(viewport.GetCenter().X, viewport.End.Y)
                - new Vector2(_legend.Size.X * 0.5f, _legend.Size.Y + 30);
            return _legend.Position.IsFinite();
        }

        public void SetVisible(bool visible)
        {
            if (IsLiveNode(_root) && _root.Visible != visible)
                _root.Visible = visible;
        }

        public void Dispose()
        {
            if (!IsLiveNode(_root))
                return;
            _root.Hide();
            _root.QueueFree();
        }
    }

    [HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.Close))]
    private static class MapPotionLabelsOnClose
    {
        private static void Prefix(NMapScreen __instance) => HideMapPotionLabels(__instance);
    }

    [HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.Open))]
    private static class MapPotionLabelsOnOpen
    {
        private static void Postfix(NMapScreen __instance) => RefreshMapPotionLabels(__instance);
    }

    [HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.SetMap))]
    private static class MapPotionLabelsOnSetMap
    {
        private static void Prefix(NMapScreen __instance) => ForgetMapPotionLabels(__instance);
    }

    [HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen.TravelToMapCoord))]
    private static class MapPotionLabelsOnTravel
    {
        private static void Prefix(NMapScreen __instance) => ForgetMapPotionLabels(__instance);
    }

    [HarmonyPatch(typeof(NMapScreen), nameof(NMapScreen._Process))]
    private static class MapPotionLabelsOnProcess
    {
        private static void Postfix(NMapScreen __instance) => RefreshMapPotionLabels(__instance);
    }
}
