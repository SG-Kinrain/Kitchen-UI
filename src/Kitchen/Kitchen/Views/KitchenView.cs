using Fuju;
using Fuju.Animation;
using Fuju.Input;
using Fuju.Platform;
using Fuju.Styling;
using Fuju.Theming;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// The kitchen curtain: a full-screen frosted overlay over the desktop. Top strip = live open windows with preview
/// thumbnails; left rail = verbs &amp; permission boundaries; center = prep countertop (screen 0) or execution flow
/// (screen 1), switched smoothly by Ctrl + wheel; bottom drawer = snapshot pool with 5 filters.
/// </summary>
public sealed partial class KitchenView : Component
{
    private readonly AppState _state;
    private readonly Animated<float> _curtainAlpha = Animated.Create(0f);
    private readonly Animated<float> _curtainSlide = Animated.Create(16f);

    public KitchenView(AppState state) => _state = state;

    protected override Node Build()
    {
        _ = EnterAsync();
        _ = BlurAsync();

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
                ToastBanner())
            .Background(Tokens.Veil)
            .Theme(ThemeVariant.Dark)
            .DropTarget(DragEffects.Copy, DataFormat.Files, DataFormat.Text, DataFormat.Url)
            .OnDrop(OnDropAsync)
            .OnScroll(OnScroll, first: true)
            .OnKeyDown(OnKeyDown);
    }

    private async Task EnterAsync()
    {
        _ = _curtainAlpha.AnimateTo(1f, MotionKit.Base);
        await _curtainSlide.AnimateTo(0f, MotionKit.Base);
    }

    /// <summary>
    /// Ensures system acrylic blur behind the full-screen curtain and removes any stray window frame.
    /// </summary>
    private async Task BlurAsync()
    {
        await Task.Delay(80, Unmounted);
        if (AppWindow.Of(this)?.NativeHandle is { } handle && handle != 0)
        {
            _state.Desktop.TryApplyFramelessOverlay(handle, hideFromTaskbar: false);
            bool ok = _state.Desktop.TryEnableBlur(handle, 0x99_18_16_1B);
            if (Environment.GetEnvironmentVariable("KITCHEN_UI_DEMO") is not null)
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "blur.txt"), ok ? "blur ok" : "blur refused");
        }
    }

    private Node Center() =>
        Dynamic(() =>
        {
            _ = I18n.Culture;
            return (Node)(_state.ScreenIndex == 0
                ? new PrepScreen(_state)
                : new FlowScreen(_state));
        });

    private Node TopBar() =>
        Dynamic(() =>
        {
            _ = I18n.Culture;
            return Row(
                    Row(
                            Icon(FluentIcons.WindowMultiple20Regular).Width(15).Height(15).Foreground(Tokens.InkMuted),
                            W.Label(I18n.T("windows.title")))
                        .Gap(6)
                        .AlignItems(Align.Center),
                    ScrollView(
                            Dynamic(() => _state.Windows.Count == 0
                                ? (Node)W.Empty(I18n.T("windows.empty"), FluentIcons.Window20Regular)
                                : Row(_state.Windows.Select(w => (Node)WindowChip(w)).ToArray()).Gap(10)),
                            ScrollAxes.Horizontal)
                        .Grow(),
                    Row(
                            W.IconButton(FluentIcons.ArrowReset20Regular, I18n.T("kitchen.refresh"), () =>
                            {
                                int count = _state.RefreshDesktopWindows(includeThumbnails: true);
                                _state.Notify(I18n.T("toast.refreshed", count));
                            }),
                            W.IconButton(FluentIcons.ClipboardPaste20Regular, I18n.T("kitchen.paste"), () => _state.CaptureClipboard()),
                            W.IconButton(FluentIcons.Translate20Regular, I18n.T("kitchen.lang"), () => I18n.Toggle())
                                .TestId("toggle-lang"),
                            Stack().Width(1).Height(18).Background(Tokens.StrokeSubtle),
                            Row(ScreenDot(0), ScreenDot(1))
                                .Gap(6)
                                .Padding(8, 6)
                                .CornerRadius(Tokens.RadiusChip)
                                .Background(Tokens.PanelRaised)
                                .Border(1, Tokens.StrokeSubtle)
                                .ToolTip(I18n.T("kitchen.screen.hint")),
                            W.IconButton(FluentIcons.Dismiss20Regular, I18n.T("kitchen.close"), () => _state.KitchenOpen = false))
                        .Gap(6)
                        .AlignItems(Align.Center))
                .Gap(14)
                .Padding(14, 10)
                .CornerRadius(Tokens.RadiusPanel)
                .Background(Tokens.Panel)
                .Border(1, Tokens.StrokeSubtle)
                .AlignItems(Align.Center);
        });

    private Node ScreenDot(int index)
    {
        bool active = _state.ScreenIndex == index;
        return Stack()
            .Width(active ? 24 : 8)
            .Height(8)
            .CornerRadius(4)
            .Background(active ? Tokens.Fire : Tokens.StrokeStrong)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s.Background(active ? Tokens.FireHover : Tokens.InkMuted).Transition(StyleProperties.Background, MotionKit.Quick))
            .Transition(StyleProperties.Background | StyleProperties.CornerRadii, MotionKit.Base)
            .TestId("screen-" + index)
            .OnPointerPressed(_ => _state.ScreenIndex = index)
            .ToolTip(index == 0 ? I18n.T("kitchen.screen.prep") : I18n.T("kitchen.screen.flow"));
    }

    /// <summary>A window of the machine: live thumbnail when available (schematic fallback), app name, and title.</summary>
    private Node WindowChip(WindowItem window) =>
        Row(
                Stack(
                        window.PreviewImage is { } preview
                            ? (Node)Image(preview).Stretch(Stretch.UniformToFill).Width(92).Height(52)
                            : Canvas(c => Thumbnails.PaintWindow(c, Thumbnails.TintFor(window.App))).Width(92).Height(52),
                        Show(() => window.WasActive, () =>
                            W.Dot(Tokens.Green, 7).AlignSelf(Align.End, Align.Start)))
                    .Width(92)
                    .Height(52)
                    .CornerRadius(7)
                    .Border(1, Tokens.StrokeSubtle)
                    .Clip(),
                Column(
                        Row(
                                W.Dot(window.WasActive ? Tokens.Green : Tokens.StrokeStrong, 6),
                                Text(window.App).FontSize(12).FontWeight(600).Foreground(Tokens.Ink).MaxLines(1))
                            .Gap(6)
                            .AlignItems(Align.Center),
                        Text(window.Title).FontSize(11).Foreground(Tokens.InkMuted).MaxLines(1).MaxWidth(156))
                    .Gap(3)
                    .MaxWidth(164)
                    .AlignItems(Align.Start)
                    .Clip())
            .Gap(10)
            .Padding(8, 6)
            .CornerRadius(11)
            .Background(Tokens.PanelRaised)
            .Border(1, window.WasActive ? Tokens.Green.WithAlpha(0.45f) : Tokens.StrokeSubtle)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s
                .Background(Tokens.PanelHover)
                .BorderColor(Tokens.StrokeStrong)
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
            .Pressed(s => s
                .Background(Tokens.PanelPressed)
                .Scale(0.97f)
                .Transition(StyleProperties.Background | StyleProperties.Transform, MotionKit.Quick))
            .FocusVisible(s => s.Ring(Tokens.FocusRing, 2f, 2f))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick)
            .TestId("window-" + window.Id)
            .TabStop(true)
            .OnPointerPressed(_ => AddWindowToCountertop(window))
            .OnKeyDown(e =>
            {
                if (e.Kind == KeyEventKind.Down && (e.Key == Key.Enter || e.Key == Key.Space))
                {
                    e.Handled = true;
                    AddWindowToCountertop(window);
                }
            })
            .ToolTip(window.App + " — " + window.Title)
            .MaxWidth(290);

    private void AddWindowToCountertop(WindowItem window)
    {
        int index = _state.Cards.Count;
        float x = 72f + (index % 4) * 214f;
        float y = 52f + (index / 4) * 184f;
        _state.AddCard(CardSource.Window, window.Id, window.Title, window.App, x, y, SnapshotKind.Image, window.PreviewImage);
        _state.Notify(I18n.T("toast.added_card", window.Title));
    }

    private Node Rail() =>
        Dynamic(() =>
        {
            _ = I18n.Culture;
            return Column(
                    W.Label(I18n.T("verbs.hint")),
                    Column(Verbs.All.Select(v => (Node)VerbButton(v)).ToArray())
                        .Gap(6)
                        .AlignItems(Align.Stretch),
                    Spacer(),
                    W.Hairline(124),
                    Row(
                            W.Dot(Tokens.Blue, 6),
                            Text(I18n.T("verb.readonly")).FontSize(10).Foreground(Tokens.InkFaint))
                        .Gap(6)
                        .AlignItems(Align.Center),
                    Row(
                            W.Dot(Tokens.Fire, 6),
                            Text(I18n.T("verb.writable")).FontSize(10).Foreground(Tokens.InkFaint))
                        .Gap(6)
                        .AlignItems(Align.Center))
                .Gap(10)
                .Padding(14)
                .CornerRadius(Tokens.RadiusPanel)
                .Background(Tokens.Panel)
                .Border(1, Tokens.StrokeSubtle)
                .AlignItems(Align.Stretch)
                .Clip();
        });

    private Node VerbButton(VerbKind verb)
    {
        bool active = _state.ActiveVerb == verb;
        Color tint = verb.AccentColor();
        string name = I18n.T("verbs." + verb.ToString().ToLowerInvariant());
        string perm = verb.IsReadOnly() ? I18n.T("verb.readonly") : I18n.T("verb.writable");

        return Row(
                Icon(verb.IconPath()).Width(15).Height(15).Foreground(active ? tint : Tokens.InkMuted),
                Text(name)
                    .FontSize(13)
                    .FontWeight(active ? 600 : 400)
                    .Foreground(active ? tint : Tokens.Ink)
                    .Grow(),
                W.Dot(tint.WithAlpha(active ? 1f : 0.45f), 6))
            .Gap(8)
            .Padding(11, 9)
            .CornerRadius(10)
            .Background(active ? tint.WithAlpha(0.18f) : Color.Transparent)
            .Border(1, active ? tint.WithAlpha(0.55f) : Color.Transparent)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s
                .Background(active ? tint.WithAlpha(0.24f) : Tokens.PanelHover)
                .BorderColor(active ? tint : Tokens.Stroke)
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
            .Pressed(s => s
                .Background(Tokens.PanelPressed)
                .Scale(0.96f)
                .Transition(StyleProperties.Background | StyleProperties.Transform, MotionKit.Quick))
            .FocusVisible(s => s.Ring(Tokens.FocusRing, 2f, 2f))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick)
            .AlignItems(Align.Center)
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
                            W.Label(I18n.T("tray.title")),
                            Row(filters
                                .Select((f, index) => (Node)FilterButton(f.Icon, I18n.T(f.Key), _state.FilterIndex == index, () => _state.FilterIndex = index))
                                .ToArray())
                                .Gap(6),
                            Spacer(),
                            W.IconButton(FluentIcons.ClipboardPaste20Regular, I18n.T("kitchen.paste"), () => _state.CaptureClipboard()))
                        .Gap(10)
                        .Height(32)
                        .AlignItems(Align.Center),
                    visible.Count == 0
                        ? (Node)Stack(W.Empty(
                                _state.Snapshots.Count == 0 ? I18n.T("tray.empty") : I18n.T("tray.filter_empty"),
                                FluentIcons.ClipboardPaste20Regular))
                            .Padding(12, 24)
                        : ScrollView(
                            Row(visible.Select(s => (Node)SnapshotChip(s)).ToArray()).Gap(10),
                            ScrollAxes.Horizontal))
                .Gap(10)
                .Padding(14)
                .CornerRadius(Tokens.RadiusPanel)
                .Background(Tokens.Panel)
                .Border(1, Tokens.StrokeSubtle)
                .AlignItems(Align.Stretch)
                .Clip();
        });

    private static Node FilterButton(VectorPath icon, string label, bool active, Action onClick) =>
        Row(
                Icon(icon).Width(13).Height(13).Foreground(active ? Tokens.Fire : Tokens.InkMuted),
                Text(label).FontSize(12).FontWeight(active ? 600 : 400).Foreground(active ? Tokens.Ink : Tokens.InkMuted))
            .Gap(6)
            .Padding(10, 5)
            .CornerRadius(Tokens.RadiusChip)
            .Background(active ? Tokens.FireSoft : Tokens.PanelRaised)
            .Border(1, active ? Tokens.Fire.WithAlpha(0.6f) : Tokens.StrokeSubtle)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s
                .Background(active ? Tokens.Fire.WithAlpha(0.28f) : Tokens.PanelHover)
                .BorderColor(active ? Tokens.Fire : Tokens.StrokeStrong)
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
            .Pressed(s => s.Scale(0.96f).Transition(StyleProperties.Transform, MotionKit.Quick))
            .FocusVisible(s => s.Ring(Tokens.FocusRing, 2f, 2f))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick)
            .AlignItems(Align.Center)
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

    /// <summary>A snapshot in the tray: its preview image first, its title below, and a badge once fed to context.</summary>
    private Node SnapshotChip(SnapshotItem snapshot)
    {
        Color tint = Thumbnails.TintFor(snapshot.Id + snapshot.Title);

        return Column(
                Stack(
                        snapshot.PreviewImage is { } preview
                            ? (Node)Image(preview).Stretch(Stretch.UniformToFill).Width(142).Height(74)
                            : Canvas(c => Thumbnails.Paint(c, snapshot.Kind, snapshot.Title, tint)).Width(142).Height(74),
                        Show(() => snapshot.Used, () => Stack(
                                Text(I18n.T("tray.used"))
                                    .FontSize(9)
                                    .FontWeight(600)
                                    .Foreground(Tokens.Ink))
                            .Padding(6, 2)
                            .CornerRadius(6)
                            .Background(Tokens.Scrim.WithAlpha(0.82f))
                            .Border(1, Tokens.StrokeSubtle)
                            .AlignSelf(Align.End, Align.Start)))
                    .Width(142)
                    .Height(74)
                    .CornerRadius(8)
                    .Border(1, Tokens.StrokeSubtle)
                    .Clip(),
                Row(
                        W.Dot(snapshot.Used ? Tokens.StrokeStrong : tint, 5),
                        Text(snapshot.Title).FontSize(11).Foreground(snapshot.Used ? Tokens.InkFaint : Tokens.Ink).MaxLines(1).MaxWidth(128))
                    .Gap(5)
                    .MaxWidth(142)
                    .Clip()
                    .AlignItems(Align.Center))
            .Width(158)
            .Height(112)
            .Padding(8)
            .Gap(6)
            .CornerRadius(11)
            .Background(Tokens.PanelRaised)
            .Border(1, Tokens.StrokeSubtle)
            .Opacity(snapshot.Used ? 0.58f : 1f)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s
                .Background(Tokens.PanelHover)
                .BorderColor(Tokens.Fire.WithAlpha(0.65f))
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
            .Pressed(s => s
                .Background(Tokens.PanelPressed)
                .Scale(0.96f)
                .Transition(StyleProperties.Background | StyleProperties.Transform, MotionKit.Quick))
            .FocusVisible(s => s.Ring(Tokens.FocusRing, 2f, 2f))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick)
            .TestId("snap-" + snapshot.Id)
            .TabStop(true)
            .OnPointerPressed(_ => DropSnapshot(snapshot))
            .OnKeyDown(e =>
            {
                if (e.Kind == KeyEventKind.Down && (e.Key == Key.Enter || e.Key == Key.Space))
                {
                    e.Handled = true;
                    DropSnapshot(snapshot);
                }
            })
            .Draggable(e =>
            {
                if (e.Phase == DragPhase.Ended && e.Total.Y < -40)
                    DropSnapshot(snapshot);
            })
            .ToolTip(snapshot.Title);
    }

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
                .Background(Tokens.PanelHover)
                .Border(1, Tokens.StrokeStrong)
                .AlignSelf(Align.Center, Align.Start));

    private void DropSnapshot(SnapshotItem snapshot)
    {
        int index = _state.Cards.Count;
        float x = 72f + (index % 4) * 214f;
        float y = 52f + (index / 4) * 184f;
        _state.AddCard(
            CardSource.Snapshot,
            snapshot.Id,
            snapshot.Title,
            I18n.T("kind." + snapshot.Kind.ToString().ToLowerInvariant()),
            x,
            y,
            snapshot.Kind,
            snapshot.PreviewImage);
        _state.Notify(I18n.T("toast.added_card", snapshot.Title));
    }

    private async Task OnDropAsync(DropEventArgs e)
    {
        if (e.Data.Contains(DataFormat.Files) && await e.Data.GetFilesAsync() is { Length: > 0 } files)
        {
            foreach (var file in files.Take(8))
            {
                string name = Path.GetFileName((file.LocalPath ?? file.Name));
                bool isImg = name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase)
                    || name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase);

                Fuju.Imaging.ImageSource? preview = isImg && File.Exists((file.LocalPath ?? file.Name))
                    ? Fuju.Imaging.ImageSource.File((file.LocalPath ?? file.Name))
                    : null;

                _state.AddSnapshot(isImg ? SnapshotKind.Image : SnapshotKind.File, name, (file.LocalPath ?? file.Name), preview);
            }

            _state.Notify(I18n.T("pet.pasted", Path.GetFileName((files[0].LocalPath ?? files[0].Name))));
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
            if (_state.PendingFromId is not null || _state.ActiveVerb is not null)
            {
                _state.PendingFromId = null;
                _state.ActiveVerb = null;
                return;
            }

            // Clear pending link or close curtain on Esc, keeping countertop draft intact.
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

        if ((e.Modifiers & KeyModifiers.Control) != 0 && (e.Key.IsCharacter && (e.Key.CodePoint == 'v' || e.Key.CodePoint == 'V')))
        {
            e.Handled = true;
            _state.CaptureClipboard();
        }
    }
}
