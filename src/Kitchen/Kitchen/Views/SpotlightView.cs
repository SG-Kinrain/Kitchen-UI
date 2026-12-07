using Fuju;
using Fuju.Animation;
using Fuju.Fluent;
using Fuju.Graphics;
using Fuju.Input;
using Fuju.Platform;
using Fuju.Styling;
using Fuju.Theming;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// Full-screen click-through spatial annotation overlay (AI -> Human): dims the surrounding screen while keeping
/// the target cutout bright, draws a pulsing red highlight frame + directional arrow, and hosts a compact
/// interactive callout HUD whose bounds alone intercept clicks so the user can click straight through to the desktop,
/// taskbar, and target app underneath.
/// </summary>
public sealed partial class SpotlightView : Component
{
    private const float HudWidth = 288f;
    private const float HudApproxHeight = 116f;
    private const float ArrowLength = 46f;

    private readonly AppState _state;
    private readonly Animated<float> _alpha = Animated.Create(0f);
    private readonly Animated<float> _pulse = Animated.Create(0f);
    private readonly Animated<float> _boxX = Animated.Create(220f);
    private readonly Animated<float> _boxY = Animated.Create(120f);
    private readonly Animated<float> _boxW = Animated.Create(240f);
    private readonly Animated<float> _boxH = Animated.Create(64f);

    private StackLayout? _root;
    private Node? _canvasNode;
    private Node? _hudCard;
    private string? _activeTargetKey;
    private bool _exiting;

    public SpotlightView(AppState state)
    {
        _state = state;
        if (_state.CurrentSpotlight is { } initial)
        {
            Rect r = ResolveLogicalRect(initial, 0);
            _boxX.SnapTo(r.X);
            _boxY.SnapTo(r.Y);
            _boxW.SnapTo(r.Width);
            _boxH.SnapTo(r.Height);
            _activeTargetKey = TargetKey(initial, _state.SpotlightIndex);
        }
    }

    protected override Node Build()
    {
        _ = InitializeAndRunAsync();
        _ = PulseLoopAsync();

        return Dynamic(() =>
        {
            _ = ThemeManager.CurrentId;
            _ = I18n.Culture;

            SpotlightTarget? current = _state.CurrentSpotlight;
            if (current is not null)
            {
                string key = TargetKey(current, _state.SpotlightIndex);
                if (key != _activeTargetKey)
                {
                    _activeTargetKey = key;
                    _ = MoveToTargetAsync(current);
                }
            }

            _canvasNode = Canvas(DrawSpotlight)
                .TestId("spotlight-canvas")
                .AlignSelf(Align.Stretch, Align.Stretch);

            _root = Stack(
                    _canvasNode,
                    Absolute(BuildHudCard())
                        .AlignSelf(Align.Stretch, Align.Stretch))
                .AlignSelf(Align.Stretch, Align.Stretch)
                .Theme(Tokens.Variant)
                .Shortcut(new KeyChord(Key.Escape), () => _state.DismissSpotlight())
                .OnKeyDown(e =>
                {
                    if (e.Kind != KeyEventKind.Down)
                        return;
                    if (e.Key == Key.Escape)
                    {
                        e.Handled = true;
                        _state.DismissSpotlight();
                    }
                    else if (e.Key == Key.ArrowRight || e.Key == Key.Enter)
                    {
                        e.Handled = true;
                        _state.NextSpotlight();
                    }
                    else if (e.Key == Key.ArrowLeft)
                    {
                        e.Handled = true;
                        _state.PrevSpotlight();
                    }
                });
            return _root;
        });
    }

