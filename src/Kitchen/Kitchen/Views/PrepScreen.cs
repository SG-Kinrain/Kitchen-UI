using Fuju.Platform;
using Fuju;
using Fuju.Animation;
using Fuju.Graphics;
using Fuju.Input;
using Fuju.Styling;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// The prep screen: a subtle dot-grid countertop where cards carry previews and bezier verb links show both intent
/// and permission boundaries, plus a compact bottom action bar with optional short intent and the Fire button.
/// </summary>
public sealed partial class PrepScreen : Component
{
    private readonly AppState _state;
    private readonly List<CardView> _cards = [];

    public PrepScreen(AppState state) => _state = state;

    protected override Node Build() =>
        Column(
                Stack(
                        Canvas(DrawCountertop).Grow(),
                        Dynamic(() =>
                        {
                            _cards.Clear();
                            foreach (CountertopCard card in _state.Cards)
                                _cards.Add(new CardView(_state, card, _cards.Count).At(card.X, card.Y));
                            return (Node)Absolute(_cards.Cast<Node>().ToArray()).Grow();
                        }).Grow(),
                        Show(() => _state.Cards.Count == 0, () =>
                            Stack(W.Empty(I18n.T("kitchen.empty"), FluentIcons.Sparkle20Regular))
                                .Padding(18, 12)
                                .CornerRadius(12)
                                .Background(Tokens.Panel.WithAlpha(0.72f))
                                .Border(1, Tokens.StrokeSubtle)
                                .AlignSelf(Align.Center, Align.Center)))
                    .CornerRadius(Tokens.RadiusPanel)
                    .Background(Tokens.Panel.WithAlpha(0.42f))
                    .Border(1, Tokens.StrokeSubtle)
                    .Grow()
                    .Clip(),
                ActionBar())
            .Gap(10)
            .AlignItems(Align.Stretch)
            .AlignSelf(Align.Stretch)
            .Grow();

