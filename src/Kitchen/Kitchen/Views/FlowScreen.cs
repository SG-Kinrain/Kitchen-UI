using System.Globalization;
using Fuju;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// The flow screen: every step of every round, newest round last, each step a thing that can be read, sent back to
/// the countertop, or forked from.
/// </summary>
public sealed partial class FlowScreen : Component
{
    private readonly AppState _state;

    public FlowScreen(AppState state) => _state = state;

    protected override Node Build() =>
        Column(
                Row(
                        Text(I18n.T("flow.title")).FontSize(13).FontWeight(600).Foreground(Tokens.Ink),
                        Spacer(),
                        Show(() => _state.Running, () => W.Pill(I18n.T("flow.stop"), false, () => _state.Engine.Abort())))
                    .Gap(8),
                Dynamic(() => _state.Rounds.Count == 0
                    ? (Node)Stack(W.Empty(I18n.T("flow.empty"))).Padding(24)
                    : ScrollView(
                        Column(_state.Rounds.Select(r => (Node)RoundView(r)).ToArray()).Gap(18))))
            .Gap(12)
            .Padding(16)
            .CornerRadius(Tokens.RadiusPanel)
            .Background(Tokens.Panel)
            .Grow();

    private Node RoundView(RoundInfo round)
    {
        _ = _state.StepsVersion;
        return Column(
                Row(
                        W.Dot(round.Index % 2 == 0 ? Tokens.Blue : Tokens.Violet, 8),
                        Text("Round " + round.Index.ToString(CultureInfo.InvariantCulture)).FontSize(11).FontWeight(600).Foreground(Tokens.InkMuted),
                        Text(round.Goal).FontSize(11).Foreground(Tokens.InkFaint).MaxLines(1))
                    .Gap(8),
                Column(round.Steps.Select(s => (Node)StepRow(s)).ToArray()).Gap(6))
            .Gap(8)
            .AlignItems(Align.Stretch);
    }

    private Node StepRow(StepNode step)
    {
        Color dot = step.Pacing switch
        {
            TrafficLight.Yellow => Tokens.Yellow,
            TrafficLight.Red => Tokens.Red,
            _ => step.Status == StepStatus.Done ? Tokens.Green : Tokens.StrokeStrong,
        };

        return Row(
                W.Dot(dot, 8),
                Column(
                        Text(step.Title).FontSize(12).Foreground(Tokens.Ink).MaxLines(1),
                        Text(step.Detail).FontSize(10).Foreground(Tokens.InkFaint).MaxLines(1))
                    .Gap(2)
                    .Grow(),
                Row(
                        W.IconButton(FluentIcons.ArrowUpRight20Regular, I18n.T("flow.send_back"), () => SendBack(step)).TestId("send-" + step.Id),
                        W.IconButton(FluentIcons.ArrowSplit20Regular, I18n.T("flow.fork"), () => _state.Engine.Fork(step)).TestId("fork-" + step.Id))
                    .Gap(2))
            .Gap(10)
            .Padding(10, 8)
            .CornerRadius(10)
            .Background(Tokens.PanelRaised)
            .AlignItems(Align.Center);
    }

    private void SendBack(StepNode step)
    {
        _state.AddSnapshot(SnapshotKind.Step, step.Title, step.Detail);
        int index = _state.Cards.Count;
        _state.AddCard(CardSource.Step, step.Id, step.Title, "round " + step.Round.ToString(CultureInfo.InvariantCulture), 48f + (index % 4) * 190f, 40f + (index / 4) * 122f);
        _state.ScreenIndex = 0;
    }
}
