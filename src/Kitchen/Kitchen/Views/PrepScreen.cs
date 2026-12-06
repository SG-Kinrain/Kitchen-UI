using Fuju;
using Fuju.Graphics;
using Fuju.Styling;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// The prep screen: the countertop, which fills the middle of the curtain, and the fire button under it. A card
/// carries a picture of what it is; a line between two cards carries the verb that gives it meaning and permission.
/// </summary>
public sealed partial class PrepScreen : Component
{
    private readonly AppState _state;
    private readonly List<CardView> _cards = [];

    public PrepScreen(AppState state) => _state = state;

protected override Node Build() =>
        Column(
                Stack(
                        Canvas(DrawEdges).Grow(),
                        Dynamic(() =>
                        {
                            _cards.Clear();
                            foreach (CountertopCard card in _state.Cards)
                                _cards.Add(new CardView(_state, card, _cards.Count).At(card.X, card.Y));
                            return (Node)Absolute(_cards.Cast<Node>().ToArray()).Grow();
                        }).Grow(),
                        Show(() => _state.Cards.Count == 0, () => W.Empty(I18n.T("kitchen.empty"))))
                    .Grow()
                    .Clip(),
                Row(
                        Text(() => I18n.T("kitchen.links", _state.Edges.Count))
                            .FontSize(11)
                            .Foreground(Tokens.InkFaint),
                        Show(() => _state.PendingFromId is not null, () => W.Pill(I18n.T("kitchen.pick_second"), false, () => _state.PendingFromId = null)),
                        Spacer(),
                        Stack(
                                Row(
                                        Icon(FluentIcons.Fire20Filled).Width(16).Height(16).Foreground(Tokens.Ink),
                                        Text(I18n.T("kitchen.fire")).FontSize(14).FontWeight(600).Foreground(Tokens.Ink))
                                    .Gap(8))
                            .Padding(20, 11)
                            .CornerRadius(Tokens.RadiusChip)
                            .Background(Tokens.Fire)
                            .Hover(s => s.Background(Tokens.Fire).Opacity(0.88f).Transition(StyleProperties.Opacity, MotionKit.Quick))
                            .Transition(StyleProperties.Opacity, MotionKit.Quick)
                            .TestId("fire")
                            .OnPointerPressed(_ => Fire())
                            .ToolTip(I18n.T("kitchen.fire"))
                            .TabStop(true))
                    .Height(52)
                    .AlignSelf(Align.Stretch)
                    .AlignItems(Align.Center))
            .Gap(10)
            .AlignItems(Align.Stretch)
            .Grow();

    private void Fire()
    {
        if (_state.Running || _state.Cards.Count == 0)
            return;

        _state.MarkCardsUsed();
        _state.Firing = true;
        for (int i = 0; i < _cards.Count; i++)
            _ = _cards[i].FlyAwayAsync(i);

        // The round starts as the cards leave, so the pet is already working while the curtain goes up.
        _state.Engine.Start("mock.goal.tidy");
        _ = CurtainAsync();
    }

    private async Task CurtainAsync()
    {
        await Task.Delay(560, Unmounted);
        _state.Firing = false;
        _state.KitchenOpen = false;
    }

