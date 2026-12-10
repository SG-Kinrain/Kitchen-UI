using Fuju;
using Fuju.Fluent;
using Fuju.Input;
using Fuju.Platform;
using Fuju.Styling;
using Fuju.Theming;
using Kitchen.Core;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// Shared lightweight Question &amp; Output cards (and their temporarily-minimized pills)
/// rendered in both <see cref="PetView"/> and <see cref="KitchenView"/>.
/// </summary>
internal static class AgentCards
{
    public static Node QuestionCard(AppState state, bool compact = false) =>
        Dynamic(() =>
        {
            _ = ThemeManager.CurrentId;
            _ = I18n.Culture;
            if (state.PendingQuestion is not { } req || req.Items.Count == 0)
                return Stack();

            AgentQuestionItem first = req.Items[0];

            return Column(
                    Row(
                            W.Dot(Tokens.Blue, 7),
                            Text(first.Header.Length > 0 ? first.Header : I18n.T("question.title"))
                                .FontSize(12)
                                .FontWeight(600)
                                .Foreground(Tokens.Ink)
                                .Grow(),
                            W.IconButton(FluentIcons.ChevronDown20Regular, I18n.T("question.minimize"), () =>
                            {
                                state.QuestionCollapsed = true;
                            }, Tokens.InkMuted).TestId("question-minimize"),
                            W.IconButton(FluentIcons.Dismiss20Regular, I18n.T("question.skip"), () =>
                            {
                                state.DismissPendingQuestion();
                            }, Tokens.InkMuted).TestId("question-skip"))
                        .Gap(6)
                        .AlignItems(Align.Center),
                    ScrollView(
                            Text(first.Question)
                                .FontSize(11.5f)
                                .Foreground(Tokens.InkMuted)
                                .Wrap(),
                            ScrollAxes.Vertical)
                        .MaxHeight(compact ? 64f : 110f),
                    Show(() => first.Options.Count > 0, () =>
                        Dynamic(() =>
                        {
                            _ = state.QuestionDraftVersion;
                            string draft = state.GetQuestionAnswer(first.Id);
                            var optionNodes = new List<Node>(first.Options.Count);
                            foreach (AgentQuestionOption opt in first.Options)
                            {
                                bool selected = string.Equals(draft, opt.Label, StringComparison.Ordinal);
                                optionNodes.Add(
                                    W.Pill(opt.Label, selected, () =>
                                    {
                                        state.SetQuestionAnswer(first.Id, opt.Label);
                                    }, Tokens.Blue)
                                    .TestId("question-option-" + opt.Label));
                            }
                            return Wrap(optionNodes.ToArray()).Gap(6);
                        })),
                    Row(
                            TextField(() => state.GetQuestionAnswer(first.Id), v => state.SetQuestionAnswer(first.Id, v))
                                .Placeholder(I18n.T("question.placeholder"))
                                .FontSize(11.5f)
                                .Background(Tokens.CanvasWell)
                                .Foreground(Tokens.Ink)
                                .Border(1, Tokens.StrokeSubtle)
                                .CornerRadius(9)
                                .Padding(10, 6)
                                .TestId("question-input")
                                .OnKeyDown(e =>
                                {
                                    if (e.Kind == KeyEventKind.Down && e.Key == Key.Enter)
                                    {
                                        e.Handled = true;
                                        state.SubmitPendingQuestion();
                                    }
                                })
                                .Grow(),
                            W.IconButton(FluentIcons.Send20Filled, I18n.T("question.submit"), () =>
                            {
                                state.SubmitPendingQuestion();
                            }, Tokens.Accent, active: true).TestId("question-submit"))
                        .Gap(6)
                        .AlignItems(Align.Center))
                .Width(compact ? 328f : 460f)
                .AlignItems(Align.Stretch)
                .Padding(12)
                .Gap(8)
                .CornerRadius(Tokens.RadiusPanel)
                .Background(Tokens.PanelRaised)
                .Border(1.2f, Tokens.Blue)
                .Elevation(FluentElevation.Flyout)
                .TestId("question-card");
        });

    public static Node QuestionCollapsedPill(AppState state) =>
        Dynamic(() =>
        {
            _ = ThemeManager.CurrentId;
            _ = I18n.Culture;
            return Row(
                    W.Dot(Tokens.Blue, 7),
                    Icon(FluentIcons.Chat20Regular).Width(13).Height(13).Foreground(Tokens.Blue),
                    Text(I18n.T("question.pending_pill"))
                        .FontSize(11.5f)
                        .FontWeight(600)
                        .Foreground(Tokens.Ink))
                .Gap(6)
                .Padding(11, 7)
                .CornerRadius(Tokens.RadiusChip)
                .Background(Tokens.PanelRaised)
                .Border(1.2f, Tokens.Blue)
                .Elevation(FluentElevation.Flyout)
                .Cursor(CursorShape.PointingHand)
                .AlignItems(Align.Center)
                .TestId("question-reopen")
                .OnPointerPressed(e =>
                {
                    e.Handled = true;
                    state.QuestionCollapsed = false;
                });
        });

