using Fuju;
using Fuju.Animation;
using Fuju.Fluent;
using Fuju.Input;
using Fuju.Platform;
using Fuju.Styling;
using Fuju.Theming;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// Full-screen frosted kitchen curtain modeled on Windows 11 Task View:
/// - Top strip: height-aligned live window previews whose widths follow each window's real aspect ratio; drag
///   any window preview straight onto the countertop (or click to add).
/// - Left rail: compact icon-only verb bar (meaning &amp; permission in tooltips), zero clutter.
/// - Center: Prep Countertop (screen 0) or Execution Flow (screen 1), flipped via Ctrl+Wheel / Ctrl+1/2.
/// - Bottom drawer: Explorer-style thumbnail grid for snapshots with icon-only filters; drag any snapshot up onto
///   the countertop at the exact drop point.
/// </summary>
public sealed partial class KitchenView : Component
{
    private readonly AppState _state;
    private readonly Animated<float> _curtainAlpha = Animated.Create(0f);
    private readonly Animated<float> _topBarSlide = Animated.Create(-28f);
    private readonly Animated<float> _topBarAlpha = Animated.Create(0f);
    private readonly Animated<float> _railSlide = Animated.Create(-(Tokens.RailWidth + 36f));
    private readonly Animated<float> _railAlpha = Animated.Create(0f);
    private readonly Animated<float> _centerSlide = Animated.Create(20f);
    private readonly Animated<float> _centerScale = Animated.Create(0.97f);
    private readonly Animated<float> _centerAlpha = Animated.Create(0f);
    private readonly Animated<float> _traySlide = Animated.Create(Tokens.TrayHeight + 44f);
    private readonly Animated<float> _trayAlpha = Animated.Create(0f);
    private readonly Animated<float> _windowTravel = Animated.Create(0f);
    private readonly Animated<float> _screenSlide = Animated.Create(0f);
    private readonly Animated<float> _screenScale = Animated.Create(1f);
    private readonly Animated<float> _screenAlpha = Animated.Create(1f);
    private Node? _foregroundTile;
    [State] private partial WindowFlight? ForegroundFlight { get; set; }
    [State] private partial bool ForegroundArrived { get; set; }
    [State] private partial int DisplayedScreen { get; set; }

    [State] private partial int TrayLimit { get; set; } = 16;
    private int _targetScreen;
    private sealed record WindowFlight(Fuju.Imaging.ImageSource Image, Rect From, Rect To, float RadiusFrom, float RadiusTo);
    private bool _chipDragged;
    private bool _exiting;
    private float _resizeStartWidth;
    private float _resizeStartX;

    public KitchenView(AppState state)
    {
        _state = state;
        DisplayedScreen = _state.ScreenIndex;
        _targetScreen = _state.ScreenIndex;
        ForegroundArrived = !_state.Windows.Any(w => w.WasActive && w.Handle != 0 && w.PreviewImage is not null);
    }

