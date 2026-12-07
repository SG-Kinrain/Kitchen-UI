using Fuju;
using Fuju.Animation;
using Fuju.Fluent;
using Fuju.Graphics;
using Fuju.Input;
using Fuju.Platform;
using Fuju.Styling;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// The prep screen: direct-manipulation zoomable/pannable countertop with rock-solid card dragging,
/// edge-port bezier wiring with directional arrowheads, bidirectional loopback separation, inline verb picker
/// (preset, plain ->, or custom text), double-click edge verb editing, and fly-away animation on fire.
/// </summary>
public sealed partial class PrepScreen : Component
{
    private const float CanvasVirtualWidth = 3200f;
    private const float CanvasVirtualHeight = 2000f;

    private readonly AppState _state;
    private readonly Dictionary<string, CardView> _cardViews = new();
    private StackLayout? _canvasHost;
    private ScrollViewNode? _scrollHost;
    private AbsoluteLayout? _surfaceNode;
    private bool _panning;
    private Point _panStartWin;
    private Point _panStartOffset;

    public PrepScreen(AppState state) => _state = state;

    protected override Node Build()
    {
        // Keep the background canvas, cards, edge badges, and inline verb popover as siblings in a single
        // Absolute layout so no stacked overlay container steals pointer hit-testing from upstream cards.
        _surfaceNode = Absolute(
                Canvas(DrawGrid)
                    .Start(0f)
                    .Top(0f)
                    .End(0f)
                    .Bottom(0f)
                    .ZIndex(0),
                Canvas(DrawWires)
                    .Start(0f)
                    .Top(0f)
                    .End(0f)
                    .Bottom(0f)
                    .ZIndex(0)
                    .OnPointerPressed(_ =>
                    {
                        _state.PendingVerbPopover = null;
                        _state.PendingFromId = null;
                        _state.ActiveVerb = null;
                        if (_state.EditingEdgeId is not null)
                            _state.CancelEditEdge();
                    })
                    .OnPointerReleased(_ =>
                    {
                        if (!_panning)
                            _canvasHost?.Focus();
                    }),
                For(() => _state.Cards, c => c.Id, BuildCardNode),
                For(() => _state.Edges, e => e.Id, BuildEdgeBadge),
                For(
                    () =>
                    {
                        _ = I18n.Culture;
                        _ = ThemeManager.CurrentId;
                        return _state.PendingVerbPopover is { } p ? [p] : Array.Empty<PendingVerbChoice>();
                    },
                    p => $"{p.FromId}->{p.ToId}@{p.MidX:0.##},{p.MidY:0.##}|{I18n.Culture}|{ThemeManager.CurrentId}",
                    BuildInlineVerbPopoverCard))
            .Width(CanvasVirtualWidth)
            .Height(CanvasVirtualHeight);

        _scrollHost = ScrollView(_surfaceNode, ScrollAxes.Both)
            .ZoomRange(0.35f, 2.4f)
            .ZoomMode(ScrollZoomMode.Disabled)
            .ZoomFactor(() => _state.CanvasZoom, z => _state.CanvasZoom = z)
            .ScrollBars(false)
            .TestId("prep-scroll")
            .Grow();

        _canvasHost = Stack(
                _scrollHost,
                Show(() => _state.Cards.Count == 0, () =>
                    Stack(W.Empty(I18n.T("kitchen.empty"), FluentIcons.Sparkle20Regular))
                        .Padding(18, 12)
                        .CornerRadius(12)
                        .Background(Tokens.PanelRaised)
                        .Border(1, Tokens.StrokeSubtle)
                        .Elevation(FluentElevation.Card)
                        .AlignSelf(Align.Center, Align.Center)),
                Show(() => _state.CanvasSpacePanning, () =>
                    Stack()
                        .AlignSelf(Align.Stretch, Align.Stretch)
                        .Cursor(CursorShape.Grabbing)))
            .CornerRadius(Tokens.RadiusPanel)
            .Background(Tokens.CanvasWell)
            .Border(1, Tokens.StrokeSubtle)
            .Focusable()
            .Cursor(() => _panning || _state.CanvasSpacePanning, CursorShape.Grabbing, CursorShape.Arrow)
            .OnPreviewScroll(OnCanvasScroll)
            .OnPointerPressed(OnCanvasPointerPressed)
            .OnPointerMoved(OnCanvasPointerMoved)
            .OnPointerReleased(OnCanvasPointerReleased)
            .OnKeyDown(e =>
            {
                if (e.Kind == KeyEventKind.Down && (e.Key == Key.Space || e.Code == KeyCode.Space))
                {
                    _state.CanvasSpacePanning = true;
                    e.Handled = true;
                }
            })
            .OnKeyUp(e =>
            {
                if (e.Key == Key.Space || e.Code == KeyCode.Space)
                {
                    _state.CanvasSpacePanning = false;
                    e.Handled = true;
                }
            })
            .Grow()
            .Clip();

        Func<Rect> viewportProvider = () => _canvasHost?.BoundsInWindow ?? default;
        Func<(Rect, Rect)> geometryProvider = () => (_canvasHost?.BoundsInWindow ?? default, _surfaceNode?.BoundsInWindow ?? default);
        Action resetView = () =>
        {
            if (_scrollHost is { } sv)
            {
                sv.ZoomFactor = 1f;
                sv.ScrollTo(0f, 0f, animate: false);
                _state.CanvasZoom = sv.ZoomFactor;
                _state.CanvasPanX = sv.ScrollOffset.X;
                _state.CanvasPanY = sv.ScrollOffset.Y;
            }
        };
        _state.LiveCountertopBounds = viewportProvider;
        _state.LiveCanvasGeometry = geometryProvider;
        _state.ResetCanvasViewRequested = resetView;
        Unmounted.Register(() =>
        {
            if (_state.LiveCountertopBounds == viewportProvider)
                _state.LiveCountertopBounds = null;
            if (_state.LiveCanvasGeometry == geometryProvider)
                _state.LiveCanvasGeometry = null;
            if (_state.ResetCanvasViewRequested == resetView)
                _state.ResetCanvasViewRequested = null;
        });
        _ = SyncCountertopBoundsAsync();

        return Column(
                _canvasHost,
                ActionBar())
            .Gap(10)
            .AlignItems(Align.Stretch)
            .AlignSelf(Align.Stretch)
            .Grow();
    }

