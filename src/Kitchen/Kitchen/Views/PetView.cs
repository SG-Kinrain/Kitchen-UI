using Fuju;
using Fuju.Animation;
using Fuju.Graphics;
using Fuju.Input;
using Fuju.Platform;
using Fuju.Styling;
using Fuju.Theming;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// The pet: a small breathing body that sits transparently over the desktop with true click-through outside the
/// pet &amp; bubble area, supports drag-to-move, Ctrl+V / file-drop snapshot capture, a live thought bubble with
/// inline Steer and Stop, and a traffic-light ring with a 3-second yellow buffer.
/// </summary>
public sealed partial class PetView : Component
{
    private const float WindowWidth = 340f;
    private const float WindowHeight = 320f;
    private const float PetLeft = 96f;
    private const float PetTop = 166f;
    private const float PetBox = 148f;

    private readonly AppState _state;
    private readonly Animated<float> _breath;
    private readonly Animated<float> _hop;
    private bool _dragged;
    private bool _dragging;
    private Point _dragStartLogical;
    private int _dragStartCursorX;
    private int _dragStartCursorY;
    private int _dragStartWinX;
    private int _dragStartWinY;
    private bool _dragUsesScreenCoords;
    private bool _isClickThrough;

    public PetView(AppState state)
    {
        _state = state;
        _breath = Animated.Create(1f);
        _hop = Animated.Create(0f);
    }

    protected override Node Build()
    {
        _ = BreatheAsync();
        _ = InitializePetWindowAsync();

        return Absolute(
                Show(() => _state.Bubble.Length > 0, Bubble).At(28, 8),
                Canvas(DrawPet)
                    .Width(PetBox)
                    .Height(PetBox)
                    .At(PetLeft, PetTop)
                    .Style(() => new Style().Translate(0, _hop.Value))
                    .Cursor(() => _dragging, CursorShape.Grabbing, CursorShape.PointingHand)
                    .TestId("pet")
                    .TabStop(true)
                    .FocusVisible(s => s.Ring(Tokens.FocusRing, 2f, 2f))
                    .DropTarget(DragEffects.Copy, DataFormat.Files, DataFormat.Text, DataFormat.Url)
                    .OnDrop(OnDropOnPetAsync)
                    .OnPointerPressed(_ => _dragged = false)
                    .Draggable(OnDrag, threshold: 8)
                    .OnPointerReleased(_ =>
                    {
                        if (_dragged)
                        {
                            _dragged = false;
                            return;
                        }

                        ToggleKitchen();
                    })
                    .OnKeyDown(OnKeyDown)
                    .ToolTip(I18n.T("pets.kitchen")),
                KitchenWindow())
            .Width(WindowWidth)
            .Height(WindowHeight)
            .Theme(ThemeVariant.Dark)
            .OnKeyDown(OnKeyDown);
    }

    private void ToggleKitchen()
    {
        bool opening = !_state.KitchenOpen;
        if (opening)
            _state.RefreshDesktopWindows(includeThumbnails: true);
        _state.KitchenOpen = opening;
        _ = HopAsync();
    }

    private async Task HopAsync()
    {
        await _hop.AnimateTo(-10f, MotionKit.Quick);
        await _hop.AnimateTo(0f, MotionKit.Pop);
    }

