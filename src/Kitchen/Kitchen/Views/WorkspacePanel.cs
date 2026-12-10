using Fuju;
using Fuju.Animation;
using Fuju.Fluent;
using Fuju.Imaging;
using Fuju.Input;
using Fuju.Platform;
using Fuju.Styling;
using Fuju.Theming;
using Kitchen.Core;
using Kitchen.Platform;
using static Fuju.UI;

namespace Kitchen.Views;

/// <summary>
/// Resizable, collapsible right-side workspace &amp; tools drawer:
/// - Workspace file browser + inline read-only code/text viewer (select text &amp; drag snippet as a countertop node)
/// - Git branch, uncommitted changes, and recent commits (draggable onto countertop)
/// - Embedded WebView2 multi-tab browser (graceful fallback if WebView2 Runtime is absent) + captured external
///   Chromium browser tabs (Vivaldi / Edge / Chrome / Brave / Opera)
/// - Win11 stacked launcher cards hub (Files / Git / New Terminal / Browser / More Tools)
/// </summary>
public sealed partial class WorkspacePanel : Component
{
    private readonly AppState _state;
    private readonly Action<DragPayload, DragEventArgs> _onExternalDrag;
    private readonly Action<DragPayload> _onQuickAdd;
    private readonly WebView2EnvironmentHost _wvEnv = new();
    private readonly Dictionary<string, WebView2TabController> _wvTabs = new(StringComparer.Ordinal);
    private readonly HashSet<string> _wvCreating = new(StringComparer.Ordinal);
    private bool _itemDragged;
    private bool _urlInputFocused;
    private Node? _webViewportNode;
    private TextEditorNode? _urlField;
    private TextEditorNode? _codeEditor;
    private float _wvResizeStartH;
    private float _wvResizeStartY;

    private readonly Animated<float> _browserSyncPulse = Animated.Create(1f);
    [State] private partial bool MoreToolsExpanded { get; set; }

    public WorkspacePanel(
        AppState state,
        Action<DragPayload, DragEventArgs> onExternalDrag,
        Action<DragPayload> onQuickAdd)
    {
        _state = state;
        _onExternalDrag = onExternalDrag;
        _onQuickAdd = onQuickAdd;
    }

    protected override Node Build()
    {
        _state.UiSync ??= SynchronizationContext.Current;
        _state.EnsureWorkspaceInitialized();

        Unmounted.Register(DisposeWebViews);
        _ = SyncWebViewLoopAsync();

        return Dynamic(() =>
        {
            _ = ThemeManager.CurrentId;
            _ = I18n.Culture;

            return _state.RightPanelOpen ? BuildExpandedPanel() : BuildCollapsedDock();
        });
    }

    private Node BuildCollapsedDock() =>
        Column(
                W.IconButton(FluentIcons.PanelRightExpand20Regular, I18n.T("right.expand"), () => _state.ToggleRightPanel())
                    .TestId("right-panel-toggle"),
                Stack().AlignSelf(Align.Stretch).Height(1).Background(Tokens.StrokeSubtle),
                DockTabIcon(0, FluentIcons.Folder20Regular, I18n.T("right.files.title")),
                DockTabIcon(1, FluentIcons.Branch20Regular, I18n.T("right.git.title")),
                DockTabIcon(2, FluentIcons.Globe20Regular, I18n.T("right.browser.title")),
                DockTabIcon(3, FluentIcons.Apps20Regular, I18n.T("right.tab.tools")),
                Spacer(),
                W.IconButton(FluentIcons.WindowConsole20Regular, I18n.T("right.terminal.title"), OpenTerminal, Tokens.Blue)
                    .TestId("right-open-terminal-dock"))
            .Width(Tokens.RightDockWidth)
            .Padding(6, 10)
            .Gap(8)
            .CornerRadius(Tokens.RadiusPanel)
            .Background(Tokens.Panel)
            .Border(1, Tokens.StrokeSubtle)
            .Elevation(FluentElevation.Control)
            .AlignItems(Align.Center)
            .TestId("right-workspace-dock")
            .Clip();

    private Node DockTabIcon(int tab, VectorPath icon, string tip) =>
        W.IconButton(icon, tip, () => _state.OpenRightPanelTab(tab), _state.RightPanelTab == tab ? Tokens.Accent : null)
            .TestId("right-dock-tab-" + tab);

    private Node BuildExpandedPanel() =>
        Column(
                HeaderRow(),
                TabBar(),
                Stack().AlignSelf(Align.Stretch).Height(1).Background(Tokens.StrokeSubtle),
                Dynamic(BuildActiveTabContent).Grow())
            .Width(() => _state.RightPanelWidth)
            .Padding(12, 10)
            .Gap(9)
            .CornerRadius(Tokens.RadiusPanel)
            .Background(Tokens.Panel)
            .Border(1, Tokens.StrokeSubtle)
            .Elevation(FluentElevation.Control)
            .AlignItems(Align.Stretch)
            .TestId("right-workspace-panel")
            .Clip();

    private Node HeaderRow()
    {
        string folderName = Path.GetFileName(_state.WorkspaceBrowseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(folderName))
            folderName = I18n.T("right.title");

        return Row(
                Icon(FluentIcons.CompassNorthwest20Regular).Width(15).Height(15).Foreground(Tokens.Accent),
                Text(folderName)
                    .FontSize(12.5f)
                    .FontWeight(600)
                    .Foreground(Tokens.Ink)
                    .MaxLines(1)
                    .Grow(),
                W.IconButton(FluentIcons.WindowConsole20Regular, I18n.T("right.terminal.title"), OpenTerminal, Tokens.Blue)
                    .TestId("right-open-terminal"),
                W.IconButton(FluentIcons.ArrowClockwise20Regular, I18n.T("kitchen.refresh"), RefreshActiveTab)
                    .TestId("right-refresh"),
                W.IconButton(FluentIcons.PanelRightContract20Regular, I18n.T("right.collapse"), () => _state.ToggleRightPanel())
                    .TestId("right-panel-toggle"))
            .Gap(4)
            .AlignItems(Align.Center);
    }

    private Node TabBar() =>
        Row(
                TabButton(0, FluentIcons.Folder20Regular, I18n.T("right.tab.files")),
                TabButton(1, FluentIcons.Branch20Regular, I18n.T("right.tab.git")),
                TabButton(2, FluentIcons.Globe20Regular, I18n.T("right.tab.browser")),
                TabButton(3, FluentIcons.Apps20Regular, I18n.T("right.tab.tools")))
            .Gap(3)
            .Padding(3)
            .CornerRadius(9)
            .Background(Tokens.CanvasWell)
            .Border(1, Tokens.StrokeSubtle);

