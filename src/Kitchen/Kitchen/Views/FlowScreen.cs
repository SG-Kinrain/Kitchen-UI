using Fuju;
using Fuju.Styling;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// The flow screen: every step of every round as a vertical timeline, each node also a snapshot that can be sent
/// back to the prep countertop or forked into a new branch.
/// </summary>
public sealed partial class FlowScreen : Component
{
    private readonly AppState _state;

    public FlowScreen(AppState state) => _state = state;

    protected override Node Build() =>
        Column(
                Row(
                        Column(
                                Row(
                                        Icon(FluentIcons.Branch20Regular).Width(15).Height(15).Foreground(Tokens.Violet),
                                        Text(I18n.T("flow.title")).FontSize(14).FontWeight(600).Foreground(Tokens.Ink))
                                    .Gap(8)
                                    .AlignItems(Align.Center),
                                Text(I18n.T("flow.subtitle")).FontSize(11).Foreground(Tokens.InkFaint))
                            .Gap(2),
                        Spacer(),
                        Show(() => _state.Running, () =>
                            W.IconChip(FluentIcons.Stop20Filled, I18n.T("flow.stop"), true, () =>
                            {
                                _state.Engine.Abort();
                                _state.Notify(I18n.T("toast.aborted"));
                            }, Tokens.Red)))
                    .Gap(10)
                    .AlignItems(Align.Center),
                W.Hairline(9999),
                Dynamic(() => _state.Rounds.Count == 0
                    ? (Node)Stack(W.Empty(I18n.T("flow.empty"), FluentIcons.History20Regular))
                        .Padding(24, 48)
                        .AlignSelf(Align.Center, Align.Center)
                    : ScrollView(
                        Column(_state.Rounds.Select(r => (Node)RoundView(r)).ToArray())
                            .Gap(20)
                            .AlignItems(Align.Stretch))
                        .Grow()))
            .Gap(12)
            .Padding(18)
            .CornerRadius(Tokens.RadiusPanel)
            .Background(Tokens.Panel)
            .Border(1, Tokens.StrokeSubtle)
            .AlignItems(Align.Stretch)
            .AlignSelf(Align.Stretch)
            .Grow();

    private Node RoundView(RoundInfo round)
    {
        _ = _state.StepsVersion;
        Color roundColor = round.Index % 2 == 0 ? Tokens.Blue : Tokens.Violet;

        return Column(
                Row(
                        W.Dot(roundColor, 8),
                        Text(I18n.T("common.round", round.Index))
                            .FontSize(11)
                            .FontWeight(600)
                            .Foreground(roundColor),
                        Text(round.Goal)
                            .FontSize(12)
                            .Foreground(Tokens.InkMuted)
                            .MaxLines(1)
                            .Grow())
                    .Gap(8)
                    .AlignItems(Align.Center),
                Column(round.Steps.Select((s, idx) => (Node)StepRow(s, idx + 1)).ToArray())
                    .Gap(8)
                    .Padding(14, 0, 0, 0)
                    .Border(new Insets(2, 0, 0, 0), roundColor.WithAlpha(0.32f))
                    .AlignItems(Align.Stretch))
            .Gap(10)
            .AlignItems(Align.Stretch);
    }

    private Node StepRow(StepNode step, int stepNumber)
    {
        (Color dot, Color border, VectorPath statusIcon) = step.Pacing switch
        {
            TrafficLight.Yellow => (Tokens.Yellow, Tokens.Yellow.WithAlpha(0.45f), FluentIcons.Warning20Filled),
            TrafficLight.Red => (Tokens.Red, Tokens.Red.WithAlpha(0.55f), FluentIcons.ShieldError20Filled),
            _ => step.Status == StepStatus.Done
                ? (Tokens.Green, Tokens.StrokeSubtle, FluentIcons.CheckmarkCircle20Filled)
                : (Tokens.Blue, Tokens.Blue.WithAlpha(0.45f), FluentIcons.Sparkle20Filled),
        };

        return Row(
                Stack(Icon(statusIcon).Width(14).Height(14).Foreground(dot))
                    .Padding(6)
                    .CornerRadius(8)
                    .Background(dot.WithAlpha(0.14f)),
                Text(stepNumber.ToString("00", System.Globalization.CultureInfo.InvariantCulture))
                    .FontSize(11)
                    .FontWeight(600)
                    .Foreground(Tokens.InkFaint),
                Column(
                        Text(step.Title).FontSize(13).FontWeight(500).Foreground(Tokens.Ink).MaxLines(1),
                        Text(step.Detail).FontSize(11).Foreground(Tokens.InkFaint).MaxLines(1))
                    .Gap(2)
                    .Grow(),
                Row(
                        W.IconButton(FluentIcons.ArrowUpRight20Regular, I18n.T("flow.send_back"), () => SendBack(step), Tokens.Blue)
                            .TestId("send-" + step.Id),
                        W.IconButton(FluentIcons.ArrowSplit20Regular, I18n.T("flow.fork"), () => _state.Engine.Fork(step), Tokens.Violet)
                            .TestId("fork-" + step.Id))
                    .Gap(4))
            .Gap(12)
            .Padding(12, 10)
            .CornerRadius(11)
            .Background(Tokens.PanelRaised)
            .Border(1, border)
            .Hover(s => s
                .Background(Tokens.PanelHover)
                .BorderColor(Tokens.StrokeStrong)
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick)
            .AlignItems(Align.Center);
    }

    private void SendBack(StepNode step)
    {
        _state.AddSnapshot(SnapshotKind.Step, step.Title, step.Detail);
        int index = _state.Cards.Count;
        _state.AddCard(
            CardSource.Step,
            step.Id,
            step.Title,
            I18n.T("common.round", step.Round),
            72f + (index % 4) * 214f,
            52f + (index / 4) * 184f,
            SnapshotKind.Step);
        _state.ScreenIndex = 0;
        _state.Notify(I18n.T("toast.added_card", step.Title));
    }
}
