using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Threading;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.Debug;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace STS2_MCP;

public static partial class McpMod
{
    private static readonly object OverlayLock = new();
    private static ICombatState? _overlayCombat;
    private static OverlaySession? _overlaySession;
    private static OverlayDisplay? _visibleOverlay;
    private static CombatOverlayPanel? _overlayPanel;

    private sealed class OverlaySession
    {
        internal OverlayState? State;
    }

    private static double OverlayNow() => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

    private static void HandlePostOverlay(HttpListenerRequest request, HttpListenerResponse response, bool pretty)
    {
        const int limit = OverlayContract.MaxBodyBytes;
        if (request.ContentLength64 > limit)
        {
            SendError(response, 400, $"Body exceeds {limit} bytes", pretty);
            return;
        }

        OverlaySession? session;
        lock (OverlayLock)
            session = _overlaySession;

        // Read up to one byte past the limit, including requests with no declared length.
        using var body = new MemoryStream();
        var buffer = new byte[8192];
        while (body.Length <= limit)
        {
            int read = request.InputStream.Read(buffer, 0, Math.Min(buffer.Length, limit + 1 - (int)body.Length));
            if (read == 0)
                break;
            body.Write(buffer, 0, read);
        }

        var update = OverlayContract.Parse(body.GetBuffer().AsMemory(0, (int)body.Length), out string error);
        if (update == null)
        {
            SendError(response, 400, error, pretty);
            return;
        }

        // A body read that spans a fight boundary cannot update the next fight.
        lock (OverlayLock)
        {
            if (session != null && ReferenceEquals(session, _overlaySession))
                session.State = OverlayContract.Apply(session.State, update, OverlayNow());
        }
        SendJson(response, new { status = "ok" }, pretty);
    }

    private static void HandleGetOverlay(HttpListenerResponse response, bool pretty)
    {
        var display = Volatile.Read(ref _visibleOverlay);
        SendJson(response, new Dictionary<string, object?>
        {
            ["status"] = "ok",
            ["visible"] = display != null,
            ["overlay"] = display
        }, pretty);
    }

    private static void UpdateOverlayFrame()
    {
        var run = NRun.Instance;
        var combat = run != null && RunManager.Instance.IsInProgress
            && RunManager.Instance.DebugOnlyGetState()?.CurrentRoom is CombatRoom
            ? GetLiveCombatStateForSelection()
            : null;
        OverlayState? state;
        lock (OverlayLock)
        {
            if (!ReferenceEquals(_overlayCombat, combat))
            {
                _overlayCombat = combat;
                _overlaySession = combat == null ? null : new OverlaySession();
            }
            state = _overlaySession?.State;
        }

        if (_overlayPanel != null && !ReferenceEquals(_overlayPanel.Run, run))
        {
            _overlayPanel.Remove();
            _overlayPanel = null;
        }

        OverlayDisplay? display = null;
        if (state != null && _combatOverlayEnabled && run != null && run.CombatRoom is { } room
            && !run.GlobalUi.CapstoneContainer.InUse && !IsMapScreenOpenOrVisible()
            && GetOpenModalNode() == null
            && NOverlayStack.Instance?.Peek() == null && NPlayerHand.Instance?.IsInCardSelection != true)
        {
            _overlayPanel ??= new CombatOverlayPanel(run);
            display = _overlayPanel.Update(state, room, OverlayNow());
        }
        if (display == null)
            _overlayPanel?.Hide();
        Volatile.Write(ref _visibleOverlay, display);
    }

    private sealed class CombatOverlayPanel
    {
        private const float Gap = 4;
        private const float FallbackRight = 11;
        private const float FallbackTop = 96;
        private static readonly Color BodyColor = new("#eeeeee");
        private static readonly Color DimmedColor = new("#969da8");

        private readonly CanvasLayer _layer;
        private readonly Panel _panel;
        private readonly StyleBoxFlat _frame;
        private readonly Label _heading;
        private readonly Label _title;
        private readonly Label[] _steps = new Label[OverlayContract.MaxVisibleSteps];
        private readonly Label _omittedSteps;
        private readonly Control?[] _debugLabels;
        private OverlayState? _state;
        private OverlayTiming _timing;
        private OverlayDisplay? _display;
        private (NCombatRoom Room, OverlayBounds Area, float ButtonBottom, OverlayRows Rows)? _placementInputs;
        private OverlayPlacement _placement;

