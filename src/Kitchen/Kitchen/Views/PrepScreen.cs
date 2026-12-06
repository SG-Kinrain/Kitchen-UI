using Fuju.Styling;
using Fuju.Graphics;
using Fuju;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// The prep screen: cards on the countertop, lines between them, and the fire button. A card is dragged to move,
/// clicked to end a line, and the fire button throws the whole countertop at the pet.
/// </summary>
public sealed partial class PrepScreen : Component
{
    private const float AreaWidth = 1104f;
    private const float AreaHeight = 484f;

    private readonly AppState _state;
    private readonly List<CardView> _cards = [];

    public PrepScreen(AppState state) => _state = state;

    protected override Node Build() =>
        Column(
                Stack(
                        Canvas(DrawEdges).Width(AreaWidth).Height(AreaHeight),
                        Dynamic(() =>
                        {
                            _cards.Clear();
                            foreach (CountertopCard card in _state.Cards)
                                _cards.Add(new CardView(_state, card, _cards.Count).At(card.X, card.Y));
                            return (Node)Absolute(_cards.Cast<Node>().ToArray())
                                .Width(AreaWidth)
                                .Height(AreaHeight);
                        }).Width(AreaWidth).Height(AreaHeight),
                        Show(() => _state.Cards.Count == 0, () => W.Empty(I18n.T("kitchen.empty"))))
                    .Width(AreaWidth)
                    .Height(AreaHeight),
                Row(
                        Text(() => _state.Edges.Count + " links")
                            .FontSize(11)
                            .Foreground(Tokens.InkFaint),
                        Spacer(),
                        Stack(
                                Row(
                                        Icon(FluentIcons.Fire20Filled).Width(16).Height(16).Foreground(Tokens.Ink),
                                        Text(I18n.T("kitchen.fire")).FontSize(14).FontWeight(600).Foreground(Tokens.Ink))
                                    .Gap(8))
                            .Padding(18, 10)
                            .CornerRadius(Tokens.RadiusChip)
                            .Background(Tokens.Fire)
                            .Hover(s => s.Background(Tokens.Fire).Opacity(0.88f).Transition(StyleProperties.Opacity, MotionKit.Quick))
                            .Transition(StyleProperties.Opacity, MotionKit.Quick)
                            .TestId("fire")
                            .OnPointerPressed(_ => Fire())
                            .ToolTip(I18n.T("kitchen.fire"))
                            .TabStop(true))
                    .Height(48)
                    .AlignItems(Align.Center))
            .Width(AreaWidth)
            .Gap(8)
            .AlignItems(Align.Stretch);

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

            var a = new Point(from.X + (Tokens.CardWidth / 2f), from.Y + (Tokens.CardHeight / 2f));
            var b = new Point(to.X + (Tokens.CardWidth / 2f), to.Y + (Tokens.CardHeight / 2f));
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

/// <summary>A card on the countertop: drag to move, click to end a line, fly away when the kitchen fires.</summary>
public sealed partial class CardView : Component
{
    private readonly AppState _state;
    private readonly CountertopCard _card;
    private readonly int _index;
    private readonly Fuju.Animation.Animated<float> _dx = Fuju.Animation.Animated.Create(0f);
    private readonly Fuju.Animation.Animated<float> _dy = Fuju.Animation.Animated.Create(0f);
    private readonly Fuju.Animation.Animated<float> _lift = Fuju.Animation.Animated.Create(1f);
    private readonly Fuju.Animation.Animated<float> _fade = Fuju.Animation.Animated.Create(1f);
    private bool _dragged;

    public CardView(AppState state, CountertopCard card, int index)
    {
        _state = state;
        _card = card;
        _index = index;
    }

    protected override Node Build() =>
        Column(
                Row(
                        Icon(IconOf(_card.Source)).Width(13).Height(13).Foreground(Tokens.InkMuted),
                        Spacer(),
                        Text(_card.SourceId).FontSize(9).Foreground(Tokens.InkFaint))
                    .Gap(6),
                Text(_card.Title).FontSize(12).FontWeight(600).Foreground(Tokens.Ink).Wrap().MaxLines(2),
                Text(_card.Subtitle).FontSize(10).Foreground(Tokens.InkMuted).MaxLines(1))
            .Width(Tokens.CardWidth)
            .Height(Tokens.CardHeight)
            .Padding(10)
            .Gap(4)
            .CornerRadius(Tokens.RadiusCard)
            .Background(Tokens.PanelRaised)
            .Border(1, Tokens.Stroke)
            .Style(() => new Fuju.Styling.Style()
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

    private float _baseX;
    private float _baseY;

    /// <summary>Throws the card toward the pet with a stagger, then fades it.</summary>
    public async Task FlyAwayAsync(int index)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(index * 46), Unmounted);
        _ = _lift.AnimateTo(1.12f, MotionKit.Pop);
        _ = _fade.AnimateTo(0f, MotionKit.Leave);
        await _dx.AnimateTo(420f + index * 26f, MotionKit.Pop);
        await _dy.AnimateTo(260f, MotionKit.Pop);
    }
}



