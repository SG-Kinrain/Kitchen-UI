using Fuju;
using Fuju.Animation;
using Fuju.Fluent;
using Fuju.Graphics;
using Fuju.Imaging;
using Fuju.Input;
using Fuju.Platform;
using Fuju.Styling;
using Fuju.Theming;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// The desktop pet: a lively pixel-art sous-chef spirit (user-replaceable via <c>KITCHEN_UI_PET_IMAGE</c> or
/// <c>Assets/pet.png</c>) floating transparently over the desktop with dynamic click-through, smooth screen-space
/// dragging, spring breathing &amp; hops, a traffic-light halo, and a theme-aware status bubble with Stop/Steer/Allow.
/// </summary>
public sealed partial class PetView : Component
{
    private const float WindowWidth = Tokens.PetWindowWidth;
    private const float WindowHeight = Tokens.PetWindowHeight;
    private const float PetLeft = 106f;
    private const float PetTop = 216f;
    private const float PetBox = 148f;

    private readonly AppState _state;
    private readonly Animated<float> _floatY;
    private readonly Animated<float> _scale;
    private readonly ImageSource? _petSprite;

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
        _floatY = Animated.Create(0f);
        _scale = Animated.Create(1f);
        _petSprite = ResolvePetSprite();
    }

    private static ImageSource? ResolvePetSprite()
    {
        // Allow user-customised sprite via environment variable or local Assets/pet.png.
        string? custom = Environment.GetEnvironmentVariable("KITCHEN_UI_PET_IMAGE");
        if (!string.IsNullOrWhiteSpace(custom) && File.Exists(custom))
            return ImageSource.File(custom);

        string bundled = Path.Combine(AppContext.BaseDirectory, "Assets", "pet.png");
        if (File.Exists(bundled))
            return ImageSource.File(bundled);

        if (File.Exists("Assets/pet.png"))
            return ImageSource.File("Assets/pet.png");

        return null;
    }

    protected override Node Build()
    {
        _state.UiSync ??= SynchronizationContext.Current;
        _ = FloatIdleAsync();
        _ = InitializePetWindowAsync();

        return Dynamic(() =>
        {
            _ = ThemeManager.CurrentId;
            return Absolute(
                    Show(() => HasPetFloatingUi(), PetFloatingOverlay).At(16, 6),
                    Stack(
                            Canvas(DrawHaloAndShadow).Width(PetBox).Height(PetBox),
                            _petSprite is { } sprite
                                ? (Node)Image(sprite)
                                    .Stretch(Stretch.Uniform)
                                    .Width(116)
                                    .Height(116)
                                    .AlignSelf(Align.Center, Align.Center)
                                : Canvas(DrawFallbackSprite).Width(PetBox).Height(PetBox))
                        .Width(PetBox)
                        .Height(PetBox)
                        .At(PetLeft, PetTop)
                        .Style(() => new Style().Translate(0f, _floatY.Value).Scale(_scale.Value))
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
                    KitchenWindow(),
                    SpotlightWindow())
                .Width(WindowWidth)
                .Height(WindowHeight)
                .Theme(Tokens.Variant)
                .Shortcut(new KeyChord(Key.Escape), () => { if (_state.SpotlightOpen) _state.DismissSpotlight(); else _state.RequestCloseKitchen(); })
                .OnKeyDown(OnKeyDown);
        });
    }

    private void ToggleKitchen()
    {
        if (_state.KitchenOpen)
        {
            _state.RequestCloseKitchen();
        }
        else
        {
            _state.OpenKitchen();
        }
        _ = HopAsync();
    }

    private async Task HopAsync()
    {
        _ = _scale.AnimateTo(1.09f, MotionKit.Quick);
        await _floatY.AnimateTo(-14f, MotionKit.Quick);
        _ = _scale.AnimateTo(1f, MotionKit.Pop);
        await _floatY.AnimateTo(0f, MotionKit.Pop);
    }

    private async Task OnDropOnPetAsync(DropEventArgs e)
    {
        if (e.Data.Contains(DataFormat.Files) && await e.Data.GetFilesAsync() is { Length: > 0 } files)
        {
            foreach (var file in files.Take(8))
            {
                string path = file.LocalPath ?? file.Name;
                _state.AddDroppedFile(path, Path.GetFileName(path));
            }

            _state.Bubble = I18n.T("pet.pasted", Path.GetFileName(files[0].LocalPath ?? files[0].Name));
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

        if ((e.Modifiers & KeyModifiers.Control) != 0 && e.Key.IsCharacter && (e.Key.CodePoint == 'v' || e.Key.CodePoint == 'V'))
        {
            e.Handled = true;
            if (_state.CaptureClipboard() is { } snap)
            {
                _state.Bubble = I18n.T("pet.pasted", snap.Title);
                _ = HopAsync();
            }

            return;
        }

        if (e.Key == Key.Escape && (_state.SpotlightOpen || _state.KitchenOpen))
        {
            e.Handled = true;
            if (_state.SpotlightOpen)
                _state.DismissSpotlight();
            else
                _state.RequestCloseKitchen();
        }
    }

    private bool ShouldShowOutputCard() =>
        _state.OutputCardOpen
        && _state.LatestOutput.Length > 0
        && (!_state.Running || (_state.OutputStreaming && _state.Traffic == TrafficLight.Green));

    private bool HasPetFloatingUi() =>
        !_state.KitchenOpen
        && (_state.PendingQuestion is not null || ShouldShowOutputCard() || _state.Bubble.Length > 0);

    private Node PetFloatingOverlay() =>
        Dynamic(() =>
        {
            if (_state.PendingQuestion is not null)
            {
                return _state.QuestionCollapsed
                    ? Stack(AgentCards.QuestionCollapsedPill(_state)).AlignSelf(Align.Center, Align.End).Width(328)
                    : Stack(AgentCards.QuestionCard(_state, compact: true)).Width(328);
            }

            if (ShouldShowOutputCard())
            {
                return _state.OutputCollapsed
                    ? Stack(AgentCards.OutputCollapsedPill(_state)).AlignSelf(Align.Center, Align.End).Width(328)
                    : Stack(AgentCards.OutputCard(_state, compact: true)).Width(328);
            }

            return Bubble();
        });

    private Node Bubble() =>
        Dynamic(() =>
        {
            _ = I18n.Culture;
            _ = ThemeManager.CurrentId;
            TrafficLight light = _state.Traffic;
            Color tint = light switch
            {
                TrafficLight.Yellow => Tokens.Yellow,
                TrafficLight.Red => Tokens.Red,
                _ => Tokens.Stroke,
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
                                W.IconButton(FluentIcons.Send20Filled, I18n.T("pet.steer"), SubmitSteer, Tokens.Accent))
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
                                }, Tokens.Green)),
                            Show(() => _state.Traffic == TrafficLight.Red, () => Row(
                                W.Pill(I18n.T("pet.allow"), true, () =>
                                {
                                    _state.Engine.ResolveRed(allow: true);
                                    _state.Notify(I18n.T("toast.allowed"));
                                }, Tokens.Green).TestId("pet-approve"),
                                W.Pill(I18n.T("traffic.stop_now"), false, () =>
                                {
                                    _state.Engine.ResolveRed(allow: false);
                                    _state.Notify(I18n.T("toast.aborted"));
                                }, Tokens.Red).TestId("pet-deny")).Gap(4)))
                        .Gap(6)
                        .AlignItems(Align.Center)))
                .Padding(12)
                .Gap(8)
                .CornerRadius(14)
                .Background(Tokens.PanelRaised)
                .Border(1.2f, tint)
                .Elevation(FluentElevation.Flyout)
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
                Backdrop = Backdrop.Transparent,
                Background = Color.Transparent,
                TitleBar = TitleBarStyle.Custom,
                AlwaysOnTop = true,
                State = WindowState.FullScreen,
                Hidden = true,
            },
            closed: () => _state.KitchenOpen = false);

    private Node SpotlightWindow() =>
        ShowWindow(
            () => _state.SpotlightOpen,
            new Window(I18n.T("spotlight.title"), new Size(1280, 820), () => new SpotlightView(_state))
            {
                Backdrop = Backdrop.Transparent,
                Background = Color.Transparent,
                TitleBar = TitleBarStyle.Custom,
                AlwaysOnTop = true,
                ShowInactive = true,
                State = WindowState.FullScreen,
                Hidden = true,
            },
            closed: () => _state.SpotlightOpen = false);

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

                _dragUsesScreenCoords = handle != 0
                    && _state.Desktop.TryGetCursorScreenPoint(out _dragStartCursorX, out _dragStartCursorY)
                    && _state.Desktop.TryGetWindowRect(handle, out _dragStartWinX, out _dragStartWinY, out _, out _);

                if (_dragUsesScreenCoords)
                    SetClickThrough(handle, false);
                _ = _scale.AnimateTo(1.06f, MotionKit.Quick);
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
                    window.Position = new Point(_dragStartLogical.X + e.Total.X, _dragStartLogical.Y + e.Total.Y);
                }

                break;

            case DragPhase.Ended:
            case DragPhase.Cancelled:
                _dragging = false;
                _dragUsesScreenCoords = false;
                _ = _scale.AnimateTo(1f, MotionKit.Pop);
                break;
        }
    }

    private void DrawHaloAndShadow(CanvasContext canvas)
    {
        Size size = canvas.Size;
        float cx = size.Width / 2f;
        float cy = size.Height / 2f;

        // Soft floating drop shadow underneath the spirit.
        canvas.FillRoundedRect(new Rect(cx - 28f, cy + 50f, 56f, 10f), new CornerRadii(5f), Color.Argb(0x28000000));

        // Traffic-light status halo behind the sprite.
        TrafficLight light = _state.Traffic;
        if (light != TrafficLight.Green)
        {
            Color ring = light == TrafficLight.Yellow ? Tokens.Yellow : Tokens.Red;
            canvas.FillCircle(new Point(cx, cy), 62f, ring.WithAlpha(0.16f));

            var track = canvas.NewPath();
            track.AddCircle(new Point(cx, cy), 62f);
            canvas.StrokePath(track, ring.WithAlpha(0.30f), 3.5f, StrokeJoin.Round, StrokeCap.Round);

            var arc = canvas.NewPath();
            float sweep = light == TrafficLight.Yellow ? 360f * (1f - Math.Clamp(_state.YellowProgress, 0f, 1f)) : 360f;
            arc.AddArc(new Point(cx, cy), 62f, -90f, Math.Max(6f, sweep));
            canvas.StrokePath(arc, ring, 3.8f, StrokeJoin.Round, StrokeCap.Round);
        }
        else if (_state.Running)
        {
            var runningRing = canvas.NewPath();
            runningRing.AddCircle(new Point(cx, cy), 60f);
            canvas.StrokePath(runningRing, Tokens.Green.WithAlpha(0.65f), 2.8f, StrokeJoin.Round, StrokeCap.Round);
        }
    }

    private void DrawFallbackSprite(CanvasContext canvas)
    {
        Size size = canvas.Size;
        float cx = size.Width / 2f;
        float cy = size.Height / 2f;
        canvas.FillCircle(new Point(cx, cy), 40f, Color.Rgb(0xFF, 0xE6, 0xB8));
        canvas.FillCircle(new Point(cx - 12f, cy - 6f), 4f, Color.Rgb(0x2A, 0x22, 0x1E));
        canvas.FillCircle(new Point(cx + 12f, cy - 6f), 4f, Color.Rgb(0x2A, 0x22, 0x1E));
    }

    /// <summary>Gentle spring-eased floating bob so the pixel spirit feels alive on the desktop.</summary>
    private async Task FloatIdleAsync()
    {
        while (!Unmounted.IsCancellationRequested)
        {
            await _floatY.AnimateTo(-5f, MotionKit.Slow);
            await _floatY.AnimateTo(0f, MotionKit.Slow);
        }
    }

    /// <summary>
    /// Strips the pet window's Win32 frame and polls pointer hit-testing so the transparent area around the sprite
    /// passes clicks straight through to the desktop behind it.
    /// </summary>
    private async Task InitializePetWindowAsync()
    {
        nint handle = 0;
        for (int i = 0; i < 100 && !Unmounted.IsCancellationRequested; i++)
        {
            handle = AppWindow.Of(this)?.NativeHandle ?? 0;
            if (handle != 0)
                break;
            await Task.Delay(4, Unmounted);
        }
        if (handle == 0)
            return;

        _state.PetHandle = handle;
        _state.Desktop.TryDisableWindowTransitions(handle);
        _state.Desktop.TryApplyFramelessOverlay(handle, hideFromTaskbar: true, noActivate: true);
        _state.Desktop.TrySetAlwaysOnTop(handle, true);

        int clipTick = 0;
        bool lastRegionClipped = false;
        while (!Unmounted.IsCancellationRequested)
        {
            await Task.Delay(33, Unmounted);
            bool shouldClip = _state.KitchenOpen && !_dragging;
            if (shouldClip != lastRegionClipped)
            {
                lastRegionClipped = shouldClip;
                _ = _state.Desktop.TrySetEllipticRegion(
                    handle,
                    PetLeft + 10f,
                    PetTop + 10f,
                    PetLeft + PetBox - 10f,
                    PetTop + PetBox - 10f,
                    clear: !shouldClip);
            }
            if (++clipTick >= 8)
            {
                clipTick = 0;
                try { _state.CaptureClipboardIfChanged(notify: false); } catch { }
            }
            if (_state.KitchenOpen && _state.KitchenHandle != 0)
                _state.Desktop.TryEnsureWindowAbove(handle, _state.KitchenHandle);
            if (_state.SpotlightOpen && _state.SpotlightHandle != 0)
                _state.Desktop.TryEnsureWindowAbove(handle, _state.SpotlightHandle);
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

            float petCx = PetLeft + (PetBox / 2f);
            float petCy = PetTop + (PetBox / 2f);
            float dx = lx - petCx;
            float dy = ly - petCy;
            bool overPet = (dx * dx) + (dy * dy) <= 54f * 54f;

            bool isCollapsedPill = (_state.PendingQuestion is not null && _state.QuestionCollapsed)
                || (_state.PendingQuestion is null && ShouldShowOutputCard() && _state.OutputCollapsed);
            bool overBubble = HasPetFloatingUi()
                && lx >= 12f && lx <= 348f
                && (isCollapsedPill
                    ? (ly >= 154f && ly <= 214f)
                    : (ly >= 4f && ly <= 214f));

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