    private Node ActionBar() =>
        Row(
                Row(
                        W.Dot(Tokens.StrokeStrong, 6),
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
                    }, Tokens.Fire)),
                TextField(() => _state.ShortIntent, v => _state.ShortIntent = v)
                    .Placeholder(I18n.T("kitchen.intent_placeholder"))
                    .Background(Tokens.PanelRaised)
                    .Foreground(Tokens.Ink)
                    .Border(1, Tokens.StrokeSubtle)
                    .CornerRadius(10)
                    .Padding(12, 8)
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
            .Gap(12)
            .Height(56)
            .Padding(14, 8)
            .CornerRadius(Tokens.RadiusPanel)
            .Background(Tokens.Panel)
            .Border(1, Tokens.StrokeSubtle)
            .AlignSelf(Align.Stretch)
            .AlignItems(Align.Center);

    private Node FireButton() =>
        Stack(
                Row(
                        Icon(FluentIcons.Fire20Filled).Width(16).Height(16).Foreground(Tokens.Ink),
                        Text(I18n.T("kitchen.fire")).FontSize(14).FontWeight(600).Foreground(Tokens.Ink))
                    .Gap(8)
                    .AlignItems(Align.Center))
            .Padding(22, 10)
            .CornerRadius(Tokens.RadiusChip)
            .Background(() => _state.Cards.Count > 0 && !_state.Running ? Tokens.Fire : Tokens.PanelRaised)
            .Border(1, () => _state.Cards.Count > 0 && !_state.Running ? Tokens.FireHover : Tokens.StrokeSubtle)
            .Opacity(() => _state.Cards.Count > 0 && !_state.Running ? 1f : 0.55f)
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

        _state.MarkCardsUsed();
        _state.Firing = true;

        // Cards hop up in staggered rhythm and fly toward the bottom-right pet before the curtain lifts.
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
        _ = I18n.Culture;

        // Subtle spatial dot-grid so the countertop reads as a tangible workspace, not a black void.
        Size sz = canvas.Size;
        const float Step = 32f;
        Color dotColor = Color.Argb(0x16FFFFFF);
        for (float y = Step; y < sz.Height; y += Step)
        {
            for (float x = Step; x < sz.Width; x += Step)
                canvas.FillCircle(new Point(x, y), 1.1f, dotColor);
        }

        // Bezier verb edges with directional arrowhead + mid-curve verb badge.
        foreach (VerbEdge edge in _state.Edges)
        {
            CountertopCard? from = Find(edge.FromId);
            CountertopCard? to = Find(edge.ToId);
            if (from is null || to is null)
                continue;

            var a = new Point(from.X + (CardView.Width / 2f), from.Y + (CardView.Height / 2f));
            var b = new Point(to.X + (CardView.Width / 2f), to.Y + (CardView.Height / 2f));
            float dx = (Math.Abs(b.X - a.X) * 0.45f) + 48f;
            var c1 = new Point(a.X + dx, a.Y);
            var c2 = new Point(b.X - dx, b.Y);

            Color color = edge.Verb.AccentColor();

            // Soft glow underlay.
            var glow = canvas.NewPath();
            glow.MoveTo(a.X, a.Y);
            glow.CubicTo(c1.X, c1.Y, c2.X, c2.Y, b.X, b.Y);
            canvas.StrokePath(glow, color.WithAlpha(0.22f), 6f, StrokeJoin.Round, StrokeCap.Round);

            // Crisp curve.
            var path = canvas.NewPath();
            path.MoveTo(a.X, a.Y);
            path.CubicTo(c1.X, c1.Y, c2.X, c2.Y, b.X, b.Y);
            canvas.StrokePath(path, color, 2.2f, StrokeJoin.Round, StrokeCap.Round);

            canvas.FillCircle(a, 3.5f, color);
            canvas.FillCircle(b, 4.5f, color);

            // Midpoint (t = 0.5) verb pill with permission dot.
            Point mid = CubicAt(a, c1, c2, b, 0.5f);
            string label = I18n.T("verbs." + edge.Verb.ToString().ToLowerInvariant());
            Size textSize = canvas.MeasureText(label, 11f, 600);
            float pillW = textSize.Width + 20f;
            float pillH = textSize.Height + 10f;
            var pillRect = new Rect(mid.X - (pillW / 2f), mid.Y - (pillH / 2f), pillW, pillH);
            canvas.DrawRect(pillRect, Tokens.PanelHover, color.WithAlpha(0.75f), 1.2f, new CornerRadii(pillH / 2f));
            canvas.DrawText(label, new Point(mid.X - (textSize.Width / 2f), mid.Y - (textSize.Height / 2f)), color, 11f, 600);
        }
    }

    private static Point CubicAt(Point p0, Point p1, Point p2, Point p3, float t)
    {
        float u = 1f - t;
        float tt = t * t;
        float uu = u * u;
        float uuu = uu * u;
        float ttt = tt * t;
        float x = (uuu * p0.X) + (3f * uu * t * p1.X) + (3f * u * tt * p2.X) + (ttt * p3.X);
        float y = (uuu * p0.Y) + (3f * uu * t * p1.Y) + (3f * u * tt * p2.Y) + (ttt * p3.Y);
        return new Point(x, y);
    }

    private CountertopCard? Find(string id)
    {
        foreach (CountertopCard card in _state.Cards)
        {
            if (card.Id == id)
                return card;
        }

        return null;
    }
}

/// <summary>
/// A card on the countertop: live/schematic preview, title, source badge, and close button. Arrives with a spring
/// pop, drags smoothly, clicks to complete a verb link, and hops toward the pet in staggered sequence on fire.
/// </summary>
public sealed partial class CardView : Component
{
    /// <summary>The card's width, which the lines between cards also use.</summary>
    public const float Width = 196f;

    /// <summary>The card's height.</summary>
    public const float Height = 152f;

    private readonly AppState _state;
    private readonly CountertopCard _card;
    private readonly int _index;
    private readonly Animated<float> _dx = Animated.Create(0f);
    private readonly Animated<float> _dy = Animated.Create(0f);
    private readonly Animated<float> _lift = Animated.Create(0.92f);
    private readonly Animated<float> _fade = Animated.Create(0f);
    private bool _dragged;
    private bool _dragging;
    private float _baseX;
    private float _baseY;

    public CardView(AppState state, CountertopCard card, int index)
    {
        _state = state;
        _card = card;
        _index = index;
    }