    private Node TabButton(int tab, VectorPath icon, string label)
    {
        bool active = _state.RightPanelTab == tab;
        return Row(
                Icon(icon).Width(13).Height(13).Foreground(active ? Tokens.Accent : Tokens.InkMuted),
                Text(label).FontSize(11).FontWeight(active ? 600 : 500).Foreground(active ? Tokens.Ink : Tokens.InkMuted))
            .Gap(4)
            .Padding(7, 5)
            .CornerRadius(6)
            .Background(active ? Tokens.PanelRaised : Color.Transparent)
            .Border(1, active ? Tokens.Stroke : Color.Transparent)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s
                .Background(active ? Tokens.PanelHover : Tokens.PanelRaised.WithAlpha(0.55f))
                .Transition(StyleProperties.Background, MotionKit.Quick))
            .Transition(StyleProperties.Background, MotionKit.Quick)
            .AlignItems(Align.Center)
            .Justify(Justify.Center)
            .Grow()
            .TestId("right-tab-" + tab)
            .TabStop(true)
            .OnPointerPressed(_ => _state.OpenRightPanelTab(tab))
            .OnKeyDown(e =>
            {
                if (e.Kind == KeyEventKind.Down && (e.Key == Key.Enter || e.Key == Key.Space))
                {
                    e.Handled = true;
                    _state.OpenRightPanelTab(tab);
                }
            });
    }

    private Node BuildActiveTabContent()
    {
        _ = _state.WorkspaceVersion;
        _ = _state.GitLoading;
        _ = _state.Windows.Count;
        _ = _state.ViewingFilePath;

        return _state.RightPanelTab switch
        {
            1 => BuildGitTab(),
            2 => BuildBrowserTab(),
            3 => BuildToolsHubTab(),
            _ => _state.ViewingFilePath is not null ? BuildFileCodeViewer() : BuildFilesTab(),
        };
    }

    // ---- Tab 0: Workspace Files & Inline Code Viewer ----

    private Node BuildFilesTab()
    {
        IReadOnlyList<string> candidates = _state.CandidateProjectDirectories();

        return Column(
                Row(
                        TextField(() => _state.WorkspacePathDraft, v => _state.WorkspacePathDraft = v)
                            .Placeholder(I18n.T("right.files.path_placeholder"))
                            .FontSize(10.5f)
                            .Background(Tokens.CanvasWell)
                            .Foreground(Tokens.Ink)
                            .Border(1, Tokens.StrokeSubtle)
                            .CornerRadius(7)
                            .Padding(8, 4)
                            .TestId("ws-path-input")
                            .OnKeyDown(e =>
                            {
                                if (e.Kind == KeyEventKind.Down && e.Key == Key.Enter)
                                {
                                    e.Handled = true;
                                    _state.NavigateWorkspacePathDraft();
                                }
                            })
                            .Grow(),
                        W.IconButton(FluentIcons.ArrowForward20Regular, I18n.T("right.browser.go"), () => _state.NavigateWorkspacePathDraft(), Tokens.Accent)
                            .TestId("ws-path-go"))
                    .Gap(4)
                    .AlignItems(Align.Center),
                TextField(() => _state.WorkspaceFilter, v => _state.WorkspaceFilter = v)
                    .Placeholder(I18n.T("right.files.filter"))
                    .FontSize(11)
                    .Background(Tokens.PanelRaised)
                    .Foreground(Tokens.Ink)
                    .Border(1, Tokens.StrokeSubtle)
                    .CornerRadius(8)
                    .Padding(9, 5)
                    .TestId("ws-filter-input"),
                Dynamic(() =>
                {
                    bool isCurrentProject = string.Equals(
                        _state.WorkspaceBrowseDir.TrimEnd(Path.DirectorySeparatorChar),
                        _state.ProjectDirectory.TrimEnd(Path.DirectorySeparatorChar),
                        StringComparison.OrdinalIgnoreCase);

                    return Row(
                            W.IconButton(FluentIcons.FolderArrowUp20Regular, I18n.T("right.files.parent"), () => _state.BrowseWorkspaceParent())
                                .TestId("ws-parent"),
                            W.IconButton(FluentIcons.Home20Regular, I18n.T("right.files.home"), () => _state.BrowseWorkspaceRoot())
                                .TestId("ws-home"),
                            W.IconButton(FluentIcons.FolderOpen20Regular, I18n.T("agent.project_browse"), () => _ = PickWorkspaceFolderAsync())
                                .TestId("ws-pick-folder"),
                            W.IconButton(
                                    FluentIcons.Checkmark20Regular,
                                    I18n.T("right.files.set_project"),
                                    () => _state.UseWorkspaceAsProject(_state.WorkspaceBrowseDir),
                                    isCurrentProject ? Tokens.Green : Tokens.Accent)
                                .TestId("ws-set-project"),
                            W.IconButton(FluentIcons.Open20Regular, I18n.T("right.files.reveal"), () => _state.Desktop.TryRevealPath(_state.WorkspaceBrowseDir))
                                .TestId("ws-reveal"),
                            Spacer(),
                            Text(() => _state.WorkspaceEntries.Count.ToString(System.Globalization.CultureInfo.InvariantCulture))
                                .FontSize(10.5f)
                                .Foreground(Tokens.InkFaint))
                        .Gap(2)
                        .AlignItems(Align.Center);
                }),
                candidates.Count > 1
                    ? (Node)W.HorizontalScroll(
                            Row(candidates.Take(5).Select(dir => (Node)CandidateDirChip(dir)).ToArray()).Gap(5))
                        .Height(26)
                    : Stack(),
                Dynamic(() =>
                {
                    IReadOnlyList<WorkspaceEntry> entries = _state.VisibleWorkspaceEntries();
                    return entries.Count == 0
                        ? (Node)Stack(W.Empty(I18n.T("right.files.empty"), FluentIcons.Folder20Regular))
                            .Padding(12, 24)
                            .AlignSelf(Align.Center, Align.Center)
                            .Grow()
                        : ScrollView(
                                Column(entries.Select(BuildWorkspaceEntryRow).ToArray())
                                    .Gap(4)
                                    .AlignItems(Align.Stretch),
                                ScrollAxes.Vertical)
                            .ScrollBars(true)
                            .Grow();
                }).Grow())
            .Gap(7)
            .AlignItems(Align.Stretch)
            .Grow();
    }

    private Node BuildFileCodeViewer()
    {
        string path = _state.ViewingFilePath ?? string.Empty;
        string title = _state.ViewingFileTitle;
        var fullFileEntry = new WorkspaceEntry(title, path, false, 0, Path.GetExtension(path));
        DragPayload fullFilePayload = _state.CreateWorkspaceEntryPayload(fullFileEntry);

        _codeEditor = TextArea(() => _state.ViewingFileContent, _ => { })
            .FontSize(11)
            .Background(Tokens.CanvasWell)
            .Foreground(Tokens.Ink)
            .Border(1, Tokens.StrokeSubtle)
            .CornerRadius(8)
            .Padding(10, 8)
            .TestId("ws-code-editor")
            .OnPointerReleased(_ => SyncSelectedSnippet())
            .OnKeyUp(_ => SyncSelectedSnippet());
        _codeEditor.IsReadOnly = true;

        return Column(
                Row(
                        W.IconButton(FluentIcons.ChevronLeft20Regular, I18n.T("right.files.back"), () => _state.CloseWorkspaceFilePreview())
                            .TestId("ws-viewer-back"),
                        Text(title).FontSize(12).FontWeight(600).Foreground(Tokens.Ink).MaxLines(1).Grow(),
                        Row(
                                Icon(FluentIcons.Add20Regular).Width(12).Height(12).Foreground(Tokens.Accent),
                                Text(I18n.T("right.files.add_file")).FontSize(10.5f).FontWeight(600).Foreground(Tokens.Accent))
                            .Gap(4)
                            .Padding(8, 4)
                            .CornerRadius(Tokens.RadiusChip)
                            .Background(Tokens.AccentSoft)
                            .Border(1, Tokens.Accent.WithAlpha(0.45f))
                            .Cursor(CursorShape.Grab)
                            .AlignItems(Align.Center)
                            .TestId("ws-viewer-add-file")
                            .OnPointerPressed(_ => _itemDragged = false)
                            .Draggable(e => HandleItemDrag(fullFilePayload, e), threshold: 6)
                            .OnPointerReleased(_ =>
                            {
                                if (_itemDragged) { _itemDragged = false; return; }
                                _onQuickAdd(fullFilePayload);
                            }))
                    .Gap(6)
                    .AlignItems(Align.Center),
                Show(() => _state.SelectedCodeSnippet.Length > 0, () =>
                {
                    DragPayload snippetPayload = _state.CreateCodeSnippetPayload(_state.SelectedCodeSnippet, path);
                    return Row(
                            Icon(FluentIcons.Copy20Regular).Width(13).Height(13).Foreground(Color.White),
                            Text(() => I18n.T("right.files.drag_snippet", _state.SelectedCodeSnippet.Length))
                                .FontSize(11)
                                .FontWeight(600)
                                .Foreground(Color.White)
                                .Grow())
                        .Gap(6)
                        .Padding(10, 6)
                        .CornerRadius(8)
                        .Background(Tokens.Accent)
                        .Border(1, Tokens.AccentHover)
                        .Cursor(CursorShape.Grab)
                        .AlignItems(Align.Center)
                        .TestId("ws-viewer-drag-snippet")
                        .OnPointerPressed(_ => _itemDragged = false)
                        .Draggable(e => HandleItemDrag(snippetPayload, e), threshold: 6)
                        .OnPointerReleased(_ =>
                        {
                            if (_itemDragged) { _itemDragged = false; return; }
                            _onQuickAdd(snippetPayload);
                        });
                }),
                _state.ViewingFileIsBinary
                    ? (Node)Stack(W.Empty(I18n.T("right.files.binary"), FluentIcons.Document20Regular))
                        .Padding(14, 24)
                        .AlignSelf(Align.Center, Align.Center)
                        .Grow()
                    : _codeEditor.Grow())
            .Gap(7)
            .AlignItems(Align.Stretch)
            .TestId("ws-file-viewer")
            .Grow();
    }

    private void SyncSelectedSnippet()
    {
        if (_codeEditor is null)
            return;

        (int start, int end) = _codeEditor.Selection;
        string text = _codeEditor.Text ?? string.Empty;
        int lo = Math.Clamp(Math.Min(start, end), 0, text.Length);
        int hi = Math.Clamp(Math.Max(start, end), lo, text.Length);
        _state.SelectedCodeSnippet = hi > lo ? text[lo..hi].Trim() : string.Empty;
    }

    private Node CandidateDirChip(string dir)
    {
        string label = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(label))
            label = dir;
        bool active = string.Equals(
            dir.TrimEnd(Path.DirectorySeparatorChar),
            _state.WorkspaceBrowseDir.TrimEnd(Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);

        return Text(label)
            .FontSize(10)
            .FontWeight(active ? 600 : 500)
            .Foreground(active ? Tokens.Accent : Tokens.InkMuted)
            .Padding(8, 3)
            .CornerRadius(Tokens.RadiusChip)
            .Background(active ? Tokens.AccentSoft : Tokens.PanelRaised)
            .Border(1, active ? Tokens.Accent : Tokens.StrokeSubtle)
            .Cursor(CursorShape.PointingHand)
            .OnPointerPressed(_ => _state.BrowseWorkspaceDirectory(dir))
            .ToolTip(dir);
    }

    private Node BuildWorkspaceEntryRow(WorkspaceEntry entry)
    {
        DragPayload payload = _state.CreateWorkspaceEntryPayload(entry);
        VectorPath icon = entry.IsDirectory
            ? FluentIcons.Folder20Filled
            : (IsCodeExt(entry.Extension) ? FluentIcons.Code20Regular
                : IsImageExt(entry.Extension) ? FluentIcons.Image20Regular
                : FluentIcons.Document20Regular);
        Color iconColor = entry.IsDirectory
            ? Tokens.Yellow
            : (IsCodeExt(entry.Extension) ? Tokens.Blue : IsImageExt(entry.Extension) ? Tokens.Accent : Tokens.InkMuted);

        string meta = entry.IsDirectory ? string.Empty : FormatFileSize(entry.SizeBytes);

        return Row(
                entry.PreviewImage is { } img
                    ? (Node)Image(img).Stretch(Stretch.UniformToFill).Width(20).Height(20).CornerRadius(4).Clip()
                    : Icon(icon).Width(15).Height(15).Foreground(iconColor),
                Text(entry.Name)
                    .FontSize(11)
                    .FontWeight(entry.IsDirectory ? 600 : 500)
                    .Foreground(Tokens.Ink)
                    .MaxLines(1)
                    .Grow(),
                meta.Length > 0
                    ? (Node)Text(meta).FontSize(9.5f).Foreground(Tokens.InkFaint)
                    : Stack(),
                Row(
                        Stack(Icon(FluentIcons.Add20Regular).Width(11).Height(11).Foreground(Tokens.InkMuted))
                            .Padding(3)
                            .CornerRadius(5)
                            .Hover(s => s.Background(Tokens.AccentSoft))
                            .TestId((entry.IsDirectory ? "ws-dir-add-" : "ws-file-add-") + entry.Name)
                            .OnPointerPressed(e =>
                            {
                                e.Handled = true;
                                _onQuickAdd(payload);
                            })
                            .ToolTip(I18n.T("right.files.add_file")),
                        entry.IsDirectory
                            ? (Node)Icon(FluentIcons.ChevronRight20Regular).Width(12).Height(12).Foreground(Tokens.InkFaint)
                            : Stack())
                    .Gap(2)
                    .AlignItems(Align.Center))
            .Gap(7)
            .Padding(8, 6)
            .CornerRadius(8)
            .Background(Tokens.PanelRaised)
            .Border(1, Tokens.StrokeSubtle)
            .Cursor(entry.IsDirectory ? CursorShape.PointingHand : CursorShape.Grab)
            .Hover(s => s
                .Background(Tokens.PanelHover)
                .BorderColor(Tokens.Accent.WithAlpha(0.65f))
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick)
            .AlignItems(Align.Center)
            .TestId((entry.IsDirectory ? "ws-dir-" : "ws-file-") + entry.Name)
            .OnPointerPressed(_ => _itemDragged = false)
            .Draggable(e => HandleItemDrag(payload, e), threshold: 6)
            .OnPointerReleased(_ =>
            {
                if (_itemDragged)
                {
                    _itemDragged = false;
                    return;
                }

                if (entry.IsDirectory)
                    _state.BrowseWorkspaceDirectory(entry.FullPath);
                else
                    _state.OpenWorkspaceFilePreview(entry);
            })
            .ToolTip(entry.FullPath);
    }

    // ---- Tab 1: Git History ----

    private Node BuildGitTab()
    {
        bool gitReady = _state.GitAvailable;
        var header = Row(
                Icon(FluentIcons.Branch20Regular).Width(14).Height(14).Foreground(() => _state.GitAvailable ? Tokens.Violet : Tokens.InkFaint),
                Text(() => _state.GitAvailable ? _state.GitBranch : I18n.T("right.git.title"))
                    .FontSize(11.5f)
                    .FontWeight(600)
                    .Foreground(Tokens.Ink)
                    .MaxLines(1)
                    .Grow(),
                W.IconButton(FluentIcons.ArrowClockwise20Regular, I18n.T("kitchen.refresh"), () => _ = _state.RefreshGitStatusAsync())
                    .TestId("git-refresh"))
            .Gap(6)
            .Padding(8, 5)
            .CornerRadius(8)
            .Background(gitReady ? Tokens.VioletSoft : Tokens.CanvasWell)
            .Border(1, gitReady ? Tokens.Violet.WithAlpha(0.45f) : Tokens.StrokeSubtle)
            .Style(() => new Style()
                .Background(_state.GitAvailable ? Tokens.VioletSoft : Tokens.CanvasWell)
                .BorderColor(_state.GitAvailable ? Tokens.Violet.WithAlpha(0.45f) : Tokens.StrokeSubtle))
            .AlignItems(Align.Center);

        if (_state.GitLoading)
        {
            return Column(
                    header,
                    Stack(W.Empty(I18n.T("right.git.loading"), FluentIcons.History20Regular))
                        .Padding(12, 24)
                        .AlignSelf(Align.Center, Align.Center)
                        .Grow())
                .Gap(8)
                .Grow();
        }

        if (!_state.GitAvailable)
        {
            return Column(
                    header,
                    Stack(W.Empty(I18n.T("right.git.empty"), FluentIcons.Branch20Regular))
                        .Padding(12, 24)
                        .AlignSelf(Align.Center, Align.Center)
                        .Grow())
                .Gap(8)
                .Grow();
        }

        var items = new List<Node>();
        if (_state.GitChanges.Count > 0)
        {
            items.Add(W.Label(() => I18n.T("right.git.changes", _state.GitChanges.Count)));
            foreach (GitChangedFile change in _state.GitChanges)
                items.Add(BuildGitChangeRow(change));
        }

        items.Add(W.Label(I18n.T("right.git.commits")));
        foreach (GitCommitItem commit in _state.GitCommits)
            items.Add(BuildGitCommitRow(commit));

        return Column(
                header,
                ScrollView(Column(items.ToArray()).Gap(5).AlignItems(Align.Stretch), ScrollAxes.Vertical)
                    .ScrollBars(true)
                    .Grow())
            .Gap(8)
            .AlignItems(Align.Stretch)
            .Grow();
    }

    private Node BuildGitChangeRow(GitChangedFile change)
    {
        DragPayload payload = _state.CreateGitChangePayload(change);
        Color badgeColor = change.Status.Contains('D') ? Tokens.Red
            : (change.Status.Contains('?') || change.Status.Contains('A')) ? Tokens.Green
            : Tokens.Yellow;

        return Row(
                Stack(Text(change.Status).FontSize(9.5f).FontWeight(700).Foreground(badgeColor))
                    .Padding(5, 1)
                    .CornerRadius(4)
                    .Background(badgeColor.WithAlpha(0.16f)),
                Text(change.RelativePath).FontSize(11).Foreground(Tokens.Ink).MaxLines(1).Grow())
            .Gap(6)
            .Padding(8, 5)
            .CornerRadius(8)
            .Background(Tokens.PanelRaised)
            .Border(1, Tokens.StrokeSubtle)
            .Cursor(CursorShape.Grab)
            .Hover(s => s
                .Background(Tokens.PanelHover)
                .BorderColor(Tokens.Accent.WithAlpha(0.65f))
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick)
            .AlignItems(Align.Center)
            .OnPointerPressed(_ => _itemDragged = false)
            .Draggable(e => HandleItemDrag(payload, e), threshold: 6)
            .OnPointerReleased(_ =>
            {
                if (_itemDragged) { _itemDragged = false; return; }
                _onQuickAdd(payload);
            })
            .ToolTip(change.FullPath);
    }

    private Node BuildGitCommitRow(GitCommitItem commit)
    {
        DragPayload payload = AppState.CreateGitCommitPayload(commit);
        return Column(
                Row(
                        Stack(Text(commit.ShortHash).FontSize(10).FontWeight(600).Foreground(Tokens.Violet))
                            .Padding(6, 1)
                            .CornerRadius(5)
                            .Background(Tokens.VioletSoft),
                        Text(commit.RelativeTime).FontSize(9.5f).Foreground(Tokens.InkFaint),
                        Spacer(),
                        Text(commit.Author).FontSize(9.5f).Foreground(Tokens.InkFaint).MaxLines(1))
                    .Gap(6)
                    .AlignItems(Align.Center),
                Text(commit.Subject)
                    .FontSize(11)
                    .FontWeight(500)
                    .Foreground(Tokens.Ink)
                    .Wrap()
                    .MaxLines(2))
            .Gap(4)
            .Padding(9, 7)
            .CornerRadius(9)
            .Background(Tokens.PanelRaised)
            .Border(1, Tokens.StrokeSubtle)
            .Cursor(CursorShape.Grab)
            .Hover(s => s
                .Background(Tokens.PanelHover)
                .BorderColor(Tokens.Violet.WithAlpha(0.65f))
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick)
            .TestId("git-commit-" + commit.ShortHash)
            .OnPointerPressed(_ => _itemDragged = false)
            .Draggable(e => HandleItemDrag(payload, e), threshold: 6)
            .OnPointerReleased(_ =>
            {
                if (_itemDragged) { _itemDragged = false; return; }
                _onQuickAdd(payload);
            })
            .ToolTip($"{commit.Hash}\n{commit.Subject}");
    }

    // ---- Tab 2: Embedded Multi-Tab WebView2 + Captured External Chromium Tabs ----

    private WebView2TabController? ActiveWebViewController() =>
        _state.ActiveEmbeddedTabId is { } id && _wvTabs.TryGetValue(id, out WebView2TabController? ctrl) ? ctrl : null;

    private void HideAllWebViews()
    {
        foreach (WebView2TabController ctrl in _wvTabs.Values)
            ctrl.SetVisible(false);
    }

    private Node BuildBrowserTab()
    {

        bool hasWebViewRuntime = WebView2EnvironmentHost.IsAvailableOnSystem();

        var tabStrip = Row(
                W.HorizontalScroll(
                        Dynamic(() =>
                        {
                            _ = _state.BrowserVersion;
                            _ = _state.ActiveEmbeddedTabId;
                            return Row(_state.EmbeddedTabs.Select(BuildEmbeddedTabPill).ToArray()).Gap(5);
                        }))
                    .Grow(),
                W.IconButton(FluentIcons.Add20Regular, I18n.T("right.browser.new_tab"), () => _state.AddEmbeddedTab("https://www.bing.com"), Tokens.Accent)
                    .TestId("browser-emb-new"))
            .Gap(4)
            .AlignItems(Align.Center);

        _urlField = TextField(() => _state.EmbeddedUrlDraft, v => _state.EmbeddedUrlDraft = v)
            .Placeholder(I18n.T("right.browser.url_placeholder"))
            .FontSize(11)
            .Background(Tokens.PanelRaised)
            .Foreground(Tokens.Ink)
            .Border(1, Tokens.StrokeSubtle)
            .CornerRadius(7)
            .Padding(8, 4)
            .TestId("browser-url-input")
            .OnFocusChanged(focused =>
            {
                _urlInputFocused = focused;

                if (focused && _state.KitchenHandle != 0)
                    _state.Desktop.TryFocusWindow(_state.KitchenHandle);
            })
            .OnPointerPressed(_ =>
            {
                if (_state.KitchenHandle != 0)
                    _state.Desktop.TryFocusWindow(_state.KitchenHandle);
                _urlField?.Focus();
            })
            .OnKeyDown(e =>
            {
                if (e.Kind == KeyEventKind.Down && e.Key == Key.Enter)
                {
                    e.Handled = true;
                    _urlInputFocused = false;
                    NavigateActiveEmbeddedTab(_state.EmbeddedUrlDraft);
                }
            });

        var navBar = Row(
                W.IconButton(FluentIcons.ArrowLeft20Regular, "Back", () => ActiveWebViewController()?.GoBack())
                    .TestId("browser-emb-back"),
                W.IconButton(FluentIcons.ArrowRight20Regular, "Forward", () => ActiveWebViewController()?.GoForward())
                    .TestId("browser-emb-fwd"),
                W.IconButton(FluentIcons.ArrowSync20Regular, I18n.T("kitchen.refresh"), () => ActiveWebViewController()?.Reload())
                    .TestId("browser-emb-reload"),
                _urlField.Grow(),
                W.IconButton(FluentIcons.ArrowForward20Regular, I18n.T("right.browser.go"), () =>
                {
                    _urlInputFocused = false;
                    NavigateActiveEmbeddedTab(_state.EmbeddedUrlDraft);
                }, Tokens.Blue)
                    .TestId("browser-url-go"),
                W.IconButton(FluentIcons.Add20Regular, I18n.T("right.browser.drag_tab"), () =>
                {
                    EmbeddedBrowserTab cur = _state.EnsureEmbeddedTabExists();
                    string draft = _state.EmbeddedUrlDraft.Trim();
                    if (draft.Length > 0 && !string.Equals(draft, cur.Url, StringComparison.OrdinalIgnoreCase))
                        _state.AddBrowserUrlToCountertop(draft);
                    else
                        _onQuickAdd(AppState.CreateEmbeddedTabPayload(cur));
                }, Tokens.Accent)
                    .TestId("browser-url-add"),
                W.IconButton(FluentIcons.Open20Regular, I18n.T("right.browser.open"), () =>
                {
                    string target = !string.IsNullOrWhiteSpace(_state.EmbeddedUrlDraft)
                        ? _state.EmbeddedUrlDraft
                        : _state.EnsureEmbeddedTabExists().Url;
                    _state.Desktop.TryOpenUrl(target);
                }, Tokens.Blue)
                    .TestId("browser-url-open"))
            .Gap(3)
            .AlignItems(Align.Center);

        Node viewport;
        Node viewportResizer = Stack();
        if (hasWebViewRuntime && _state.KitchenHandle != 0)
        {
            _webViewportNode = Stack(
                    Dynamic(() =>
                    {
                        _ = _state.BrowserVersion;
                        _ = _state.ActiveEmbeddedTabId;
                        EmbeddedBrowserTab cur = _state.EnsureEmbeddedTabExists();
                        return cur.IsLoading
                            ? (Node)Text(I18n.T("agent.loading"))
                                .FontSize(11)
                                .Foreground(Tokens.InkFaint)
                                .AlignSelf(Align.Center, Align.Center)
                            : Stack();
                    }))
                .Height(() => _state.WebViewExpanded ? 460f : _state.WebViewHeight)
                .CornerRadius(8)
                .Background(Tokens.CanvasWell)
                .Border(1, Tokens.StrokeSubtle)
                .TestId("browser-webview-host")
                .Clip();
            viewport = _webViewportNode;

            viewportResizer = Stack(
                    Stack()
                        .Width(42)
                        .Height(3)
                        .CornerRadius(2)
                        .Background(Tokens.StrokeStrong)
                        .AlignSelf(Align.Center, Align.Center))
                .Height(9)
                .AlignSelf(Align.Stretch, Align.Center)
                .CornerRadius(4)
                .Cursor(CursorShape.ResizeUpDown)
                .Hover(s => s.Background(Tokens.Accent.WithAlpha(0.18f)))
                .TestId("browser-webview-resizer")
                .Draggable(OnWebViewHeightResizeDrag, threshold: 2)
                .OnDoubleClick(() =>
                {
                    _state.WebViewExpanded = false;
                    _state.WebViewHeight = 168f;
                })
                .ToolTip(I18n.T("right.browser.resize_hint"));
        }
        else
        {
            _webViewportNode = null;
            viewport = Column(
                    W.Empty(I18n.T("right.browser.no_webview2"), FluentIcons.Globe20Regular))
                .Padding(12)
                .CornerRadius(8)
                .Background(Tokens.CanvasWell)
                .Border(1, Tokens.StrokeSubtle)
                .AlignItems(Align.Center);
        }

        return Column(
                Row(
                        Icon(FluentIcons.Globe20Regular).Width(13).Height(13).Foreground(Tokens.Blue),
                        Text(I18n.T("right.browser.embedded")).FontSize(11).FontWeight(600).Foreground(Tokens.Ink).Grow(),
                        Dynamic(() => W.IconButton(
                                _state.WebViewExpanded ? FluentIcons.ArrowMinimize20Regular : FluentIcons.ArrowMaximize20Regular,
                                I18n.T("right.browser.expand_toggle"),
                                () => _state.WebViewExpanded = !_state.WebViewExpanded,
                                _state.WebViewExpanded ? Tokens.Accent : null)
                            .TestId("browser-webview-expand")),
                        W.IconButton(FluentIcons.ArrowClockwise20Regular, I18n.T("kitchen.refresh"), () =>
                        {
                            _state.RefreshDesktopWindows(includeThumbnails: true);
                            _ = _state.RefreshCapturedBrowserTabsAsync(showLoading: true);
                        }).TestId("browser-ext-refresh"))
                    .Gap(4)
                    .AlignItems(Align.Center),
                tabStrip,
                navBar,
                viewport,
                viewportResizer,
                Row(
                        W.Label(I18n.T("right.browser.external_tabs")).Grow(),
                        Show(() => _state.BrowserTabsLoading, () =>
                            Row(
                                    W.Dot(Tokens.Blue, 6),
                                    Text(I18n.T("right.browser.syncing")).FontSize(10).FontWeight(600).Foreground(Tokens.Blue))
                                .Gap(5)
                                .Padding(7, 2)
                                .CornerRadius(999)
                                .Background(Tokens.BlueSoft)
                                .AlignItems(Align.Center)
                                .Style(() => new Style().Opacity(_browserSyncPulse.Value))
                                .TestId("browser-sync-indicator")))
                    .Gap(6)
                    .AlignItems(Align.Center),
                ScrollView(
                        Column(
                                Show(() => _state.CapturedBrowserTabs.Count == 0 && _state.BrowserTabsLoading, () =>
                                    Row(
                                            W.Dot(Tokens.Blue, 7),
                                            Text(I18n.T("right.browser.loading")).FontSize(11).Foreground(Tokens.InkMuted))
                                        .Gap(8)
                                        .Padding(12, 16)
                                        .CornerRadius(9)
                                        .Background(Tokens.CanvasWell)
                                        .Border(1, Tokens.StrokeSubtle)
                                        .Style(() => new Style().Opacity(_browserSyncPulse.Value))
                                        .AlignSelf(Align.Center, Align.Center)
                                        .TestId("browser-tabs-loading")),
                                Show(() => _state.CapturedBrowserTabs.Count == 0 && !_state.BrowserTabsLoading, () =>
                                    Stack(W.Empty(I18n.T("right.browser.empty"), FluentIcons.Globe20Regular))
                                        .Padding(10, 14)
                                        .AlignSelf(Align.Center, Align.Center)),
                                For(() => _state.CapturedBrowserTabs, t => t.Id + "|" + t.Title + "|" + t.Url, BuildExternalBrowserTabCard))
                            .Gap(6)
                            .AlignItems(Align.Stretch),
                        ScrollAxes.Vertical)
                    .ScrollBars(true)
                    .Grow())
            .Gap(7)
            .AlignItems(Align.Stretch)
            .Grow();
    }

    private void OnWebViewHeightResizeDrag(DragEventArgs e)
    {
        switch (e.Phase)
        {
            case DragPhase.Started:
                _state.PanelResizing = true;
                HideAllWebViews();
                _wvResizeStartH = _state.WebViewExpanded ? 460f : _state.WebViewHeight;
                _wvResizeStartY = e.WindowPosition.Y;
                _state.WebViewExpanded = false;
                break;
            case DragPhase.Moved:
                float dy = e.WindowPosition.Y - _wvResizeStartY;
                _state.WebViewHeight = Math.Clamp(_wvResizeStartH + dy, 100f, 600f);
                break;
            case DragPhase.Ended:
            case DragPhase.Cancelled:
                _state.PanelResizing = false;
                break;
        }
    }

    private Node BuildEmbeddedTabPill(EmbeddedBrowserTab tab)
    {
        bool active = tab.Id == _state.ActiveEmbeddedTabId;
        string title = string.IsNullOrWhiteSpace(tab.Title) ? tab.Url : tab.Title;
        if (title.Length > 20)
            title = title[..20] + "…";

        return Row(
                Icon(FluentIcons.Globe20Regular).Width(11).Height(11).Foreground(active ? Tokens.Blue : Tokens.InkFaint),
                Text(title).FontSize(10.5f).FontWeight(active ? 600 : 500).Foreground(active ? Tokens.Ink : Tokens.InkMuted).MaxLines(1),
                Stack(Icon(FluentIcons.Dismiss20Regular).Width(10).Height(10).Foreground(Tokens.InkFaint))
                    .Padding(2)
                    .CornerRadius(999)
                    .Hover(s => s.Background(Tokens.RedSoft))
                    .TestId("browser-emb-close-" + tab.Id)
                    .OnPointerPressed(e =>
                    {
                        e.Handled = true;
                        CloseEmbeddedTabAndController(tab.Id);
                    }))
            .Gap(5)
            .Padding(8, 4)
            .CornerRadius(7)
            .Background(active ? Tokens.PanelRaised : Tokens.CanvasWell)
            .Border(1, active ? Tokens.Blue : Tokens.StrokeSubtle)
            .Cursor(CursorShape.Grab)
            .AlignItems(Align.Center)
            .TestId("browser-emb-tab-" + tab.Id)
            .OnPointerPressed(_ => _itemDragged = false)
            .Draggable(e => HandleItemDrag(AppState.CreateEmbeddedTabPayload(tab), e), threshold: 6)
            .OnPointerReleased(_ =>
            {
                if (_itemDragged) { _itemDragged = false; return; }
                _state.SelectEmbeddedTab(tab.Id);
            })
            .ToolTip($"{tab.Title}\n{tab.Url}\n({I18n.T("right.browser.drag_tab")})");
    }

    private Node BuildExternalBrowserTabCard(ExternalBrowserTab tab)
    {
        DragPayload payload = AppState.CreateExternalBrowserTabPayload(tab);
        bool hasUrl = !string.IsNullOrWhiteSpace(tab.Url);

        return Row(
                Stack(
                        tab.PreviewImage is { } preview
                            ? (Node)Image(preview).Stretch(Stretch.UniformToFill).Width(56).Height(38)
                            : Canvas(c => Thumbnails.Paint(c, SnapshotKind.Link, tab.Title, Thumbnails.TintFor(tab.Id + tab.Title), tab.Url))
                                .Width(56)
                                .Height(38))
                    .Width(56)
                    .Height(38)
                    .CornerRadius(6)
                    .Border(1, Tokens.StrokeSubtle)
                    .Clip(),
                Column(
                        Text(tab.Title).FontSize(11).FontWeight(600).Foreground(Tokens.Ink).MaxLines(1),
                        Row(
                                Stack(Text(tab.BrowserApp).FontSize(9).FontWeight(600).Foreground(Tokens.Blue))
                                    .Padding(5, 1)
                                    .CornerRadius(4)
                                    .Background(Tokens.BlueSoft),
                                Text(hasUrl ? tab.Url : tab.BrowserApp)
                                    .FontSize(9.5f)
                                    .Foreground(hasUrl ? Tokens.InkMuted : Tokens.InkFaint)
                                    .MaxLines(1)
                                    .Grow())
                            .Gap(5)
                            .AlignItems(Align.Center))
                    .Gap(3)
                    .Grow())
            .Gap(8)
            .Padding(7)
            .CornerRadius(9)
            .Background(Tokens.PanelRaised)
            .Border(1, Tokens.StrokeSubtle)
            .Cursor(CursorShape.Grab)
            .Hover(s => s
                .Background(Tokens.PanelHover)
                .BorderColor(Tokens.Blue)
                .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor, MotionKit.Quick)
            .AlignItems(Align.Center)
            .TestId("browser-" + tab.Id)
            .OnPointerPressed(_ => _itemDragged = false)
            .Draggable(e => HandleItemDrag(payload, e), threshold: 6)
            .OnPointerReleased(_ =>
            {
                if (_itemDragged) { _itemDragged = false; return; }
                _onQuickAdd(payload);
            })
            .ToolTip(hasUrl ? $"{tab.BrowserApp} — {tab.Title}\n{tab.Url}" : $"{tab.BrowserApp} — {tab.Title}");
    }

    private void NavigateActiveEmbeddedTab(string url)
    {
        string trimmed = url.Trim();
        if (trimmed.Length == 0)
            return;

        EmbeddedBrowserTab active = _state.EnsureEmbeddedTabExists();
        string normalized = trimmed.Contains("://", StringComparison.Ordinal) ? trimmed : "https://" + trimmed;
        active.Url = normalized;
        active.IsLoading = true;
        _state.EmbeddedUrlDraft = normalized;
        if (_wvTabs.TryGetValue(active.Id, out WebView2TabController? ctrl))
            ctrl.Navigate(normalized);
        _state.BrowserVersion++;
    }

    private void CloseEmbeddedTabAndController(string tabId)
    {
        if (_wvTabs.Remove(tabId, out WebView2TabController? ctrl))
            ctrl.Dispose();
        _state.CloseEmbeddedTab(tabId);
    }

    private async Task CaptureTabPreviewDelayedAsync(EmbeddedBrowserTab tab)
    {
        try
        {
            await Task.Delay(320, Unmounted);
            if (Unmounted.IsCancellationRequested || _state.ActiveDrag is not null)
                return;
            if (!_wvTabs.TryGetValue(tab.Id, out WebView2TabController? ctrl) || !ctrl.IsReady || !ctrl.IsVisible)
                return;
            byte[]? png = await ctrl.CapturePreviewPngAsync();
            if (png is { Length: > 0 } && !Unmounted.IsCancellationRequested)
            {
                var img = ImageSource.FromBytes(png, "webtab-" + tab.Id + "-" + DateTimeOffset.UtcNow.Ticks);
                _state.UpdateEmbeddedTabPreview(tab, img);
            }
        }
        catch (OperationCanceledException)
        {
            // Panel unmounted.
        }
        catch (Exception ex)
        {
            KitchenLog.Warn("WebView2", $"CaptureTabPreviewDelayedAsync failed: {ex.Message}");
        }
    }

    private async Task PulseBrowserSyncAsync()
    {
        while (!Unmounted.IsCancellationRequested)
        {
            if (_state.BrowserTabsLoading && _state.RightPanelOpen && _state.RightPanelTab == 2)
            {
                await _browserSyncPulse.AnimateTo(0.38f, MotionKit.Slow);
                if (!Unmounted.IsCancellationRequested)
                    await _browserSyncPulse.AnimateTo(1f, MotionKit.Slow);
            }
            else
            {
                _browserSyncPulse.SnapTo(1f);
                await Task.Delay(140, Unmounted);
            }
        }
    }

    private async Task SyncWebViewLoopAsync()
    {
        bool visibleNow = false;
        while (!Unmounted.IsCancellationRequested)
        {
            try
            {
                bool shouldShow = _state.KitchenOpen
                    && !_state.Firing
                    && _state.RightPanelOpen
                    && _state.RightPanelTab == 2
                    && !_state.AgentPanelOpen
                    && _state.ActiveDrag is null
                    && !_state.PanelResizing
                    && !_state.SpotlightOpen
                    && _state.KitchenHandle != 0
                    && _webViewportNode is not null

                    && _state.Desktop is WindowsDesktop

                    && WebView2EnvironmentHost.IsAvailableOnSystem();

                visibleNow = shouldShow;
                if (!shouldShow)
                {
                    HideAllWebViews();
                }
                else
                {
                    EmbeddedBrowserTab active = _state.EnsureEmbeddedTabExists();
                    if (!_wvTabs.TryGetValue(active.Id, out _))
                    {
                        if (_wvCreating.Add(active.Id))
                            _ = InitWebViewTabAsync(active);
                    }

                    Rect bounds = _webViewportNode!.BoundsInWindow;
                    float scale = _state.Desktop.GetWindowScale(_state.KitchenHandle);
                    int left = (int)Math.Round(bounds.X * scale);
                    int top = (int)Math.Round(bounds.Y * scale);
                    int right = (int)Math.Round((bounds.X + bounds.Width) * scale);
                    int bottom = (int)Math.Round((bounds.Y + bounds.Height) * scale);

                    foreach ((string tabId, WebView2TabController ctrl) in _wvTabs)
                    {
                        if (tabId == active.Id && bounds.Width > 20 && bounds.Height > 20)
                        {
                            ctrl.SetBounds(left, top, right, bottom);
                            ctrl.SetVisible(true);
                        }
                        else
                        {
                            ctrl.SetVisible(false);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                KitchenLog.Warn("WebView2", $"SyncWebViewLoopAsync warning: {ex.Message}");
            }

            await Task.Delay(visibleNow ? 20 : 75, Unmounted);
        }
    }

    private async Task InitWebViewTabAsync(EmbeddedBrowserTab tab)
    {
        WebView2TabController? ctrl = await _wvEnv.CreateTabAsync(
            _state.KitchenHandle,
            tab.Url,
            changed =>
            {
                void Update()
                {
                    if (Unmounted.IsCancellationRequested)
                        return;
                    tab.Url = changed.CurrentUrl;
                    if (!string.IsNullOrWhiteSpace(changed.DocumentTitle))
                        tab.Title = changed.DocumentTitle;
                    tab.IsLoading = changed.IsLoading;
                    tab.CanGoBack = changed.CanGoBack;
                    tab.CanGoForward = changed.CanGoForward;
                    if (_state.ActiveEmbeddedTabId == tab.Id && !_urlInputFocused)
                        _state.EmbeddedUrlDraft = tab.Url;
                    if (_state.ActiveDrag is null)
                        _state.BrowserVersion++;
                    if (!changed.IsLoading)
                        _ = CaptureTabPreviewDelayedAsync(tab);
                }

                if (_state.UiSync is { } sync)
                    sync.Post(_ => Update(), null);
                else
                    Update();
            },
            newUrl =>
            {
                if (_state.UiSync is { } sync)
                    sync.Post(_ => _state.AddEmbeddedTab(newUrl), null);
            });

        _wvCreating.Remove(tab.Id);
        if (ctrl is not null)
        {
            if (Unmounted.IsCancellationRequested)
                ctrl.Dispose();
            else
                _wvTabs[tab.Id] = ctrl;
        }
    }

    private void DisposeWebViews()
    {
        foreach (WebView2TabController ctrl in _wvTabs.Values)
            ctrl.Dispose();
        _wvTabs.Clear();
        _wvCreating.Clear();
        _wvEnv.Dispose();
    }

    // ---- Tab 3: Tools Hub ----

    private Node BuildToolsHubTab() =>
        ScrollView(
                Column(
                        Stack(Icon(FluentIcons.CompassNorthwest20Regular).Width(20).Height(20).Foreground(Tokens.InkFaint)
                                .AlignSelf(Align.Center, Align.Center))
                            .Width(42)
                            .Height(42)
                            .CornerRadius(21)
                            .Background(Tokens.PanelRaised)
                            .Border(1, Tokens.StrokeSubtle)
                            .AlignSelf(Align.Center, Align.Start),
                        ToolLauncherCard(
                            "tool-card-files",
                            FluentIcons.Folder20Filled,
                            Tokens.Yellow,
                            I18n.T("right.files.title"),
                            I18n.T("right.files.desc"),
                            "Ctrl + P",
                            () => _state.OpenRightPanelTab(0)),
                        ToolLauncherCard(
                            "tool-card-git",
                            FluentIcons.Branch20Regular,
                            Tokens.Violet,
                            I18n.T("right.git.title"),
                            _state.GitAvailable ? $"{_state.GitBranch} · {I18n.T("right.git.desc")}" : I18n.T("right.git.desc"),
                            "Ctrl + G",
                            () => _state.OpenRightPanelTab(1)),
                        ToolLauncherCard(
                            "tool-card-terminal",
                            FluentIcons.WindowConsole20Regular,
                            Tokens.Blue,
                            I18n.T("right.terminal.title"),
                            I18n.T("right.terminal.desc"),
                            "Ctrl + `",
                            OpenTerminal),
                        ToolLauncherCard(
                            "tool-card-browser",
                            FluentIcons.Globe20Regular,
                            Tokens.Blue,
                            I18n.T("right.browser.title"),
                            I18n.T("right.browser.desc"),
                            "Ctrl + T",
                            () => _state.OpenRightPanelTab(2)),
                        ToolLauncherCard(
                            "tool-card-more",
                            FluentIcons.Apps20Regular,
                            Tokens.InkMuted,
                            I18n.T("right.tools.more"),
                            I18n.T("right.tools.more_desc"),
                            string.Empty,
                            () => MoreToolsExpanded = !MoreToolsExpanded),
                        Show(() => MoreToolsExpanded, () =>
                            Column(
                                    W.Pill(I18n.T("right.tools.refresh"), false, RefreshActiveTab, Tokens.Accent),
                                    W.Pill(I18n.T("right.tools.spotlight"), false, () => _state.PreviewSpotlightGuide(), Tokens.Blue),
                                    W.Pill(I18n.T("right.tools.agent"), false, () =>
                                    {
                                        _state.AgentPanelOpen = true;
                                        _ = _state.RefreshSessionsAsync();
                                    }, Tokens.Violet),
                                    W.Pill(I18n.T("right.tools.logs"), false, () =>
                                    {
                                        Directory.CreateDirectory(KitchenLog.LogDirectory);
                                        _ = _state.Desktop.TryRevealPath(File.Exists(KitchenLog.LogFilePath) ? KitchenLog.LogFilePath : KitchenLog.LogDirectory);
                                    }, Tokens.InkMuted).TestId("tool-open-logs"))
                                .Gap(6)
                                .Padding(10)
                                .CornerRadius(10)
                                .Background(Tokens.CanvasWell)
                                .Border(1, Tokens.StrokeSubtle)))
                    .Gap(8)
                    .Padding(2, 6, 2, 4)
                    .AlignItems(Align.Stretch),
                ScrollAxes.Vertical)
            .ScrollBars(true)
            .Grow();

    private Node ToolLauncherCard(
        string testId,
        VectorPath icon,
        Color iconColor,
        string title,
        string subtitle,
        string shortcut,
        Action onClick) =>
        Row(
                Icon(icon).Width(17).Height(17).Foreground(iconColor),
                Column(
                        Text(title).FontSize(12).FontWeight(600).Foreground(Tokens.Ink).MaxLines(1),
                        Text(subtitle).FontSize(10).Foreground(Tokens.InkFaint).MaxLines(1))
                    .Gap(2)
                    .Grow(),
                shortcut.Length > 0
                    ? (Node)Text(shortcut).FontSize(10).Foreground(Tokens.InkFaint)
                    : Stack())
            .Gap(10)
            .Padding(12, 10)
            .CornerRadius(12)
            .Background(Tokens.PanelRaised)
            .Border(1, Tokens.StrokeSubtle)
            .Elevation(FluentElevation.Card)
            .Cursor(CursorShape.PointingHand)
            .Hover(s => s
                .Background(Tokens.PanelHover)
                .BorderColor(Tokens.StrokeStrong)
                .Scale(1.01f)
                .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick))
            .Pressed(s => s
                .Background(Tokens.PanelPressed)
                .Scale(0.985f)
                .Transition(StyleProperties.Background | StyleProperties.Transform, MotionKit.Quick))
            .Transition(StyleProperties.Background | StyleProperties.BorderColor | StyleProperties.Transform, MotionKit.Quick)
            .AlignItems(Align.Center)
            .TestId(testId)
            .TabStop(true)
            .OnPointerPressed(e =>
            {
                e.Handled = true;
                onClick();
            })
            .OnKeyDown(e =>
            {
                if (e.Kind == KeyEventKind.Down && (e.Key == Key.Enter || e.Key == Key.Space))
                {
                    e.Handled = true;
                    onClick();
                }
            });

    private void HandleItemDrag(DragPayload payload, DragEventArgs e)
    {
        if (e.Phase == DragPhase.Started)
        {
            _itemDragged = true;
            HideAllWebViews();
        }
        else if (e.Phase == DragPhase.Moved)
        {
            _itemDragged = true;
        }
        _onExternalDrag(payload, e);
    }

    private async Task PickWorkspaceFolderAsync()
    {
        if (!FilePicker.CanPickFolder)
            return;

        FolderItem? start = Directory.Exists(_state.WorkspaceBrowseDir) ? FolderItem.FromPath(_state.WorkspaceBrowseDir) : null;
        FolderItem? picked = await FilePicker.PickFolder(new FolderPickerOptions
        {
            Title = I18n.T("right.files.title"),
            StartIn = start,
            Owner = AppWindow.Of(this),
        });
        if (picked?.LocalPath is { Length: > 0 } localPath)
            _state.UseWorkspaceAsProject(localPath);
    }

    private void OpenTerminal()
    {
        string dir = Directory.Exists(_state.WorkspaceBrowseDir) ? _state.WorkspaceBrowseDir : _state.ProjectDirectory;
        if (_state.Desktop.TryOpenTerminal(dir))
            _state.Notify(I18n.T("toast.terminal_opened"));
    }

    private void RefreshActiveTab()
    {
        _state.RefreshDesktopWindows(includeThumbnails: true);
        _state.RefreshWorkspaceFiles();
        if (_state.RightPanelTab == 1)
            _ = _state.RefreshGitStatusAsync();
        else if (_state.RightPanelTab == 2)
            _ = _state.RefreshCapturedBrowserTabsAsync(showLoading: true);
    }

    private static bool IsCodeExt(string ext) =>
        ext.Equals(".cs", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".ts", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".tsx", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".js", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".py", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".json", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".md", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".csproj", StringComparison.OrdinalIgnoreCase);

    private static bool IsImageExt(string ext) =>
        ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".webp", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".gif", StringComparison.OrdinalIgnoreCase);

    private static string FormatFileSize(long bytes)
    {
        if (bytes < 1024)
            return bytes.ToString(System.Globalization.CultureInfo.InvariantCulture) + " B";
        if (bytes < 1024 * 1024)
            return (bytes / 1024.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " KB";
        return (bytes / (1024.0 * 1024.0)).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " MB";
    }
}
