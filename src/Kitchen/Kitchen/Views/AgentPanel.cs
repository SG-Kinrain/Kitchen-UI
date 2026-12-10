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
/// Modular floating Win11 Agent control center:
/// 1. Execution backend adapter (<c>Codex</c> / <c>OpenCode</c> / <c>tcode</c> / <c>Mock</c>)
/// 2. Execution safety &amp; approval mode (<c>Ask Approval</c> / <c>Auto Review</c> / <c>Full Access</c>)
/// 3. Backend-specific Model &amp; per-model Reasoning Effort selector
/// 4. Project working directory &amp; candidate switcher
/// 5. Project sessions (New / Attach / Fork)
/// </summary>
public sealed partial class AgentPanel : Component
{
    private readonly AppState _state;
    private readonly Animated<float> _alpha = Animated.Create(0f);
    private readonly Animated<float> _slideY = Animated.Create(-10f);
    private string _lastSyncedProjectDir = string.Empty;
    [State] private partial string ProjectDraft { get; set; } = string.Empty;

    public AgentPanel(AppState state)
    {
        _state = state;
        _lastSyncedProjectDir = state.ProjectDirectory;
        ProjectDraft = state.ProjectDirectory;
    }

    protected override Node Build()
    {
        _ = EnterAsync();
        if (Reactive.Untracked(() => _state.AvailableModels.Count == 0 && !_state.ModelsLoading))
            _ = _state.RefreshModelsAsync();

        Action<string> onProjectSynced = dir => { if (!string.Equals(ProjectDraft.Trim(), dir, StringComparison.Ordinal)) ProjectDraft = dir; };
        _state.ProjectDirectoryChanged += onProjectSynced;
        Unmounted.Register(() => _state.ProjectDirectoryChanged -= onProjectSynced);

        return Column(
                Dynamic(() =>
                {
                    _ = ThemeManager.CurrentId;
                    _ = I18n.Culture;
                    _ = _state.ActiveBackend;
                    _ = _state.SessionVersion;
                    _ = _state.ExecutionMode;
                    _ = _state.ModelsVersion;

                    return Column(
                            HeaderRow(),
                            CurrentBindingBanner())
                        .Gap(8)
                        .AlignItems(Align.Stretch);
                }),
                W.Hairline(468),
                ScrollView(
                        Column(
                                Dynamic(() =>
                                {
                                    _ = ThemeManager.CurrentId;
                                    _ = I18n.Culture;
                                    _ = _state.ActiveBackend;
                                    return Column(
                                            BackendSection(),
                                            Show(() => _state.ActiveBackend == AgentBackendKind.Tcode, TcodeEndpointSection))
                                        .Gap(10)
                                        .AlignItems(Align.Stretch);
                                }),
                                Dynamic(() =>
                                {
                                    _ = ThemeManager.CurrentId;
                                    _ = I18n.Culture;
                                    _ = _state.ActiveBackend;
                                    _ = _state.ExecutionMode;
                                    return ExecutionModeSection();
                                }),
                                W.Hairline(456),
                                Dynamic(ModelAndEffortSection),
                                W.Hairline(456),
                                ProjectSection(),
                                W.Hairline(456),
                                Dynamic(SessionsSection))
                            .Gap(10)
                            .Padding(new Insets(0, 2, 4, 2))
                            .AlignItems(Align.Stretch),
                        ScrollAxes.Vertical)
                    .ScrollBars(true)
                    .Grow())
            .Width(504)
            .MaxHeight(640)
            .Padding(16, 14)
            .Gap(10)
            .CornerRadius(Tokens.RadiusPanel)
            .Background(Tokens.PanelRaised)
            .Border(1.2f, Tokens.Stroke)
            .Elevation(FluentElevation.Flyout)
            .Style(() => new Style().Translate(0f, _slideY.Value).Opacity(_alpha.Value))
            .TestId("agent-panel")
            .OnPointerPressed(e => e.Handled = true);
    }

    private async Task EnterAsync()
    {
        if (WindowHost?.Clock.ReducesMotion == true)
        {
            _alpha.SnapTo(1f);
            _slideY.SnapTo(0f);
            return;
        }

        _ = _alpha.AnimateTo(1f, MotionKit.Quick);
        await _slideY.AnimateTo(0f, MotionKit.Quick);
    }