    protected override Node Build()
    {
        _ = EnterAsync();

        return Column(
                Stack(
                        _card.PreviewImage is { } preview
                            ? (Node)Image(preview).Stretch(Stretch.UniformToFill).Width(Width - 16).Height(92)
                            : Canvas(c => Thumbnails.Paint(c, _card.Kind, _card.Title, Thumbnails.TintFor(_card.Id + _card.Title)))
                                .Width(Width - 16)
                                .Height(92),
                        Stack(Icon(FluentIcons.Dismiss20Regular).Width(11).Height(11).Foreground(Tokens.InkMuted))
                            .Padding(5)
                            .CornerRadius(999)
                            .Background(Tokens.Scrim.WithAlpha(0.75f))
                            .Border(1, Tokens.StrokeSubtle)
                            .Cursor(CursorShape.PointingHand)
                            .Hover(s => s.Background(Tokens.Red.WithAlpha(0.85f)).Transition(StyleProperties.Background, MotionKit.Quick))
                            .Transition(StyleProperties.Background, MotionKit.Quick)
                            .AlignSelf(Align.End, Align.Start)
                            .OnPointerPressed(e =>
                            {
                                e.Handled = true;
                                _state.RemoveCard(_card);
                            })
                            .ToolTip(I18n.T("kitchen.remove_card")))
                    .Width(Width - 16)
                    .Height(92)
                    .CornerRadius(9)
                    .Border(1, Tokens.StrokeSubtle)
                    .Clip(),
                Row(
                        Icon(IconOf(_card.Source)).Width(13).Height(13).Foreground(Tokens.InkMuted),
                        Text(_card.Title).FontSize(12).FontWeight(600).Foreground(Tokens.Ink).MaxLines(1).Grow(),
                        Text(_card.Subtitle).FontSize(10).Foreground(Tokens.InkFaint).MaxLines(1))
                    .Gap(6)
                    .AlignItems(Align.Center))
            .Width(Width)
            .Height(Height)
            .Padding(8)
            .Gap(8)
            .CornerRadius(Tokens.RadiusCard)
            .Background(Tokens.PanelRaised)
            .Border(1.2f, Tokens.Stroke)
            .Style(() => new Style()
                .Translate(_dx.Value, _dy.Value)
                .Scale(_lift.Value)
                .Opacity(_fade.Value)
                .BorderColor(_state.PendingFromId == _card.Id ? Tokens.Fire : Tokens.Stroke))
            .Cursor(() => _dragging, CursorShape.Grabbing, CursorShape.Grab)
            .TestId("card-" + _card.Id)
            .TabStop(true)
            .FocusVisible(s => s.Ring(Tokens.FocusRing, 2f, 2f))
            .Draggable(OnDrag, threshold: 5)
            .OnPointerReleased(_ =>
            {
                if (_dragged)
                    return;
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
            .ToolTip(_card.Title);
    }

    private async Task EnterAsync()
    {
        _ = _fade.AnimateTo(1f, MotionKit.Quick);
        await _lift.AnimateTo(1f, MotionKit.Pop);
    }

    private static VectorPath IconOf(CardSource source) => source switch
    {
        CardSource.Window => FluentIcons.Window20Regular,
        CardSource.Step => FluentIcons.Branch20Regular,
        _ => FluentIcons.Document20Regular,
    };

    private void OnDrag(DragEventArgs e)
    {
        switch (e.Phase)
        {
            case DragPhase.Started:
                _dragged = false;
                _dragging = true;
                _baseX = _card.X;
                _baseY = _card.Y;
                _ = _lift.AnimateTo(1.03f, MotionKit.Quick);
                break;
            case DragPhase.Moved:
                _dragged = true;
                _dx.SnapTo(e.Total.X);
                _dy.SnapTo(e.Total.Y);
                _card.X = Math.Max(8f, _baseX + e.Total.X);
                _card.Y = Math.Max(8f, _baseY + e.Total.Y);
                _state.LayoutVersion++;
                break;
            case DragPhase.Ended:
            case DragPhase.Cancelled:
                _dragging = false;
                _ = _lift.AnimateTo(1f, MotionKit.Pop);
                break;
        }
    }

    /// <summary>
    /// Staggered spring hop toward the bottom-right pet: slight upward anticipation, then an arc toward the pet
    /// while scaling down and fading out. Never linear.
    /// </summary>
    public async Task FlyAwayAsync(int index)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(index * 55), Unmounted);

        // Anticipation hop (arc upward before diving toward the pet).
        _ = _lift.AnimateTo(1.08f, MotionKit.Quick);
        await _dy.AnimateTo(-38f, MotionKit.Quick);

        // Dive into the pet with spring + eased fade.
        _ = _lift.AnimateTo(0.42f, MotionKit.Leave);
        _ = _fade.AnimateTo(0f, MotionKit.Leave);
        Task moveX = _dx.AnimateTo(560f + (index * 24f), MotionKit.Pop);
        Task moveY = _dy.AnimateTo(340f, MotionKit.Pop);
        await Task.WhenAll(moveX, moveY);
    }
}
