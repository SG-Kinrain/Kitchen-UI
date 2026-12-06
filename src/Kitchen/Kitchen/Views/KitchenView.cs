using Fuju;
using Fuju.Input;
using Fuju.Styling;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// The kitchen curtain, in flow: the window strip on top, the verb rail and the working area in the middle, the
/// snapshot tray at the bottom. Ctrl + wheel flips the two screens.
/// </summary>
public sealed partial class KitchenView : Component
{
    private readonly AppState _state;

    public KitchenView(AppState state) => _state = state;

    protected override Node Build()
    {
        if (Environment.GetEnvironmentVariable("KITCHEN_UI_DEMO") == "1")
            _ = DumpAsync();

        return Absolute(
                Stack(TopBar()).At(16, 16).Width(1248).Height(72),
                Stack(Rail()).At(16, 104).Width(132).Height(548),
                Stack(Center()).At(160, 104).Width(1104).Height(548),
                Stack(Tray()).At(16, 664).Width(1248).Height(140))
            .Width(1280)
            .Height(820)
            .Background(Tokens.Scrim)
            .OnScroll(OnScroll, first: true);
    }

    private async Task DumpAsync()
    {
        await Task.Delay(800, Unmounted);
        LayoutDump.Write(this, "kitchen-layout");
    }

    private Node Center() =>
        Dynamic(() => (Node)(_state.ScreenIndex == 0
            ? new PrepScreen(_state)
            : new FlowScreen(_state)));

    private Node TopBar() =>
        Row(
                W.Label(I18n.T("windows.title")),
                ScrollView(
                        Dynamic(() => Row(_state.Windows.Select(w => (Node)WindowChip(w)).ToArray()).Gap(8)),
                        ScrollAxes.Horizontal)
                    .Grow(),
                Row(ScreenDot(0), ScreenDot(1)).Gap(6),
                W.IconButton(FluentIcons.Dismiss20Regular, I18n.T("kitchen.close"), () => _state.KitchenOpen = false))
            .Gap(10)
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

    private Node WindowChip(WindowItem window) =>
        Stack(
                Row(
                        W.Dot(window.WasActive ? Tokens.Green : Tokens.StrokeStrong, 6),
                        Text(window.App).FontSize(12).Foreground(Tokens.Ink),
                        Text(window.Title).FontSize(12).Foreground(Tokens.InkMuted).MaxLines(1))
                    .Gap(8))
            .Padding(12, 8)
            .CornerRadius(10)
            .Background(Tokens.Panel)
            .Hover(s => s.Background(Tokens.PanelRaised).Transition(StyleProperties.Background, MotionKit.Quick))
            .Transition(StyleProperties.Background, MotionKit.Quick)
            .TestId("window-" + window.Id)
            .OnPointerPressed(_ => _state.AddCard(CardSource.Window, window.Id, window.Title, window.App, 48, 48))
            .ToolTip(I18n.T("windows.title"))
            .MaxWidth(260);

    private Node Rail() =>
        Column(
                W.Label(I18n.T("verbs.hint")),
                Dynamic(() => Column(new[] { VerbKind.Do, VerbKind.Write, VerbKind.Read, VerbKind.Edit, VerbKind.Delete, VerbKind.Reference, VerbKind.Fork }
                        .Select(v => (Node)VerbButton(v))
                        .ToArray()).Gap(6)))
            .Gap(10)
            .Padding(12)
            .CornerRadius(Tokens.RadiusPanel)
            .Background(Tokens.Panel)
            .Clip();

    private Node VerbButton(VerbKind verb)
    {
        bool active = _state.ActiveVerb == verb;
        return Stack(
                Text(I18n.T("verbs." + verb.ToString().ToLowerInvariant()))
                    .FontSize(13)
                    .FontWeight(active ? 600 : 400)
                    .Foreground(active ? Tokens.Fire : Tokens.Ink))
            .Padding(12, 8)
            .CornerRadius(10)
            .Background(active ? Tokens.FireSoft : Color.Transparent)
            .Hover(s => s.Background(active ? Tokens.FireSoft : Tokens.PanelRaised).Transition(StyleProperties.Background, MotionKit.Quick))
            .Transition(StyleProperties.Background, MotionKit.Quick)
            .TestId("verb-" + verb.ToString().ToLowerInvariant())
            .OnPointerPressed(_ => _state.PickVerb(verb))
            .ToolTip(I18n.T("verbs." + verb.ToString().ToLowerInvariant()))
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
                Dynamic(() => _state.Snapshots.Count == 0
                    ? (Node)W.Empty(I18n.T("tray.empty"))
                    : ScrollView(
                        Row(_state.Snapshots.Select(s => (Node)SnapshotChip(s)).ToArray()).Gap(8),
                        ScrollAxes.Horizontal)))
            .Gap(8)
            .Padding(12)
            .CornerRadius(Tokens.RadiusPanel)
            .Background(Tokens.Panel)
            .Clip();
    }

    private Node SnapshotChip(SnapshotItem snapshot)
    {
        (VectorPath icon, string kind) = snapshot.Kind switch
        {
            SnapshotKind.Image => (FluentIcons.Image20Regular, "image"),
            SnapshotKind.Link => (FluentIcons.Link20Regular, "link"),
            SnapshotKind.File => (FluentIcons.Folder20Regular, "file"),
            SnapshotKind.Step => (FluentIcons.Branch20Regular, "step"),
            _ => (FluentIcons.Document20Regular, "text"),
        };

        return Column(
                Row(Icon(icon).Width(14).Height(14).Foreground(Tokens.InkMuted), Spacer(),
                        Show(() => !snapshot.Used, () => W.Dot(Tokens.Fire, 6)))
                    .Gap(6),
                Text(snapshot.Title).FontSize(12).Foreground(snapshot.Used ? Tokens.InkFaint : Tokens.Ink).MaxLines(2))
            .Width(132)
            .Height(64)
            .Padding(10)
            .Gap(6)
            .CornerRadius(10)
            .Background(Tokens.PanelRaised)
            .Opacity(snapshot.Used ? 0.55f : 1f)
            .Hover(s => s.Background(Tokens.FireSoft).Transition(StyleProperties.Background, MotionKit.Quick))
            .Transition(StyleProperties.Background, MotionKit.Quick)
            .TestId("snap-" + snapshot.Id)
            .OnPointerPressed(_ => DropSnapshot(snapshot))
            .Draggable(e =>
            {
                if (e.Phase == DragPhase.Ended && e.Total.Y < -40)
                    DropSnapshot(snapshot);
            })
            .ToolTip(I18n.T(snapshot.Used ? "tray.used" : "tray.title"));
    }

    private void DropSnapshot(SnapshotItem snapshot)
    {
        int index = _state.Cards.Count;
        float x = 48f + (index % 5) * 190f;
        float y = 40f + (index / 5) * 122f;
        _state.AddCard(CardSource.Snapshot, snapshot.Id, snapshot.Title, snapshot.Kind.ToString().ToLowerInvariant(), x, y);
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