    private Node HeaderRow()
    {
        string activeSession = _state.Engine.ActiveSessionId is { Length: > 0 } sid
            ? "#" + (sid.Length > 8 ? sid[..8] : sid)
            : I18n.T("agent.session_new_badge");

        return Row(
                Icon(FluentIcons.Bot20Regular).Width(16).Height(16).Foreground(Tokens.Accent),
                Text(I18n.T("agent.title")).FontSize(13.5f).FontWeight(600).Foreground(Tokens.Ink),
                Stack(Text(activeSession).FontSize(10.5f).FontWeight(600).Foreground(Tokens.Accent))
                    .Padding(8, 2)
                    .CornerRadius(Tokens.RadiusChip)
                    .Background(Tokens.AccentSoft),
                Spacer(),
                W.IconButton(FluentIcons.Dismiss20Regular, I18n.T("kitchen.close"), () => _state.AgentPanelOpen = false)
                    .TestId("agent-panel-close"))
            .Gap(8)
            .AlignItems(Align.Center);
    }

    private Node CurrentBindingBanner()
    {
        IAgentEngine engine = _state.Engine;
        bool bound = !string.IsNullOrEmpty(engine.ActiveSessionId);
        string text = bound
            ? I18n.T("agent.current_bound",
                engine.ActiveSessionId!.Length > 8 ? engine.ActiveSessionId[..8] : engine.ActiveSessionId,
                string.IsNullOrWhiteSpace(engine.ActiveSessionTitle) ? engine.DisplayName : engine.ActiveSessionTitle)
            : I18n.T("agent.current_new");

        string modelBadge = string.IsNullOrWhiteSpace(_state.SelectedModel)
            ? string.Empty
            : (_state.SelectedModel.Contains('/') ? _state.SelectedModel[(_state.SelectedModel.IndexOf('/') + 1)..] : _state.SelectedModel);
        if (!string.IsNullOrWhiteSpace(modelBadge) && !string.IsNullOrWhiteSpace(_state.SelectedEffort))
            modelBadge += " · " + _state.SelectedEffort;

        return Row(
                W.Dot(bound ? Tokens.Green : Tokens.Accent, 7),
                Text(text).FontSize(11).FontWeight(600).Foreground(Tokens.Ink).MaxLines(1).Grow(),
                modelBadge.Length > 0
                    ? (Node)Stack(Text(modelBadge).FontSize(10).FontWeight(600).Foreground(Tokens.Blue))
                        .Padding(7, 2)
                        .CornerRadius(Tokens.RadiusChip)
                        .Background(Tokens.BlueSoft)
                    : Stack())
            .Gap(7)
            .Padding(10, 6)
            .CornerRadius(8)
            .Background(bound ? Tokens.Green.WithAlpha(0.14f) : Tokens.AccentSoft)
            .Border(1, bound ? Tokens.Green.WithAlpha(0.42f) : Tokens.Accent.WithAlpha(0.35f))
            .AlignItems(Align.Center);
    }

    // ---- Module 1: Execution Backend ----

    private Node BackendSection() =>
        Column(
                W.Label(() => I18n.T("agent.backend_label")),
                Wrap(_state.Engines.Select(BackendChip).ToArray())
                    .Gap(6))
            .Gap(6);

    private Node BackendChip(IAgentEngine engine)
    {
        bool selected = _state.ActiveBackend == engine.Kind;
        bool ready = engine.Available;
        bool enabled = ready || engine.Kind == AgentBackendKind.Tcode;
        Color dotColor = ready ? Tokens.Green : Tokens.StrokeStrong;

        RowLayout chip = Row(
                W.Dot(dotColor, 6),
                Text(engine.DisplayName)
                    .FontSize(11.5f)
                    .FontWeight(selected ? 600 : 500)
                    .Foreground(selected ? Tokens.Ink : (enabled ? Tokens.InkMuted : Tokens.InkFaint)))
            .Gap(6)
            .Padding(10, 6)
            .CornerRadius(9)
            .Background(selected ? Tokens.AccentSoft : Tokens.Panel)
            .Border(1.2f, selected ? Tokens.Accent : Tokens.StrokeSubtle)
            .Opacity(enabled ? 1f : 0.42f)
            .Cursor(enabled ? CursorShape.PointingHand : CursorShape.Arrow)
            .AlignItems(Align.Center)
            .TestId("backend-" + engine.Kind.ToString().ToLowerInvariant());

        if (!enabled)
        {
            chip.ToolTip(I18n.T("agent.backend_not_installed", engine.DisplayName));
            return chip;
        }

        return chip
            .Hover(s => s
                .Background(selected ? Tokens.AccentSoft : Tokens.PanelHover)
                .BorderColor(selected ? Tokens.Accent : Tokens.StrokeStrong)
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
            .Pressed(s => s.Scale(0.97f).Transition(StyleProperties.Transform, MotionKit.Quick))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick)
            .TabStop(true)
            .OnPointerPressed(_ => _state.SelectBackend(engine.Kind));
    }