    private Node BuildHudCard()
    {
        SpotlightTarget? target = _state.CurrentSpotlight;
        if (target is null)
            return Stack();

        int total = _state.Spotlights.Count;
        int step = _state.SpotlightIndex + 1;
        bool hasPrev = _state.SpotlightIndex > 0;
        bool isLast = step >= total;

        (float viewW, float viewH) = ViewportSize();
        nint handle = SafeWindowHandle();
        Rect targetRect = ResolveLogicalRect(target, handle);
        var cutout = new Rect(targetRect.X - 4f, targetRect.Y - 4f, Math.Max(20f, targetRect.Width + 8f), Math.Max(20f, targetRect.Height + 8f));
        (_, _, float hx, float hy) = ComputeArrowAndHud(cutout, viewW, viewH, 0f);

        Node card = Column(
                Row(
                        Stack(Text(I18n.T("spotlight.step", step, total))
                                .FontSize(10)
                                .FontWeight(700)
                                .Foreground(Color.White))
                            .Padding(7, 2)
                            .CornerRadius(Tokens.RadiusChip)
                            .Background(Tokens.Red),
                        Text(target.Title)
                            .FontSize(13)
                            .FontWeight(600)
                            .Foreground(Tokens.Ink)
                            .MaxLines(1)
                            .Grow(),
                        W.IconButton(FluentIcons.Dismiss20Regular, I18n.T("spotlight.done"), () => _state.DismissSpotlight())
                            .TestId("spotlight-close"))
                    .Gap(8)
                    .AlignItems(Align.Center),
                Text(target.Instruction)
                    .FontSize(11.5f)
                    .Foreground(Tokens.InkMuted)
                    .Wrap()
                    .MaxLines(2),
                Row(
                        Show(() => hasPrev, () =>
                            W.IconChip(FluentIcons.ChevronLeft20Regular, I18n.T("spotlight.prev"), false, () => _state.PrevSpotlight(), Tokens.Accent)
                                .TestId("spotlight-prev")),
                        Spacer(),
                        W.Pill(
                            isLast ? I18n.T("spotlight.done") : I18n.T("spotlight.next"),
                            true,
                            () => _state.NextSpotlight(),
                            Tokens.Red).TestId("spotlight-next"))
                    .Gap(8)
                    .AlignItems(Align.Center))
            .Width(HudWidth)
            .Padding(12)
            .Gap(8)
            .CornerRadius(12)
            .Background(Tokens.PanelRaised)
            .Border(1.4f, Tokens.Red.WithAlpha(0.85f))
            .Elevation(FluentElevation.Flyout)
            .Style(() => new Style().Opacity(_alpha.Value))
            .TestId("spotlight-hud")
            .At(hx, hy);

        _hudCard = card;
        return card;
    }

