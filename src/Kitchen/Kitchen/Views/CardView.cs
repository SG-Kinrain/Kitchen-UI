using Fuju;
using Fuju.Animation;
using Fuju.Fluent;
using Fuju.Input;
using Fuju.Platform;
using Fuju.Styling;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// A visual-first countertop card whose width follows its preview's true aspect ratio (uniform height).
/// Dragging updates <see cref="Node.AbsoluteStart"/> / <see cref="Node.AbsoluteTop"/> directly in countertop space
/// so repeated drags stay 100% locked to the pointer, while the right-edge port drags out a live bezier wire.
/// </summary>
public sealed partial class CardView : Component
{
    public const float PreviewHeight = 96f;
    public const float Height = 148f;
    public const float FullHeight = Height + 38f;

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
                        Icon(IconOf(_card)).Width(12).Height(12).Foreground(_card.Kind == SnapshotKind.Folder ? Tokens.Yellow : Tokens.InkMuted),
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

        var noteBox = TextField(() => _card.Note, v => _card.Note = v)
            .Placeholder(I18n.T("kitchen.card_note_placeholder"))
            .FontSize(11)
            .Foreground(Tokens.Ink)
            .Background(Tokens.PanelRaised)
            .Border(1, Tokens.StrokeSubtle)
            .CornerRadius(9)
            .Padding(10, 5)
            .Width(cardWidth)
            .Height(32)
            .TestId("note-" + _card.Id)
            .ToolTip(I18n.T("kitchen.card_note_hint"))
            .At(0, Height + 6f);

        return Absolute(body, wirePort, noteBox)
            .Width(cardWidth + 12f)
            .Height(FullHeight)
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

    private static VectorPath IconOf(CountertopCard card)
    {
        if (card.Kind == SnapshotKind.Folder)
            return FluentIcons.Folder20Filled;
        if (card.Source == CardSource.Window)
            return FluentIcons.Window20Regular;
        if (card.Source == CardSource.Step)
            return FluentIcons.Branch20Regular;
        return card.Kind switch
        {
            SnapshotKind.Link => FluentIcons.Globe20Regular,
            SnapshotKind.Image => FluentIcons.Image20Regular,
            _ => FluentIcons.Document20Regular,
        };
    }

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
                this.AbsoluteZIndex = _card.ZOrder;
                _ = _scale.AnimateTo(1.03f, MotionKit.Quick);
                break;

            case DragPhase.Moved:
                _dragged = true;
                float zoom = Math.Clamp(_state.CanvasZoom, 0.35f, 2.4f);
                float dx = (e.WindowPosition.X - _dragStartWinPos.X) / zoom;
                float dy = (e.WindowPosition.Y - _dragStartWinPos.Y) / zoom;
                Rect bounds = _getCountertopBounds();
                float worldW = bounds.Width > 0 ? bounds.Width / zoom : 3200f;
                float worldH = bounds.Height > 0 ? bounds.Height / zoom : 2000f;
                float cardW = AppState.ComputeCardWidth(_card.AspectRatio);
                float maxX = worldW > cardW + 24f ? worldW - cardW - 12f : 3100f;
                float maxY = worldH > FullHeight + 24f ? worldH - FullHeight - 12f : 1900f;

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
        float zoom = Math.Clamp(_state.CanvasZoom, 0.35f, 2.4f);
        float tipX = (e.WindowPosition.X - area.X) / zoom;
        float tipY = (e.WindowPosition.Y - area.Y) / zoom;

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
