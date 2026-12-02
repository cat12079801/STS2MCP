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
        private const float Padding = 7;
        private const float RowHeight = 19;
        private const float HeadingHeight = 22;
        private const float Gap = 4;
        private const float FallbackWidth = 159;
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
            _heading = AddLabel(bold, 14);
            _title = AddLabel(regular, 13);
            _title.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            _title.MaxLinesVisible = 2;
            for (int row = 0; row < _steps.Length; row++)
                _steps[row] = AddLabel(regular, 13);
            _omittedSteps = AddLabel(regular, 13);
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

        internal OverlayDisplay? Update(OverlayState state, NCombatRoom room, double now)
        {
            var timing = OverlayContract.GetTiming(state, now);
            if (!ReferenceEquals(_state, state) || _timing != timing)
            {
                _state = state;
                _timing = timing;
                _display = OverlayContract.Describe(state, timing);
                SetText(_display);
            }
            return Place(room, _display!) ? _display : null;
        }

        private void SetText(OverlayDisplay display)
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
                var step = row < display.Steps.Count ? display.Steps[row] : null;
                string? text = step?.Style == "current" ? $"▶ {step.Text}" : step?.Text;
                SetLabel(_steps[row], text, step?.Style is "completed" or "dimmed" ? DimmedColor : BodyColor);
            }
            SetLabel(_omittedSteps, display.OmittedSteps, DimmedColor);
        }

        private static void SetLabel(Label label, string? text, Color color)
        {
            label.Text = text ?? "";
            label.AddThemeColorOverride("font_color", color);
            label.Visible = text != null;
        }

        private static Rect2 ViewportRect(Control control) =>
            control.GetGlobalTransformWithCanvas() * new Rect2(Vector2.Zero, control.Size);

        private bool Place(NCombatRoom room, OverlayDisplay display)
        {
            var viewport = _panel.GetViewportRect();
            float right = viewport.End.X - FallbackRight;
            float width = FallbackWidth;
            float top = viewport.Position.Y + FallbackTop;
            Rect2? releaseLine = null;
            float? debugBottom = null;
            for (int i = 0; i < _debugLabels.Length; i++)
            {
                if (_debugLabels[i] is not { } label || !IsNodeVisible(label))
                    continue;
                var rect = ViewportRect(label);
                if (rect.HasArea())
                {
                    // ReleaseInfo is first. If hidden, use the first visible debug line.
                    releaseLine ??= rect;
                    debugBottom = Math.Max(debugBottom ?? rect.End.Y, rect.End.Y);
                }
            }
            if (releaseLine is { } line)
            {
                right = Math.Min(viewport.End.X, line.End.X);
                width = line.Size.X;
                top = debugBottom!.Value + Gap;
            }
            width = Math.Min(width, right - viewport.Position.X);

            NTopBar topBar = Run.GlobalUi.TopBar;
            top = BelowButton(topBar.Map, right, width, top);
            top = BelowButton(topBar.Deck, right, width, top);
            top = BelowButton(topBar.Pause, right, width, top);
            float bottom = viewport.End.Y;
            if (room.Ui.EndTurnButton is { } endTurn && IsNodeVisible(endTurn))
            {
                var rect = ViewportRect(endTurn);
                if (rect.Position.X < right && rect.End.X > right - width)
                    bottom = Math.Min(bottom, rect.Position.Y - Gap);
            }
            foreach (var creature in room.CreatureNodes)
            {
                if (!creature.Entity.IsEnemy || !IsNodeVisible(creature.IntentContainer))
                    continue;
                foreach (var child in creature.IntentContainer.GetChildren())
                {
                    if (child is not NIntent intent || !IsNodeVisible(intent))
                        continue;
                    float intentTop = ViewportRect(intent).Position.Y;
                    if (intent.GetNodeOrNull<Sprite2D>("%Intent") is { } sprite && sprite.Texture != null)
                        intentTop = Math.Min(intentTop, (sprite.GetGlobalTransformWithCanvas() * sprite.GetRect()).Position.Y);
                    bottom = Math.Min(bottom, intentTop - Gap);
                }
            }
            if (width <= 2 * Padding || bottom <= top)
                return false;

            float y = Padding;
            PlaceRow(_heading, width, HeadingHeight, ref y);
            PlaceRow(_title, width, display.Phase == "waiting" ? 2 * RowHeight : RowHeight, ref y);
            foreach (var step in _steps)
                PlaceRow(step, width, RowHeight, ref y);
            PlaceRow(_omittedSteps, width, RowHeight, ref y);

            float height = y + Padding;
            float scale = Math.Min(1, (bottom - top) / height);
            _panel.Size = new Vector2(width, height);
            _panel.Scale = new Vector2(scale, scale);
            _panel.Position = new Vector2(right - width * scale, top);
            _panel.Show();
            return true;
        }

        private static float BelowButton(Control button, float right, float width, float top)
        {
            if (!IsNodeVisible(button))
                return top;
            var rect = ViewportRect(button);
            return rect.Position.X < right && rect.End.X > right - width ? Math.Max(top, rect.End.Y + Gap) : top;
        }

        private static void PlaceRow(Label label, float width, float height, ref float y)
        {
            if (!label.Visible)
                return;
            label.Position = new Vector2(Padding, y);
            label.Size = new Vector2(width - 2 * Padding, height);
            y += height;
        }

        internal void Hide() => _panel.Hide();

        internal void Remove()
        {
            if (IsLiveNode(_layer))
                _layer.QueueFree();
        }
    }
}