    protected override Node Build()
    {
        _ = InitializeAndEnterAsync();

        return Dynamic(() =>
        {
            _ = ThemeManager.CurrentId;
            _ = I18n.Culture;

            return Stack(
                    Stack().AlignSelf(Align.Stretch, Align.Stretch)
                        .Style(() => new Style().Background(Tokens.Veil).Opacity(_curtainAlpha.Value)),
                    Column(
                            Stack(TopBar()).Height(Tokens.TopBarHeight)
                                .Style(() => new Style().Translate(0f, _topBarSlide.Value).Opacity(_topBarAlpha.Value)),
                            Row(
                                    Stack(Rail()).Width(Tokens.RailWidth)
                                        .Style(() => new Style().Translate(_railSlide.Value, 0f).Opacity(_railAlpha.Value)),
                                    Row(
                                            Stack(Center()).Grow()
                                                .Style(() => new Style().Translate(0f, _centerSlide.Value).Scale(_centerScale.Value).Opacity(_centerAlpha.Value)),
                                            RightPanelResizeGrip(),
                                            Stack(new WorkspacePanel(_state, HandleExternalDrag, AddPayloadAtNextSlot))
                                                .Style(() => new Style().Opacity(_centerAlpha.Value)))
                                        .Gap(3)
                                        .Grow())
                                .Gap(14)
                                .Grow(),
                            Stack(Tray()).Height(Tokens.TrayHeight)
                                .Style(() => new Style().Translate(0f, _traySlide.Value).Opacity(_trayAlpha.Value)))
                        .Gap(14)
                        .Padding(20)
                        .AlignItems(Align.Stretch),
                    Dynamic(ForegroundFlightLayer),
                    DragGhostLayer(),
                    Show(() => _state.ActiveVerb == VerbKind.Custom, () =>
                        Stack(
                                Row(
                                        Icon(FluentIcons.Edit20Regular).Width(14).Height(14).Foreground(Tokens.Accent),
                                        TextField(() => _state.CustomRailVerb, v => _state.CustomRailVerb = v)
                                            .Placeholder(I18n.T("verb.custom_placeholder"))
                                            .FontSize(11.5f)
                                            .Foreground(Tokens.Ink)
                                            .Background(Tokens.CanvasWell)
                                            .Border(1, Tokens.Accent)
                                            .CornerRadius(7)
                                            .Padding(8, 4)
                                            .Width(190)
                                            .TestId("rail-custom-verb-input"))
                                    .Gap(6)
                                    .Padding(10, 7)
                                    .CornerRadius(11)
                                    .Background(Tokens.PanelRaised)
                                    .Border(1.2f, Tokens.Accent)
                                    .Elevation(FluentElevation.Flyout)
                                    .AlignItems(Align.Center))
                            .Padding(new Insets(Tokens.RailWidth + 34f, Tokens.TopBarHeight + 34f, 0, 0))
                            .AlignSelf(Align.Start, Align.Start)),
                    Show(() => _state.AgentPanelOpen, () =>
                        Stack(new AgentPanel(_state))
                            .Padding(new Insets(0, Tokens.TopBarHeight + 28f, 20f, 0))
                            .AlignSelf(Align.End, Align.Start)),
                    Show(() => _state.PendingQuestion is not null || (_state.OutputCardOpen && _state.LatestOutput.Length > 0), KitchenAgentOverlay),
                    ToastBanner())
                .Theme(Tokens.Variant)
                .Focusable()
                .Shortcut(new KeyChord(Key.Escape), Dismiss)
                .DropTarget(DragEffects.Copy, DataFormat.Files, DataFormat.Text, DataFormat.Url)
                .OnDrop(OnDropAsync)
                .OnPointerPressed(_ => { if (_state.AgentPanelOpen) _state.AgentPanelOpen = false; EnsurePetOnTop(); })
                .OnPreviewScroll(OnScroll)
                .OnKeyDown(OnKeyDown)
                .OnKeyUp(OnKeyUp);
        });
    }

    internal int CurrentDisplayedScreen => DisplayedScreen;

    private Node KitchenAgentOverlay() =>
        Dynamic(() =>
        {
            if (_state.PendingQuestion is not null)
            {
                return _state.QuestionCollapsed
                    ? Stack(AgentCards.QuestionCollapsedPill(_state))
                        .Padding(new Insets(0, Tokens.TopBarHeight + 22f, 0, 0))
                        .AlignSelf(Align.Center, Align.Start)
                    : Stack(AgentCards.QuestionCard(_state))
                        .Width(460)
                        .Padding(new Insets(0, Tokens.TopBarHeight + 22f, 0, 0))
                        .AlignSelf(Align.Center, Align.Start);
            }

            if (_state.OutputCardOpen && _state.LatestOutput.Length > 0)
            {
                return _state.OutputCollapsed
                    ? Stack(AgentCards.OutputCollapsedPill(_state))
                        .Padding(new Insets(0, Tokens.TopBarHeight + 22f, 0, 0))
                        .AlignSelf(Align.Center, Align.Start)
                    : Stack(AgentCards.OutputCard(_state))
                        .Width(480)
                        .Padding(new Insets(0, Tokens.TopBarHeight + 22f, 0, 0))
                        .AlignSelf(Align.Center, Align.Start);
            }

            return Stack();
        });

    private Node Center() =>
        Column(
                Stack(
                        Dynamic(() =>
                        {
                            _ = I18n.Culture;
                            _ = ThemeManager.CurrentId;
                            int target = _state.ScreenIndex;
                            if (target != _targetScreen)
                                _ = SwitchScreenAsync(target);

                            return (Node)(DisplayedScreen == 0
                                ? new PrepScreen(_state)
                                : new FlowScreen(_state));
                        }))
                    .Style(() => new Style()
                        .Translate(_screenSlide.Value, 0f)
                        .Scale(_screenScale.Value)
                        .Opacity(_screenAlpha.Value))
                    .Grow(),
                SharedActionBar())
            .Gap(10)
            .AlignItems(Align.Stretch)
            .AlignSelf(Align.Stretch)
            .Grow();