    private void OnCanvasScroll(ScrollEventArgs e)
    {
        if ((e.Modifiers & KeyModifiers.Alt) == 0 || _scrollHost is not { } sv)
            return;

        e.Handled = true;
        float step = e.DeltaY < 0 ? 1.12f : (1f / 1.12f);
        float nextZoom = Math.Clamp(_state.CanvasZoom * step, 0.35f, 2.4f);
        Rect vp = sv.BoundsInWindow;
        Point? focal = vp.Width > 0 && vp.Height > 0
            ? new Point(e.Event.Position.X - vp.X, e.Event.Position.Y - vp.Y)
            : null;
        sv.ChangeZoom(nextZoom, focal);
        _state.CanvasZoom = sv.ZoomFactor;
        _state.CanvasPanX = sv.ScrollOffset.X;
        _state.CanvasPanY = sv.ScrollOffset.Y;
    }

    private void OnCanvasPointerPressed(PointerEventArgs e)
    {
        if (_scrollHost is not { } sv)
            return;

        bool middleBtn = e.Button == PointerButton.Middle;
        bool spacePan = e.Button == PointerButton.Primary && _state.CanvasSpacePanning;
        if (!middleBtn && !spacePan)
            return;

        _panning = true;
        _panStartWin = e.WindowPosition;
        _panStartOffset = sv.ScrollOffset;
        e.Handled = true;
    }

    private void OnCanvasPointerMoved(PointerEventArgs e)
    {
        if (!_panning || _scrollHost is not { } sv)
            return;

        float dx = e.WindowPosition.X - _panStartWin.X;
        float dy = e.WindowPosition.Y - _panStartWin.Y;
        sv.ScrollTo(_panStartOffset.X - dx, _panStartOffset.Y - dy, animate: false);
        _state.CanvasPanX = sv.ScrollOffset.X;
        _state.CanvasPanY = sv.ScrollOffset.Y;
        e.Handled = true;
    }

    private void OnCanvasPointerReleased(PointerEventArgs e)
    {
        if (!_panning)
            return;
        _panning = false;
        e.Handled = true;
    }

