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
/// The prep screen: direct-manipulation countertop with rock-solid card dragging (updating <see cref="Node.AbsoluteStart"/>
/// and <see cref="Node.AbsoluteTop"/> directly), edge-port bezier wiring with an inline midpoint verb picker, clickable
/// edge badges to remove links, and a staggered spring fly-away animation toward the pet on fire.
/// </summary>
public sealed partial class PrepScreen : Component
{
    private readonly AppState _state;
    private readonly List<CardView> _cards = [];
    private StackLayout? _canvasHost;

    public PrepScreen(AppState state) => _state = state;

    protected override Node Build()
    {
        _canvasHost = Stack(
                Canvas(DrawCountertop).Grow(),
                Dynamic(BuildCardsLayer).Grow(),
                Dynamic(BuildEdgeBadgesLayer).Grow(),
                Dynamic(BuildInlineVerbPopover).Grow(),
                Show(() => _state.Cards.Count == 0, () =>
                    Stack(W.Empty(I18n.T("kitchen.empty"), FluentIcons.Sparkle20Regular))
                        .Padding(18, 12)
                        .CornerRadius(12)
                        .Background(Tokens.PanelRaised)
                        .Border(1, Tokens.StrokeSubtle)
                        .Elevation(FluentElevation.Card)
                        .AlignSelf(Align.Center, Align.Center)))
            .CornerRadius(Tokens.RadiusPanel)
            .Background(Tokens.CanvasWell)
            .Border(1, Tokens.StrokeSubtle)
            .Grow()
            .Clip();

        _ = SyncCountertopBoundsAsync();

        return Column(
                _canvasHost,
                ActionBar())
            .Gap(10)
            .AlignItems(Align.Stretch)
            .AlignSelf(Align.Stretch)
            .Grow();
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

    private Node BuildCardsLayer()
    {
        _cards.Clear();
        foreach (CountertopCard card in _state.Cards)
        {
            var view = new CardView(_state, card, _cards.Count, () => _canvasHost?.BoundsInWindow ?? default);
            view.At(card.X, card.Y);
            view.ZIndex(card.ZOrder);
            _cards.Add(view);
        }

        return Absolute(_cards.Cast<Node>().ToArray()).Grow();
    }

    /// <summary>Interactive midpoint verb badges on top of every existing bezier edge (click to remove).</summary>
    private Node BuildEdgeBadgesLayer()
    {
        _ = _state.LayoutVersion;
        _ = I18n.Culture;
        _ = ThemeManager.CurrentId;

        var badges = new List<Node>(_state.Edges.Count);
        foreach (VerbEdge edge in _state.Edges)
        {
            CountertopCard? from = _state.FindCard(edge.FromId);
            CountertopCard? to = _state.FindCard(edge.ToId);
            if (from is null || to is null)
                continue;

            (Point a, Point c1, Point c2, Point b) = ComputeEdgeCurve(from, to);
            Point mid = CubicAt(a, c1, c2, b, 0.5f);
            Color tint = edge.Verb.AccentColor();
            string verbName = I18n.T("verbs." + edge.Verb.ToString().ToLowerInvariant());

            VerbEdge captured = edge;
            var badge = Row(
                    Icon(edge.Verb.IconPath()).Width(12).Height(12).Foreground(tint),
                    Text(verbName).FontSize(11).FontWeight(600).Foreground(tint),
                    Icon(FluentIcons.Dismiss20Regular).Width(10).Height(10).Foreground(Tokens.InkFaint))
                .Gap(5)
                .Padding(10, 4)
                .CornerRadius(Tokens.RadiusChip)
                .Background(Tokens.PanelRaised)
                .Border(1.2f, tint.WithAlpha(0.75f))
                .Elevation(FluentElevation.Control)
                .Cursor(CursorShape.PointingHand)
                .Hover(s => s
                    .Background(Tokens.PanelHover)
                    .BorderColor(Tokens.Red)
                    .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick)
                .AlignItems(Align.Center)
                .TestId("edge-" + edge.Id)
                .OnPointerPressed(e =>
                {
                    e.Handled = true;
                    _state.RemoveEdge(captured);
                })
                .ToolTip(verbName + " · " + I18n.T("kitchen.remove_edge"))
                .At(Math.Max(8f, mid.X - 38f), Math.Max(8f, mid.Y - 14f));

            badges.Add(badge);
        }

        return Absolute(badges.ToArray()).Grow();
    }

    /// <summary>Inline icon verb menu popped at the wire midpoint immediately when releasing a dragged wire on a card.</summary>
    private Node BuildInlineVerbPopover()
    {
        _ = I18n.Culture;
        _ = ThemeManager.CurrentId;

        if (_state.PendingVerbPopover is not { } pending)
            return Stack();

        var buttons = Verbs.All.Select(verb =>
        {
            Color tint = verb.AccentColor();
            string name = I18n.T("verbs." + verb.ToString().ToLowerInvariant());
            string perm = verb.IsReadOnly() ? I18n.T("verb.readonly") : I18n.T("verb.writable");

            return (Node)Stack(Icon(verb.IconPath()).Width(16).Height(16).Foreground(tint))
                .Padding(8)
                .CornerRadius(8)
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
        }).ToArray();

        float popW = 292f;
        float x = Math.Max(12f, pending.MidX - (popW * 0.5f));
        float y = Math.Max(12f, pending.MidY - 26f);

        return Absolute(
                Row(buttons)
                    .Gap(6)
                    .Padding(8)
                    .CornerRadius(14)
                    .Background(Tokens.PanelRaised)
                    .Border(1.2f, Tokens.StrokeStrong)
                    .Elevation(FluentElevation.Flyout)
                    .AlignItems(Align.Center)
                    .At(x, y))
            .Grow();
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
                    .AlignItems(Align.Center),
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

    private Node FireButton() =>
        Stack(
                Row(
                        Icon(FluentIcons.Fire20Filled).Width(16).Height(16).Foreground(() => _state.Cards.Count > 0 && !_state.Running ? Color.White : Tokens.InkMuted),
                        Text(I18n.T("kitchen.fire")).FontSize(13).FontWeight(600).Foreground(() => _state.Cards.Count > 0 && !_state.Running ? Color.White : Tokens.InkMuted))
                    .Gap(7)
                    .AlignItems(Align.Center))
            .Padding(20, 9)
            .CornerRadius(Tokens.RadiusChip)
            .Background(() => _state.Cards.Count > 0 && !_state.Running ? Tokens.Fire : Tokens.PanelRaised)
            .Border(1, () => _state.Cards.Count > 0 && !_state.Running ? Tokens.FireHover : Tokens.StrokeSubtle)
            .Opacity(() => _state.Cards.Count > 0 && !_state.Running ? 1f : 0.6f)
            .Cursor(() => _state.Cards.Count > 0 && !_state.Running, CursorShape.PointingHand, CursorShape.Arrow)
            .Hover(s => s
                .Background(Tokens.FireHover)
                .Scale(1.02f)
                .Transition(StyleProperties.Background | StyleProperties.Transform, MotionKit.Quick))
            .Pressed(s => s
                .Background(Tokens.FirePressed)
                .Scale(0.96f)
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

    private void Fire()
    {
        if (_state.Running || _state.Cards.Count == 0)
            return;

        _state.PendingVerbPopover = null;
        _state.MarkCardsUsed();
        _state.Firing = true;

        for (int i = 0; i < _cards.Count; i++)
            _ = _cards[i].FlyAwayAsync(i);

        string customGoal = _state.ShortIntent.Trim();
        if (customGoal.Length > 0)
            _state.Engine.StartCustom(customGoal);
        else
            _state.Engine.Start("mock.goal.tidy");

        _ = CurtainAsync();
    }

    private async Task CurtainAsync()
    {
        await Task.Delay(560, Unmounted);
        _state.Firing = false;
        _state.KitchenOpen = false;
    }

    private void DrawCountertop(CanvasContext canvas)
    {
        _ = _state.LayoutVersion;
        _ = ThemeManager.CurrentId;

        Size sz = canvas.Size;
        const float Step = 32f;
        Color dotColor = Tokens.GridDot;
        for (float y = Step; y < sz.Height; y += Step)
        {
            for (float x = Step; x < sz.Width; x += Step)
                canvas.FillCircle(new Point(x, y), 1.15f, dotColor);
        }

        // Committed bezier verb edges.
        foreach (VerbEdge edge in _state.Edges)
        {
            CountertopCard? from = _state.FindCard(edge.FromId);
            CountertopCard? to = _state.FindCard(edge.ToId);
            if (from is null || to is null)
                continue;

            (Point a, Point c1, Point c2, Point b) = ComputeEdgeCurve(from, to);
            DrawBezierWire(canvas, a, c1, c2, b, edge.Verb.AccentColor());
        }

        // Pending midpoint-popover preview wire.
        if (_state.PendingVerbPopover is { } pending)
        {
            CountertopCard? from = _state.FindCard(pending.FromId);
            CountertopCard? to = _state.FindCard(pending.ToId);
            if (from is not null && to is not null)
            {
                (Point a, Point c1, Point c2, Point b) = ComputeEdgeCurve(from, to);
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

        canvas.FillCircle(a, 4f, color);
        canvas.FillCircle(b, 5f, color);
    }

    private static (Point A, Point C1, Point C2, Point B) ComputeEdgeCurve(CountertopCard from, CountertopCard to)
    {
        float fromW = AppState.ComputeCardWidth(from.AspectRatio);
        float toW = AppState.ComputeCardWidth(to.AspectRatio);
        float fromCenterX = from.X + (fromW * 0.5f);
        float toCenterX = to.X + (toW * 0.5f);

        // Attach to right->left when flowing left-to-right, or left->right when reversed so curves never cross through cards.
        bool forward = toCenterX >= fromCenterX;
        var a = new Point(forward ? from.X + fromW : from.X, from.Y + (CardView.Height * 0.5f));
        var b = new Point(forward ? to.X : to.X + toW, to.Y + (CardView.Height * 0.5f));
        float span = Math.Max(54f, Math.Abs(b.X - a.X) * 0.46f);
        var c1 = new Point(forward ? a.X + span : a.X - span, a.Y);
        var c2 = new Point(forward ? b.X - span : b.X + span, b.Y);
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

/// <summary>
/// A visual-first countertop card whose width follows its preview's true aspect ratio (uniform height).
/// Dragging updates <see cref="Node.AbsoluteStart"/> / <see cref="Node.AbsoluteTop"/> directly in countertop space
/// so repeated drags stay 100% locked to the pointer, while the right-edge port drags out a live bezier wire.
/// </summary>
public sealed partial class CardView : Component
{
    public const float PreviewHeight = 96f;
    public const float Height = 148f;

    private readonly AppState _state;
    private readonly CountertopCard _card;
    private readonly int _index;
    private readonly Func<Rect> _getCountertopBounds;
    private readonly Animated<float> _flyX = Animated.Create(0f);
    private readonly Animated<float> _flyY = Animated.Create(0f);
    private readonly Animated<float> _scale = Animated.Create(0.92f);
    private readonly Animated<float> _fade = Animated.Create(0f);

    private bool _dragged;
    private bool _dragging;
    private float _dragBaseX;
    private float _dragBaseY;
    private Point _dragStartWinPos;

    public CardView(AppState state, CountertopCard card, int index, Func<Rect> getCountertopBounds)
    {
        _state = state;
        _card = card;
        _index = index;
        _getCountertopBounds = getCountertopBounds;
    }

    protected override Node Build()
    {
        _ = EnterAsync();

        float cardWidth = AppState.ComputeCardWidth(_card.AspectRatio);
        float previewW = cardWidth - 16f;

        // Wire port handle mounted cleanly on the right edge of the card.
        var wirePort = Stack(Icon(FluentIcons.PlugConnected20Filled).Width(11).Height(11).Foreground(Color.White)
                .AlignSelf(Align.Center, Align.Center))
            .Width(22)
            .Height(22)
            .CornerRadius(11)
            .Background(Tokens.Accent)
            .Border(2, Tokens.PanelRaised)
            .Elevation(FluentElevation.Control)
            .Cursor(CursorShape.Crosshair)
            .Hover(s => s
                .Background(Tokens.AccentHover)
                .Scale(1.18f)
                .Transition(StyleProperties.Background | StyleProperties.Transform, MotionKit.Quick))
            .Transition(StyleProperties.Background | StyleProperties.Transform, MotionKit.Quick)
            .TestId("port-" + _card.Id)
            .OnPointerPressed(e => e.Handled = true)
            .Draggable(OnWireDrag, threshold: 2)
            .ToolTip(I18n.T("kitchen.wire_port"))
            .At(cardWidth - 11f, (Height * 0.5f) - 11f);

        var body = Column(
                Stack(
                        _card.PreviewImage is { } preview
                            ? (Node)Image(preview).Stretch(Stretch.UniformToFill).Width(previewW).Height(PreviewHeight)
                            : Canvas(c => Thumbnails.Paint(c, _card.Kind, _card.Title, Thumbnails.TintFor(_card.Id + _card.Title), _card.BodyPreview))
                                .Width(previewW)
                                .Height(PreviewHeight),
                        Stack(Icon(FluentIcons.Dismiss20Regular).Width(11).Height(11).Foreground(Tokens.Ink))
                            .Padding(4)
                            .CornerRadius(999)
                            .Background(Tokens.PanelRaised.WithAlpha(0.88f))
                            .Border(1, Tokens.StrokeSubtle)
                            .Cursor(CursorShape.PointingHand)
                            .Hover(s => s
                                .Background(Tokens.Red)
                                .Foreground(Color.White)
                                .Transition(StyleProperties.Background, MotionKit.Quick))
                            .Transition(StyleProperties.Background, MotionKit.Quick)
                            .AlignSelf(Align.End, Align.Start)
                            .OnPointerPressed(e =>
                            {
                                e.Handled = true;
                                _state.RemoveCard(_card);
                            })
                            .ToolTip(I18n.T("kitchen.remove_card")))
                    .Width(previewW)
                    .Height(PreviewHeight)
                    .CornerRadius(7)
                    .Border(1, Tokens.StrokeSubtle)
                    .Clip(),
                Row(
                        Icon(IconOf(_card.Source)).Width(12).Height(12).Foreground(Tokens.InkMuted),
                        Text(_card.Title).FontSize(11).FontWeight(600).Foreground(Tokens.Ink).MaxLines(1).MaxWidth(previewW - 22f))
                    .Gap(5)
                    .MaxWidth(previewW)
                    .Clip()
                    .AlignItems(Align.Center))
            .Width(cardWidth)
            .Height(Height)
            .Padding(8)
            .Gap(7)
            .CornerRadius(Tokens.RadiusCard)
            .Background(Tokens.PanelRaised)
            .Border(1.5f, Tokens.StrokeSubtle)
            .Elevation(FluentElevation.Card)
            .Style(() =>
            {
                bool isWireTarget = _state.WiringHoverCardId == _card.Id;
                bool isPendingSrc = _state.PendingFromId == _card.Id || _state.WiringFromCardId == _card.Id;
                Color border = isWireTarget ? Tokens.Green : isPendingSrc ? Tokens.Accent : Tokens.StrokeSubtle;
                return new Style().BorderColor(border);
            })
            .Cursor(() => _dragging, CursorShape.Grabbing, CursorShape.Grab)
            .TestId("card-" + _card.Id)
            .TabStop(true)
            .FocusVisible(s => s.Ring(Tokens.FocusRing, 2f, 2f))
            .OnPointerPressed(_ => _dragged = false)
            .Draggable(OnCardDrag, threshold: 4)
            .OnPointerReleased(_ =>
            {
                if (_dragged)
                {
                    _dragged = false;
                    return;
                }

                _state.ClickCard(_card);
            })
            .OnKeyDown(e =>
            {
                if (e.Kind == KeyEventKind.Down && (e.Key == Key.Delete || e.Key == Key.Backspace))
                {
                    e.Handled = true;
                    _state.RemoveCard(_card);
                }
                else if (e.Kind == KeyEventKind.Down && (e.Key == Key.Enter || e.Key == Key.Space))
                {
                    e.Handled = true;
                    _state.ClickCard(_card);
                }
            })
            .Hover(s => s
                .Background(Tokens.PanelHover)
                .BorderColor(Tokens.StrokeStrong)
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick)
            .ToolTip(_card.Title + (_card.Subtitle.Length > 0 ? " · " + _card.Subtitle : string.Empty))
            .At(0, 0);

        return Absolute(body, wirePort)
            .Width(cardWidth + 12f)
            .Height(Height)
            .Style(() => new Style()
                .Translate(_flyX.Value, _flyY.Value)
                .Scale(_scale.Value)
                .Opacity(_fade.Value));
    }

    private async Task EnterAsync()
    {
        _ = _fade.AnimateTo(1f, MotionKit.Quick);
        await _scale.AnimateTo(1f, MotionKit.Pop);
    }

    private static VectorPath IconOf(CardSource source) => source switch
    {
        CardSource.Window => FluentIcons.Window20Regular,
        CardSource.Step => FluentIcons.Branch20Regular,
        _ => FluentIcons.Document20Regular,
    };

    private void OnCardDrag(DragEventArgs e)
    {
        switch (e.Phase)
        {
            case DragPhase.Started:
                _dragged = true;
                _dragging = true;
                _dragBaseX = _card.X;
                _dragBaseY = _card.Y;
                _dragStartWinPos = e.WindowPosition;
                _state.BringToFront(_card);
                this.ZIndex(_card.ZOrder);
                _ = _scale.AnimateTo(1.03f, MotionKit.Quick);
                break;

            case DragPhase.Moved:
                _dragged = true;
                float dx = e.WindowPosition.X - _dragStartWinPos.X;
                float dy = e.WindowPosition.Y - _dragStartWinPos.Y;
                Rect bounds = _getCountertopBounds();
                float cardW = AppState.ComputeCardWidth(_card.AspectRatio);
                float maxX = bounds.Width > cardW + 24f ? bounds.Width - cardW - 12f : 4000f;
                float maxY = bounds.Height > Height + 24f ? bounds.Height - Height - 12f : 2400f;

                float nx = Math.Clamp(_dragBaseX + dx, 8f, maxX);
                float ny = Math.Clamp(_dragBaseY + dy, 8f, maxY);
                _card.X = nx;
                _card.Y = ny;
                this.AbsoluteStart = nx;
                this.AbsoluteTop = ny;
                _state.LayoutVersion++;
                break;

            case DragPhase.Ended:
            case DragPhase.Cancelled:
                _dragging = false;
                _ = _scale.AnimateTo(1f, MotionKit.Pop);
                break;
        }
    }

    private void OnWireDrag(DragEventArgs e)
    {
        Rect area = _getCountertopBounds();
        float tipX = e.WindowPosition.X - area.X;
        float tipY = e.WindowPosition.Y - area.Y;

        switch (e.Phase)
        {
            case DragPhase.Started:
                _state.BeginWire(_card, tipX, tipY);
                break;
            case DragPhase.Moved:
                _state.UpdateWire(tipX, tipY);
                break;
            case DragPhase.Ended:
                _state.EndWire(tipX, tipY);
                break;
            case DragPhase.Cancelled:
                _state.WiringFromCardId = null;
                _state.WiringHoverCardId = null;
                _state.LayoutVersion++;
                break;
        }
    }

    /// <summary>Staggered spring hop toward the bottom-right pet before lifting the curtain.</summary>
    public async Task FlyAwayAsync(int index)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(index * 55), Unmounted);
        _ = _scale.AnimateTo(1.08f, MotionKit.Quick);
        await _flyY.AnimateTo(-38f, MotionKit.Quick);

        _ = _scale.AnimateTo(0.42f, MotionKit.Leave);
        _ = _fade.AnimateTo(0f, MotionKit.Leave);
        Task moveX = _flyX.AnimateTo(560f + (index * 24f), MotionKit.Pop);
        Task moveY = _flyY.AnimateTo(340f, MotionKit.Pop);
        await Task.WhenAll(moveX, moveY);
    }
}