    private bool CanFire => !_state.Running && (_state.Cards.Count > 0 || !string.IsNullOrWhiteSpace(_state.ShortIntent));

    private Node SharedActionBar() =>
        Dynamic(() =>
        {
            _ = ThemeManager.CurrentId;
            _ = I18n.Culture;
            bool isFlow = DisplayedScreen == 1;

            if (isFlow)
            {
                return Row(
                        TextField(() => _state.FlowReplyDraft, v => _state.FlowReplyDraft = v)
                            .Placeholder(I18n.T("flow.reply_placeholder"))
                            .Background(Tokens.PanelRaised)
                            .Foreground(Tokens.Ink)
                            .Border(1, Tokens.StrokeSubtle)
                            .CornerRadius(9)
                            .Padding(12, 7)
                            .TestId("flow-reply-input")
                            .OnKeyDown(e =>
                            {
                                if (e.Kind == KeyEventKind.Down && e.Key == Key.Enter)
                                {
                                    e.Handled = true;
                                    _state.SubmitFlowReply();
                                }
                            })
                            .Grow(),
                        Dynamic(() => SharedPrimaryButton(
                            FluentIcons.Send20Filled,
                            I18n.T("flow.reply_send"),
                            !string.IsNullOrWhiteSpace(_state.FlowReplyDraft),
                            () => _state.SubmitFlowReply(),
                            "flow-reply-send")))
                    .Gap(10)
                    .Height(52)
                    .Padding(12, 7)
                    .CornerRadius(Tokens.RadiusPanel)
                    .Background(Tokens.Panel)
                    .Border(1, Tokens.StrokeSubtle)
                    .Elevation(FluentElevation.Control)
                    .AlignSelf(Align.Stretch)
                    .AlignItems(Align.Center);
            }

            return Row(
                    Row(
                            W.Dot(Tokens.Accent, 6),
                            Text(() => I18n.T("kitchen.cards_count", _state.Cards.Count))
                                .FontSize(11)
                                .Foreground(Tokens.InkMuted),
                            W.Dot(Tokens.StrokeStrong, 4),
                            Text(() => I18n.T("kitchen.links", _state.Edges.Count))
                                .FontSize(11)
                                .Foreground(Tokens.InkMuted))
                        .Gap(8)
                        .AlignItems(Align.Center)
                        .ToolTip(I18n.T("canvas.zoom_hint")),
                    Show(() => Math.Abs(_state.CanvasZoom - 1f) > 0.02f || Math.Abs(_state.CanvasPanX) > 4f || Math.Abs(_state.CanvasPanY) > 4f, () =>
                        W.Pill(
                            I18n.T("canvas.reset_view", (int)Math.Round(_state.CanvasZoom * 100f)),
                            false,
                            () => _state.ResetCanvasView(),
                            Tokens.Accent).TestId("canvas-reset-view")),
                    Show(() => _state.PendingFromId is not null, () =>
                        W.Pill(I18n.T("kitchen.pick_second"), true, () =>
                        {
                            _state.PendingFromId = null;
                            _state.ActiveVerb = null;
                        }, Tokens.Accent)),
                    TextField(() => _state.ShortIntent, v => _state.ShortIntent = v)
                        .Placeholder(I18n.T("kitchen.intent_placeholder"))
                        .Background(Tokens.PanelRaised)
                        .Foreground(Tokens.Ink)
                        .Border(1, Tokens.StrokeSubtle)
                        .CornerRadius(9)
                        .Padding(12, 7)
                        .TestId("intent-input")
                        .OnKeyDown(e =>
                        {
                            if (e.Kind == KeyEventKind.Down && e.Key == Key.Enter && (e.Modifiers & KeyModifiers.Control) != 0)
                            {
                                e.Handled = true;
                                _state.FireRequested?.Invoke();
                            }
                        })
                        .Grow(),
                    Show(() => _state.Cards.Count > 0, () =>
                        W.IconButton(FluentIcons.Delete20Regular, I18n.T("kitchen.clear"), () => _state.ClearCountertop())
                            .TestId("clear-countertop")),
                    Dynamic(() => SharedPrimaryButton(
                        FluentIcons.Fire20Filled,
                        I18n.T("kitchen.fire"),
                        CanFire,
                        () => _state.FireRequested?.Invoke(),
                        "fire")))
                .Gap(10)
                .Height(52)
                .Padding(12, 7)
                .CornerRadius(Tokens.RadiusPanel)
                .Background(Tokens.Panel)
                .Border(1, Tokens.StrokeSubtle)
                .Elevation(FluentElevation.Control)
                .AlignSelf(Align.Stretch)
                .AlignItems(Align.Center);
        });