    private void OnSpacePanDrag(DragEventArgs e)
    {
        if (_scrollHost is not { } sv)
            return;

        switch (e.Phase)
        {
            case DragPhase.Started:
                _panning = true;
                _panStartWin = e.WindowPosition;
                _panStartOffset = sv.ScrollOffset;
                break;
            case DragPhase.Moved:
                float dx = e.WindowPosition.X - _panStartWin.X;
                float dy = e.WindowPosition.Y - _panStartWin.Y;
                sv.ScrollTo(_panStartOffset.X - dx, _panStartOffset.Y - dy);
                _state.CanvasPanX = sv.ScrollOffset.X;
                _state.CanvasPanY = sv.ScrollOffset.Y;
                break;
            case DragPhase.Ended:
            case DragPhase.Cancelled:
                _panning = false;
                break;
        }
    }

    private async Task SyncCountertopBoundsAsync()
    {
        while (!Unmounted.IsCancellationRequested)
        {
            if (_canvasHost is { } host)
            {
                Rect rect = host.BoundsInWindow;
                if (rect.Width > 0 && rect.Height > 0)
                    _state.CountertopBoundsInWindow = rect;
            }

            await Task.Delay(120, Unmounted);
        }
    }

    private Node BuildCardNode(CountertopCard card)
    {
        var view = new CardView(_state, card, _cardViews.Count, () => _surfaceNode?.BoundsInWindow ?? default);
        _cardViews[card.Id] = view;
        return view
            .Start(() =>
            {
                _ = _state.LayoutVersion;
                return card.X;
            })
            .Top(() =>
            {
                _ = _state.LayoutVersion;
                return card.Y;
            })
            .ZIndex(() =>
            {
                _ = _state.LayoutVersion;
                return card.ZOrder;
            });
    }

    private Point ComputeEdgeBadgeOrigin(VerbEdge edge)
    {
        CountertopCard? from = _state.FindCard(edge.FromId);
        CountertopCard? to = _state.FindCard(edge.ToId);
        if (from is null || to is null)
            return new Point(-1000f, -1000f);

        (Point a, Point c1, Point c2, Point b) = ComputeEdgeCurve(edge, from, to);
        Point mid = CubicAt(a, c1, c2, b, 0.5f);
        return new Point(Math.Max(8f, mid.X - 42f), Math.Max(8f, mid.Y - 14f));
    }

    /// <summary>Interactive midpoint verb badge on top of an existing bezier edge (double-click to edit, click × to remove).</summary>
    private Node BuildEdgeBadge(VerbEdge edge)
    {
        return Dynamic(() =>
        {
            _ = I18n.Culture;
            _ = ThemeManager.CurrentId;
            _ = _state.EditingEdgeId;
            Color tint = edge.Verb.AccentColor();
            bool isEditing = _state.EditingEdgeId == edge.Id;

        Node badge;
        if (isEditing)
        {
            badge = Row(
                    TextField(() => _state.EditingEdgeDraft, v => _state.EditingEdgeDraft = v)
                        .Placeholder(I18n.T("verb.custom_placeholder"))
                        .FontSize(11)
                        .Foreground(Tokens.Ink)
                        .Background(Tokens.CanvasWell)
                        .Border(1, Tokens.Accent)
                        .CornerRadius(6)
                        .Padding(7, 3)
                        .Width(132)
                        .TestId("edge-edit-input-" + edge.Id)
                        .OnKeyDown(e =>
                        {
                            if (e.Kind == KeyEventKind.Down && e.Key == Key.Enter)
                            {
                                e.Handled = true;
                                _state.CommitEditEdge(edge, _state.EditingEdgeDraft);
                            }
                            else if (e.Kind == KeyEventKind.Down && e.Key == Key.Escape)
                            {
                                e.Handled = true;
                                _state.CancelEditEdge();
                            }
                        }),
                    Stack(Icon(FluentIcons.Checkmark20Regular).Width(12).Height(12).Foreground(Tokens.Green))
                        .Padding(4)
                        .CornerRadius(6)
                        .Cursor(CursorShape.PointingHand)
                        .TestId("edge-edit-commit-" + edge.Id)
                        .OnPointerPressed(e =>
                        {
                            e.Handled = true;
                            _state.CommitEditEdge(edge, _state.EditingEdgeDraft);
                        }))
                .Gap(4)
                .Padding(6, 4)
                .CornerRadius(10)
                .Background(Tokens.PanelRaised)
                .Border(1.4f, Tokens.Accent)
                .Elevation(FluentElevation.Flyout)
                .AlignItems(Align.Center)
                .OnPointerPressed(e => e.Handled = true);
        }
        else
        {
            string label = AppState.FormatEdgeLabel(edge.Verb, edge.CustomLabel);
            badge = Row(
                    Row(
                            Icon(edge.Verb.IconPath()).Width(12).Height(12).Foreground(tint),
                            Text(label).FontSize(11).FontWeight(600).Foreground(tint))
                        .Gap(5)
                        .AlignItems(Align.Center)
                        .TestId("edge-body-" + edge.Id)
                        .OnDoubleClick(() => _state.BeginEditEdge(edge))
                        .ToolTip(label + " · " + I18n.T("verb.double_click_edit")),
                    Stack(Icon(FluentIcons.Dismiss20Regular).Width(10).Height(10).Foreground(Tokens.InkFaint))
                        .Padding(3)
                        .CornerRadius(999)
                        .Hover(s => s.Background(Tokens.RedSoft))
                        .TestId("edge-" + edge.Id)
                        .OnPointerPressed(e =>
                        {
                            e.Handled = true;
                            _state.RemoveEdge(edge);
                        })
                        .ToolTip(I18n.T("kitchen.remove_edge")))
                .Gap(5)
                .Padding(10, 4)
                .CornerRadius(Tokens.RadiusChip)
                .Background(Tokens.PanelRaised)
                .Border(1.2f, tint.WithAlpha(0.75f))
                .Elevation(FluentElevation.Control)
                .Cursor(CursorShape.PointingHand)
                .Hover(s => s
                    .Background(Tokens.PanelHover)
                    .BorderColor(Tokens.Accent)
                    .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick)
                .AlignItems(Align.Center);
        }

            return badge
                .Start(() =>
                {
                    _ = _state.LayoutVersion;
                    return ComputeEdgeBadgeOrigin(edge).X;
                })
                .Top(() =>
                {
                    _ = _state.LayoutVersion;
                    return ComputeEdgeBadgeOrigin(edge).Y;
                })
                .ZIndex(isEditing ? 1_500_000 : 1_000_000);
        });
    }

