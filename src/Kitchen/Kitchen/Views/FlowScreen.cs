using Fuju;
using Fuju.Input;
using Fuju.Platform;
using Fuju.Styling;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// The flow screen: persistent, auto-following timeline with smart pause-on-manual-scroll &amp; resume-at-bottom,
/// 3-tier step visual hierarchy (active running > sensitive highlight > recessed completed), auto-collapsed
/// previous rounds with manual expand/collapse, and lazy step loading for smooth large-session performance.
/// </summary>
public sealed partial class FlowScreen : Component
{
    private readonly AppState _state;
    private ScrollViewNode? _flowScroll;
    private bool _autoFollowLatest = true;
    private float _lastMaxScrollY;

    public FlowScreen(AppState state) => _state = state;

    protected override Node Build()
    {
        _flowScroll = ScrollView(
                Column(
                        For(() => _state.Rounds, r => r.Index, RoundView))
                    .Gap(14)
                    .Padding(new Insets(0, 0, 8, 4))
                    .AlignItems(Align.Stretch),
                ScrollAxes.Vertical)
            .ScrollBars(true)
            .TestId("flow-scroll")
            .OnPreviewScroll(e =>
            {
                if (e.DeltaY < -0.5f && _flowScroll is { MaxScrollOffset.Y: > 4f })
                    _autoFollowLatest = false;
            })
            .Grow();

        return Column(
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
                Show(() => _state.Running && _state.Traffic == TrafficLight.Red, ApprovalBanner),
                W.Hairline(9999),
                Stack(
                        Show(() => _state.Rounds.Count == 0, () =>
                            Stack(W.Empty(I18n.T("flow.empty"), FluentIcons.History20Regular))
                                .Padding(24, 48)
                                .AlignSelf(Align.Center, Align.Center)),
                        Show(() => _state.Rounds.Count > 0, () => _flowScroll!),
                        Show(EvaluateFollowAndJumpVisibility, () =>
                            Row(
                                    Icon(FluentIcons.ArrowDown20Regular).Width(13).Height(13).Foreground(Color.White),
                                    Text(I18n.T("flow.jump_latest")).FontSize(11).FontWeight(600).Foreground(Color.White))
                                .Gap(6)
                                .Padding(12, 6)
                                .CornerRadius(Tokens.RadiusChip)
                                .Background(Tokens.Accent)
                                .Border(1, Tokens.AccentHover)
                                .Elevation(FluentElevation.Flyout)
                                .Cursor(CursorShape.PointingHand)
                                .AlignSelf(Align.End, Align.End)
                                .Padding(new Insets(12, 6))
                                .TestId("flow-jump-latest")
                                .OnPointerPressed(e =>
                                {
                                    e.Handled = true;
                                    JumpToLatest();
                                })))
                    .Grow())
            .Gap(12)
            .Padding(18)
            .CornerRadius(Tokens.RadiusPanel)
            .Background(Tokens.Panel)
            .Border(1, Tokens.StrokeSubtle)
            .AlignItems(Align.Stretch)
            .AlignSelf(Align.Stretch)
            .Grow();
    }

    internal bool IsAutoFollowActive => _autoFollowLatest;

    private void JumpToLatest()
    {
        _autoFollowLatest = true;
        if (_flowScroll is { } sv)
        {
            float target = Math.Max(0f, sv.MaxScrollOffset.Y);
            _lastMaxScrollY = target;
            sv.ScrollTo(0f, target, animate: true);
        }
    }

    private bool EvaluateFollowAndJumpVisibility()
    {
        if (_flowScroll is not { } sv)
            return false;

        float maxY = Math.Max(0f, sv.MaxScrollOffset.Y);
        float curY = sv.ScrollOffset.Y;
        _ = _state.StepsVersion;
        _ = _state.Rounds.Count;

        if (maxY > _lastMaxScrollY + 0.5f)
        {
            _lastMaxScrollY = maxY;
            if (_autoFollowLatest)
            {
                ScheduleScrollToBottom(sv, maxY);
                return false;
            }
        }
        else
        {
            _lastMaxScrollY = maxY;
            if (maxY <= 4f || curY >= maxY - 12f)
                _autoFollowLatest = true;
            else if (curY < maxY - 20f)
                _autoFollowLatest = false;
        }

        return !_autoFollowLatest && maxY > 12f;
    }