    private static Node SharedPrimaryButton(VectorPath icon, string label, bool ready, Action onClick, string testId) =>
        Stack(
                Row(
                        Icon(icon).Width(16).Height(16).Foreground(ready ? Color.White : Tokens.InkMuted),
                        Text(label).FontSize(13).FontWeight(600).Foreground(ready ? Color.White : Tokens.InkMuted))
                    .Gap(7)
                    .AlignItems(Align.Center))
            .Padding(20, 9)
            .CornerRadius(Tokens.RadiusChip)
            .Background(ready ? Tokens.Fire : Tokens.PanelRaised)
            .Border(1, ready ? Tokens.Fire : Tokens.Stroke)
            .Cursor(ready ? CursorShape.PointingHand : CursorShape.Arrow)
            .Opacity(ready ? 1f : 0.72f)
            .Hover(s =>
            {
                if (ready)
                    s.Background(Tokens.FireHover).Scale(1.03f);
            })
            .Pressed(s =>
            {
                if (ready)
                    s.Background(Tokens.FirePressed).Scale(0.98f);
            })
            .Transition(StyleProperties.Background | StyleProperties.Transform | StyleProperties.Opacity, MotionKit.Quick)
            .TestId(testId)
            .OnPointerPressed(_ => onClick())
            .OnKeyDown(e =>
            {
                if (e.Kind == KeyEventKind.Down && (e.Key == Key.Enter || e.Key == Key.Space))
                {
                    e.Handled = true;
                    onClick();
                }
            })
            .ToolTip(label)
            .TabStop(true);

    private Node TopBar() =>
        Row(
                W.HorizontalScroll(
                        Dynamic(() => _state.Windows.Count == 0
                            ? (Node)W.Empty(I18n.T("windows.empty"), FluentIcons.Window20Regular)
                            : Row(_state.Windows.Select(w => (Node)WindowPreviewTile(w)).ToArray())
                                .Gap(14)
                                .AlignItems(Align.Center)))
                    .TestId("top-windows-scroll")
                    .Grow(),
                Column(
                        Row(
                                W.IconButton(FluentIcons.ArrowReset20Regular, I18n.T("kitchen.refresh"), () =>
                                {
                                    int count = _state.RefreshDesktopWindows(includeThumbnails: true);
                                    _state.RefreshSystemSnapshots(includeClipboard: true);
                                    _state.Notify(I18n.T("toast.refreshed", count));
                                }),
                                W.IconButton(FluentIcons.ClipboardPaste20Regular, I18n.T("kitchen.paste"), () => _state.CaptureClipboard()),
                                W.IconButton(FluentIcons.DarkTheme20Regular, ThemeTooltip(), () =>
                                {
                                    ThemeManager.Cycle();
                                    RefreshBlur();
                                }).TestId("toggle-theme"),
                                W.IconButton(FluentIcons.Translate20Regular, I18n.T("kitchen.lang"), () => I18n.Toggle())
                                    .TestId("toggle-lang"),
                                W.IconButton(FluentIcons.Target20Regular, I18n.T("kitchen.spotlight"), () => _state.PreviewSpotlightGuide())
                                    .TestId("preview-spotlight"),
                                W.IconButton(FluentIcons.Dismiss20Regular, I18n.T("kitchen.close"), () => _state.RequestCloseKitchen()))
                            .Gap(4)
                            .AlignItems(Align.Center),
                        Row(AgentStatusPill(), ScreenSwitcher())
                            .Gap(8)
                            .AlignItems(Align.Center)
                            .AlignSelf(Align.End))
                    .Gap(8)
                    .AlignItems(Align.End))
            .Gap(14)
            .Padding(14, 10)
            .CornerRadius(Tokens.RadiusPanel)
            .Background(Tokens.Panel)
            .Border(1, Tokens.StrokeSubtle)
            .Elevation(FluentElevation.Control)
            .AlignItems(Align.Center);