    private void DrawSpotlight(CanvasContext canvas)
    {
        float w = canvas.Size.Width;
        float h = canvas.Size.Height;
        float a = _alpha.Value;
        if (w < 16f || h < 16f || a <= 0.005f)
            return;

        Rect cutout = CurrentCutout();
        float cx0 = Math.Clamp(cutout.X, 0f, w);
        float cy0 = Math.Clamp(cutout.Y, 0f, h);
        float cx1 = Math.Clamp(cutout.Right, cx0, w);
        float cy1 = Math.Clamp(cutout.Bottom, cy0, h);

        // Four surrounding dim bands keep the target box 100% un-dimmed and crystal clear.
        Color dim = Color.Argb(0x88080A10).WithAlpha(0.50f * a);
        if (cy0 > 0f)
            canvas.FillRect(new Rect(0f, 0f, w, cy0), dim);
        if (cy1 < h)
            canvas.FillRect(new Rect(0f, cy1, w, h - cy1), dim);
        if (cx0 > 0f && cy1 > cy0)
            canvas.FillRect(new Rect(0f, cy0, cx0, cy1 - cy0), dim);
        if (cx1 < w && cy1 > cy0)
            canvas.FillRect(new Rect(cx1, cy0, w - cx1, cy1 - cy0), dim);

        float pulse = _pulse.Value;
        Color red = Tokens.Red;
        var boxRect = new Rect(cx0, cy0, Math.Max(12f, cx1 - cx0), Math.Max(12f, cy1 - cy0));

        // Breathing outer halo + crisp red target frame.
        float glowPad = 3f + (2.5f * pulse);
        var glowRect = new Rect(boxRect.X - glowPad, boxRect.Y - glowPad, boxRect.Width + (glowPad * 2f), boxRect.Height + (glowPad * 2f));
        canvas.DrawRect(glowRect, Color.Transparent, red.WithAlpha((0.24f + (0.16f * pulse)) * a), 6f, new CornerRadii(11f));
        canvas.DrawRect(boxRect, Color.Transparent, red.WithAlpha(a), 2.8f, new CornerRadii(8f));

        // Directional arrow pointing from the callout HUD edge into the highlighted red box.
        (Point tail, Point tip, _, _) = ComputeArrowAndHud(boxRect, w, h, pulse);
        float dx = tip.X - tail.X;
        float dy = tip.Y - tail.Y;
        float len = MathF.Sqrt((dx * dx) + (dy * dy));
        if (len < 10f)
            return;

        float ux = dx / len;
        float uy = dy / len;
        float px = -uy;
        float py = ux;

        var shaftEnd = new Point(tip.X - (ux * 10f), tip.Y - (uy * 10f));
        canvas.DrawLine(tail, shaftEnd, red.WithAlpha(0.28f * a), 8f, StrokeCap.Round);
        canvas.DrawLine(tail, shaftEnd, red.WithAlpha(a), 3.4f, StrokeCap.Round);

        var headBase = new Point(tip.X - (ux * 14f), tip.Y - (uy * 14f));
        var arrowHead = canvas.NewPath();
        arrowHead.MoveTo(tip.X, tip.Y);
        arrowHead.LineTo(headBase.X + (px * 8f), headBase.Y + (py * 8f));
        arrowHead.LineTo(headBase.X - (px * 8f), headBase.Y - (py * 8f));
        canvas.FillPath(arrowHead, red.WithAlpha(a));
    }

    private Rect CurrentCutout() =>
        new(_boxX.Value - 4f, _boxY.Value - 4f, Math.Max(20f, _boxW.Value + 8f), Math.Max(20f, _boxH.Value + 8f));

    private (float W, float H) ViewportSize()
    {
        if (_root is { BoundsInWindow: { Width: > 16f, Height: > 16f } b })
            return (b.Width, b.Height);
        return (1280f, 820f);
    }

    private nint SafeWindowHandle()
    {
        try
        {
            return AppWindow.Of(this)?.NativeHandle ?? 0;
        }
        catch
        {
            return 0;
        }
    }

    private static (Point Tail, Point Tip, float HudX, float HudY) ComputeArrowAndHud(Rect cutout, float viewW, float viewH, float pulse)
    {
        float nudge = 5f * pulse;
        const float margin = 16f;
        float centerX = cutout.X + (cutout.Width * 0.5f);
        float centerY = cutout.Y + (cutout.Height * 0.5f);

        if (cutout.Y >= HudApproxHeight + ArrowLength + margin)
        {
            float hx = Math.Clamp(centerX - (HudWidth * 0.5f), margin, Math.Max(margin, viewW - HudWidth - margin));
            float hy = cutout.Y - ArrowLength - HudApproxHeight;
            var tip = new Point(centerX, cutout.Y - 4f - nudge);
            var tail = new Point(Math.Clamp(centerX, hx + 20f, hx + HudWidth - 20f), hy + HudApproxHeight + 4f);
            return (tail, tip, hx, hy);
        }

        if (viewH - cutout.Bottom >= HudApproxHeight + ArrowLength + margin)
        {
            float hx = Math.Clamp(centerX - (HudWidth * 0.5f), margin, Math.Max(margin, viewW - HudWidth - margin));
            float hy = cutout.Bottom + ArrowLength;
            var tip = new Point(centerX, cutout.Bottom + 4f + nudge);
            var tail = new Point(Math.Clamp(centerX, hx + 20f, hx + HudWidth - 20f), hy - 4f);
            return (tail, tip, hx, hy);
        }

        if (viewW - cutout.Right >= HudWidth + ArrowLength + margin)
        {
            float hx = cutout.Right + ArrowLength;
            float hy = Math.Clamp(centerY - (HudApproxHeight * 0.5f), margin, Math.Max(margin, viewH - HudApproxHeight - margin));
            var tip = new Point(cutout.Right + 4f + nudge, centerY);
            var tail = new Point(hx - 4f, Math.Clamp(centerY, hy + 20f, hy + HudApproxHeight - 20f));
            return (tail, tip, hx, hy);
        }

        float lx = Math.Max(margin, cutout.X - ArrowLength - HudWidth);
        float ly = Math.Clamp(centerY - (HudApproxHeight * 0.5f), margin, Math.Max(margin, viewH - HudApproxHeight - margin));
        return (new Point(lx + HudWidth + 4f, Math.Clamp(centerY, ly + 20f, ly + HudApproxHeight - 20f)),
            new Point(cutout.X - 4f - nudge, centerY), lx, ly);
    }