    /// <summary>Inline icon verb menu popped at the wire midpoint immediately when releasing a dragged wire on a card.</summary>
    private Node BuildInlineVerbPopoverCard(PendingVerbChoice pending)
    {
        var buttons = Verbs.All.Select(verb =>
        {
            Color tint = verb.AccentColor();
            string name = I18n.T("verbs." + verb.ToString().ToLowerInvariant());
            string perm = verb.IsReadOnly() ? I18n.T("verb.readonly") : I18n.T("verb.writable");

            return (Node)Stack(Icon(verb.IconPath()).Width(16).Height(16).Foreground(tint))
                .Padding(6)
                .CornerRadius(7)
                .Background(tint.WithAlpha(0.12f))
                .Border(1, tint.WithAlpha(0.35f))
                .Cursor(CursorShape.PointingHand)
                .Hover(s => s
                    .Background(tint.WithAlpha(0.26f))
                    .BorderColor(tint)
                    .Scale(1.08f)
                    .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick))
                .Pressed(s => s.Scale(0.94f).Transition(StyleProperties.Transform, MotionKit.Quick))
                .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick)
                .TestId("inline-verb-" + verb.ToString().ToLowerInvariant())
                .OnPointerPressed(e =>
                {
                    e.Handled = true;
                    _state.CommitPendingWire(verb);
                })
                .ToolTip(name + " · " + perm);
        }).ToList();

        // Plain "->" directional association button
        buttons.Add(Stack(Text("->").FontSize(11).FontWeight(700).Foreground(Tokens.Ink))
            .Padding(6, 5)
            .CornerRadius(7)
            .Background(Tokens.CanvasWell)
            .Border(1, Tokens.StrokeSubtle)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s.Background(Tokens.PanelHover).BorderColor(Tokens.Accent))
            .TestId("inline-verb-link")
            .OnPointerPressed(e =>
            {
                e.Handled = true;
                _state.CommitPendingWire(VerbKind.Link);
            })
            .ToolTip(I18n.T("verb.plain_hint")));

        var customRow = Row(
                TextField(() => _state.InlinePopoverCustomDraft, v => _state.InlinePopoverCustomDraft = v)
                    .Placeholder(I18n.T("verb.custom_placeholder"))
                    .FontSize(11)
                    .Foreground(Tokens.Ink)
                    .Background(Tokens.CanvasWell)
                    .Border(1, Tokens.StrokeSubtle)
                    .CornerRadius(7)
                    .Padding(8, 4)
                    .TestId("inline-verb-custom-input")
                    .OnKeyDown(e =>
                    {
                        if (e.Kind == KeyEventKind.Down && e.Key == Key.Enter)
                        {
                            e.Handled = true;
                            _state.CommitPendingWire(VerbKind.Custom, _state.InlinePopoverCustomDraft);
                        }
                        else if (e.Kind == KeyEventKind.Down && e.Key == Key.Escape)
                        {
                            e.Handled = true;
                            _state.PendingVerbPopover = null;
                        }
                    })
                    .Grow(),
                W.IconButton(
                        FluentIcons.Checkmark20Regular,
                        I18n.T("verbs.custom"),
                        () => _state.CommitPendingWire(VerbKind.Custom, _state.InlinePopoverCustomDraft),
                        Tokens.Accent)
                    .TestId("inline-verb-custom-commit"))
            .Gap(5)
            .AlignItems(Align.Center);

        float popW = 288f;
        float x = Math.Max(12f, pending.MidX - (popW * 0.5f));
        float y = Math.Max(12f, pending.MidY - 32f);

        return Column(
                Row(buttons.ToArray()).Gap(4).AlignItems(Align.Center),
                customRow)
            .Gap(6)
            .Width(popW)
            .Padding(8)
            .CornerRadius(14)
            .Background(Tokens.PanelRaised)
            .Border(1.2f, Tokens.StrokeStrong)
            .Elevation(FluentElevation.Flyout)
            .TestId("inline-verb-popover")
            .At(x, y)
            .ZIndex(2_000_000);
    }

    private Node ActionBar() =>
        Row(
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
                    .OnKeyDown(e =>
                    {
                        if (e.Kind == KeyEventKind.Down && e.Key == Key.Enter && (e.Modifiers & KeyModifiers.Control) != 0)
                        {
                            e.Handled = true;
                            Fire();
                        }
                    })
                    .Grow(),
                Show(() => _state.Cards.Count > 0, () =>
                    W.IconButton(FluentIcons.Delete20Regular, I18n.T("kitchen.clear"), () => _state.ClearCountertop())
                        .TestId("clear-countertop")),
                FireButton())
            .Gap(10)
            .Height(52)
            .Padding(12, 7)
            .CornerRadius(Tokens.RadiusPanel)
            .Background(Tokens.Panel)
            .Border(1, Tokens.StrokeSubtle)
            .Elevation(FluentElevation.Control)
            .AlignSelf(Align.Stretch)
            .AlignItems(Align.Center);

    private bool CanFire => !_state.Running && (_state.Cards.Count > 0 || !string.IsNullOrWhiteSpace(_state.ShortIntent));

    private Node FireButton() =>
        Dynamic(() =>
        {
            _ = _state.Running;
            _ = _state.Cards.Count;
            _ = _state.ShortIntent;
            bool ready = CanFire;
            return Stack(
                    Row(
                            Icon(FluentIcons.Fire20Filled).Width(16).Height(16).Foreground(ready ? Color.White : Tokens.InkMuted),
                            Text(I18n.T("kitchen.fire")).FontSize(13).FontWeight(600).Foreground(ready ? Color.White : Tokens.InkMuted))
                        .Gap(7)
                        .AlignItems(Align.Center))
                .Padding(20, 9)
                .CornerRadius(Tokens.RadiusChip)
                .Background(ready ? Tokens.Fire : Tokens.PanelRaised)
                .Border(1, ready ? Tokens.FireHover : Tokens.StrokeSubtle)
                .Opacity(ready ? 1f : 0.7f)
                .Cursor(ready ? CursorShape.PointingHand : CursorShape.Arrow)
                .Hover(s => s
                    .Background(ready ? Tokens.FireHover : Tokens.PanelHover)
                    .Scale(ready ? 1.02f : 1f)
                    .Transition(StyleProperties.Background | StyleProperties.Transform, MotionKit.Quick))
                .Pressed(s => s
                    .Background(ready ? Tokens.FirePressed : Tokens.PanelPressed)
                    .Scale(ready ? 0.96f : 1f)
                    .Transition(StyleProperties.Background | StyleProperties.Transform, MotionKit.Quick))
                .FocusVisible(s => s.Ring(Tokens.FocusRing, 2f, 2f))
                .Transition(StyleProperties.Background | StyleProperties.Transform | StyleProperties.Opacity, MotionKit.Quick)
                .TestId("fire")
                .OnPointerPressed(_ => Fire())
                .OnKeyDown(e =>
                {
                    if (e.Kind == KeyEventKind.Down && (e.Key == Key.Enter || e.Key == Key.Space))
                    {
                        e.Handled = true;
                        Fire();
                    }
                })
                .ToolTip(I18n.T("kitchen.fire"))
                .TabStop(true);
        });

    private void Fire()
    {
        if (_state.Running)
        {
            _state.Notify(I18n.T("toast.already_running"));
            return;
        }

        if (_state.Cards.Count == 0 && string.IsNullOrWhiteSpace(_state.ShortIntent))
        {
            _state.Notify(I18n.T("toast.need_input"));
            return;
        }

        _state.PendingVerbPopover = null;
        _state.CancelEditEdge();
        _state.MarkCardsUsed();
        _state.Firing = true;

        int i = 0;
        foreach (CountertopCard card in _state.Cards)
        {
            if (_cardViews.TryGetValue(card.Id, out CardView? view))
                _ = view.FlyAwayAsync(i++);
        }

        _state.Engine.Dispatch(_state.BuildDispatch());

        _ = CurtainAsync();
    }

    private async Task CurtainAsync()
    {
        await Task.Delay(560, Unmounted);
        _state.Firing = false;
        _state.RequestCloseKitchen();
    }

    private void DrawGrid(CanvasContext canvas)
    {
        _ = ThemeManager.CurrentId;
        Size sz = canvas.Size;
        const float Step = 32f;
        Color dotColor = Tokens.GridDot;
        for (float y = Step; y < sz.Height; y += Step)
        {
            for (float x = Step; x < sz.Width; x += Step)
                canvas.FillCircle(new Point(x, y), 1.15f, dotColor);
        }
    }

    private void DrawWires(CanvasContext canvas)
    {
        _ = _state.LayoutVersion;
        _ = ThemeManager.CurrentId;

        // Committed bezier verb edges with directional arrowheads & bidirectional curve separation.
        foreach (VerbEdge edge in _state.Edges)
        {
            CountertopCard? from = _state.FindCard(edge.FromId);
            CountertopCard? to = _state.FindCard(edge.ToId);
            if (from is null || to is null)
                continue;

            (Point a, Point c1, Point c2, Point b) = ComputeEdgeCurve(edge, from, to);
            DrawBezierWire(canvas, a, c1, c2, b, edge.Verb.AccentColor());
        }

        // Pending midpoint-popover preview wire.
        if (_state.PendingVerbPopover is { } pending)
        {
            CountertopCard? from = _state.FindCard(pending.FromId);
            CountertopCard? to = _state.FindCard(pending.ToId);
            if (from is not null && to is not null)
            {
                (Point a, Point c1, Point c2, Point b) = ComputeEdgeCurve(null, from, to);
                DrawBezierWire(canvas, a, c1, c2, b, Tokens.Accent);
            }
        }

        // Live rubber-band bezier wire while dragging from a card's port.
        if (_state.WiringFromCardId is { } wireFromId && _state.FindCard(wireFromId) is { } wireFrom)
        {
            float fromW = AppState.ComputeCardWidth(wireFrom.AspectRatio);
            var a = new Point(wireFrom.X + fromW, wireFrom.Y + (CardView.Height * 0.5f));
            var b = new Point(_state.WiringTipX, _state.WiringTipY);
            float dx = Math.Max(48f, Math.Abs(b.X - a.X) * 0.45f);
            Color wireColor = _state.WiringHoverCardId is not null ? Tokens.Green : Tokens.Accent;
            DrawBezierWire(canvas, a, new Point(a.X + dx, a.Y), new Point(b.X - dx, b.Y), b, wireColor);
        }
    }

    private static void DrawBezierWire(CanvasContext canvas, Point a, Point c1, Point c2, Point b, Color color)
    {
        var glow = canvas.NewPath();
        glow.MoveTo(a.X, a.Y);
        glow.CubicTo(c1.X, c1.Y, c2.X, c2.Y, b.X, b.Y);
        canvas.StrokePath(glow, color.WithAlpha(0.22f), 6.5f, StrokeJoin.Round, StrokeCap.Round);

        var path = canvas.NewPath();
        path.MoveTo(a.X, a.Y);
        path.CubicTo(c1.X, c1.Y, c2.X, c2.Y, b.X, b.Y);
        canvas.StrokePath(path, color, 2.3f, StrokeJoin.Round, StrokeCap.Round);

        canvas.FillCircle(a, 3.8f, color);

        // Directional arrowhead pointing into target card at b along end tangent (b - c2).
        float tx = b.X - c2.X;
        float ty = b.Y - c2.Y;
        float tLen = MathF.Sqrt((tx * tx) + (ty * ty));
        if (tLen > 0.001f)
        {
            float ux = tx / tLen;
            float uy = ty / tLen;
            float px = -uy;
            float py = ux;
            const float ArrowLen = 11f;
            const float ArrowHalfW = 5.2f;
            var wing1 = new Point(b.X - (ux * ArrowLen) + (px * ArrowHalfW), b.Y - (uy * ArrowLen) + (py * ArrowHalfW));
            var wing2 = new Point(b.X - (ux * ArrowLen) - (px * ArrowHalfW), b.Y - (uy * ArrowLen) - (py * ArrowHalfW));
            var arrow = canvas.NewPath();
            arrow.MoveTo(b.X, b.Y);
            arrow.LineTo(wing1.X, wing1.Y);
            arrow.LineTo(wing2.X, wing2.Y);
            arrow.Close();
            canvas.FillPath(arrow, color);
        }
        else
        {
            canvas.FillCircle(b, 5f, color);
        }
    }

    private (Point A, Point C1, Point C2, Point B) ComputeEdgeCurve(VerbEdge? edge, CountertopCard from, CountertopCard to)
    {
        float fromW = AppState.ComputeCardWidth(from.AspectRatio);
        float toW = AppState.ComputeCardWidth(to.AspectRatio);
        float fromCenterX = from.X + (fromW * 0.5f);
        float toCenterX = to.X + (toW * 0.5f);

        bool hasReverse = edge is not null && _state.Edges.Any(e => e.FromId == edge.ToId && e.ToId == edge.FromId);
        int sameDirIndex = 0;
        int sameDirCount = 1;
        if (edge is not null)
        {
            var sameDir = _state.Edges.Where(e => e.FromId == edge.FromId && e.ToId == edge.ToId).ToList();
            sameDirCount = Math.Max(1, sameDir.Count);
            sameDirIndex = Math.Max(0, sameDir.IndexOf(edge));
        }

        // Separate bidirectional loopback wires (A->B arches above, B->A arches below) and parallel wires.
        float biOffset = 0f;
        if (hasReverse && edge is not null)
            biOffset = string.CompareOrdinal(edge.FromId, edge.ToId) < 0 ? -34f : 34f;
        float parallelOffset = (sameDirIndex - ((sameDirCount - 1) * 0.5f)) * 28f;
        float totalBowY = biOffset + parallelOffset;
        float portShiftY = hasReverse ? (biOffset < 0 ? -12f : 12f) : (parallelOffset * 0.3f);

        bool forward = toCenterX >= fromCenterX;
        var a = new Point(forward ? from.X + fromW : from.X, from.Y + (CardView.Height * 0.5f) + portShiftY);
        var b = new Point(forward ? to.X : to.X + toW, to.Y + (CardView.Height * 0.5f) + portShiftY);
        float span = Math.Max(54f, Math.Abs(b.X - a.X) * 0.46f);
        var c1 = new Point(forward ? a.X + span : a.X - span, a.Y + totalBowY);
        var c2 = new Point(forward ? b.X - span : b.X + span, b.Y + totalBowY);
        return (a, c1, c2, b);
    }

    private static Point CubicAt(Point p0, Point p1, Point p2, Point p3, float t)
    {
        float u = 1f - t;
        float tt = t * t;
        float uu = u * u;
        float uuu = uu * u;
        float ttt = tt * t;
        return new Point(
            (uuu * p0.X) + (3f * uu * t * p1.X) + (3f * u * tt * p2.X) + (ttt * p3.X),
            (uuu * p0.Y) + (3f * uu * t * p1.Y) + (3f * u * tt * p2.Y) + (ttt * p3.Y));
    }
}
