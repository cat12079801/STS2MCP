using System;

namespace STS2_MCP;

internal readonly record struct OverlayBounds(float Left, float Top, float Right, float Bottom)
{
    internal bool HasArea => Right > Left && Bottom > Top;
}

internal readonly record struct OverlayRows(string Phase, int TitleRows, int AvailableSteps, int TotalSteps, int CurrentRow)
{
    internal static OverlayRows FromDisplay(OverlayDisplay display)
    {
        int titleRows = display.Title == null ? 0 : display.Phase == "waiting" ? 2 : 1;
        int currentRow = -1;
        for (int row = 0; row < display.Steps.Count; row++)
        {
            if (display.Steps[row].Style == "current")
                currentRow = row;
        }
        return new(display.Phase, titleRows, display.Steps.Count, display.StepCount, currentRow);
    }
}

internal readonly record struct OverlayPlacement(
    float Left, float Top, float Width, float Height, float Scale, int FirstStep, int VisibleSteps, int OmittedSteps);

internal static class OverlayLayout
{
    internal const float Padding = 8;
    internal const float RowHeight = 28;
    internal const float HeadingHeight = 31;
    internal const float MinScale = 0.85f;
    private const float Gap = 4;
    private const float WidthFraction = 280f / 1920;

    // v0.114.0 intent.tscn centers the icon at (30, 31). The intent atlas frames are at most 72 x 72.
    // NIntent._Process only moves the holder, by -(sin(t) * 10 + 8) on Y.
    private const float IntentHalfSize = 36;
    private const float IntentMaxRise = 18;

    internal static OverlayBounds IntentBounds(float width, float height) => new(
        30 - IntentHalfSize, 31 - IntentHalfSize - IntentMaxRise,
        Math.Max(width, 30 + IntentHalfSize), Math.Max(height, 31 + IntentHalfSize + 2));

    internal static OverlayBounds PanelArea(OverlayBounds viewport, float right, float top)
    {
        right = Math.Clamp(right, viewport.Left, viewport.Right);
        float width = (viewport.Right - viewport.Left) * WidthFraction;
        return new(Math.Max(viewport.Left, right - width), Math.Max(viewport.Top, top), right, viewport.Bottom);
    }

    private static bool OverlapsHorizontally(OverlayBounds panel, OverlayBounds obstacle) =>
        obstacle.HasArea && obstacle.Left < panel.Right && obstacle.Right > panel.Left;

    internal static OverlayBounds Below(OverlayBounds panel, OverlayBounds obstacle) =>
        OverlapsHorizontally(panel, obstacle) ? panel with { Top = Math.Max(panel.Top, obstacle.Bottom + Gap) } : panel;

    internal static float Above(OverlayBounds panel, OverlayBounds obstacle, float bottom) =>
        OverlapsHorizontally(panel, obstacle) ? Math.Min(bottom, obstacle.Top - Gap) : bottom;

    internal static OverlayPlacement Fit(OverlayBounds area, float buttonBottom, float intentBottom, OverlayRows rows)
    {
        int minSteps = rows.CurrentRow < 0 ? 0 : 1;
        // Keep a readable scale, shortening the plan before allowing overlap with intents.
        var layout = FitAbove(Math.Min(buttonBottom, intentBottom));
        layout ??= FitAbove(buttonBottom);
        layout ??= FitAbove(area.Bottom);
        return layout ?? Place(minSteps, MinScale);

        OverlayPlacement? FitAbove(float bottom)
        {
            float available = bottom - area.Top;
            for (int count = rows.AvailableSteps; count >= minSteps; count--)
            {
                float scale = Math.Min(1, available / Height(count));
                if (scale >= MinScale)
                    return Place(count, scale);
            }
            return null;
        }

        float Height(int count) =>
            2 * Padding + HeadingHeight + RowHeight * (rows.TitleRows + count + (count < rows.TotalSteps ? 1 : 0));

        OverlayPlacement Place(int count, float scale) => new(
            area.Left, area.Top, (area.Right - area.Left) / scale, Height(count), scale,
            Math.Max(0, rows.CurrentRow - count + 1), count, rows.TotalSteps - count);
    }
}