    private Node TcodeEndpointSection() =>
        Column(
                W.Label(() => I18n.T("agent.tcode_url")),
                Row(
                        TextField(() => _state.TcodeEndpoint, v => _state.TcodeEndpoint = v)
                            .FontSize(11.5f)
                            .Background(Tokens.Panel)
                            .Foreground(Tokens.Ink)
                            .Border(1, Tokens.StrokeSubtle)
                            .CornerRadius(8)
                            .Padding(10, 6)
                            .Grow(),
                        W.Pill(I18n.T("agent.tcode_probe"), true, () =>
                        {
                            _ = _state.RefreshModelsAsync(force: true);
                            _ = _state.RefreshSessionsAsync();
                        }, Tokens.Accent)
                            .TestId("tcode-probe"))
                    .Gap(6)
                    .AlignItems(Align.Center))
            .Gap(5);

    // ---- Module 2: Permission & Approval Modes ----

    private Node ExecutionModeSection()
    {
        IReadOnlyList<AgentExecutionMode> modes = _state.Engine.SupportedExecutionModes;
        return Column(
                W.Label(() => I18n.T("agent.mode_label")),
                Row(modes.Select(ModeChip).ToArray())
                    .Gap(6)
                    .AlignItems(Align.Center))
            .Gap(6);
    }