    public static Node OutputCard(AppState state, bool compact = false) =>
        Dynamic(() =>
        {
            _ = ThemeManager.CurrentId;
            _ = I18n.Culture;
            bool expanded = state.OutputExpanded;
            bool streaming = state.OutputStreaming;

            Node bodyNode = ScrollView(
                    Dynamic(() => MarkdownView.Render(state.LatestOutput, Tokens.Ink, Tokens.InkMuted, 11.5f)),
                    ScrollAxes.Vertical)
                .ScrollBars(expanded)
                .MaxHeight(expanded ? (compact ? 120f : 220f) : (compact ? 56f : 84f));

            return Column(
                    Row(
                            W.Dot(streaming ? Tokens.Green : Tokens.Accent, 7),
                            Text(streaming ? I18n.T("output.streaming") : I18n.T("output.title"))
                                .FontSize(12)
                                .FontWeight(600)
                                .Foreground(Tokens.Ink)
                                .Grow(),
                            W.IconButton(
                                expanded ? FluentIcons.ArrowMinimize20Regular : FluentIcons.ArrowMaximize20Regular,
                                I18n.T(expanded ? "output.collapse_text" : "output.expand"),
                                () => state.OutputExpanded = !state.OutputExpanded,
                                Tokens.InkMuted).TestId("output-expand"),
                            W.IconButton(FluentIcons.ChevronDown20Regular, I18n.T("output.minimize"), () =>
                            {
                                state.OutputCollapsed = true;
                            }, Tokens.InkMuted).TestId("output-minimize"),
                            W.IconButton(FluentIcons.Dismiss20Regular, I18n.T("output.close"), () =>
                            {
                                state.CloseOutputCard();
                            }, Tokens.InkMuted).TestId("output-close"))
                        .Gap(4)
                        .AlignItems(Align.Center),
                    bodyNode,
                    Show(() => state.OutputReplyOpen, () =>
                        Row(
                                TextField(() => state.OutputReplyDraft, v => state.OutputReplyDraft = v)
                                    .Placeholder(I18n.T("output.reply_placeholder"))
                                    .FontSize(11.5f)
                                    .Background(Tokens.CanvasWell)
                                    .Foreground(Tokens.Ink)
                                    .Border(1, Tokens.StrokeSubtle)
                                    .CornerRadius(9)
                                    .Padding(10, 6)
                                    .TestId("output-reply-input")
                                    .OnKeyDown(e =>
                                    {
                                        if (e.Kind == KeyEventKind.Down && e.Key == Key.Enter)
                                        {
                                            e.Handled = true;
                                            state.SubmitOutputReply();
                                        }
                                        else if (e.Kind == KeyEventKind.Down && e.Key == Key.Escape)
                                        {
                                            e.Handled = true;
                                            state.OutputReplyOpen = false;
                                        }
                                    })
                                    .Grow(),
                                W.IconButton(FluentIcons.Send20Filled, I18n.T("output.reply"), () =>
                                {
                                    state.SubmitOutputReply();
                                }, Tokens.Accent, active: true).TestId("output-reply-submit"))
                            .Gap(6)
                            .AlignItems(Align.Center)),
                    Row(
                            W.IconChip(FluentIcons.Chat20Regular, I18n.T("output.reply"), state.OutputReplyOpen, () =>
                            {
                                state.OutputReplyOpen = !state.OutputReplyOpen;
                            }, Tokens.Blue).TestId("output-reply-toggle"),
                            W.IconChip(FluentIcons.ClipboardPaste20Regular, I18n.T("output.save_snapshot"), false, () =>
                            {
                                state.SaveOutputAsSnapshot();
                            }, Tokens.Accent).TestId("output-save-snapshot"))
                        .Gap(6)
                        .AlignItems(Align.Center))
                .Width(compact ? 328f : 480f)
                .AlignItems(Align.Stretch)
                .Padding(12)
                .Gap(8)
                .CornerRadius(Tokens.RadiusPanel)
                .Background(Tokens.PanelRaised)
                .Border(1.2f, streaming ? Tokens.Green : Tokens.Stroke)
                .Elevation(FluentElevation.Flyout)
                .TestId("output-card");
        });

    public static Node OutputCollapsedPill(AppState state) =>
        Dynamic(() =>
        {
            _ = ThemeManager.CurrentId;
            _ = I18n.Culture;
            return Row(
                    W.Dot(state.OutputStreaming ? Tokens.Green : Tokens.Accent, 7),
                    Icon(FluentIcons.Sparkle20Filled).Width(13).Height(13).Foreground(Tokens.Accent),
                    Text(I18n.T("output.pending_pill"))
                        .FontSize(11.5f)
                        .FontWeight(600)
                        .Foreground(Tokens.Ink))
                .Gap(6)
                .Padding(11, 7)
                .CornerRadius(Tokens.RadiusChip)
                .Background(Tokens.PanelRaised)
                .Border(1.2f, Tokens.Stroke)
                .Elevation(FluentElevation.Flyout)
                .Cursor(CursorShape.PointingHand)
                .AlignItems(Align.Center)
                .TestId("output-reopen")
                .OnPointerPressed(e =>
                {
                    e.Handled = true;
                    state.OutputCollapsed = false;
                });
        });
}