    private void ScheduleScrollToBottom(ScrollViewNode sv, float targetY)
    {
        if (AppWindow.Of(this) is { } win)
        {
            win.Post(() =>
            {
                if (!Unmounted.IsCancellationRequested && _autoFollowLatest)
                {
                    float latestMax = Math.Max(0f, sv.MaxScrollOffset.Y);
                    _lastMaxScrollY = latestMax;
                    sv.ScrollTo(0f, latestMax, animate: false);
                }
            });
            return;
        }

        // Headless UITest fallback when no platform AppWindow is attached.
        if (Math.Abs(Reactive.Untracked(() => sv.ScrollOffset.Y) - targetY) > 0.5f)
            sv.ScrollTo(0f, targetY, animate: false);
    }

    private Node ApprovalBanner() =>
        Row(
                Icon(FluentIcons.ShieldError20Filled).Width(18).Height(18).Foreground(Tokens.Red),
                Text(() => _state.ApprovalReason.Length > 0 ? _state.ApprovalReason : I18n.T("traffic.red_reason"))
                    .FontSize(12)
                    .FontWeight(600)
                    .Foreground(Tokens.Ink)
                    .Wrap()
                    .Grow(),
                W.Pill(I18n.T("pet.allow"), true, () =>
                {
                    _state.Engine.ResolveRed(allow: true);
                    _state.Notify(I18n.T("toast.allowed"));
                }, Tokens.Green).TestId("flow-approve"),
                W.Pill(I18n.T("traffic.stop_now"), false, () =>
                {
                    _state.Engine.ResolveRed(allow: false);
                    _state.Notify(I18n.T("toast.aborted"));
                }, Tokens.Red).TestId("flow-deny"))
            .Gap(10)
            .Padding(12, 9)
            .CornerRadius(10)
            .Background(Tokens.RedSoft)
            .Border(1.2f, Tokens.Red.WithAlpha(0.65f))
            .AlignItems(Align.Center);