        internal NRun Run { get; }

        internal CombatOverlayPanel(NRun run)
        {
            Run = run;
            var debug = run.GetNodeOrNull<NDebugInfoLabelManager>("DebugInfoManager")
                ?? FindFirst<NDebugInfoLabelManager>(run);
            _debugLabels =
            [
                debug?.GetNodeOrNull<Control>("%ReleaseInfo"),
                debug?.GetNodeOrNull<Control>("%DebugSeed"),
                debug?.GetNodeOrNull<Control>("%ModdedWarning"),
                debug?.GetNodeOrNull<Control>("%ModWarningContainer"),
                debug?.GetNodeOrNull<Control>("%ModWarningLabel")
            ];

            _layer = new CanvasLayer { Name = "STS2MCPCombatOverlay", Layer = 2 };
            _panel = new Panel
            {
                MouseFilter = Control.MouseFilterEnum.Ignore,
                FocusMode = Control.FocusModeEnum.None,
                ClipContents = true,
                Visible = false
            };
            _frame = new StyleBoxFlat { BgColor = new Color(0.04f, 0.06f, 0.09f, 0.92f) };
            _frame.SetBorderWidthAll(1);
            _frame.SetCornerRadiusAll(4);
            _panel.AddThemeStyleboxOverride("panel", _frame);

            // Use the game's Japanese fonts even when the game is set to another locale.
            var regular = ResourceLoader.Load<Font>("res://themes/fonts/jpn/noto_sans_cjkjp_regular_shared.tres");
            var bold = ResourceLoader.Load<Font>("res://themes/fonts/jpn/noto_sans_cjkjp_bold_shared.tres");
            _heading = AddLabel(bold, 20);
            _title = AddLabel(regular, 18);
            _title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _title.MaxLinesVisible = 2;
            for (int row = 0; row < _steps.Length; row++)
                _steps[row] = AddLabel(regular, 18);
            _omittedSteps = AddLabel(regular, 18);
            _layer.AddChild(_panel);
            run.AddChild(_layer);
        }

        private Label AddLabel(Font? font, int fontSize)
        {
            var label = new Label
            {
                MouseFilter = Control.MouseFilterEnum.Ignore,
                FocusMode = Control.FocusModeEnum.None,
                TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                Visible = false
            };
            if (font != null)
                label.AddThemeFontOverride("font", font);
            label.AddThemeFontSizeOverride("font_size", fontSize);
            _panel.AddChild(label);
            return label;
        }

        internal OverlayDisplay Update(OverlayState state, NCombatRoom room, double now)
        {
            var timing = OverlayContract.GetTiming(state, now);
            bool textChanged = !ReferenceEquals(_state, state) || _timing != timing;
            if (textChanged)
            {
                _state = state;
                _timing = timing;
                _display = OverlayContract.Describe(state, timing);
            }
            var display = _display!;
            var rows = OverlayRows.FromDisplay(display);
            bool placementChanged = Place(room, rows);
            if (textChanged || placementChanged)
                SetText(display, _placement);
            if (placementChanged)
                PlaceRows(rows.TitleRows);
            _panel.Show();
            return display;
        }

        private void SetText(OverlayDisplay display, OverlayPlacement placement)
        {
            var accent = display.Phase switch
            {
                "searching" => new Color("#80b9ff"),
                "executing" => new Color("#89d9a0"),
                "waiting" => new Color("#f1d175"),
                _ => new Color("#b7bdc7")
            };
            _frame.BorderColor = accent;
            SetLabel(_heading, display.Heading, accent);
            SetLabel(_title, display.Title, BodyColor);
            for (int row = 0; row < _steps.Length; row++)
            {
                var step = row < placement.VisibleSteps ? display.Steps[placement.FirstStep + row] : null;
                string? text = step?.Style == "current" ? $"▶ {step.Text}" : step?.Text;
                SetLabel(_steps[row], text, step?.Style is "completed" or "dimmed" ? DimmedColor : BodyColor);
            }
            string? omitted = placement.OmittedSteps > 0
                ? FormattableString.Invariant($"…ほか {placement.OmittedSteps} 手")
                : null;
            SetLabel(_omittedSteps, omitted, DimmedColor);
        }