    private void DrawEdges(CanvasContext canvas)
    {
        _ = _state.LayoutVersion;
        foreach (VerbEdge edge in _state.Edges)
        {
            CountertopCard? from = Find(edge.FromId);
            CountertopCard? to = Find(edge.ToId);
            if (from is null || to is null)
                continue;

            var a = new Point(from.X + (CardView.Width / 2f), from.Y + (CardView.Height / 2f));
            var b = new Point(to.X + (CardView.Width / 2f), to.Y + (CardView.Height / 2f));
            float dx = Math.Abs(b.X - a.X) * 0.5f + 40f;

            var path = canvas.NewPath();
            path.MoveTo(a.X, a.Y);
            path.CubicTo(a.X + dx, a.Y, b.X - dx, b.Y, b.X, b.Y);

            Color color = edge.Verb switch
            {
                VerbKind.Read or VerbKind.Reference => Tokens.Blue,
                VerbKind.Delete => Tokens.Red,
                VerbKind.Fork => Tokens.Violet,
                _ => Tokens.Fire,
            };
            canvas.StrokePath(path, color, 2f, StrokeJoin.Round, StrokeCap.Round);
            canvas.FillCircle(new Point(a.X, a.Y), 3f, color);
            canvas.FillCircle(new Point(b.X, b.Y), 3f, color);
        }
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
/// A card on the countertop: a picture of the thing, its name, and what kind of thing it is. Drag to move, click to
/// end a line, and it flies at the pet when the kitchen fires.
/// </summary>
public sealed partial class CardView : Component
{
    /// <summary>The card's width, which the lines between cards also use.</summary>
    public const float Width = 188f;

    /// <summary>The card's height.</summary>
    public const float Height = 158f;

    private readonly AppState _state;
    private readonly CountertopCard _card;
    private readonly int _index;
    private readonly Fuju.Animation.Animated<float> _dx = Fuju.Animation.Animated.Create(0f);
    private readonly Fuju.Animation.Animated<float> _dy = Fuju.Animation.Animated.Create(0f);
    private readonly Fuju.Animation.Animated<float> _lift = Fuju.Animation.Animated.Create(1f);
    private readonly Fuju.Animation.Animated<float> _fade = Fuju.Animation.Animated.Create(1f);
    private bool _dragged;
    private float _baseX;
    private float _baseY;

    public CardView(AppState state, CountertopCard card, int index)
    {
        _state = state;
        _card = card;
        _index = index;
    }

protected override Node Build() =>
        Column(
                Stack(Canvas(c => Thumbnails.Paint(c, _card.Kind, _card.Title, Thumbnails.TintFor(_card.Id + _card.Title)))
                        .Width(Width - 16)
                        .Height(86))
                    .CornerRadius(8)
                    .Clip(),
                Row(
                        Icon(IconOf(_card.Source)).Width(12).Height(12).Foreground(Tokens.InkMuted),
                        Text(_card.Title).FontSize(12).FontWeight(600).Foreground(Tokens.Ink).MaxLines(1),
                        Spacer(),
                        Text(_card.Subtitle).FontSize(9).Foreground(Tokens.InkFaint).MaxLines(1))
                    .Gap(6))
            .Width(Width)
            .Height(Height)
            .Padding(8)
            .Gap(6)
            .CornerRadius(Tokens.RadiusCard)
            .Background(Tokens.PanelRaised)
            .Border(1, Tokens.Stroke)
            .Style(() => new Style()
                .Translate(_dx.Value, _dy.Value)
                .Scale(_lift.Value)
                .Opacity(_fade.Value)
                .BorderColor(_state.PendingFromId == _card.Id ? Tokens.Fire : Tokens.Stroke))
            .TestId("card-" + _card.Id)
            .Draggable(OnDrag, threshold: 5)
            .OnPointerReleased(_ =>
            {
                if (_dragged)
                    return;
                _state.ClickCard(_card);
            })
            .Hover(s => s.Background(Tokens.Panel).Transition(StyleProperties.Background, MotionKit.Quick))
            .Transition(StyleProperties.Background, MotionKit.Quick)
            .ToolTip(_card.Title);

    private static VectorPath IconOf(CardSource source) => source switch
    {
        CardSource.Window => FluentIcons.Folder20Regular,
        CardSource.Step => FluentIcons.Branch20Regular,
        _ => FluentIcons.Document20Regular,
    };

    private void OnDrag(DragEventArgs e)
    {
        switch (e.Phase)
        {
            case DragPhase.Started:
                _dragged = false;
                _baseX = _card.X;
                _baseY = _card.Y;
                break;
            case DragPhase.Moved:
                _dragged = true;
                _dx.SnapTo(e.Total.X);
                _dy.SnapTo(e.Total.Y);
                _card.X = _baseX + e.Total.X;
                _card.Y = _baseY + e.Total.Y;
                _state.LayoutVersion++;
                break;
        }
    }

    /// <summary>Throws the card toward the pet with a stagger, then fades it.</summary>
    public async Task FlyAwayAsync(int index)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(index * 46), Unmounted);
        _ = _lift.AnimateTo(1.12f, MotionKit.Pop);
        _ = _fade.AnimateTo(0f, MotionKit.Leave);
        await _dx.AnimateTo(420f + (index * 26f), MotionKit.Pop);
        await _dy.AnimateTo(260f, MotionKit.Pop);
    }
}