    private Rect ResolveLogicalRect(SpotlightTarget target, nint handle)
    {
        if (!target.IsScreenPixels || handle == 0
            || !_state.Desktop.TryGetWindowRect(handle, out int originX, out int originY, out _, out _))
            return new Rect(target.X, target.Y, Math.Max(24f, target.Width), Math.Max(24f, target.Height));

        float scale = _state.Desktop.GetWindowScale(handle);
        return new Rect(
            (target.X - originX) / scale,
            (target.Y - originY) / scale,
            Math.Max(24f, target.Width / scale),
            Math.Max(24f, target.Height / scale));
    }

    private static string TargetKey(SpotlightTarget t, int index) => $"{index}:{t.Id}:{t.X}:{t.Y}:{t.Width}:{t.Height}";

    private async Task MoveToTargetAsync(SpotlightTarget target)
    {
        nint handle = SafeWindowHandle();
        Rect r = ResolveLogicalRect(target, handle);
        if (_hudCard is { } hud)
        {
            (float viewW, float viewH) = ViewportSize();
            var cutout = new Rect(r.X - 4f, r.Y - 4f, Math.Max(20f, r.Width + 8f), Math.Max(20f, r.Height + 8f));
            (_, _, float hx, float hy) = ComputeArrowAndHud(cutout, viewW, viewH, 0f);
            hud.AbsoluteStart = hx;
            hud.AbsoluteTop = hy;
        }

        if (WindowHost?.Clock.ReducesMotion == true)
        {
            _boxX.SnapTo(r.X);
            _boxY.SnapTo(r.Y);
            _boxW.SnapTo(r.Width);
            _boxH.SnapTo(r.Height);
            return;
        }

        Motion travel = Motion.Milliseconds(260, MotionKit.Travel);
        _ = _boxX.AnimateTo(r.X, travel);
        _ = _boxY.AnimateTo(r.Y, travel);
        _ = _boxW.AnimateTo(r.Width, travel);
        await _boxH.AnimateTo(r.Height, travel);
    }

    private async Task PulseLoopAsync()
    {
        while (!Unmounted.IsCancellationRequested && !_exiting)
        {
            if (WindowHost?.Clock.ReducesMotion == true)
                return;
            await _pulse.AnimateTo(1f, Motion.Milliseconds(680, MotionKit.Travel));
            if (_exiting || Unmounted.IsCancellationRequested)
                return;
            await _pulse.AnimateTo(0f, Motion.Milliseconds(680, MotionKit.Travel));
        }
    }