    private static string ThemeTooltip()
    {
        string name = ThemeManager.CurrentId switch
        {
            KitchenThemeId.Win11Dark => I18n.T("theme.win11_dark"),
            KitchenThemeId.LiquidGlass => I18n.T("theme.liquid_glass"),
            _ => I18n.T("theme.win11_light"),
        };
        return I18n.T("kitchen.theme") + " · " + name;
    }

    private Node AgentStatusPill() =>
        Dynamic(() =>
        {
            _ = _state.ActiveBackend;
            _ = _state.SessionVersion;
            _ = _state.ExecutionMode;
            _ = _state.ModelsVersion;
            _ = I18n.Culture;
            _ = ThemeManager.CurrentId;

            IAgentEngine engine = _state.Engine;
            bool ready = engine.Available || engine.Kind == AgentBackendKind.Mock;
            string sessionTag = engine.ActiveSessionId is { Length: > 0 } sid
                ? "#" + (sid.Length > 6 ? sid[..6] : sid)
                : I18n.T("agent.session_new_badge");

            string modeLabel = _state.ExecutionMode switch
            {
                AgentExecutionMode.AutoReview => I18n.T("agent.mode.auto_review"),
                AgentExecutionMode.FullAccess => I18n.T("agent.mode.full_access"),
                _ => I18n.T("agent.mode.ask_approval"),
            };
            Color modeColor = _state.ExecutionMode switch
            {
                AgentExecutionMode.AutoReview => Tokens.Violet,
                AgentExecutionMode.FullAccess => Tokens.Fire,
                _ => Tokens.Blue,
            };

            string modelTag = string.Empty;
            if (!string.IsNullOrWhiteSpace(_state.SelectedModel))
            {
                string shortModel = _state.SelectedModel.Contains('/')
                    ? _state.SelectedModel[(_state.SelectedModel.IndexOf('/') + 1)..]
                    : _state.SelectedModel;
                if (shortModel.Length > 16)
                    shortModel = shortModel[..16] + "…";
                modelTag = string.IsNullOrWhiteSpace(_state.SelectedEffort)
                    ? shortModel
                    : $"{shortModel} ({_state.SelectedEffort})";
            }

            string summary = string.IsNullOrEmpty(modelTag)
                ? $"{engine.DisplayName} · {sessionTag}"
                : $"{engine.DisplayName} · {modelTag} · {sessionTag}";

            return Row(
                    W.Dot(ready ? Tokens.Green : Tokens.Yellow, 6),
                    Text(summary)
                        .FontSize(11)
                        .FontWeight(600)
                        .Foreground(Tokens.Ink)
                        .MaxLines(1),
                    Stack(Text(modeLabel).FontSize(9.5f).FontWeight(700).Foreground(modeColor))
                        .Padding(6, 1)
                        .CornerRadius(999)
                        .Background(modeColor.WithAlpha(0.15f)))
                .Gap(6)
                .Padding(10, 6)
                .CornerRadius(10)
                .Background(_state.AgentPanelOpen ? Tokens.AccentSoft : Tokens.CanvasWell)
                .Border(1, _state.AgentPanelOpen ? Tokens.Accent : Tokens.StrokeSubtle)
                .Cursor(CursorShape.PointingHand)
                .Hover(s => s
                    .Background(Tokens.PanelHover)
                    .BorderColor(Tokens.StrokeStrong)
                    .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick)
                .AlignItems(Align.Center)
                .TestId("agent-panel-toggle")
                .TabStop(true)
                .OnPointerPressed(e =>
                {
                    e.Handled = true;
                    _state.AgentPanelOpen = !_state.AgentPanelOpen;
                    if (_state.AgentPanelOpen)
                    {
                        _ = _state.RefreshModelsAsync();
                        _ = _state.RefreshSessionsAsync();
                    }
                })
                .ToolTip(I18n.T("agent.tooltip"));
        });

    private Node ScreenSwitcher() =>
        Row(
                ScreenTabButton(0, FluentIcons.Grid20Regular, I18n.T("kitchen.screen.prep")),
                ScreenTabButton(1, FluentIcons.Branch20Regular, I18n.T("kitchen.screen.flow")))
            .Gap(3)
            .Padding(3)
            .CornerRadius(10)
            .Background(Tokens.CanvasWell)
            .Border(1, Tokens.StrokeSubtle)
            .AlignSelf(Align.End)
            .ToolTip(I18n.T("kitchen.screen.hint"));