    private Node RoundView(RoundInfo round)
    {
        return Dynamic(() =>
        {
            _ = ThemeManager.CurrentId;
            _ = I18n.Culture;
            _ = _state.Rounds.Count;
            _ = round.ExpandedOverride;

            bool isLatest = _state.Rounds.Count == 0 || round.Index == _state.Rounds[^1].Index;
            bool expanded = round.ExpandedOverride ?? isLatest;
            Color roundColor = round.Index % 2 == 0 ? Tokens.Blue : Tokens.Violet;

            var header = Row(
                    Icon(expanded ? FluentIcons.ChevronDown20Regular : FluentIcons.ChevronRight20Regular)
                        .Width(14)
                        .Height(14)
                        .Foreground(roundColor),
                    W.Dot(roundColor, 8),
                    Text(I18n.T("common.round", round.Index))
                        .FontSize(11.5f)
                        .FontWeight(600)
                        .Foreground(roundColor),
                    Text(round.Goal)
                        .FontSize(12)
                        .FontWeight(expanded ? 600 : 500)
                        .Foreground(expanded ? Tokens.Ink : Tokens.InkMuted)
                        .MaxLines(1)
                        .Grow(),
                    Dynamic(() =>
                    {
                        int total = round.Steps.Count;
                        int sensCount = round.Steps.Count(s => s.IsSensitive || s.Pacing is TrafficLight.Red or TrafficLight.Yellow);
                        return Row(
                                sensCount > 0
                                    ? (Node)Stack(Text(I18n.T("flow.round_sensitive_count", sensCount))
                                            .FontSize(10)
                                            .FontWeight(600)
                                            .Foreground(Tokens.Fire))
                                        .Padding(7, 2)
                                        .CornerRadius(Tokens.RadiusChip)
                                        .Background(Tokens.FireSoft)
                                    : Stack(),
                                Stack(Text(I18n.T("flow.round_steps", total))
                                        .FontSize(10)
                                        .FontWeight(600)
                                        .Foreground(Tokens.InkMuted))
                                    .Padding(7, 2)
                                    .CornerRadius(Tokens.RadiusChip)
                                    .Background(Tokens.CanvasWell))
                            .Gap(6)
                            .AlignItems(Align.Center);
                    }))
                .Gap(8)
                .Padding(10, 8)
                .CornerRadius(10)
                .Background(expanded ? Color.Transparent : Tokens.PanelRaised)
                .Border(1, expanded ? Color.Transparent : Tokens.StrokeSubtle)
                .Cursor(CursorShape.PointingHand)
                .Hover(s => s
                    .Background(Tokens.PanelHover)
                    .Transition(StyleProperties.Background, MotionKit.Quick))
                .AlignItems(Align.Center)
                .TestId("round-toggle-" + round.Index)
                .TabStop(true)
                .OnPointerPressed(e =>
                {
                    e.Handled = true;
                    round.ExpandedOverride = !expanded;
                })
                .ToolTip(I18n.T(expanded ? "flow.round_collapse" : "flow.round_expand"));

            if (!expanded)
                return header;

            return Column(
                    header,
                    Column(
                            Show(() => round.Steps.Count > round.VisibleStepLimit, () =>
                                Row(
                                        Icon(FluentIcons.History20Regular).Width(13).Height(13).Foreground(Tokens.Accent),
                                        Text(() => I18n.T("flow.load_earlier", Math.Max(0, round.Steps.Count - round.VisibleStepLimit)))
                                            .FontSize(11)
                                            .FontWeight(600)
                                            .Foreground(Tokens.Accent))
                                    .Gap(6)
                                    .Padding(10, 6)
                                    .CornerRadius(8)
                                    .Background(Tokens.AccentSoft)
                                    .Border(1, Tokens.Accent.WithAlpha(0.35f))
                                    .Cursor(CursorShape.PointingHand)
                                    .AlignSelf(Align.Start)
                                    .TestId("round-load-more-" + round.Index)
                                    .OnPointerPressed(e =>
                                    {
                                        e.Handled = true;
                                        round.VisibleStepLimit += 24;
                                    })),
                            For(
                                () =>
                                {
                                    int limit = Math.Max(1, round.VisibleStepLimit);
                                    int skip = Math.Max(0, round.Steps.Count - limit);
                                    return skip == 0 ? round.Steps : round.Steps.Skip(skip);
                                },
                                s => s.Id,
                                s => StepRow(s, round)))
                        .Gap(8)
                        .Padding(14, 0, 0, 0)
                        .Border(new Insets(2, 0, 0, 0), roundColor.WithAlpha(0.32f))
                        .AlignItems(Align.Stretch))
                .Gap(8)
                .AlignItems(Align.Stretch);
        });
    }

