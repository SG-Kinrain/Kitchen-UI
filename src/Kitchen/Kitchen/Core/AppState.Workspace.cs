using System.Diagnostics;
using System.Text;
using Fuju;
using Fuju.Imaging;
using Kitchen.Platform;

namespace Kitchen.Core;

public sealed partial class AppState
{
    private static readonly HashSet<string> SkippedWorkspaceDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", "bin", "obj", "node_modules", ".vs", ".idea", "dist", "target",
    };

    private readonly int _workspaceUiThreadId = Environment.CurrentManagedThreadId;
    private CancellationTokenSource? _gitCts;

    /// <summary>Whether the collapsible right-side workspace/tools drawer is expanded.</summary>
    [State] public partial bool RightPanelOpen { get; set; } = true;

    /// <summary>User-adjustable width of the right-side workspace drawer.</summary>
    [State] public partial float RightPanelWidth { get; set; } = Tokens.RightPanelWidth;

    /// <summary>Path of the workspace file currently opened in the inline text/code viewer, or null.</summary>
    [State] public partial string? ViewingFilePath { get; set; }

    /// <summary>Display name of the opened workspace file.</summary>
    [State] public partial string ViewingFileTitle { get; set; } = string.Empty;

    /// <summary>Text contents loaded for the inline workspace code viewer.</summary>
    [State] public partial string ViewingFileContent { get; set; } = string.Empty;

    /// <summary>True when the opened file is binary or exceeds text preview bounds.</summary>
    [State] public partial bool ViewingFileIsBinary { get; set; }

    /// <summary>Currently highlighted text snippet inside the inline code viewer.</summary>
    [State] public partial string SelectedCodeSnippet { get; set; } = string.Empty;

    /// <summary>Active embedded WebView2 tab id.</summary>
    [State] public partial string? ActiveEmbeddedTabId { get; set; }

    /// <summary>Address bar text for the active embedded WebView2 tab.</summary>
    [State] public partial string EmbeddedUrlDraft { get; set; } = string.Empty;

    /// <summary>Bumped when embedded or external browser tabs change.</summary>
    [State] public partial int BrowserVersion { get; set; }

    /// <summary>True while lazily scanning/diffing live browser tabs via UIA.</summary>
    [State] public partial bool BrowserTabsLoading { get; set; }

    private int _browserRefreshGen;
    internal Task? PendingBrowserRefreshTask { get; private set; }

    /// <summary>Tabs captured from running/installed external Chromium browsers + live browser windows.</summary>
    public StateList<ExternalBrowserTab> CapturedBrowserTabs { get; } = [];

    /// <summary>Open tabs inside the embedded WebView2 multi-tab browser.</summary>
    public StateList<EmbeddedBrowserTab> EmbeddedTabs { get; } = [];

    /// <summary>Active tab in the right panel: 0 files, 1 git, 2 browser, 3 tools hub.</summary>
    [State] public partial int RightPanelTab { get; set; }

    /// <summary>Directory currently browsed in the right-side workspace file tab.</summary>
    [State] public partial string WorkspaceBrowseDir { get; set; } = string.Empty;

    /// <summary>Editable directory path draft in the workspace files tab.</summary>
    [State] public partial string WorkspacePathDraft { get; set; } = string.Empty;

    /// <summary>Filename filter inside the workspace file browser.</summary>
    [State] public partial string WorkspaceFilter { get; set; } = string.Empty;

    /// <summary>Bumped whenever workspace files or git metadata update.</summary>
    [State] public partial int WorkspaceVersion { get; set; }

    /// <summary>Draft URL typed in the Browser tab.</summary>
    [State] public partial string BrowserUrlDraft { get; set; } = string.Empty;

    /// <summary>Whether git status/log is currently loading.</summary>
    [State] public partial bool GitLoading { get; set; }

    /// <summary>Whether the active workspace folder sits inside a git repository.</summary>
    [State] public partial bool GitAvailable { get; set; }

    /// <summary>Current git branch name when available.</summary>
    [State] public partial string GitBranch { get; set; } = string.Empty;

    /// <summary>Resolved git repository root when available.</summary>
    [State] public partial string GitRepoRoot { get; set; } = string.Empty;

    /// <summary>Folders and files inside <see cref="WorkspaceBrowseDir"/>.</summary>
    public StateList<WorkspaceEntry> WorkspaceEntries { get; } = [];

    /// <summary>Recent commits in the active git repository.</summary>
    public StateList<GitCommitItem> GitCommits { get; } = [];

    /// <summary>Uncommitted changes in the active git repository.</summary>
    public StateList<GitChangedFile> GitChanges { get; } = [];

    /// <summary>Opens the right panel on a specific tab (0 files, 1 git, 2 browser, 3 tools).</summary>
    public void OpenRightPanelTab(int tab)
    {
        RightPanelOpen = true;
        RightPanelTab = Math.Clamp(tab, 0, 3);
        EnsureWorkspaceInitialized();
        if (RightPanelTab == 1)
            _ = RefreshGitStatusAsync();
        else if (RightPanelTab == 2)
        {
            EnsureEmbeddedTabExists();
            _ = RefreshCapturedBrowserTabsAsync(showLoading: true);
        }
    }

    /// <summary>Toggles the collapsible right panel open or closed.</summary>
    public void ToggleRightPanel()
    {
        RightPanelOpen = !RightPanelOpen;
        if (RightPanelOpen)
            EnsureWorkspaceInitialized();
    }

    /// <summary>Ensures <see cref="WorkspaceBrowseDir"/> points at an existing directory and populates entries.</summary>
    public void EnsureWorkspaceInitialized()
    {
        if (string.IsNullOrWhiteSpace(WorkspaceBrowseDir) || !Directory.Exists(WorkspaceBrowseDir))
        {
            string initial = Directory.Exists(ProjectDirectory) ? ProjectDirectory : Environment.CurrentDirectory;
            WorkspaceBrowseDir = initial;
            WorkspacePathDraft = initial;
            RefreshWorkspaceFiles();
        }
        if (string.IsNullOrEmpty(WorkspacePathDraft) && !string.IsNullOrEmpty(WorkspaceBrowseDir))
            WorkspacePathDraft = WorkspaceBrowseDir;
        else if (WorkspaceEntries.Count == 0)
        {
            RefreshWorkspaceFiles();
        }
    }

    /// <summary>Navigates the workspace file browser to <paramref name="path"/>.</summary>
    public bool BrowseWorkspaceDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            return false;

        string full = Path.GetFullPath(path);
        WorkspaceBrowseDir = full;
        WorkspacePathDraft = full;
        WorkspaceFilter = string.Empty;
        RefreshWorkspaceFiles();
        if (RightPanelTab == 1)
            _ = RefreshGitStatusAsync();
        return true;
    }

    /// <summary>Navigates the workspace file browser up to its parent directory.</summary>
    public void NavigateWorkspacePathDraft()
    {
        string target = WorkspacePathDraft.Trim();
        if (!BrowseWorkspaceDirectory(target))
            Notify(I18n.T("right.files.path_not_found"));
    }

    public bool BrowseWorkspaceParent()
    {
        if (string.IsNullOrWhiteSpace(WorkspaceBrowseDir))
            return false;

        DirectoryInfo? parent = Directory.GetParent(WorkspaceBrowseDir);
        if (parent is null || !parent.Exists)
            return false;

        return BrowseWorkspaceDirectory(parent.FullName);
    }

    /// <summary>Navigates back to the active <see cref="ProjectDirectory"/>.</summary>
    public void BrowseWorkspaceRoot()
    {
        string root = Directory.Exists(ProjectDirectory) ? ProjectDirectory : Environment.CurrentDirectory;
        _ = BrowseWorkspaceDirectory(root);
    }

    /// <summary>Binds <paramref name="path"/> as the active agent project directory and refreshes files &amp; git.</summary>
    public void UseWorkspaceAsProject(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            return;

        string full = Path.GetFullPath(path);
        SetProjectDirectory(full);
        WorkspaceBrowseDir = full;
        WorkspacePathDraft = full;
        RefreshWorkspaceFiles();
        _ = RefreshGitStatusAsync();
        Notify(I18n.T("toast.project_set", Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) is { Length: > 0 } name ? name : full));
    }

    /// <summary>Reads directories and files from <see cref="WorkspaceBrowseDir"/> (non-recursive, bounded).</summary>
    public void RefreshWorkspaceFiles()
    {
        string dir = WorkspaceBrowseDir;
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            WorkspaceEntries.Clear();
            WorkspaceVersion++;
            return;
        }

        var entries = new List<WorkspaceEntry>(64);
        const int MaxEntries = 240;
        int thumbBudget = 24;

        try
        {
            var subDirs = new DirectoryInfo(dir)
                .EnumerateDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, ReturnSpecialDirectories = false })
                .Where(d => !SkippedWorkspaceDirs.Contains(d.Name) && (d.Attributes & FileAttributes.Hidden) == 0)
                .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase);

            foreach (DirectoryInfo sub in subDirs)
            {
                entries.Add(new WorkspaceEntry(sub.Name, sub.FullName, true, 0, string.Empty));
                if (entries.Count >= MaxEntries)
                    break;
            }

            if (entries.Count < MaxEntries)
            {
                var files = new DirectoryInfo(dir)
                    .EnumerateFiles("*", new EnumerationOptions { IgnoreInaccessible = true })
                    .Where(f => (f.Attributes & FileAttributes.Hidden) == 0)
                    .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase);

                foreach (FileInfo file in files)
                {
                    ImageSource? preview = null;
                    if (thumbBudget > 0 && IsWorkspaceImageExtension(file.Extension) && file.Length > 0 && file.Length <= 4 * 1024 * 1024)
                    {
                        preview = ImageSource.File(file.FullName);
                        thumbBudget--;
                    }

                    entries.Add(new WorkspaceEntry(file.Name, file.FullName, false, file.Length, file.Extension, preview));
                    if (entries.Count >= MaxEntries)
                        break;
                }
            }
        }
        catch
        {
            // Ignore transient IO/permission errors when browsing external folders.
        }

        WorkspaceEntries.ReplaceAll(entries);
        WorkspaceVersion++;
    }

    /// <summary>Returns <see cref="WorkspaceEntries"/> filtered by <see cref="WorkspaceFilter"/>.</summary>
    public IReadOnlyList<WorkspaceEntry> VisibleWorkspaceEntries()
    {
        _ = WorkspaceVersion;
        string q = WorkspaceFilter.Trim();
        if (q.Length == 0)
            return WorkspaceEntries.ToList();

        return WorkspaceEntries
            .Where(e => e.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    /// <summary>Asynchronously inspects git branch, uncommitted changes, and recent commits for the active folder.</summary>
    public async Task RefreshGitStatusAsync()
    {
        string targetDir = Directory.Exists(WorkspaceBrowseDir)
            ? WorkspaceBrowseDir
            : (Directory.Exists(ProjectDirectory) ? ProjectDirectory : Environment.CurrentDirectory);

        _gitCts?.Cancel();
        var cts = new CancellationTokenSource();
        _gitCts = cts;
        CancellationToken token = cts.Token;

        if (UiSync is null)
        {
            RefreshGitStatusSync();
            return;
        }

        GitLoading = true;
        try
        {
            (bool available, string root, string branch, List<GitChangedFile> changes, List<GitCommitItem> commits) =
                await Task.Run(() => ProbeGitRepository(targetDir, token), token);

            if (token.IsCancellationRequested)
                return;

            RunWorkspaceOnUi(() =>
            {
                if (token.IsCancellationRequested)
                    return;
                ApplyGitProbeResult(available, root, branch, changes, commits);
            });
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer refresh.
        }
        catch
        {
            RunWorkspaceOnUi(() => ApplyGitProbeResult(false, string.Empty, string.Empty, [], []));
        }
    }

    /// <summary>Synchronous git probe used when no UI SynchronizationContext is present (e.g., headless tests).</summary>
    public void RefreshGitStatusSync()
    {
        string targetDir = Directory.Exists(WorkspaceBrowseDir)
            ? WorkspaceBrowseDir
            : (Directory.Exists(ProjectDirectory) ? ProjectDirectory : Environment.CurrentDirectory);
        (bool available, string root, string branch, List<GitChangedFile> changes, List<GitCommitItem> commits) =
            ProbeGitRepository(targetDir, CancellationToken.None);
        ApplyGitProbeResult(available, root, branch, changes, commits);
    }

    private void ApplyGitProbeResult(
        bool available,
        string root,
        string branch,
        List<GitChangedFile> changes,
        List<GitCommitItem> commits)
    {
        GitAvailable = available;
        GitRepoRoot = root;
        GitBranch = branch;
        GitChanges.ReplaceAll(changes);
        GitCommits.ReplaceAll(commits);
        GitLoading = false;
        WorkspaceVersion++;
    }

    private void RunWorkspaceOnUi(Action action)
    {
        if (UiSync is { } sync)
            sync.Post(_ => action(), null);
        else if (Environment.CurrentManagedThreadId == _workspaceUiThreadId)
            action();
    }

    private static (bool Available, string Root, string Branch, List<GitChangedFile> Changes, List<GitCommitItem> Commits)
        ProbeGitRepository(string directory, CancellationToken token)
    {
        if (!Directory.Exists(directory))
            return (false, string.Empty, string.Empty, [], []);

        string? root = RunGitCommand(directory, "rev-parse --show-toplevel", token)?.Trim();
        if (string.IsNullOrWhiteSpace(root))
            return (false, string.Empty, string.Empty, [], []);

        string branch = RunGitCommand(root, "branch --show-current", token)?.Trim() ?? string.Empty;
        if (branch.Length == 0)
            branch = RunGitCommand(root, "rev-parse --short HEAD", token)?.Trim() ?? "HEAD";

        var changes = new List<GitChangedFile>();
        string? statusOut = RunGitCommand(root, "status --porcelain=v1 -uall", token);
        if (!string.IsNullOrEmpty(statusOut))
        {
            foreach (string rawLine in statusOut.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries))
            {
                if (rawLine.Length < 4)
                    continue;
                string code = rawLine[..2].Trim();
                if (code.Length == 0)
                    code = "M";
                string rel = rawLine[3..].Trim().Trim('"');
                int arrow = rel.IndexOf(" -> ", StringComparison.Ordinal);
                if (arrow >= 0)
                    rel = rel[(arrow + 4)..];
                string full = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                changes.Add(new GitChangedFile(code, rel, full));
                if (changes.Count >= 40)
                    break;
            }
        }

        var commits = new List<GitCommitItem>();
        string? logOut = RunGitCommand(root, "log -n 20 --format=%H%x1f%h%x1f%s%x1f%an%x1f%cr%x1e", token);
        if (!string.IsNullOrEmpty(logOut))
        {
            foreach (string rec in logOut.Split('\x1e', StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = rec.Trim().Split('\x1f');
                if (parts.Length < 5 || string.IsNullOrWhiteSpace(parts[0]))
                    continue;
                commits.Add(new GitCommitItem(parts[0], parts[1], parts[2], parts[3], parts[4]));
            }
        }

        return (true, root, branch, changes, commits);
    }

    private static string? RunGitCommand(string workingDir, string args, CancellationToken token)
    {
        try
        {
            using var proc = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "git",
                    Arguments = args,
                    WorkingDirectory = workingDir,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                },
            };

            if (!proc.Start())
                return null;

            string output = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(2500) || token.IsCancellationRequested)
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return null;
            }

            return proc.ExitCode == 0 ? output : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Builds a drag/drop payload for a workspace file or directory.</summary>
    public DragPayload CreateWorkspaceEntryPayload(WorkspaceEntry entry)
    {
        SnapshotKind kind = entry.IsDirectory
            ? SnapshotKind.Folder
            : (IsWorkspaceImageExtension(entry.Extension) ? SnapshotKind.Image : SnapshotKind.File);
        string subtitle = entry.IsDirectory
            ? I18n.T("right.files.folder")
            : (entry.Extension.Length > 0 ? entry.Extension.TrimStart('.').ToUpperInvariant() : I18n.T("kind.file"));

        ImageSource? preview = entry.PreviewImage;
        if (preview is null && !entry.IsDirectory && Desktop.CaptureFileThumbnail(entry.FullPath) is { Length: > 0 } thumb)
            preview = ImageSource.FromBytes(thumb, "ws-" + entry.Name);

        return new DragPayload(
            Source: CardSource.Snapshot,
            SourceId: "file:" + entry.FullPath,
            Title: entry.Name,
            Subtitle: subtitle,
            Kind: kind,
            AspectRatio: 1.55f,
            PreviewImage: preview,
            BodyPreview: entry.FullPath);
    }

    /// <summary>Builds a drag/drop payload for a git commit record.</summary>
    public static DragPayload CreateGitCommitPayload(GitCommitItem commit) =>
        new(
            Source: CardSource.Snapshot,
            SourceId: "git:" + commit.Hash,
            Title: $"{commit.ShortHash} · {commit.Subject}",
            Subtitle: $"{commit.Author} · {commit.RelativeTime}",
            Kind: SnapshotKind.Text,
            AspectRatio: 1.6f,
            PreviewImage: null,
            BodyPreview: $"commit {commit.Hash}\nAuthor: {commit.Author} ({commit.RelativeTime})\n\n{commit.Subject}");

    /// <summary>Builds a drag/drop payload for an uncommitted git file change.</summary>
    public DragPayload CreateGitChangePayload(GitChangedFile change) =>
        new(
            Source: CardSource.Snapshot,
            SourceId: "file:" + change.FullPath,
            Title: Path.GetFileName(change.RelativePath),
            Subtitle: $"Git [{change.Status}]",
            Kind: IsWorkspaceImageExtension(Path.GetExtension(change.RelativePath)) ? SnapshotKind.Image : SnapshotKind.File,
            AspectRatio: 1.55f,
            PreviewImage: null,
            BodyPreview: change.FullPath);

    /// <summary>Opens a workspace file inside the inline text/code viewer so snippets can be selected &amp; dragged.</summary>
    public void OpenWorkspaceFilePreview(WorkspaceEntry entry)
    {
        if (entry.IsDirectory || !File.Exists(entry.FullPath))
            return;

        ViewingFilePath = entry.FullPath;
        ViewingFileTitle = entry.Name;
        SelectedCodeSnippet = string.Empty;

        try
        {
            var fi = new FileInfo(entry.FullPath);
            if (IsWorkspaceImageExtension(entry.Extension) || fi.Length > 512 * 1024)
            {
                ViewingFileIsBinary = true;
                ViewingFileContent = string.Empty;
                return;
            }

            byte[] sample = new byte[(int)Math.Min(4096, fi.Length)];
            using (var fs = new FileStream(entry.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                int read = fs.Read(sample, 0, sample.Length);
                for (int i = 0; i < read; i++)
                {
                    if (sample[i] == 0)
                    {
                        ViewingFileIsBinary = true;
                        ViewingFileContent = string.Empty;
                        return;
                    }
                }
            }

            string text = File.ReadAllText(entry.FullPath, Encoding.UTF8);
            if (text.Length > 120_000)
                text = text[..120_000] + "\n… (truncated)";
            ViewingFileIsBinary = false;
            ViewingFileContent = text.Replace("\r\n", "\n");
        }
        catch
        {
            ViewingFileIsBinary = true;
            ViewingFileContent = string.Empty;
        }
    }

    public void CloseWorkspaceFilePreview()
    {
        ViewingFilePath = null;
        ViewingFileTitle = string.Empty;
        ViewingFileContent = string.Empty;
        ViewingFileIsBinary = false;
        SelectedCodeSnippet = string.Empty;
    }

    /// <summary>Creates a truncated countertop card payload from a selected code/text snippet.</summary>
    public DragPayload CreateCodeSnippetPayload(string rawSnippet, string? sourceFilePath = null)
    {
        string normalized = rawSnippet.Replace("\r\n", "\n").Trim();
        string firstLine = normalized.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? normalized;
        if (firstLine.Length > 34)
            firstLine = firstLine[..34] + "…";
        string sourceName = !string.IsNullOrWhiteSpace(sourceFilePath) ? Path.GetFileName(sourceFilePath) : I18n.T("kind.text");
        string body = !string.IsNullOrWhiteSpace(sourceFilePath)
            ? $"// {sourceFilePath}\n{normalized}"
            : normalized;
        if (body.Length > 1200)
            body = body[..1200] + "\n…";

        return new DragPayload(
            Source: CardSource.Snapshot,
            SourceId: "snippet:" + (sourceFilePath ?? "text") + ":" + normalized.GetHashCode().ToString("X"),
            Title: firstLine.Length > 0 ? firstLine : sourceName,
            Subtitle: sourceName,
            Kind: SnapshotKind.Text,
            AspectRatio: 1.55f,
            PreviewImage: null,
            BodyPreview: body);
    }

    /// <summary>Captures live open tabs via Windows UIA TabItems with read-only SNSS fallback, updating only on real diffs.</summary>
    public void RefreshCapturedBrowserTabs()
    {
        List<ExternalBrowserTab> items = CollectCapturedBrowserTabs(OpenBrowserWindows().ToList());
        ApplyCapturedBrowserTabs(items);
    }

    /// <summary>Lazily refreshes and diffs live browser tabs off the UI thread with an optional loading indicator.</summary>
    public Task RefreshCapturedBrowserTabsAsync(bool showLoading = true)
    {
        int gen = Interlocked.Increment(ref _browserRefreshGen);
        SynchronizationContext? sync = UiSync ?? SynchronizationContext.Current;
        List<WindowItem> browserWindows = OpenBrowserWindows().ToList();

        if (sync is null || Desktop is not WindowsDesktop)

        {

            // Headless/fake desktop context (unit tests): run deterministically on the caller thread without ThreadPool races.
            if (showLoading)
                BrowserTabsLoading = true;
            List<ExternalBrowserTab> items = CollectCapturedBrowserTabs(browserWindows);
            if (gen == _browserRefreshGen)
            {
                if (ActiveDrag is null)
                    ApplyCapturedBrowserTabs(items);
                BrowserTabsLoading = false;
            }
            PendingBrowserRefreshTask = Task.CompletedTask;
            return Task.CompletedTask;
        }

        if (showLoading)
            BrowserTabsLoading = true;

        Task task = RefreshCapturedBrowserTabsCoreAsync(gen, browserWindows, sync);
        PendingBrowserRefreshTask = task;
        return task;
    }

    private async Task RefreshCapturedBrowserTabsCoreAsync(int gen, List<WindowItem> browserWindows, SynchronizationContext sync)
    {
        List<ExternalBrowserTab> items;
        try
        {
            items = await Task.Run(() => CollectCapturedBrowserTabs(browserWindows)).ConfigureAwait(false);
        }
        catch
        {
            items = [];
        }

        sync.Post(_ =>
        {
            if (gen != _browserRefreshGen)
                return;
            if (ActiveDrag is null)
                ApplyCapturedBrowserTabs(items);
            BrowserTabsLoading = false;
        }, null);
    }

    private List<ExternalBrowserTab> CollectCapturedBrowserTabs(IReadOnlyList<WindowItem> browserWindows)
    {
        var items = new List<ExternalBrowserTab>();
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var runningApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Optional read-only SNSS title->URL lookup to enrich background UIA tabs when available.
        IReadOnlyList<ChromiumTabRecord> snssAll = ChromiumSessionReader.ReadOpenTabs(null, maxTabsPerBrowser: 24);
        var snssUrlByBrowserAndTitle = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (ChromiumTabRecord rec in snssAll)
        {
            string lookupKey = rec.BrowserApp + "|" + rec.Title.Trim();
            if (!string.IsNullOrWhiteSpace(rec.Title) && !snssUrlByBrowserAndTitle.ContainsKey(lookupKey))
                snssUrlByBrowserAndTitle[lookupKey] = rec.Url;
        }

        int liveTabSeq = 0;
        bool anyLiveTabs = false;

        foreach (WindowItem w in browserWindows)
        {
            runningApps.Add(w.App);
            bool hasWindowUrl = IsMeaningfulWindowTarget(w.Target, w.App);
            string windowUrl = hasWindowUrl ? w.Target : string.Empty;

            IReadOnlyList<LiveBrowserTab> uiaTabs = w.Handle != 0
                ? Desktop.EnumerateBrowserTabs(w.Handle, w.Title, w.App, maxTabs: 24)
                : [];

            if (uiaTabs.Count > 0)
            {
                anyLiveTabs = true;
                foreach (LiveBrowserTab lt in uiaTabs)
                {
                    string tabUrl = lt.Url;
                    if (string.IsNullOrWhiteSpace(tabUrl) && lt.IsActive && windowUrl.Length > 0)
                        tabUrl = windowUrl;
                    if (string.IsNullOrWhiteSpace(tabUrl) && snssUrlByBrowserAndTitle.TryGetValue(w.App + "|" + lt.Title.Trim(), out string? matchedUrl))
                        tabUrl = matchedUrl;

                    string stableKey = "btab:" + w.App + ":" + (tabUrl.Length > 0
                        ? tabUrl
                        : (!string.IsNullOrWhiteSpace(lt.AutomationId) ? lt.AutomationId : lt.Title));
                    if (!seenKeys.Add(stableKey))
                        continue;

                    items.Add(new ExternalBrowserTab(
                        Id: "uia-" + w.Id + "-" + (++liveTabSeq),
                        BrowserApp: w.App,
                        Title: lt.Title,
                        Url: tabUrl,
                        IsLiveWindow: lt.IsActive,
                        PreviewImage: lt.IsActive ? w.PreviewImage : null,
                        StableCardKey: stableKey));
                }
            }
            else
            {
                string stableKey = "btab:" + w.App + ":" + (windowUrl.Length > 0 ? windowUrl : w.Id + ":" + w.Title);
                if (seenKeys.Add(stableKey))
                {
                    items.Add(new ExternalBrowserTab(
                        Id: "win-" + w.Id,
                        BrowserApp: w.App,
                        Title: w.Title,
                        Url: windowUrl,
                        IsLiveWindow: true,
                        PreviewImage: w.PreviewImage,
                        StableCardKey: stableKey));
                }
            }
        }

        // Only fall back to SNSS session-file tabs when UIA yielded no live browser tabs (e.g. all browsers closed).
        if (!anyLiveTabs)
        {
            IReadOnlyList<ChromiumTabRecord> fallback = runningApps.Count > 0
                ? snssAll.Where(t => runningApps.Contains(t.BrowserApp)).ToList()
                : snssAll;
            if (fallback.Count == 0 && runningApps.Count > 0)
                fallback = snssAll;

            int seq = 0;
            foreach (ChromiumTabRecord tab in fallback)
            {
                string stableKey = "btab:" + tab.BrowserApp + ":" + tab.Url;
                if (!seenKeys.Add(stableKey))
                    continue;
                items.Add(new ExternalBrowserTab(
                    Id: "snss-" + (++seq),
                    BrowserApp: tab.BrowserApp,
                    Title: tab.Title,
                    Url: tab.Url,
                    IsLiveWindow: false,
                    PreviewImage: null,
                    StableCardKey: stableKey));
            }
        }

        return items;
    }

    private void ApplyCapturedBrowserTabs(IReadOnlyList<ExternalBrowserTab> items)
    {
        if (CapturedBrowserTabs.Count == items.Count)
        {
            bool identical = true;
            for (int i = 0; i < items.Count; i++)
            {
                ExternalBrowserTab a = CapturedBrowserTabs[i];
                ExternalBrowserTab b = items[i];
                if (!string.Equals(a.BrowserApp, b.BrowserApp, StringComparison.Ordinal)
                    || !string.Equals(a.Title, b.Title, StringComparison.Ordinal)
                    || !string.Equals(a.Url, b.Url, StringComparison.Ordinal)
                    || a.IsLiveWindow != b.IsLiveWindow)
                {
                    identical = false;
                    break;
                }
            }
            if (identical)
                return;
        }

        CapturedBrowserTabs.ReplaceAll(items);
        if (ActiveDrag is null)
            BrowserVersion++;
    }

    public static DragPayload CreateExternalBrowserTabPayload(ExternalBrowserTab tab) =>
        new(
            Source: tab.IsLiveWindow ? CardSource.Window : CardSource.Snapshot,
            SourceId: string.IsNullOrWhiteSpace(tab.StableCardKey) ? tab.Id : tab.StableCardKey,
            Title: tab.Title,
            Subtitle: tab.BrowserApp,
            Kind: SnapshotKind.Link,
            AspectRatio: 1.6f,
            PreviewImage: tab.PreviewImage,
            BodyPreview: tab.Url);

    /// <summary>Updates a staged embedded browser tab's live snapshot image and propagates it to matching cards.</summary>
    public void UpdateEmbeddedTabPreview(EmbeddedBrowserTab tab, ImageSource preview)
    {
        tab.PreviewImage = preview;
        string prefix = "webtab:" + tab.Id + ":";
        bool updatedCard = false;
        foreach (CountertopCard card in Cards)
        {
            if (card.Source == CardSource.Snapshot
                && card.SourceId.StartsWith(prefix, StringComparison.Ordinal))
            {
                card.PreviewImage = preview;
                updatedCard = true;
            }
        }
        if (updatedCard)
            LayoutVersion++;
        if (ActiveDrag is null)
            BrowserVersion++;
    }

    public EmbeddedBrowserTab EnsureEmbeddedTabExists()
    {
        if (EmbeddedTabs.Count == 0)
            return AddEmbeddedTab(string.Empty);
        EmbeddedBrowserTab? active = EmbeddedTabs.FirstOrDefault(t => t.Id == ActiveEmbeddedTabId) ?? EmbeddedTabs[0];
        ActiveEmbeddedTabId = active.Id;
        return active;
    }

    public EmbeddedBrowserTab AddEmbeddedTab(string url)
    {
        string trimmed = url.Trim();
        string normalized = trimmed.Length == 0
            ? "https://www.bing.com"
            : (trimmed.Contains("://", StringComparison.Ordinal) ? trimmed : "https://" + trimmed);
        var tab = new EmbeddedBrowserTab
        {
            Id = NextId("tab"),
            Title = trimmed.Length == 0 ? I18n.T("right.browser.new_tab") : (normalized.Length > 28 ? normalized[..28] + "…" : normalized),
            Url = normalized,
            IsLoading = true,
        };
        EmbeddedTabs.Add(tab);
        ActiveEmbeddedTabId = tab.Id;
        EmbeddedUrlDraft = trimmed.Length == 0 ? string.Empty : tab.Url;
        BrowserVersion++;
        return tab;
    }

    public void SelectEmbeddedTab(string tabId)
    {
        if (EmbeddedTabs.FirstOrDefault(t => t.Id == tabId) is { } tab)
        {
            ActiveEmbeddedTabId = tab.Id;
            EmbeddedUrlDraft = tab.Url;
            BrowserVersion++;
        }
    }

    public void CloseEmbeddedTab(string tabId)
    {
        int idx = -1;
        for (int i = 0; i < EmbeddedTabs.Count; i++)
        {
            if (EmbeddedTabs[i].Id == tabId)
            {
                idx = i;
                break;
            }
        }
        if (idx < 0)
            return;

        EmbeddedTabs.RemoveAt(idx);
        if (EmbeddedTabs.Count == 0)
        {
            AddEmbeddedTab("https://www.bing.com");
            return;
        }

        if (ActiveEmbeddedTabId == tabId)
        {
            EmbeddedBrowserTab next = EmbeddedTabs[Math.Clamp(idx, 0, EmbeddedTabs.Count - 1)];
            ActiveEmbeddedTabId = next.Id;
            EmbeddedUrlDraft = next.Url;
        }
        BrowserVersion++;
    }

    public static DragPayload CreateEmbeddedTabPayload(EmbeddedBrowserTab tab) =>
        new(
            Source: CardSource.Snapshot,
            SourceId: "webtab:" + tab.Id + ":" + tab.Url,
            Title: string.IsNullOrWhiteSpace(tab.Title) ? tab.Url : tab.Title,
            Subtitle: "WebView",
            Kind: SnapshotKind.Link,
            AspectRatio: 1.55f,
            PreviewImage: tab.PreviewImage,
            BodyPreview: tab.Url);

    /// <summary>Returns open browser windows suitable for dragging onto the countertop.</summary>
    public IReadOnlyList<WindowItem> OpenBrowserWindows() =>
        Windows.Where(w => IsBrowserApp(w.App)).ToList();

    /// <summary>Builds a drag/drop payload for an open browser page window.</summary>
    public static DragPayload CreateBrowserWindowPayload(WindowItem window)
    {
        string body = IsMeaningfulWindowTarget(window.Target, window.App) ? window.Target : string.Empty;
        return new DragPayload(
            Source: CardSource.Window,
            SourceId: window.Id,
            Title: window.Title,
            Subtitle: window.App,
            Kind: SnapshotKind.Link,
            AspectRatio: window.AspectRatio,
            PreviewImage: window.PreviewImage,
            BodyPreview: body);
    }

    /// <summary>Builds a drag/drop payload for any desktop window (preserving real Explorer path or Browser URL when known).</summary>
    public static DragPayload CreateWindowPayload(WindowItem window)
    {
        string body = IsMeaningfulWindowTarget(window.Target, window.App) ? window.Target : string.Empty;
        SnapshotKind kind = IsUrlTarget(body) ? SnapshotKind.Link : SnapshotKind.Image;
        return new DragPayload(
            Source: CardSource.Window,
            SourceId: window.Id,
            Title: window.Title,
            Subtitle: window.App,
            Kind: kind,
            AspectRatio: window.AspectRatio,
            PreviewImage: window.PreviewImage,
            BodyPreview: body);
    }

    /// <summary>Adds a typed/pasted browser URL directly to snapshots and stages it onto the countertop.</summary>
    public bool AddBrowserUrlToCountertop(string rawUrl)
    {
        string trimmed = rawUrl.Trim();
        if (trimmed.Length == 0)
            return false;

        string normalized = trimmed.Contains("://", StringComparison.Ordinal) ? trimmed : "https://" + trimmed;
        string title = normalized.Length > 48 ? normalized[..48] + "…" : normalized;
        SnapshotItem snap = AddSnapshot(SnapshotKind.Link, title, normalized);
        (float x, float y) = NextCardPosition();
        ScreenIndex = 0;
        AddCard(CardSource.Snapshot, snap.Id, snap.Title, I18n.T("kind.link"), x, y, SnapshotKind.Link, null, 1.55f, snap.Body);
        BrowserUrlDraft = string.Empty;
        Notify(I18n.T("toast.added_card", title));
        return true;
    }

    /// <summary>Checks whether a window target holds a real path or URL rather than just the app name.</summary>
    public static bool IsMeaningfulWindowTarget(string target, string app) =>
        !string.IsNullOrWhiteSpace(target) && !string.Equals(target.Trim(), app.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Checks whether a string looks like a web/file URL.</summary>
    public static bool IsUrlTarget(string value) =>
        value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
        || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        || value.StartsWith("file://", StringComparison.OrdinalIgnoreCase);

    /// <summary>Identifies desktop browser process names.</summary>
    public static bool IsBrowserApp(string appName) =>
        appName.Equals("Msedge", StringComparison.OrdinalIgnoreCase)
        || appName.Equals("Chrome", StringComparison.OrdinalIgnoreCase)
        || appName.Equals("Firefox", StringComparison.OrdinalIgnoreCase)
        || appName.Equals("Brave", StringComparison.OrdinalIgnoreCase)
        || appName.Equals("Opera", StringComparison.OrdinalIgnoreCase)
        || appName.Equals("Vivaldi", StringComparison.OrdinalIgnoreCase)
        || appName.Equals("Arc", StringComparison.OrdinalIgnoreCase)
        || appName.Equals("Safari", StringComparison.OrdinalIgnoreCase);

    private static bool IsWorkspaceImageExtension(string ext) =>
        ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".webp", StringComparison.OrdinalIgnoreCase)
        || ext.Equals(".gif", StringComparison.OrdinalIgnoreCase);
}