        private static void SetLabel(Label label, string? text, Color color)
        {
            label.Text = text ?? "";
            label.AddThemeColorOverride("font_color", color);
            label.Visible = text != null;
        }

        private static OverlayBounds Bounds(Rect2 rect) => new(rect.Position.X, rect.Position.Y, rect.End.X, rect.End.Y);

        private static OverlayBounds ViewportBounds(Control control) =>
            Bounds(control.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, control.Size));

        private bool Place(NCombatRoom room, OverlayRows rows)
        {
            var viewport = Bounds(_panel.GetViewportRect());
            float? debugRight = null;
            float? debugBottom = null;
            foreach (var label in _debugLabels)
            {
                if (!IsNodeVisible(label))
                    continue;
                var bounds = ViewportBounds(label!);
                if (!bounds.HasArea)
                    continue;
                // ReleaseInfo is first. If hidden, align to the first visible debug line.
                debugRight ??= bounds.Right;
                debugBottom = Math.Max(debugBottom ?? bounds.Bottom, bounds.Bottom);
            }
            var area = OverlayLayout.PanelArea(viewport, debugRight ?? viewport.Right - FallbackRight,
                debugBottom is { } bottom ? bottom + Gap : viewport.Top + FallbackTop);

            NTopBar topBar = Run.GlobalUi.TopBar;
            area = BelowButton(area, topBar.Map);
            area = BelowButton(area, topBar.Deck);
            area = BelowButton(area, topBar.Pause);
            float buttonBottom = area.Bottom;
            if (room.Ui.EndTurnButton is { } endTurn && IsNodeVisible(endTurn))
                buttonBottom = OverlayLayout.Above(area, ViewportBounds(endTurn), buttonBottom);

            // Timer ticks and same-shape updates only change the text. Sample intent bounds when fitting again.
            var inputs = (room, area, buttonBottom, rows);
            if (_placementInputs == inputs)
                return false;
            _placementInputs = inputs;

            float intentBottom = area.Bottom;
            foreach (var creature in room.CreatureNodes)
            {
                if (!creature.Entity.IsEnemy || !IsNodeVisible(creature.IntentContainer))
                    continue;
                foreach (var child in creature.IntentContainer.GetChildren())
                {
                    if (child is not NIntent intent || !IsNodeVisible(intent))
                        continue;
                    var local = OverlayLayout.IntentBounds(intent.Size.X, intent.Size.Y);
                    var rect = new Rect2(local.Left, local.Top, local.Right - local.Left, local.Bottom - local.Top);
                    var stableBounds = Bounds(intent.GetGlobalTransformWithCanvas() * rect);
                    intentBottom = OverlayLayout.Above(area, stableBounds, intentBottom);
                }
            }

            _placement = OverlayLayout.Fit(area, buttonBottom, intentBottom, rows);
            _panel.Size = new Vector2(_placement.Width, _placement.Height);
            _panel.Scale = new Vector2(_placement.Scale, _placement.Scale);
            _panel.Position = new Vector2(_placement.Left, _placement.Top);
            return true;
        }

        private static OverlayBounds BelowButton(OverlayBounds area, Control button) =>
            IsNodeVisible(button) ? OverlayLayout.Below(area, ViewportBounds(button)) : area;

        private void PlaceRows(int titleRows)
        {
            float width = Math.Max(0, _placement.Width - 2 * OverlayLayout.Padding);
            float y = OverlayLayout.Padding;
            PlaceRow(_heading, width, OverlayLayout.HeadingHeight, ref y);
            PlaceRow(_title, width, titleRows * OverlayLayout.RowHeight, ref y);
            foreach (var step in _steps)
                PlaceRow(step, width, OverlayLayout.RowHeight, ref y);
            PlaceRow(_omittedSteps, width, OverlayLayout.RowHeight, ref y);
        }

        private static void PlaceRow(Label label, float width, float height, ref float y)
        {
            if (!label.Visible)
                return;
            label.Position = new Vector2(OverlayLayout.Padding, y);
            label.Size = new Vector2(width, height);
            y += height;
        }

        internal void Hide()
        {
            _placementInputs = null;
            _panel.Hide();
        }

        internal void Remove()
        {
            if (IsLiveNode(_layer))
                _layer.QueueFree();
        }
    }
}