    private async Task InitializeAndRunAsync()
    {
        bool reducesMotion = WindowHost?.Clock.ReducesMotion == true;
        if (AppWindow.Of(this) is not { } window)
        {
            if (reducesMotion)
                _alpha.SnapTo(1f);
            else
                await _alpha.AnimateTo(1f, Motion.Milliseconds(220, MotionKit.Enter));
            return;
        }

        nint handle = window.NativeHandle;
        for (int i = 0; i < 100 && handle == 0 && !Unmounted.IsCancellationRequested; i++)
        {
            await Task.Delay(4, Unmounted);
            handle = window.NativeHandle;
        }

        if (handle == 0)
            return;

        _state.SpotlightHandle = handle;
        Func<Task> exitHandler = () =>
        {
            window.Post(() => _ = ExitAndCloseAsync());
            return Task.CompletedTask;
        };
        _state.SpotlightExitRequested = exitHandler;
        Unmounted.Register(() =>
        {
            if (_state.SpotlightHandle == handle) _state.SpotlightHandle = 0;
            if (_state.SpotlightExitRequested == exitHandler) _state.SpotlightExitRequested = null;
        });

        _state.Desktop.TryDisableWindowTransitions(handle);
        _state.Desktop.TryApplyFramelessOverlay(handle, hideFromTaskbar: true, noActivate: true);
        window.Show();

        // Re-apply frameless, no-activate, and click-through AFTER window.Show() so Fuju's fullscreen Show() cannot clear WS_EX_TRANSPARENT.
        _state.Desktop.TryApplyFramelessOverlay(handle, hideFromTaskbar: true, noActivate: true);
        _state.Desktop.TrySetClickThrough(handle, true);

        if (_state.PetHandle != 0)
            _state.Desktop.TryEnsureWindowAbove(_state.PetHandle, handle);

        if (_state.CurrentSpotlight is { } initial)
        {
            Rect r = ResolveLogicalRect(initial, handle);
            _boxX.SnapTo(r.X);
            _boxY.SnapTo(r.Y);
            _boxW.SnapTo(r.Width);
            _boxH.SnapTo(r.Height);
            if (_hudCard is { } hud)
            {
                (float viewW, float viewH) = ViewportSize();
                var cutout = new Rect(r.X - 4f, r.Y - 4f, Math.Max(20f, r.Width + 8f), Math.Max(20f, r.Height + 8f));
                (_, _, float hx, float hy) = ComputeArrowAndHud(cutout, viewW, viewH, 0f);
                hud.AbsoluteStart = hx;
                hud.AbsoluteTop = hy;
            }
        }

        if (reducesMotion)
            _alpha.SnapTo(1f);
        else
            _ = _alpha.AnimateTo(1f, Motion.Milliseconds(220, MotionKit.Enter));

        while (!Unmounted.IsCancellationRequested && !_exiting)
        {
            await Task.Delay(33, Unmounted);
            if (_exiting)
                break;

            if (_hudCard is not { BoundsInWindow: { Width: > 0, Height: > 0 } b }
                || !_state.Desktop.TryGetCursorScreenPoint(out int cx, out int cy)
                || !_state.Desktop.TryGetWindowRect(handle, out int left, out int top, out int right, out int bottom)
                || cx < left || cx > right || cy < top || cy > bottom)
            {
                _ = _state.Desktop.TrySetClickThrough(handle, true);
                continue;
            }

            float scale = _state.Desktop.GetWindowScale(handle);
            float lx = (cx - left) / scale;
            float ly = (cy - top) / scale;
            bool overHud = lx >= b.X - 6f && lx <= b.X + b.Width + 6f
                && ly >= b.Y - 6f && ly <= b.Y + b.Height + 6f;
            _ = _state.Desktop.TrySetClickThrough(handle, !overHud);
        }
    }

    internal async Task ExitAndCloseAsync()
    {
        if (_exiting)
            return;
        _exiting = true;

        if (WindowHost?.Clock.ReducesMotion != true)
            await _alpha.AnimateTo(0f, Motion.Milliseconds(180, MotionKit.Exit));

        if (Unmounted.IsCancellationRequested)
            return;

        AppWindow.Of(this)?.Hide();
        _state.SpotlightOpen = false;
    }
}