    private Node ModeChip(AgentExecutionMode mode)
    {
        bool selected = _state.ExecutionMode == mode;
        (VectorPath icon, Color accent, string label, string hint, string tid) = mode switch
        {
            AgentExecutionMode.AutoReview => (
                FluentIcons.Eye20Regular,
                Tokens.Violet,
                I18n.T("agent.mode.auto_review"),
                I18n.T("agent.mode.auto_review_hint"),
                "mode-autoreview"),
            AgentExecutionMode.FullAccess => (
                FluentIcons.Flash20Regular,
                Tokens.Fire,
                I18n.T("agent.mode.full_access"),
                I18n.T("agent.mode.full_access_hint"),
                "mode-fullaccess"),
            _ => (
                FluentIcons.ShieldCheckmark20Regular,
                Tokens.Blue,
                I18n.T("agent.mode.ask_approval"),
                I18n.T("agent.mode.ask_approval_hint"),
                "mode-askapproval"),
        };

        return Row(
                Icon(icon).Width(14).Height(14).Foreground(selected ? accent : Tokens.InkMuted),
                Text(label)
                    .FontSize(11.5f)
                    .FontWeight(selected ? 600 : 500)
                    .Foreground(selected ? Tokens.Ink : Tokens.InkMuted))
            .Gap(6)
            .Padding(10, 6)
            .CornerRadius(9)
            .Background(selected ? accent.WithAlpha(0.18f) : Tokens.Panel)
            .Border(1.2f, selected ? accent : Tokens.StrokeSubtle)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s
                .Background(selected ? accent.WithAlpha(0.24f) : Tokens.PanelHover)
                .BorderColor(selected ? accent : Tokens.StrokeStrong)
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
            .Pressed(s => s.Scale(0.97f).Transition(StyleProperties.Transform, MotionKit.Quick))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick)
            .AlignItems(Align.Center)
            .Grow()
            .Justify(Justify.Center)
            .TestId(tid)
            .TabStop(true)
            .OnPointerPressed(_ => _state.SetExecutionMode(mode))
            .ToolTip(hint);
    }

    // ---- Module 3: Model & Reasoning Effort ----

    private Node ModelAndEffortSection()
    {
        _ = ThemeManager.CurrentId;
        _ = I18n.Culture;
        _ = _state.ActiveBackend;
        _ = _state.ModelsLoading;
        _ = _state.ModelsVersion;

        AgentModelInfo? activeModel = _state.SelectedModelInfo();
        IReadOnlyList<string> efforts = activeModel?.SupportedEfforts ?? [];

        return Column(
                Row(
                        Icon(FluentIcons.BrainCircuit20Regular).Width(13).Height(13).Foreground(Tokens.Accent),
                        W.Label(() => I18n.T("agent.model_label")),
                        Show(() => _state.ModelsLoading, () =>
                            Text(I18n.T("agent.syncing")).FontSize(10.5f).Foreground(Tokens.Accent)),
                        Spacer(),
                        W.IconButton(FluentIcons.ArrowReset20Regular, I18n.T("agent.model_refresh"), () => _ = _state.RefreshModelsAsync(force: true))
                            .TestId("model-refresh"))
                    .Gap(6)
                    .AlignItems(Align.Center),
                _state.AvailableModels.Count == 0
                    ? (Node)Text(() => _state.ModelsLoading ? I18n.T("agent.loading") : I18n.T("agent.model_empty"))
                        .FontSize(11)
                        .Foreground(Tokens.InkFaint)
                        .Padding(8, 4)
                    : W.HorizontalScroll(
                        Row(_state.AvailableModels.Select(ModelChip).ToArray())
                            .Gap(6)
                            .AlignItems(Align.Center)),
                efforts.Count > 0
                    ? (Node)Row(
                            W.Label(() => I18n.T("agent.effort_label")),
                            Row(efforts.Select(EffortChip).ToArray()).Gap(5).AlignItems(Align.Center))
                        .Gap(8)
                        .AlignItems(Align.Center)
                    : Stack())
            .Gap(7);
    }

    private Node ModelChip(AgentModelInfo model)
    {
        bool selected = string.Equals(_state.SelectedModel, model.Id, StringComparison.OrdinalIgnoreCase);
        return Column(
                Text(model.DisplayName)
                    .FontSize(11)
                    .FontWeight(selected ? 600 : 500)
                    .Foreground(selected ? Tokens.Ink : Tokens.InkMuted)
                    .MaxLines(1),
                model.SupportedEfforts.Count > 0
                    ? (Node)Text(string.Join(" / ", model.SupportedEfforts))
                        .FontSize(9.5f)
                        .Foreground(selected ? Tokens.Accent : Tokens.InkFaint)
                        .MaxLines(1)
                    : Stack())
            .Gap(2)
            .Padding(10, 6)
            .CornerRadius(9)
            .Background(selected ? Tokens.AccentSoft : Tokens.Panel)
            .Border(1.2f, selected ? Tokens.Accent : Tokens.StrokeSubtle)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s
                .Background(selected ? Tokens.AccentSoft : Tokens.PanelHover)
                .BorderColor(selected ? Tokens.Accent : Tokens.StrokeStrong)
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
            .Pressed(s => s.Scale(0.97f).Transition(StyleProperties.Transform, MotionKit.Quick))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick)
            .TestId("model-" + model.Id)
            .TabStop(true)
            .OnPointerPressed(_ => _state.SelectModel(model.Id))
            .ToolTip(string.IsNullOrWhiteSpace(model.Description) ? model.Id : $"{model.Id}\n{model.Description}");
    }

    private Node EffortChip(string effort)
    {
        bool selected = string.Equals(_state.SelectedEffort, effort, StringComparison.OrdinalIgnoreCase);
        string key = "agent.effort." + effort.ToLowerInvariant();
        string label = I18n.T(key);
        if (label == key)
            label = effort;

        Color accent = effort.Equals("xhigh", StringComparison.OrdinalIgnoreCase) ? Tokens.Violet
            : effort.Equals("high", StringComparison.OrdinalIgnoreCase) ? Tokens.Fire
            : Tokens.Blue;

        return Stack(
                Text(label)
                    .FontSize(10.5f)
                    .FontWeight(selected ? 600 : 500)
                    .Foreground(selected ? Tokens.Ink : Tokens.InkMuted))
            .Padding(9, 4)
            .CornerRadius(Tokens.RadiusChip)
            .Background(selected ? accent.WithAlpha(0.18f) : Tokens.Panel)
            .Border(1, selected ? accent : Tokens.StrokeSubtle)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s
                .Background(selected ? accent.WithAlpha(0.24f) : Tokens.PanelHover)
                .BorderColor(selected ? accent : Tokens.StrokeStrong)
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick)
            .TestId("effort-" + effort.ToLowerInvariant())
            .TabStop(true)
            .OnPointerPressed(_ => _state.SelectEffort(effort));
    }

    // ---- Module 4: Project Directory ----

    private Node ProjectSection() =>
        Column(
                W.Label(() => I18n.T("agent.project_label")),
                Row(
                        TextField(() => ProjectDraft, v =>
                        {
                            ProjectDraft = v;
                            string trimmed = v.Trim();
                            if (trimmed.Length > 0 && Directory.Exists(trimmed))
                                _state.SetProjectDirectory(trimmed);
                        })
                            .Placeholder(I18n.T("agent.project_placeholder"))
                            .FontSize(11.5f)
                            .Background(Tokens.Panel)
                            .Foreground(Tokens.Ink)
                            .Border(1, Tokens.StrokeSubtle)
                            .CornerRadius(8)
                            .Padding(10, 6)
                            .TestId("agent-project-input")
                            .OnKeyDown(e =>
                            {
                                if (e.Kind == KeyEventKind.Down && e.Key == Key.Enter)
                                {
                                    e.Handled = true;
                                    ApplyProjectDraft();
                                }
                            })
                            .Grow(),
                        W.IconButton(FluentIcons.Checkmark20Regular, I18n.T("agent.project_apply"), ApplyProjectDraft, Tokens.Green)
                            .TestId("agent-project-apply"),
                        W.IconButton(FluentIcons.FolderOpen20Regular, I18n.T("agent.project_browse"), () => _ = BrowseProjectFolderAsync(), Tokens.Accent)
                            .TestId("agent-project-browse"))
                    .Gap(6)
                    .AlignItems(Align.Center),
                Dynamic(() =>
                {
                    _ = ThemeManager.CurrentId;
                    _ = I18n.Culture;
                    _ = _state.ProjectDirectory;
                    _ = _state.Windows.Count;
                    IReadOnlyList<string> candidates = _state.CandidateProjectDirectories();
                    if (candidates.Count <= 1)
                        return Stack();

                    return W.HorizontalScroll(
                        Row(candidates.Take(6).Select(dir =>
                        {
                            string name = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                            if (string.IsNullOrEmpty(name))
                                name = dir;
                            bool active = string.Equals(dir, _state.ProjectDirectory, StringComparison.OrdinalIgnoreCase);
                            return (Node)W.Pill(name, active, () => SelectProjectDir(dir), Tokens.Blue)
                                .ToolTip(dir);
                        }).ToArray()).Gap(5));
                }))
            .Gap(6);

    private void SelectProjectDir(string dir)
    {
        _lastSyncedProjectDir = dir;
        ProjectDraft = dir;
        _state.SetProjectDirectory(dir);
    }

    private void ApplyProjectDraft()
    {
        string trimmed = ProjectDraft.Trim();
        if (trimmed.Length == 0)
            return;
        if (!Directory.Exists(trimmed))
        {
            _state.SessionStatusNote = trimmed;
            return;
        }
        _lastSyncedProjectDir = trimmed;
        _state.SetProjectDirectory(trimmed);
    }

    private async Task BrowseProjectFolderAsync()
    {
        if (!FilePicker.CanPickFolder)
            return;

        FolderItem? start = Directory.Exists(_state.ProjectDirectory) ? FolderItem.FromPath(_state.ProjectDirectory) : null;
        FolderItem? picked = await FilePicker.PickFolder(new FolderPickerOptions
        {
            Title = I18n.T("agent.project_label"),
            StartIn = start,
            Owner = AppWindow.Of(this),
        });
        if (picked?.LocalPath is { Length: > 0 } localPath)
            SelectProjectDir(localPath);
    }

    // ---- Module 5: Sessions ----

    private Node SessionsSection()
    {
        _ = _state.SessionsLoading;
        _ = _state.SessionStatusNote;
        _ = _state.SessionVersion;

        return Column(
                Row(
                        W.Label(() => I18n.T("agent.sessions_label")),
                        Show(() => _state.SessionsLoading, () =>
                            Text(I18n.T("agent.syncing")).FontSize(10.5f).Foreground(Tokens.Accent)),
                        Spacer(),
                        W.Pill(I18n.T("agent.session_new"), _state.Engine.ActiveSessionId is null, () => _state.StartFreshSession(), Tokens.Accent)
                            .TestId("session-new"),
                        W.IconButton(FluentIcons.ArrowReset20Regular, I18n.T("agent.session_refresh"), () => _ = _state.RefreshSessionsAsync())
                            .TestId("session-refresh"))
                    .Gap(6)
                    .AlignItems(Align.Center),
                Show(() => _state.SessionStatusNote.Length > 0, () =>
                    Text(() => _state.SessionStatusNote)
                        .FontSize(11)
                        .Foreground(Tokens.Yellow)
                        .Wrap()),
                _state.Sessions.Count == 0
                    ? (Node)Stack(W.Empty(
                            _state.SessionsLoading ? I18n.T("agent.loading") : I18n.T("agent.session_empty"),
                            _state.SessionsLoading ? FluentIcons.Sparkle20Regular : FluentIcons.History20Regular))
                        .Padding(8, 12)
                    : Column(_state.Sessions.Select(SessionRow).ToArray())
                        .Gap(6)
                        .AlignItems(Align.Stretch))
            .Gap(8);
    }

    private Node SessionRow(AgentSessionSummary session)
    {
        string shortId = session.Id.Length > 8 ? session.Id[..8] : session.Id;
        string folder = Path.GetFileName(session.Cwd.TrimEnd('\\', '/'));
        if (string.IsNullOrEmpty(folder))
            folder = session.Cwd;

        Node primaryAction = session.IsActive
            ? Stack(Text(I18n.T("agent.session_using")).FontSize(10.5f).FontWeight(600).Foreground(Tokens.Green))
                .Padding(9, 4)
                .CornerRadius(Tokens.RadiusChip)
                .Background(Tokens.Green.WithAlpha(0.16f))
            : session.IsLocked
                ? Stack(Text(I18n.T("agent.session_locked")).FontSize(10.5f).FontWeight(500).Foreground(Tokens.Yellow))
                    .Padding(9, 4)
                    .CornerRadius(Tokens.RadiusChip)
                    .Background(Tokens.YellowSoft)
                    .ToolTip(I18n.T("agent.session_locked_hint"))
                : W.Pill(I18n.T("agent.session_attach"), false, () => _ = _state.BindSessionAsync(session.Id, fork: false), Tokens.Blue)
                    .TestId("session-use-" + session.Id);

        return Row(
                W.Dot(session.IsActive ? Tokens.Green : (session.IsLocked ? Tokens.Yellow : Tokens.StrokeStrong), 7),
                Column(
                        Row(
                                session.IsForked
                                    ? (Node)Stack(Text(I18n.T("agent.fork_badge")).FontSize(9.5f).FontWeight(700).Foreground(Tokens.Violet))
                                        .Padding(6, 1)
                                        .CornerRadius(Tokens.RadiusChip)
                                        .Background(Tokens.VioletSoft)
                                    : Stack(),
                                Text(session.Title)
                                    .FontSize(12)
                                    .FontWeight(session.IsActive ? 600 : 500)
                                    .Foreground(Tokens.Ink)
                                    .MaxLines(1)
                                    .Grow())
                            .Gap(5)
                            .AlignItems(Align.Center),
                        Text(string.IsNullOrEmpty(folder) ? $"#{shortId}" : $"#{shortId} · {folder}")
                            .FontSize(10.5f)
                            .Foreground(Tokens.InkFaint)
                            .MaxLines(1))
                    .Gap(2)
                    .Grow(),
                primaryAction,
                W.IconChip(FluentIcons.ArrowSplit20Regular, I18n.T("agent.session_fork"), session.IsLocked, () => _ = _state.BindSessionAsync(session.Id, fork: true), Tokens.Violet)
                    .TestId("session-fork-" + session.Id))
            .Gap(8)
            .Padding(10, 7)
            .CornerRadius(9)
            .Background(session.IsActive ? Tokens.Green.WithAlpha(0.10f) : Tokens.Panel)
            .Border(1, session.IsActive ? Tokens.Green.WithAlpha(0.55f) : Tokens.StrokeSubtle)
            .AlignItems(Align.Center);
    }
}