    private Node ScreenTabButton(int index, VectorPath icon, string label)
    {
        bool active = _state.ScreenIndex == index;
        return Row(
                Icon(icon).Width(14).Height(14).Foreground(active ? Tokens.Accent : Tokens.InkMuted),
                Text(label).FontSize(11).FontWeight(active ? 600 : 500).Foreground(active ? Tokens.Ink : Tokens.InkMuted))
            .Gap(6)
            .Padding(10, 5)
            .CornerRadius(7)
            .Background(active ? Tokens.PanelRaised : Color.Transparent)
            .Border(1, active ? Tokens.Stroke : Color.Transparent)
            .Elevation(active ? FluentElevation.Card : FluentElevation.Layer)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s
                .Background(active ? Tokens.PanelHover : Tokens.PanelRaised.WithAlpha(0.55f))
                .BorderColor(active ? Tokens.StrokeStrong : Tokens.StrokeSubtle)
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
            .Pressed(s => s
                .Background(Tokens.PanelPressed)
                .Scale(0.97f)
                .Transition(StyleProperties.Background | StyleProperties.Transform, MotionKit.Quick))
            .FocusVisible(s => s.Ring(Tokens.FocusRing, 2f, 2f))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick)
            .AlignItems(Align.Center)
            .TestId("screen-" + index)
            .TabStop(true)
            .OnPointerPressed(_ => _state.ScreenIndex = index)
            .OnKeyDown(e =>
            {
                if (e.Kind == KeyEventKind.Down && (e.Key == Key.Enter || e.Key == Key.Space))
                {
                    e.Handled = true;
                    _state.ScreenIndex = index;
                }
            })
            .ToolTip(label + " · " + I18n.T("kitchen.screen.hint"));
    }

    /// <summary>Compact icon-only verb rail; hover tooltip explains verb name + read/write permission.</summary>
    private Node RightPanelResizeGrip() =>
        Show(() => _state.RightPanelOpen, () =>
            Stack(
                    Stack()
                        .Width(3)
                        .Height(52)
                        .CornerRadius(2)
                        .Background(Tokens.StrokeStrong)
                        .AlignSelf(Align.Center, Align.Center))
                .Width(10)
                .AlignSelf(Align.Stretch, Align.Stretch)
                .Cursor(CursorShape.ResizeLeftRight)
                .Hover(s => s.Background(Tokens.Accent.WithAlpha(0.18f)))
                .CornerRadius(5)
                .TestId("right-panel-resizer")
                .Draggable(OnRightPanelResizeDrag, threshold: 2)
                .OnDoubleClick(() => _state.RightPanelWidth = Tokens.RightPanelWidth)
                .ToolTip(I18n.T("right.resize_hint")));

    private void OnRightPanelResizeDrag(DragEventArgs e)
    {
        switch (e.Phase)
        {
            case DragPhase.Started:
                _state.PanelResizing = true;
                _resizeStartWidth = _state.RightPanelWidth;
                _resizeStartX = e.WindowPosition.X;
                break;
            case DragPhase.Moved:
                float dx = e.WindowPosition.X - _resizeStartX;
                _state.RightPanelWidth = Math.Clamp(_resizeStartWidth - dx, 260f, 1080f);
                break;
            case DragPhase.Ended:
            case DragPhase.Cancelled:
                _state.PanelResizing = false;
                break;
        }
    }

    private Node Rail() =>
        Column(
                Dynamic(() => Column(
                        Verbs.All
                            .Concat([VerbKind.Link, VerbKind.Custom])
                            .Select(v => (Node)VerbButton(v))
                            .ToArray())
                    .Gap(6)
                    .AlignItems(Align.Center)),
                Spacer(),
                Column(
                        W.Dot(Tokens.Blue, 7).ToolTip(I18n.T("verb.readonly")),
                        W.Dot(Tokens.Fire, 7).ToolTip(I18n.T("verb.writable")),
                        W.Dot(Tokens.Violet, 7).ToolTip(I18n.T("verbs.fork")))
                    .Gap(6)
                    .AlignItems(Align.Center))
            .Gap(10)
            .Padding(10, 12)
            .CornerRadius(Tokens.RadiusPanel)
            .Background(Tokens.Panel)
            .Border(1, Tokens.StrokeSubtle)
            .Elevation(FluentElevation.Control)
            .AlignItems(Align.Center)
            .Clip();

    private Node VerbButton(VerbKind verb)
    {
        bool active = _state.ActiveVerb == verb;
        Color tint = verb.AccentColor();
        string name = I18n.T("verbs." + verb.ToString().ToLowerInvariant());
        string perm = verb.IsReadOnly() ? I18n.T("verb.readonly") : I18n.T("verb.writable");

        return Stack(
                Icon(verb.IconPath()).Width(16).Height(16).Foreground(active ? Color.White : tint)
                    .AlignSelf(Align.Center, Align.Center))
            .Width(42)
            .Height(42)
            .CornerRadius(11)
            .Background(active ? tint : Tokens.PanelRaised)
            .Border(1.2f, active ? tint : Tokens.StrokeSubtle)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s
                .Background(active ? tint : tint.WithAlpha(0.16f))
                .BorderColor(tint)
                .Scale(1.06f)
                .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick))
            .Pressed(s => s.Scale(0.94f).Transition(StyleProperties.Transform, MotionKit.Quick))
            .FocusVisible(s => s.Ring(Tokens.FocusRing, 2f, 2f))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick)
            .TestId("verb-" + verb.ToString().ToLowerInvariant())
            .OnPointerPressed(_ => _state.PickVerb(verb))
            .OnKeyDown(e =>
            {
                if (e.Kind == KeyEventKind.Down && (e.Key == Key.Enter || e.Key == Key.Space))
                {
                    e.Handled = true;
                    _state.PickVerb(verb);
                }
            })
            .ToolTip(name + " · " + perm)
            .TabStop(true);
    }

    private Node Tray() =>
        Dynamic(() =>
        {
            _ = I18n.Culture;
            _ = ThemeManager.CurrentId;
            (VectorPath Icon, string Key)[] filters =
            [
                (FluentIcons.Apps20Regular, "filter.all"),
                (FluentIcons.Clock20Regular, "filter.time"),
                (FluentIcons.History20Regular, "filter.round"),
                (FluentIcons.Filter20Regular, "filter.kind"),
                (FluentIcons.Target20Regular, "filter.proximity"),
            ];

            return Column(
                    Row(
                            Row(filters
                                .Select((f, index) => (Node)W.IconChip(f.Icon, I18n.T(f.Key), _state.FilterIndex == index, () =>
                                {
                                    _state.FilterIndex = index;
                                    TrayLimit = 16;
                                }, Tokens.Accent))
                                .ToArray())
                                .Gap(6),
                            Spacer(),
                            W.IconButton(FluentIcons.ClipboardPaste20Regular, I18n.T("kitchen.paste"), () => _state.CaptureClipboard()))
                        .Gap(10)
                        .Height(30)
                        .AlignItems(Align.Center),
                    Show(() => _state.VisibleSnapshots().Count == 0, () =>
                        Stack(W.Empty(
                                _state.Snapshots.Count == 0 ? I18n.T("tray.empty") : I18n.T("tray.filter_empty"),
                                FluentIcons.ClipboardPaste20Regular))
                            .Padding(12, 24)),
                    Show(() => _state.VisibleSnapshots().Count > 0, () =>
                        W.HorizontalScroll(
                                Row(
                                        For(
                                            () => _state.VisibleSnapshots().Take(TrayLimit),
                                            s => s.Id + "|" + (s.Used ? "1" : "0"),
                                            SnapshotPreviewTile),
                                        Show(() => _state.VisibleSnapshots().Count > TrayLimit, () =>
                                            W.Pill(
                                                I18n.T("tray.load_more", _state.VisibleSnapshots().Count - TrayLimit),
                                                false,
                                                () => TrayLimit += 16,
                                                Tokens.Accent).TestId("tray-load-more")))
                                    .Gap(12)
                                    .AlignItems(Align.Center))
                            .TestId("tray-snapshots-scroll")
                            .Grow()))
                .Gap(10)
                .Padding(16, 12)
                .CornerRadius(Tokens.RadiusCardPanel)
                .Background(Tokens.Panel)
                .Border(1, Tokens.Stroke)
                .Elevation(FluentElevation.Flyout)
                .AlignItems(Align.Stretch)
                .Clip();
        });

    private Node ToastBanner() =>
        Show(() => _state.Toast.Length > 0, () =>
            Stack(
                    Row(
                            Icon(FluentIcons.CheckmarkCircle20Filled).Width(14).Height(14).Foreground(Tokens.Green),
                            Text(() => _state.Toast).FontSize(12).Foreground(Tokens.Ink))
                        .Gap(8)
                        .AlignItems(Align.Center))
                .Padding(14, 8)
                .CornerRadius(Tokens.RadiusChip)
                .Background(Tokens.PanelRaised)
                .Border(1, Tokens.Stroke)
                .Elevation(FluentElevation.Flyout)
                .AlignSelf(Align.Center, Align.Start));

    private async Task OnDropAsync(DropEventArgs e)
    {
        if (e.Data.Contains(DataFormat.Files) && await e.Data.GetFilesAsync() is { Length: > 0 } files)
        {
            foreach (var file in files.Take(8))
            {
                string path = file.LocalPath ?? file.Name;
                _state.AddDroppedFile(path, Path.GetFileName(path));
            }

            _state.Notify(I18n.T("pet.pasted", Path.GetFileName(files[0].LocalPath ?? files[0].Name)));
        }
        else if (e.Data.Contains(DataFormat.Url) && await e.Data.GetUrlAsync() is { Length: > 0 } url)
        {
            string title = url.Length > 42 ? url[..42] + "…" : url;
            _state.AddSnapshot(SnapshotKind.Link, title, url);
            _state.Notify(I18n.T("pet.pasted", title));
        }
        else if (await e.Data.GetTextAsync() is { Length: > 0 } text)
        {
            string trimmed = text.Trim();
            string title = trimmed.Length > 42 ? trimmed[..42] + "…" : trimmed;
            _state.AddSnapshot(SnapshotKind.Text, title, trimmed);
            _state.Notify(I18n.T("pet.pasted", title));
        }
    }

    private void OnScroll(ScrollEventArgs e)
    {
        if ((e.Modifiers & KeyModifiers.Control) == 0)
            return;
        e.Handled = true;
        if (e.DeltaY > 0)
            _state.ScreenIndex = 1;
        else if (e.DeltaY < 0)
            _state.ScreenIndex = 0;
    }

    private void Dismiss()
    {
        if (_state.AgentPanelOpen)
        {
            _state.AgentPanelOpen = false;
            return;
        }

        if (_state.PendingVerbPopover is not null)
        {
            _state.PendingVerbPopover = null;
            return;
        }

        if (_state.PendingFromId is not null || _state.ActiveVerb is not null)
        {
            _state.PendingFromId = null;
            _state.ActiveVerb = null;
            return;
        }

        _state.RequestCloseKitchen();
    }

    private void OnKeyDown(KeyEventArgs e)
    {
        if (e.Kind != KeyEventKind.Down)
            return;

        if (e.Key == Key.Space || e.Code == KeyCode.Space)
        {
            _state.CanvasSpacePanning = true;
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Dismiss();
            return;
        }

        if (e.Key.IsCharacter && e.Key.CodePoint == '1' && (e.Modifiers & KeyModifiers.Control) != 0)
        {
            e.Handled = true;
            _state.ScreenIndex = 0;
            return;
        }

        if (e.Key.IsCharacter && e.Key.CodePoint == '2' && (e.Modifiers & KeyModifiers.Control) != 0)
        {
            e.Handled = true;
            _state.ScreenIndex = 1;
            return;
        }

        if ((e.Modifiers & KeyModifiers.Control) != 0 && e.Key.IsCharacter)
        {
            int cp = e.Key.CodePoint;
            if (cp == 'v' || cp == 'V')
            {
                e.Handled = true;
                _state.CaptureClipboard();
            }
            else if (cp == 'p' || cp == 'P')
            {
                e.Handled = true;
                _state.OpenRightPanelTab(0);
            }
            else if (cp == 'g' || cp == 'G')
            {
                e.Handled = true;
                _state.OpenRightPanelTab(1);
            }
            else if (cp == 't' || cp == 'T')
            {
                e.Handled = true;
                _state.OpenRightPanelTab(2);
            }
            else if (cp == '`' || cp == '~')
            {
                e.Handled = true;
                string dir = Directory.Exists(_state.WorkspaceBrowseDir) ? _state.WorkspaceBrowseDir : _state.ProjectDirectory;
                if (_state.Desktop.TryOpenTerminal(dir))
                    _state.Notify(I18n.T("toast.terminal_opened"));
            }
        }
    }

    private void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.Space && _state.CanvasSpacePanning)
        {
            _state.CanvasSpacePanning = false;
            e.Handled = true;
        }
    }
}