    private Node StepRow(StepNode step, RoundInfo round)
    {
        return Dynamic(() =>
        {
            _ = ThemeManager.CurrentId;
            _ = I18n.Culture;
            _ = step.Version;

            int stepNumber = Math.Max(1, Reactive.Untracked(() => round.Steps.IndexOf(step)) + 1);
            bool isRunning = step.Status == StepStatus.Running;
            bool isBlocked = step.Status == StepStatus.Blocked || step.Pacing == TrafficLight.Red;
            bool isYellow = step.Pacing == TrafficLight.Yellow;
            bool isSensitive = step.IsSensitive || isBlocked || isYellow;
            bool isDone = step.Status == StepStatus.Done;
            bool isReply = step.IsReply || string.Equals(step.Title, I18n.T("flow.assistant_reply"), StringComparison.Ordinal);
            bool hasExpandableBody = !isReply && (step.Detail.Length > 0 || step.Kind != StepKind.Generic || step.Artifacts.Count > 0);
            bool showDetails = isReply || step.IsExpanded;

            Color accent;
            VectorPath statusIcon;
            if (isBlocked)
            {
                accent = Tokens.Red;
                statusIcon = FluentIcons.ShieldError20Filled;
            }
            else if (isSensitive)
            {
                accent = isYellow && !step.IsSensitive ? Tokens.Yellow : Tokens.Fire;
                statusIcon = FluentIcons.Warning20Filled;
            }
            else if (isRunning)
            {
                accent = Tokens.Blue;
                statusIcon = FluentIcons.Sparkle20Filled;
            }
            else
            {
                accent = Tokens.Green;
                statusIcon = FluentIcons.CheckmarkCircle20Filled;
            }

            float cardOpacity = isReply || isRunning ? 1f : (isSensitive ? 0.90f : 0.78f);
            Color cardBg = isReply
                ? Tokens.PanelRaised
                : (isSensitive
                    ? accent.WithAlpha(isRunning ? 0.13f : 0.07f)
                    : (isRunning ? Tokens.PanelRaised : Tokens.Panel));
            Color cardBorder = isReply
                ? Tokens.Accent.WithAlpha(0.55f)
                : (isRunning
                    ? accent.WithAlpha(0.85f)
                    : (isSensitive ? accent.WithAlpha(0.55f) : Tokens.StrokeSubtle));
            Color titleFg = isReply || isRunning || isSensitive ? Tokens.Ink : Tokens.InkMuted;
            Color detailFg = isReply ? Tokens.Ink : (isRunning || isSensitive ? Tokens.InkMuted : Tokens.InkFaint);

            var badges = new List<Node>();
            if (isRunning)
            {
                badges.Add(Stack(Text(I18n.T("flow.step_running")).FontSize(10).FontWeight(700).Foreground(accent))
                    .Padding(7, 2)
                    .CornerRadius(Tokens.RadiusChip)
                    .Background(accent.WithAlpha(0.18f))

                    .TestId("step-running-" + step.Id));
            }
            if (isSensitive)
            {
                string sensText = string.IsNullOrWhiteSpace(step.SensitivityReason)
                    ? I18n.T("flow.step_sensitive")
                    : $"{I18n.T("flow.step_sensitive")} · {step.SensitivityReason}";
                badges.Add(Stack(Text(sensText).FontSize(10).FontWeight(700).Foreground(accent))
                    .Padding(7, 2)
                    .CornerRadius(Tokens.RadiusChip)
                    .Background(accent.WithAlpha(0.16f))
                    .Border(1, accent.WithAlpha(0.45f))

                    .TestId("step-sensitive-" + step.Id));
            }
            if (step.DiffSummary.Length > 0)
            {
                badges.Add(Stack(Text(step.DiffSummary).FontSize(10.5f).FontWeight(600).Foreground(Tokens.Green))
                    .Padding(8, 3)
                    .CornerRadius(Tokens.RadiusChip)
                    .Background(Tokens.Green.WithAlpha(0.14f))
                    .Border(1, Tokens.Green.WithAlpha(0.35f)));
            }

            Node detailNode = Stack();
            if (showDetails && step.Detail.Length > 0)
            {
                detailNode = isReply
                    ? MarkdownView.Render(step.Detail, Tokens.Ink, Tokens.InkMuted, 12.5f)
                    : (Node)Text(step.Detail).FontSize(11.5f).Foreground(detailFg).Wrap();
            }

            var actions = new List<Node>();
            if (hasExpandableBody)
            {
                actions.Add(
                    W.IconButton(
                        step.IsExpanded ? FluentIcons.ChevronDown20Regular : FluentIcons.ChevronRight20Regular,
                        I18n.T(step.IsExpanded ? "flow.step_collapse" : "flow.step_expand"),
                        () => { step.IsExpanded = !step.IsExpanded; step.Touch(); },
                        Tokens.InkMuted)
                    .TestId("step-toggle-" + step.Id));
            }
            actions.Add(W.IconButton(FluentIcons.ArrowUpRight20Regular, I18n.T("flow.send_back"), () => SendBack(step), Tokens.Blue)
                .TestId("send-" + step.Id));
            actions.Add(W.IconButton(FluentIcons.ArrowSplit20Regular, I18n.T("flow.fork"), () => _state.Engine.Fork(step), Tokens.Violet)
                .TestId("fork-" + step.Id));

            var header = Row(
                    Stack(Icon(statusIcon).Width(showDetails ? 14 : 12).Height(showDetails ? 14 : 12).Foreground(accent))
                        .Padding(showDetails ? 6 : 4)
                        .CornerRadius(7)
                        .Background(accent.WithAlpha(isRunning ? 0.22f : 0.14f)),
                    Text(stepNumber.ToString("00", System.Globalization.CultureInfo.InvariantCulture))
                        .FontSize(11)
                        .FontWeight(isRunning ? 700 : 600)
                        .Foreground(isRunning ? accent : Tokens.InkFaint),
                    (hasExpandableBody
                        ? Column(
                                Text(step.Title)
                                    .FontSize(isReply || isRunning ? 13f : 12f)
                                    .FontWeight(isReply || isRunning ? 700 : (isDone && !isSensitive ? 500 : 600))
                                    .Foreground(titleFg)
                                    .Wrap(),
                                detailNode)
                            .Gap(showDetails ? 6 : 0)
                            .Cursor(CursorShape.PointingHand)
                            .OnPointerPressed(e =>
                            {
                                e.Handled = true;
                                step.IsExpanded = !step.IsExpanded;
                                step.Touch();
                            })
                            .Grow()
                        : Column(
                                Text(step.Title)
                                    .FontSize(isReply || isRunning ? 13f : 12f)
                                    .FontWeight(isReply || isRunning ? 700 : (isDone && !isSensitive ? 500 : 600))
                                    .Foreground(titleFg)
                                    .Wrap(),
                                detailNode)
                            .Gap(showDetails ? 6 : 0)
                            .Grow()),
                    Row(badges.ToArray()).Gap(6).AlignItems(Align.Center),
                    Row(actions.ToArray()).Gap(4))
                .Gap(showDetails ? 12 : 8)
                .AlignItems(showDetails ? Align.Start : Align.Center);

            Node? visual = showDetails ? BuildAdaptiveVisual(step) : null;
            ColumnLayout card = (visual is null
                    ? Column(header)
                    : Column(header, visual).Gap(8))
                .Padding(showDetails ? 12 : 10, showDetails ? 10 : 5)
                .CornerRadius(11)
                .Background(cardBg)
                .Opacity(cardOpacity)
                .Elevation(isRunning ? FluentElevation.Card : FluentElevation.Layer)
                .Hover(s => s
                    .Background(Tokens.PanelHover)
                    .BorderColor(Tokens.StrokeStrong)
                    .Opacity(1f)
                    .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Opacity, MotionKit.Quick))
                .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Opacity, MotionKit.Quick)
                .AlignItems(Align.Stretch)
                .TestId("step-card-" + step.Id);

            if (isSensitive)
                card.Border(new Insets(3.5f, isRunning ? 1.5f : 1f, isRunning ? 1.5f : 1f, isRunning ? 1.5f : 1f), cardBorder);
            else
                card.Border(isReply || isRunning ? 1.4f : 1f, cardBorder);



            return card;
        });
    }

    internal static float ComputeStepOpacity(StepNode step)
    {
        if (step.IsReply)
            return 1f;
        bool isRunning = step.Status == StepStatus.Running;
        bool isSensitive = step.IsSensitive || step.Status == StepStatus.Blocked || step.Pacing is TrafficLight.Red or TrafficLight.Yellow;
        return isRunning ? 1f : (isSensitive ? 0.90f : 0.78f);
    }

    private static Node? BuildAdaptiveVisual(StepNode step)
    {
        if (step.Kind == StepKind.Generic && step.Artifacts.Count == 0)
            return null;

        return step.Kind switch
        {
            StepKind.FileScan => BuildFileScanVisual(step),
            StepKind.CodeDiff => BuildCodeDependencyVisual(step),
            StepKind.Design => BuildDesignKeyframeVisual(step),
            _ => null,
        };
    }

    private static Node BuildFileScanVisual(StepNode step) =>
        Column(
                Row(
                        Icon(FluentIcons.Folder20Regular).Width(13).Height(13).Foreground(Tokens.Blue),
                        Text(step.Detail).FontSize(10.5f).FontWeight(600).Foreground(Tokens.InkMuted).MaxLines(1),
                        Text(I18n.T("flow.scan_badge", step.ScannedCount, step.HitCount))
                            .FontSize(10.5f)
                            .FontWeight(600)
                            .Foreground(Tokens.Blue))
                    .Gap(6)
                    .Padding(8, 4)
                    .CornerRadius(Tokens.RadiusChip)
                    .Background(Tokens.BlueSoft)
                    .AlignSelf(Align.Start)
                    .AlignItems(Align.Center),
                step.Artifacts.Count > 0
                    ? (Node)Row(step.Artifacts.Select(a => (Node)FileArtifactChip(a)).ToArray()).Gap(8)
                    : Stack())
            .Gap(7)
            .Padding(34, 0, 0, 0);

    private static Node FileArtifactChip(StepArtifact artifact) =>
        Row(
                Canvas(c => Thumbnails.Paint(c, SnapshotKind.Image, artifact.Label, Thumbnails.TintFor(artifact.Label), artifact.Detail))
                    .Width(42)
                    .Height(28)
                    .CornerRadius(4)
                    .Clip(),
                Column(
                        Text(artifact.Label).FontSize(10.5f).FontWeight(600).Foreground(Tokens.Ink).MaxLines(1).MaxWidth(112),
                        Text(artifact.Detail).FontSize(9.5f).Foreground(Tokens.InkFaint).MaxLines(1).MaxWidth(112))
                    .Gap(1))
            .Gap(7)
            .Padding(6, 5)
            .CornerRadius(8)
            .Background(Tokens.Panel)
            .Border(1, artifact.Highlighted ? Tokens.Blue.WithAlpha(0.55f) : Tokens.StrokeSubtle)
            .AlignItems(Align.Center);

    private static Node BuildCodeDependencyVisual(StepNode step)
    {
        var nodes = new List<Node>
        {
            Text(I18n.T("flow.deps_label")).FontSize(10).Foreground(Tokens.InkFaint),
        };
        for (int i = 0; i < step.Artifacts.Count; i++)
        {
            StepArtifact a = step.Artifacts[i];
            if (i > 0)
                nodes.Add(Icon(FluentIcons.ChevronRight20Regular).Width(12).Height(12).Foreground(Tokens.Blue));

            nodes.Add(Row(
                    W.Dot(a.Highlighted ? Tokens.Blue : Tokens.StrokeStrong, 6),
                    Text(a.Label).FontSize(10.5f).FontWeight(a.Highlighted ? 600 : 500)
                        .Foreground(a.Highlighted ? Tokens.Ink : Tokens.InkMuted))
                .Gap(5)
                .Padding(8, 3)
                .CornerRadius(7)
                .Background(a.Highlighted ? Tokens.BlueSoft : Tokens.Panel)
                .Border(1, a.Highlighted ? Tokens.Blue : Tokens.StrokeSubtle)
                .AlignItems(Align.Center));
        }

        return Row(nodes.ToArray()).Gap(6).Padding(34, 0, 0, 0).AlignItems(Align.Center);
    }

    private static Node BuildDesignKeyframeVisual(StepNode step) =>
        Row(
                new Node[] { Text(I18n.T("flow.design_label")).FontSize(10).Foreground(Tokens.InkFaint) }
                    .Concat(step.Artifacts.Select(a => (Node)Column(
                            Text(a.Label).FontSize(10.5f).FontWeight(a.Highlighted ? 600 : 500)
                                .Foreground(a.Highlighted ? Tokens.Accent : Tokens.Ink),
                            Text(a.Detail).FontSize(9.5f).Foreground(Tokens.InkFaint))
                        .Gap(1)
                        .Padding(9, 4)
                        .CornerRadius(8)
                        .Background(a.Highlighted ? Tokens.AccentSoft : Tokens.Panel)
                        .Border(1, a.Highlighted ? Tokens.Accent : Tokens.StrokeSubtle)))
                    .ToArray())
            .Gap(7)
            .Padding(34, 0, 0, 0)
            .AlignItems(Align.Center);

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