    private async Task OnDropOnPetAsync(DropEventArgs e)
    {
        if (e.Data.Contains(DataFormat.Files) && await e.Data.GetFilesAsync() is { Length: > 0 } files)
        {
            foreach (var file in files.Take(8))
            {
                string name = Path.GetFileName((file.LocalPath ?? file.Name));
                bool isImg = name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase);

                Fuju.Imaging.ImageSource? preview = isImg && File.Exists((file.LocalPath ?? file.Name))
                    ? Fuju.Imaging.ImageSource.File((file.LocalPath ?? file.Name))
                    : null;

                _state.AddSnapshot(isImg ? SnapshotKind.Image : SnapshotKind.File, name, (file.LocalPath ?? file.Name), preview);
            }

            _state.Bubble = I18n.T("pet.pasted", Path.GetFileName((files[0].LocalPath ?? files[0].Name)));
            _ = HopAsync();
        }
        else if (e.Data.Contains(DataFormat.Url) && await e.Data.GetUrlAsync() is { Length: > 0 } url)
        {
            _state.AddSnapshot(SnapshotKind.Link, url.Length > 42 ? url[..42] + "…" : url, url);
            _state.Bubble = I18n.T("pet.pasted", I18n.T("kind.link"));
            _ = HopAsync();
        }
        else if (await e.Data.GetTextAsync() is { Length: > 0 } text)
        {
            string trimmed = text.Trim();
            string title = trimmed.Length > 40 ? trimmed[..40] + "…" : trimmed;
            _state.AddSnapshot(SnapshotKind.Text, title, trimmed);
            _state.Bubble = I18n.T("pet.pasted", title);
            _ = HopAsync();
        }
    }

    private void OnKeyDown(KeyEventArgs e)
    {
        if (e.Kind != KeyEventKind.Down)
            return;

        if ((e.Modifiers & KeyModifiers.Control) != 0 && (e.Key.IsCharacter && (e.Key.CodePoint == 'v' || e.Key.CodePoint == 'V')))
        {
            e.Handled = true;
            if (_state.CaptureClipboard() is { } snap)
            {
                _state.Bubble = I18n.T("pet.pasted", snap.Title);
                _ = HopAsync();
            }

            return;
        }

        if (e.Key == Key.Escape && _state.KitchenOpen)
        {
            e.Handled = true;
            _state.KitchenOpen = false;
        }
    }

    private Node Bubble() =>
        Dynamic(() =>
        {
            _ = I18n.Culture;
            TrafficLight light = _state.Traffic;
            Color tint = light switch
            {
                TrafficLight.Yellow => Tokens.Yellow,
                TrafficLight.Red => Tokens.Red,
                _ => Tokens.StrokeStrong,
            };

            return Column(
                    Row(
                            W.Dot(light switch
                            {
                                TrafficLight.Yellow => Tokens.Yellow,
                                TrafficLight.Red => Tokens.Red,
                                _ => _state.Running ? Tokens.Green : Tokens.StrokeStrong,
                            }, 7),
                            Text(() => _state.Bubble)
                                .FontSize(12)
                                .Foreground(Tokens.Ink)
                                .Wrap()
                                .MaxLines(3)
                                .Grow())
                        .Gap(8)
                        .AlignItems(Align.Center),
                    Show(() => _state.Traffic == TrafficLight.Yellow, YellowBar),
                    Show(() => _state.Running && _state.SteerOpen, () =>
                        Row(
                                TextField(() => _state.SteerDraft, v => _state.SteerDraft = v)
                                    .Placeholder(I18n.T("pet.steer_placeholder"))
                                    .Background(Tokens.PanelRaised)
                                    .Foreground(Tokens.Ink)
                                    .Border(1, Tokens.StrokeSubtle)
                                    .CornerRadius(9)
                                    .Padding(10, 6)
                                    .OnKeyDown(e =>
                                    {
                                        if (e.Kind == KeyEventKind.Down && e.Key == Key.Enter)
                                        {
                                            e.Handled = true;
                                            SubmitSteer();
                                        }
                                        else if (e.Kind == KeyEventKind.Down && e.Key == Key.Escape)
                                        {
                                            e.Handled = true;
                                            _state.SteerOpen = false;
                                        }
                                    })
                                    .Grow(),
                                W.IconButton(FluentIcons.Send20Filled, I18n.T("pet.steer"), SubmitSteer, Tokens.Fire))
                            .Gap(6)
                            .AlignItems(Align.Center)),
                    Show(() => _state.Running, () => Row(
                            W.IconChip(FluentIcons.Stop20Filled, I18n.T("pet.stop"), false, () =>
                            {
                                _state.Engine.Abort();
                                _state.SteerOpen = false;
                                _state.Notify(I18n.T("toast.aborted"));
                            }, Tokens.Red),
                            W.IconChip(FluentIcons.Chat20Regular, I18n.T("pet.steer"), _state.SteerOpen, () =>
                            {
                                _state.SteerOpen = !_state.SteerOpen;
                            }, Tokens.Blue),
                            Show(() => _state.Traffic == TrafficLight.Yellow, () =>
                                W.IconChip(FluentIcons.Checkmark20Regular, I18n.T("pet.allow"), true, () =>
                                {
                                    _state.Engine.ResolveYellow(allow: true);
                                    _state.Notify(I18n.T("toast.allowed"));
                                }, Tokens.Green)))
                        .Gap(6)
                        .AlignItems(Align.Center)))
                .Padding(12)
                .Gap(8)
                .CornerRadius(15)
                .Background(Tokens.Panel)
                .Border(1.2f, tint)
                .Width(284);
        });

    private Node YellowBar() =>
        Column(
                Stack(
                        Stack()
                            .Height(4)
                            .CornerRadius(2)
                            .Background(Tokens.YellowSoft)
                            .AlignSelf(Align.Stretch),
                        Stack()
                            .Height(4)
                            .Width(() => Math.Max(4f, 256f * (1f - Math.Clamp(_state.YellowProgress, 0f, 1f))))
                            .CornerRadius(2)
                            .Background(Tokens.Yellow))
                    .Height(4))
            .Gap(4);

    private void SubmitSteer()
    {
        string text = _state.SteerDraft.Trim();
        if (text.Length == 0)
            return;
        _state.SteerDraft = string.Empty;
        _state.SteerOpen = false;
        _state.Engine.Steer(I18n.T("pet.steer_sent", text));
    }

    private Node KitchenWindow() =>
        ShowWindow(
            () => _state.KitchenOpen,
            new Window(I18n.T("kitchen.title"), new Size(1280, 820), () => new KitchenView(_state))
            {
                Backdrop = new Backdrop
                {
                    Windows = WindowsBackdrop.Acrylic,
                    MacOS = MacBackdrop.VisualEffect(MacVisualEffectMaterial.Popover),
                    Linux = LinuxBackdrop.Blur,
                },
                Background = Color.Transparent,
                TitleBar = TitleBarStyle.Custom,
                AlwaysOnTop = true,

                // The kitchen is a full-screen frosted curtain over the desktop, not a floating dialog.
                State = WindowState.FullScreen,
            },
            closed: () => _state.KitchenOpen = false);

    private void OnDrag(DragEventArgs e)
    {
        AppWindow? window = AppWindow.Of(this);
        if (window is null)
            return;

        nint handle = window.NativeHandle;
        switch (e.Phase)
        {
            case DragPhase.Started:
                _dragged = true;
                _dragging = true;
                _dragStartLogical = window.Position;

                // Use physical screen coordinates on a real OS window so moving the window never feeds back into
                // window-relative pointer deltas (which otherwise makes the window oscillate/jitter).
                _dragUsesScreenCoords = handle != 0
                    && _state.Desktop.TryGetCursorScreenPoint(out _dragStartCursorX, out _dragStartCursorY)
                    && _state.Desktop.TryGetWindowRect(handle, out _dragStartWinX, out _dragStartWinY, out _, out _);

                if (_dragUsesScreenCoords)
                    SetClickThrough(handle, false);
                break;

            case DragPhase.Moved:
                _dragged = true;
                if (_dragUsesScreenCoords && _state.Desktop.TryGetCursorScreenPoint(out int curX, out int curY))
                {
                    int targetX = _dragStartWinX + (curX - _dragStartCursorX);
                    int targetY = _dragStartWinY + (curY - _dragStartCursorY);
                    _state.Desktop.TryMoveWindow(handle, targetX, targetY);
                }
                else
                {
                    // Headless test fallback (no native HWND, so window-local coordinates do not shift under the pointer).
                    window.Position = new Point(_dragStartLogical.X + e.Total.X, _dragStartLogical.Y + e.Total.Y);
                }

                break;

            case DragPhase.Ended:
            case DragPhase.Cancelled:
                _dragging = false;
                _dragUsesScreenCoords = false;
                break;
        }
    }

    private void DrawPet(CanvasContext canvas)
    {
        Size size = canvas.Size;
        float cx = size.Width / 2f;
        float cy = size.Height / 2f;
        float scale = _breath.Value;
        float radius = 42f * scale;

        // Ground shadow (soft oval feel via layered circles).
        canvas.FillCircle(new Point(cx, cy + 40), radius * 0.72f, Color.Argb(0x28000000));
        canvas.FillCircle(new Point(cx, cy + 40), radius * 0.50f, Color.Argb(0x22000000));

        // Subtle ambient halo when running or alerting.
        TrafficLight light = _state.Traffic;
        if (light != TrafficLight.Green)
        {
            Color ring = light == TrafficLight.Yellow ? Tokens.Yellow : Tokens.Red;
            canvas.FillCircle(new Point(cx, cy), radius + 12f, ring.WithAlpha(0.16f));
            var track = canvas.NewPath();
            track.AddCircle(new Point(cx, cy), radius + 9f);
            canvas.StrokePath(track, ring.WithAlpha(0.28f), 3.5f, StrokeJoin.Round, StrokeCap.Round);

            var arc = canvas.NewPath();
            float sweep = light == TrafficLight.Yellow ? 360f * (1f - Math.Clamp(_state.YellowProgress, 0f, 1f)) : 360f;
            arc.AddArc(new Point(cx, cy), radius + 9f, -90f, Math.Max(6f, sweep));
            canvas.StrokePath(arc, ring, 3.5f, StrokeJoin.Round, StrokeCap.Round);
        }
        else if (_state.Running)
        {
            var runningRing = canvas.NewPath();
            runningRing.AddCircle(new Point(cx, cy), radius + 7f);
            canvas.StrokePath(runningRing, Tokens.Green.WithAlpha(0.65f), 2.5f, StrokeJoin.Round, StrokeCap.Round);
        }

        // Body + warm highlight + subtle rim.
        canvas.FillCircle(new Point(cx, cy), radius, Tokens.PetBody);
        canvas.FillCircle(new Point(cx - radius * 0.14f, cy - radius * 0.18f), radius * 0.72f, Color.Argb(0x24FFFFFF));

        // Rosy cheeks for lively character feel.
        float cheekY = cy + radius * 0.08f;
        canvas.FillCircle(new Point(cx - radius * 0.44f, cheekY), 5.5f * scale, Tokens.PetBlush);
        canvas.FillCircle(new Point(cx + radius * 0.44f, cheekY), 5.5f * scale, Tokens.PetBlush);

        // Eyes: expressive dark ink dots with tiny specular glints.
        float eyeY = cy - radius * 0.14f;
        Color ink = Color.Rgb(0x2A, 0x22, 0x1E);
        canvas.FillCircle(new Point(cx - radius * 0.28f, eyeY), 4.2f * scale, ink);
        canvas.FillCircle(new Point(cx + radius * 0.28f, eyeY), 4.2f * scale, ink);
        canvas.FillCircle(new Point(cx - radius * 0.28f - 1.3f, eyeY - 1.3f), 1.4f * scale, Color.White);
        canvas.FillCircle(new Point(cx + radius * 0.28f - 1.3f, eyeY - 1.3f), 1.4f * scale, Color.White);

        // Mouth: happy curve at rest, attentive "o" while working, wavy alert on yellow/red.
        var mouth = canvas.NewPath();
        if (light == TrafficLight.Yellow || light == TrafficLight.Red)
        {
            mouth.MoveTo(cx - 7f * scale, cy + radius * 0.24f);
            mouth.QuadTo(cx, cy + radius * 0.14f, cx + 7f * scale, cy + radius * 0.24f);
        }
        else if (_state.Running)
        {
            mouth.AddCircle(new Point(cx, cy + radius * 0.20f), 4.6f * scale);
        }
        else
        {
            mouth.AddArc(new Point(cx, cy + radius * 0.18f), 7.5f * scale, 22f, 136f);
        }

        canvas.StrokePath(mouth, ink, 2.4f, StrokeJoin.Round, StrokeCap.Round);
    }

    /// <summary>Breathes forever, with a spring, so the pet feels alive even when nothing runs.</summary>
    private async Task BreatheAsync()
    {
        while (!Unmounted.IsCancellationRequested)
        {
            await _breath.AnimateTo(1.045f, MotionKit.Settle);
            await _breath.AnimateTo(1f, MotionKit.Settle);
        }
    }

    /// <summary>
    /// Strips the pet window's Win32 frame and polls pointer hit-testing so the transparent area around the pet
    /// passes clicks straight through to the desktop behind it.
    /// </summary>
    private async Task InitializePetWindowAsync()
    {
        await Task.Delay(120, Unmounted);
        nint handle = AppWindow.Of(this)?.NativeHandle ?? 0;
        if (handle == 0)
            return;

        _state.Desktop.TryApplyFramelessOverlay(handle, hideFromTaskbar: true);

        // Poll at ~30 Hz: cheap two-P/Invoke check, lets clicks pass through transparent pixels reliably.
        while (!Unmounted.IsCancellationRequested)
        {
            await Task.Delay(33, Unmounted);
            if (_dragging)
            {
                SetClickThrough(handle, false);
                continue;
            }

            if (!_state.Desktop.TryGetCursorScreenPoint(out int cx, out int cy)
                || !_state.Desktop.TryGetWindowRect(handle, out int left, out int top, out int right, out int bottom))
                continue;

            if (cx < left || cx > right || cy < top || cy > bottom)
            {
                SetClickThrough(handle, false);
                continue;
            }

            float scale = _state.Desktop.GetWindowScale(handle);
            float lx = (cx - left) / scale;
            float ly = (cy - top) / scale;

            // Hit region 1: circular pet body + generous hover halo.
            float petCx = PetLeft + (PetBox / 2f);
            float petCy = PetTop + (PetBox / 2f);
            float dx = lx - petCx;
            float dy = ly - petCy;
            bool overPet = (dx * dx) + (dy * dy) <= 62f * 62f;

            // Hit region 2: thought bubble when visible.
            bool overBubble = _state.Bubble.Length > 0
                && lx >= 24f && lx <= 316f
                && ly >= 4f && ly <= 162f;

            SetClickThrough(handle, !(overPet || overBubble));
        }
    }

    private void SetClickThrough(nint handle, bool on)
    {
        if (_isClickThrough == on)
            return;
        if (_state.Desktop.TrySetClickThrough(handle, on))
            _isClickThrough = on;
    }
}
