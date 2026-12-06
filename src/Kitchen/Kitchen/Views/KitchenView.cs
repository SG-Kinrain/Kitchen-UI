using Fuju;
using Fuju.Input;
using Fuju.Styling;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// The kitchen curtain. It covers the screen — a layer over the desktop, not a window in the middle of it — with the
/// window strip on top, the verb rail on the left, the working area in the middle and the snapshot tray at the
/// bottom. Everything it shows carries a preview, never only a label.
/// </summary>
public sealed partial class KitchenView : Component
{
    private readonly AppState _state;

    public KitchenView(AppState state) => _state = state;

    protected override Node Build()
    {
        _ = BlurAsync();
        return Column(
                TopBar().Height(84),
                Row(
                        Rail().Width(150),
                        Stack(Center()).Grow())
                    .Gap(14)
                    .Grow(),
                Tray().Height(192))
            .Gap(14)
            .Padding(18)
            .Background(Tokens.Veil)
            .OnScroll(OnScroll, first: true);
    }

    /// <summary>
    /// Asks the system for the blur behind the curtain once the window exists: the desktop shows through, blurred
    /// and tinted, which is what makes the kitchen a layer over the desktop rather than an opaque window.
    /// </summary>
    private async Task BlurAsync()
    {
        await Task.Delay(120, Unmounted);
        if (AppWindow.Of(this)?.NativeHandle is { } handle && handle != 0)
        {
            bool ok = Platform.WindowsDesktop.Instance.TryEnableBlur(handle, 0x99_1B_18_1A);
            if (Environment.GetEnvironmentVariable("KITCHEN_UI_DEMO") is not null)
                System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "blur.txt"), ok ? "blur ok" : "blur refused");
        }
    }

    private Node Center() =>
        Dynamic(() => (Node)(_state.ScreenIndex == 0
            ? new PrepScreen(_state)
            : new FlowScreen(_state)));

    private Node TopBar() =>
        Row(
                W.Label(I18n.T("windows.title")),
                ScrollView(
                        Dynamic(() => Row(_state.Windows.Select(w => (Node)WindowChip(w)).ToArray()).Gap(10)),
                        ScrollAxes.Horizontal)
                    .Grow(),
                Row(ScreenDot(0), ScreenDot(1)).Gap(6),
                W.IconButton(FluentIcons.Dismiss20Regular, I18n.T("kitchen.close"), () => _state.KitchenOpen = false))
            .Gap(12)
            .AlignItems(Align.Center);

    private Node ScreenDot(int index)
    {
        bool active = _state.ScreenIndex == index;
        return Stack()
            .Width(active ? 22 : 8)
            .Height(8)
            .CornerRadius(4)
            .Background(active ? Tokens.Fire : Tokens.StrokeStrong)
            .Transition(StyleProperties.Background | StyleProperties.CornerRadii, MotionKit.Base)
            .TestId("screen-" + index)
            .OnPointerPressed(_ => _state.ScreenIndex = index)
            .ToolTip(index == 0 ? I18n.T("kitchen.screen.prep") : I18n.T("kitchen.screen.flow"));
    }

    /// <summary>A window of the machine: a picture of it, its name, and what it is.</summary>
    private Node WindowChip(WindowItem window) =>
        Row(
                Stack(Canvas(c => Thumbnails.PaintWindow(c, Thumbnails.TintFor(window.App))))
                    .Width(84)
                    .Height(46)
                    .CornerRadius(6)
                    .Clip(),
                Column(
                        Text(window.App).FontSize(12).Foreground(Tokens.Ink),
                        Text(window.Title).FontSize(11).Foreground(Tokens.InkMuted).MaxLines(1))
                    .Gap(2)
                    .AlignItems(Align.Start))
            .Gap(10)
            .Padding(8, 6)
            .CornerRadius(10)
            .Background(Tokens.Panel)
            .Hover(s => s.Background(Tokens.PanelRaised).Transition(StyleProperties.Background, MotionKit.Quick))
            .Transition(StyleProperties.Background, MotionKit.Quick)
            .TestId("window-" + window.Id)
            .OnPointerPressed(_ => _state.AddCard(CardSource.Window, window.Id, window.Title, window.App, 72, 64, SnapshotKind.Image))
            .ToolTip(window.Title)
            .MaxWidth(300);

    private Node Rail() =>
        Column(
                W.Label(I18n.T("verbs.hint")),
                Dynamic(() => Column(new[] { VerbKind.Do, VerbKind.Write, VerbKind.Read, VerbKind.Edit, VerbKind.Delete, VerbKind.Reference, VerbKind.Fork }
                        .Select(v => (Node)VerbButton(v))
                        .ToArray()).Gap(6)))
            .Gap(10)
            .Padding(14)
            .CornerRadius(Tokens.RadiusPanel)
            .Background(Tokens.Panel)
            .Clip();

    private Node VerbButton(VerbKind verb)
    {
        bool active = _state.ActiveVerb == verb;
        Color tint = verb switch
        {
            VerbKind.Read or VerbKind.Reference => Tokens.Blue,
            VerbKind.Delete => Tokens.Red,
            VerbKind.Fork => Tokens.Violet,
            _ => Tokens.Fire,
        };

        return Row(
                Stack().Width(6).Height(6).CornerRadius(3).Background(active ? tint : Tokens.StrokeStrong),
                Text(I18n.T("verbs." + verb.ToString().ToLowerInvariant()))
                    .FontSize(13)
                    .FontWeight(active ? 600 : 400)
                    .Foreground(active ? tint : Tokens.Ink))
            .Gap(8)
            .Padding(12, 9)
            .CornerRadius(10)
            .Background(active ? tint.WithAlpha(0.16f) : Color.Transparent)
            .Hover(s => s.Background(active ? tint.WithAlpha(0.16f) : Tokens.PanelRaised).Transition(StyleProperties.Background, MotionKit.Quick))
            .Transition(StyleProperties.Background, MotionKit.Quick)
            .TestId("verb-" + verb.ToString().ToLowerInvariant())
            .OnPointerPressed(_ => _state.PickVerb(verb))
            .ToolTip(I18n.T("verbs." + verb.ToString().ToLowerInvariant()) + (verb.IsReadOnly() ? " · " + I18n.T("verb.readonly") : string.Empty))
            .TabStop(true);
    }

    private Node Tray()
    {
        string[] filters =
        [
            I18n.T("filter.all"),
            I18n.T("filter.time"),
            I18n.T("filter.round"),
            I18n.T("filter.kind"),
            I18n.T("filter.proximity"),
        ];

        return Column(
                Row(
                        W.Label(I18n.T("tray.title")),
                        Dynamic(() => Row(filters
                            .Select((text, index) => (Node)W.Pill(text, _state.FilterIndex == index, () => _state.FilterIndex = index))
                            .ToArray()).Gap(6)),
                        Spacer())
                    .Gap(10)
                    .Height(30),
                Dynamic(() => _state.VisibleSnapshots().Count == 0
                    ? (Node)W.Empty(I18n.T("tray.empty"))
                    : ScrollView(
                        Row(_state.VisibleSnapshots().Select(s => (Node)SnapshotChip(s)).ToArray()).Gap(10),
                        ScrollAxes.Horizontal)))
            .Gap(10)
            .Padding(14)
            .CornerRadius(Tokens.RadiusPanel)
            .Background(Tokens.Panel)
            .Clip();
    }

    /// <summary>A snapshot in the tray: its picture first, its name under it, and the mark that it went in.</summary>
    private Node SnapshotChip(SnapshotItem snapshot)
    {
        Color tint = Thumbnails.TintFor(snapshot.Id + snapshot.Title);

        return Column(
                Stack(
                        Canvas(c => Thumbnails.Paint(c, snapshot.Kind, snapshot.Title, tint))
                            .Width(134)
                            .Height(66),
                        Show(() => snapshot.Used, () => Stack(
                                Text(I18n.T("tray.used"))
                                    .FontSize(9)
                                    .Foreground(Tokens.Ink))
                            .Padding(6, 2)
                            .CornerRadius(6)
                            .Background(Tokens.Scrim.WithAlpha(0.75f))
                            .AlignSelf(Align.End)))
                    .Height(66)
                    .CornerRadius(8)
                    .Clip(),
                Text(snapshot.Title).FontSize(11).Foreground(snapshot.Used ? Tokens.InkFaint : Tokens.Ink).MaxLines(1))
            .Width(150)
            .Height(104)
            .Padding(8)
            .Gap(6)
            .CornerRadius(10)
            .Background(Tokens.PanelRaised)
            .Opacity(snapshot.Used ? 0.6f : 1f)
            .Hover(s => s.Background(Tokens.FireSoft).Transition(StyleProperties.Background, MotionKit.Quick))
            .Transition(StyleProperties.Background, MotionKit.Quick)
            .TestId("snap-" + snapshot.Id)
            .OnPointerPressed(_ => DropSnapshot(snapshot))
            .Draggable(e =>
            {
                if (e.Phase == DragPhase.Ended && e.Total.Y < -40)
                    DropSnapshot(snapshot);
            })
            .ToolTip(snapshot.Title);
    }

    private void DropSnapshot(SnapshotItem snapshot)
    {
        int index = _state.Cards.Count;
        float x = 72f + (index % 4) * 210f;
        float y = 56f + (index / 4) * 186f;
        _state.AddCard(CardSource.Snapshot, snapshot.Id, snapshot.Title, I18n.T("kind." + snapshot.Kind.ToString().ToLowerInvariant()), x, y, snapshot.Kind);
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
}
