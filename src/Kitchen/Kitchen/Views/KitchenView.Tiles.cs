using Fuju;
using Fuju.Animation;
using Fuju.Fluent;
using Fuju.Input;
using Fuju.Platform;
using Fuju.Styling;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

public sealed partial class KitchenView
{
    /// <summary>
    /// Win11 Task View style window preview: fixed height (<see cref="Tokens.WindowThumbHeight"/>), width scales
    /// proportionally to the window's true aspect ratio, with minimal header and drag-to-countertop support.
    /// </summary>
    private Node WindowPreviewTile(WindowItem window)
    {
        float thumbH = Tokens.WindowThumbHeight;
        float thumbW = Math.Clamp(thumbH * window.AspectRatio, 88f, 232f);
        float tileW = thumbW + 12f;

        DragPayload payload = AppState.CreateWindowPayload(window);

        Node previewTile = Stack(
                window.PreviewImage is { } preview
                    ? (Node)Image(preview).Stretch(Stretch.UniformToFill).Width(thumbW).Height(thumbH)
                    : Canvas(c => Thumbnails.PaintWindow(c, Thumbnails.TintFor(window.App), window.App)).Width(thumbW).Height(thumbH))
            .Width(thumbW).Height(thumbH).CornerRadius(6).Border(1, Tokens.StrokeSubtle).Clip();
        if (window.WasActive)
        {
            _foregroundTile = previewTile;
            previewTile.Opacity(() => ForegroundArrived ? 1f : 0f);
        }

        return Column(
                Row(
                        W.Dot(window.WasActive ? Tokens.Green : Tokens.Stroke, 6),
                        Text(window.Title).FontSize(11).FontWeight(500).Foreground(Tokens.Ink).MaxLines(1).MaxWidth(thumbW - 14f))
                    .Gap(6)
                    .MaxWidth(thumbW)
                    .Clip()
                    .AlignItems(Align.Center),
                previewTile)
            .Width(tileW)
            .Padding(6)
            .Gap(5)
            .CornerRadius(10)
            .Background(Tokens.PanelRaised)
            .Border(1.2f, window.WasActive ? Tokens.Accent.WithAlpha(0.65f) : Tokens.StrokeSubtle)
            .Elevation(FluentElevation.Card)
            .Cursor(CursorShape.Grab)
            .Hover(s => s
                .Background(Tokens.PanelHover)
                .BorderColor(Tokens.Accent)
                .Scale(1.02f)
                .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick))
            .Pressed(s => s
                .Background(Tokens.PanelPressed)
                .Scale(0.98f)
                .Transition(StyleProperties.Background | StyleProperties.Transform, MotionKit.Quick))
            .FocusVisible(s => s.Ring(Tokens.FocusRing, 2f, 2f))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick)
            .TestId("window-" + window.Id)
            .TabStop(true)
            .OnPointerPressed(_ => _chipDragged = false)
            .Draggable(e => HandleExternalDrag(payload, e), threshold: 6)
            .OnPointerReleased(_ =>
            {
                if (_chipDragged)
                {
                    _chipDragged = false;
                    return;
                }

                AddPayloadAtNextSlot(payload);
            })
            .OnKeyDown(e =>
            {
                if (e.Kind == KeyEventKind.Down && (e.Key == Key.Enter || e.Key == Key.Space))
                {
                    e.Handled = true;
                    AddPayloadAtNextSlot(payload);
                }
            })
            .ToolTip(AppState.IsMeaningfulWindowTarget(window.Target, window.App)
                ? window.App + " — " + window.Title + "\n" + window.Target
                : window.App + " — " + window.Title);
    }

    /// <summary>Explorer thumbnail-grid style snapshot tile; drag up to drop anywhere on the countertop.</summary>
    private Node SnapshotPreviewTile(SnapshotItem snapshot)
    {
        Color tint = Thumbnails.TintFor(snapshot.Id + snapshot.Title);
        var payload = new DragPayload(
            Source: CardSource.Snapshot,
            SourceId: snapshot.Id,
            Title: snapshot.Title,
            Subtitle: I18n.T("kind." + snapshot.Kind.ToString().ToLowerInvariant()),
            Kind: snapshot.Kind,
            AspectRatio: 1.55f,
            PreviewImage: snapshot.PreviewImage,
            BodyPreview: snapshot.Body);

        return Column(
                Stack(
                        snapshot.PreviewImage is { } preview
                            ? (Node)Image(preview).Stretch(Stretch.UniformToFill).Width(148).Height(84)
                            : Canvas(c => Thumbnails.Paint(c, snapshot.Kind, snapshot.Title, tint, snapshot.Body)).Width(148).Height(84),
                        Show(() => snapshot.Used, () => Stack(
                                Icon(FluentIcons.CheckmarkCircle20Filled).Width(13).Height(13).Foreground(Tokens.Green))
                            .Padding(3)
                            .CornerRadius(999)
                            .Background(Tokens.PanelRaised.WithAlpha(0.92f))
                            .AlignSelf(Align.End, Align.Start)
                            .ToolTip(I18n.T("tray.used"))))
                    .Width(148)
                    .Height(84)
                    .CornerRadius(7)
                    .Border(1, Tokens.StrokeSubtle)
                    .Clip(),
                Text(snapshot.Title)
                    .FontSize(11)
                    .Foreground(snapshot.Used ? Tokens.InkFaint : Tokens.Ink)
                    .MaxLines(1)
                    .MaxWidth(146))
            .Width(160)
            .Height(118)
            .Padding(6)
            .Gap(5)
            .CornerRadius(10)
            .Background(Tokens.PanelRaised)
            .Border(1, Tokens.StrokeSubtle)
            .Elevation(FluentElevation.Card)
            .Opacity(snapshot.Used ? 0.62f : 1f)
            .Cursor(CursorShape.Grab)
            .Hover(s => s
                .Background(Tokens.PanelHover)
                .BorderColor(Tokens.Accent)
                .Scale(1.02f)
                .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick))
            .Pressed(s => s
                .Background(Tokens.PanelPressed)
                .Scale(0.97f)
                .Transition(StyleProperties.Background | StyleProperties.Transform, MotionKit.Quick))
            .FocusVisible(s => s.Ring(Tokens.FocusRing, 2f, 2f))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick)
            .TestId("snap-" + snapshot.Id)
            .TabStop(true)
            .OnPointerPressed(_ => _chipDragged = false)
            .Draggable(e => HandleExternalDrag(payload, e), threshold: 6)
            .OnPointerReleased(_ =>
            {
                if (_chipDragged)
                {
                    _chipDragged = false;
                    return;
                }

                AddPayloadAtNextSlot(payload);
            })
            .OnKeyDown(e =>
            {
                if (e.Kind == KeyEventKind.Down && (e.Key == Key.Enter || e.Key == Key.Space))
                {
                    e.Handled = true;
                    AddPayloadAtNextSlot(payload);
                }
            })
            .ToolTip(snapshot.Title + (snapshot.Used ? " · " + I18n.T("tray.used") : string.Empty));
    }

    internal void HandleExternalDrag(DragPayload payload, DragEventArgs e)
    {
        switch (e.Phase)
        {
            case DragPhase.Started:
                _chipDragged = true;
                _state.BeginExternalDrag(payload, e.WindowPosition);
                break;
            case DragPhase.Moved:
                _chipDragged = true;
                _state.UpdateExternalDrag(e.WindowPosition);
                break;
            case DragPhase.Ended:
                _state.EndExternalDrag(e.WindowPosition);
                break;
            case DragPhase.Cancelled:
                _state.ActiveDrag = null;
                break;
        }
    }

    internal void AddPayloadAtNextSlot(DragPayload payload)
    {
        _state.ScreenIndex = 0;
        (float x, float y) = _state.NextCardPosition();
        _state.AddCard(payload.Source, payload.SourceId, payload.Title, payload.Subtitle, x, y, payload.Kind, payload.PreviewImage, payload.AspectRatio, payload.BodyPreview);
        _state.Notify(I18n.T("toast.added_card", payload.Title));
    }

    /// <summary>Floating preview card that smoothly tracks the pointer during any cross-zone drag.</summary>
    private Node DragGhostLayer() =>
        Dynamic(() =>
        {
            if (_state.ActiveDrag is not { } drag)
                return Stack();

            float ghostW = 160f;
            float ghostH = 104f;
            float x = Math.Max(0f, _state.DragWindowX - (ghostW * 0.5f));
            float y = Math.Max(0f, _state.DragWindowY - (ghostH * 0.5f));

            return Absolute(
                    Stack(
                            drag.PreviewImage is { } preview
                                ? (Node)Image(preview).Stretch(Stretch.UniformToFill).Width(ghostW - 10f).Height(ghostH - 10f)
                                : Canvas(c => Thumbnails.Paint(c, drag.Kind, drag.Title, Thumbnails.TintFor(drag.SourceId + drag.Title), drag.BodyPreview))
                                    .Width(ghostW - 10f)
                                    .Height(ghostH - 10f))
                        .Width(ghostW)
                        .Height(ghostH)
                        .Padding(5)
                        .CornerRadius(10)
                        .Background(Tokens.PanelRaised)
                        .Border(2, Tokens.Accent)
                        .Elevation(FluentElevation.Flyout)
                        .Opacity(0.92f)
                        .At(x, y))
                .Grow();
        });

}
