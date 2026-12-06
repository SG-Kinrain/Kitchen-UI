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
    private readonly Animated<float> _curtainSlide = Animated.Create(14f);
    private bool _chipDragged;

    public KitchenView(AppState state) => _state = state;

    protected override Node Build()
    {
        _ = EnterAsync();
        _ = ApplyThemeBlurAsync();

        return Dynamic(() =>
        {
            _ = ThemeManager.CurrentId;
            _ = I18n.Culture;

            return Stack(
                    Column(
                            TopBar().Height(Tokens.TopBarHeight),
                            Row(
                                    Rail().Width(Tokens.RailWidth),
                                    Stack(Center()).Grow())
                                .Gap(14)
                                .Grow(),
                            Tray().Height(Tokens.TrayHeight))
                        .Gap(14)
                        .Padding(20)
                        .AlignItems(Align.Stretch)
                        .Style(() => new Style().Opacity(_curtainAlpha.Value).Translate(0f, _curtainSlide.Value)),
                    DragGhostLayer(),
                    ToastBanner())
                .Background(Tokens.Veil)
                .Theme(Tokens.Variant)
                .DropTarget(DragEffects.Copy, DataFormat.Files, DataFormat.Text, DataFormat.Url)
                .OnDrop(OnDropAsync)
                .OnScroll(OnScroll, first: true)
                .OnKeyDown(OnKeyDown);
        });
    }

    private async Task EnterAsync()
    {
        _ = _curtainAlpha.AnimateTo(1f, MotionKit.Base);
        await _curtainSlide.AnimateTo(0f, MotionKit.Base);
    }

    private async Task ApplyThemeBlurAsync()
    {
        await Task.Delay(70, Unmounted);
        RefreshBlur();
    }

    private void RefreshBlur()
    {
        if (AppWindow.Of(this)?.NativeHandle is { } handle && handle != 0)
        {
            _state.Desktop.TryApplyFramelessOverlay(handle, hideFromTaskbar: false);
            bool ok = _state.Desktop.TryEnableBlur(handle, Tokens.BlurTintAbgr);
            if (Environment.GetEnvironmentVariable("KITCHEN_UI_DEMO") is not null)
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "blur.txt"), ok ? "blur ok" : "blur refused");
        }
    }

    private Node Center() =>
        Dynamic(() =>
        {
            _ = I18n.Culture;
            _ = ThemeManager.CurrentId;
            return (Node)(_state.ScreenIndex == 0
                ? new PrepScreen(_state)
                : new FlowScreen(_state));
        });

    private Node TopBar() =>
        Row(
                ScrollView(
                        Dynamic(() => _state.Windows.Count == 0
                            ? (Node)W.Empty(I18n.T("windows.empty"), FluentIcons.Window20Regular)
                            : Row(_state.Windows.Select(w => (Node)WindowPreviewTile(w)).ToArray())
                                .Gap(14)
                                .AlignItems(Align.Center)),
                        ScrollAxes.Horizontal)
                    .Grow(),
                Column(
                        Row(
                                W.IconButton(FluentIcons.ArrowReset20Regular, I18n.T("kitchen.refresh"), () =>
                                {
                                    int count = _state.RefreshDesktopWindows(includeThumbnails: true);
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
                                W.IconButton(FluentIcons.Dismiss20Regular, I18n.T("kitchen.close"), () => _state.KitchenOpen = false))
                            .Gap(4)
                            .AlignItems(Align.Center),
                        Row(ScreenDot(0), ScreenDot(1))
                            .Gap(6)
                            .Padding(10, 6)
                            .CornerRadius(Tokens.RadiusChip)
                            .Background(Tokens.PanelRaised)
                            .Border(1, Tokens.StrokeSubtle)
                            .AlignSelf(Align.End)
                            .ToolTip(I18n.T("kitchen.screen.hint")))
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

    private Node ScreenDot(int index)
    {
        bool active = _state.ScreenIndex == index;
        return Stack()
            .Width(active ? 26 : 8)
            .Height(8)
            .CornerRadius(4)
            .Background(active ? Tokens.Accent : Tokens.Stroke)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s.Background(active ? Tokens.AccentHover : Tokens.InkMuted).Transition(StyleProperties.Background, MotionKit.Quick))
            .Transition(StyleProperties.Background | StyleProperties.CornerRadii, MotionKit.Base)
            .TestId("screen-" + index)
            .OnPointerPressed(_ => _state.ScreenIndex = index)
            .ToolTip(index == 0 ? I18n.T("kitchen.screen.prep") : I18n.T("kitchen.screen.flow"));
    }

    /// <summary>
    /// Win11 Task View style window preview: fixed height (<see cref="Tokens.WindowThumbHeight"/>), width scales
    /// proportionally to the window's true aspect ratio, with minimal header and drag-to-countertop support.
    /// </summary>
    private Node WindowPreviewTile(WindowItem window)
    {
        float thumbH = Tokens.WindowThumbHeight;
        float thumbW = Math.Clamp(thumbH * window.AspectRatio, 88f, 232f);
        float tileW = thumbW + 12f;

        var payload = new DragPayload(
            Source: CardSource.Window,
            SourceId: window.Id,
            Title: window.Title,
            Subtitle: window.App,
            Kind: SnapshotKind.Image,
            AspectRatio: window.AspectRatio,
            PreviewImage: window.PreviewImage,
            BodyPreview: string.Empty);

        return Column(
                Row(
                        W.Dot(window.WasActive ? Tokens.Green : Tokens.Stroke, 6),
                        Text(window.Title).FontSize(11).FontWeight(500).Foreground(Tokens.Ink).MaxLines(1).MaxWidth(thumbW - 14f))
                    .Gap(6)
                    .MaxWidth(thumbW)
                    .Clip()
                    .AlignItems(Align.Center),
                Stack(
                        window.PreviewImage is { } preview
                            ? (Node)Image(preview).Stretch(Stretch.UniformToFill).Width(thumbW).Height(thumbH)
                            : Canvas(c => Thumbnails.PaintWindow(c, Thumbnails.TintFor(window.App))).Width(thumbW).Height(thumbH))
                    .Width(thumbW)
                    .Height(thumbH)
                    .CornerRadius(6)
                    .Border(1, Tokens.StrokeSubtle)
                    .Clip())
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
            .ToolTip(window.App + " — " + window.Title);
    }

    /// <summary>Compact icon-only verb rail; hover tooltip explains verb name + read/write permission.</summary>
    private Node Rail() =>
        Column(
                Dynamic(() => Column(Verbs.All.Select(v => (Node)VerbButton(v)).ToArray())
                    .Gap(8)
                    .AlignItems(Align.Center)),
                Spacer(),
                Column(
                        W.Dot(Tokens.Blue, 7).ToolTip(I18n.T("verb.readonly")),
                        W.Dot(Tokens.Fire, 7).ToolTip(I18n.T("verb.writable")),
                        W.Dot(Tokens.Violet, 7).ToolTip(I18n.T("verbs.fork")))
                    .Gap(7)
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
                Icon(verb.IconPath()).Width(18).Height(18).Foreground(active ? Color.White : tint)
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

            IReadOnlyList<SnapshotItem> visible = _state.VisibleSnapshots();
            return Column(
                    Row(
                            Row(filters
                                .Select((f, index) => (Node)W.IconChip(f.Icon, I18n.T(f.Key), _state.FilterIndex == index, () => _state.FilterIndex = index, Tokens.Accent))
                                .ToArray())
                                .Gap(6),
                            Spacer(),
                            W.IconButton(FluentIcons.ClipboardPaste20Regular, I18n.T("kitchen.paste"), () => _state.CaptureClipboard()))
                        .Gap(10)
                        .Height(30)
                        .AlignItems(Align.Center),
                    visible.Count == 0
                        ? (Node)Stack(W.Empty(
                                _state.Snapshots.Count == 0 ? I18n.T("tray.empty") : I18n.T("tray.filter_empty"),
                                FluentIcons.ClipboardPaste20Regular))
                            .Padding(12, 24)
                        : ScrollView(
                            Row(visible.Select(s => (Node)SnapshotPreviewTile(s)).ToArray()).Gap(12),
                            ScrollAxes.Horizontal))
                .Gap(10)
                .Padding(14, 12)
                .CornerRadius(Tokens.RadiusPanel)
                .Background(Tokens.Panel)
                .Border(1, Tokens.StrokeSubtle)
                .Elevation(FluentElevation.Control)
                .AlignItems(Align.Stretch)
                .Clip();
        });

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

    private void HandleExternalDrag(DragPayload payload, DragEventArgs e)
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

    private void AddPayloadAtNextSlot(DragPayload payload)
    {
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
                string name = Path.GetFileName(path);
                bool isImg = name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase);

                Fuju.Imaging.ImageSource? preview = isImg && File.Exists(path)
                    ? Fuju.Imaging.ImageSource.File(path)
                    : null;

                _state.AddSnapshot(isImg ? SnapshotKind.Image : SnapshotKind.File, name, path, preview);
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
        if (e.DeltaY > 0)
            _state.ScreenIndex = 1;
        else if (e.DeltaY < 0)
            _state.ScreenIndex = 0;
    }

    private void OnKeyDown(KeyEventArgs e)
    {
        if (e.Kind != KeyEventKind.Down)
            return;

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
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

            _state.KitchenOpen = false;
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

        if ((e.Modifiers & KeyModifiers.Control) != 0 && e.Key.IsCharacter && (e.Key.CodePoint == 'v' || e.Key.CodePoint == 'V'))
        {
            e.Handled = true;
            _state.CaptureClipboard();
        }
    }
}
