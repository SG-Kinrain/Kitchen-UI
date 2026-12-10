using Fuju;
using Fuju.Input;
using Fuju.Platform;
using Fuju.Testing;
using Kitchen.Core;
using Kitchen.Platform;
using Kitchen.Views;

namespace Kitchen.Tests;

/// <summary>Verifies the collapsible right workspace panel, file/git/browser drag-to-countertop, and real window target dispatch.</summary>
[TestClass]
public sealed class WorkspacePanelTests
{
    private sealed class WorkspaceFakeDesktop : IDesktopAdapter
    {
        public List<WindowSnapshot> Windows { get; } = [];
        public string? LastTerminalDir { get; private set; }
        public string? LastOpenedUrl { get; private set; }
        public string? LastRevealedPath { get; private set; }

        public bool TrySetClickThrough(nint handle, bool on) => true;
        public bool TrySetAlwaysOnTop(nint handle, bool on) => true;
        public bool TryEnableBlur(nint handle, uint tint) => true;
        public bool TryApplyFramelessOverlay(nint handle, bool hideFromTaskbar = false, bool noActivate = false) => true;
        public bool TryDisableWindowTransitions(nint handle) => true;
        public bool TryEnsureWindowAbove(nint topHandle, nint belowHandle) => true;
        public bool TrySetEllipticRegion(nint handle, float logicalLeft, float logicalTop, float logicalRight, float logicalBottom, bool clear = false) => true;
        public bool TryGetCursorScreenPoint(out int x, out int y) { x = 0; y = 0; return false; }
        public bool TryGetWindowRect(nint handle, out int left, out int top, out int right, out int bottom) { left = top = right = bottom = 0; return false; }
        public bool TryMoveWindow(nint handle, int screenX, int screenY) => false;
        public float GetWindowScale(nint handle) => 1f;
        public (float X, float Y) GetPrimaryWorkAreaCorner(float windowWidth, float windowHeight, float margin = 24f) => (100f, 100f);
        public bool TryRegisterHotkey(string accelerator, Action callback) => false;
        public ClipboardPayload? ReadClipboard() => null;
        public IReadOnlyList<WindowSnapshot> EnumerateWindows(bool includeThumbnails = true, int maxCount = 12) => Windows;
        public byte[]? CaptureWindowThumbnail(nint handle, int maxWidth = 240, int maxHeight = 135) => null;
        public byte[]? CaptureFileThumbnail(string path, int maxWidth = 240, int maxHeight = 160) => null;
        public uint GetClipboardSequenceNumber() => 0;
        public IReadOnlyList<RecentSnapshotSeed> CollectRecentSnapshots(int maxCount = 8) => [];
        public UiaInspectResult InspectWindowElements(nint handle, string? parentElementId = null, string? controlTypeFilter = null, string? query = null, int maxDepth = 4, int limit = 40, int offset = 0)
            => new(handle, [], 0, 0, false);
        public bool TryResolveElement(string elementId, out UiaElementInfo? element) { element = null; return false; }
        public bool TryOpenTerminal(string workingDirectory) { LastTerminalDir = workingDirectory; return true; }
        public bool TryOpenUrl(string url) { LastOpenedUrl = url; return true; }
        public bool TryRevealPath(string path) { LastRevealedPath = path; return true; }
    }

    [TestMethod]
    public void ExplorerPathAndBrowserUrlFlowIntoDispatchPromptAndWorkingDirectory()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "kitchen-explorer-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        try
        {
            var desktop = new WorkspaceFakeDesktop();
            desktop.Windows.Add(new WindowSnapshot("hwnd-101", "Explorer", "ProjectFolder - 文件资源管理器", tempDir, true, new nint(0x101), null, 1280, 800));
            desktop.Windows.Add(new WindowSnapshot("hwnd-202", "Msedge", "Codex Docs - Microsoft Edge", "https://platform.openai.com/docs", false, new nint(0x202), null, 1440, 900));

            var state = new AppState(desktop, seedMockData: false);
            state.RefreshDesktopWindows(includeThumbnails: false);
            Assert.AreEqual(2, state.Windows.Count);

            // Candidate directories must automatically pick up the Explorer window's real directory path.
            Assert.IsTrue(state.CandidateProjectDirectories().Contains(tempDir, StringComparer.OrdinalIgnoreCase));

            DragPayload explorerPayload = AppState.CreateWindowPayload(state.Windows[0]);
            Assert.AreEqual(tempDir, explorerPayload.BodyPreview);
            state.AddCard(explorerPayload.Source, explorerPayload.SourceId, explorerPayload.Title, explorerPayload.Subtitle, 40, 40, explorerPayload.Kind, explorerPayload.PreviewImage, explorerPayload.AspectRatio, explorerPayload.BodyPreview);

            DragPayload browserPayload = AppState.CreateBrowserWindowPayload(state.Windows[1]);
            Assert.AreEqual("https://platform.openai.com/docs", browserPayload.BodyPreview);
            state.AddCard(browserPayload.Source, browserPayload.SourceId, browserPayload.Title, browserPayload.Subtitle, 280, 40, browserPayload.Kind, browserPayload.PreviewImage, browserPayload.AspectRatio, browserPayload.BodyPreview);

            KitchenDispatch dispatch = state.BuildDispatch();
            string prompt = CodexProtocol.FormatDispatchPrompt(dispatch);
            Assert.IsTrue(prompt.Contains(tempDir), "prompt must include real Explorer directory path");
            Assert.IsTrue(prompt.Contains("https://platform.openai.com/docs"), "prompt must include real Browser URL");
            Assert.AreEqual(tempDir, CodexProtocol.ResolveWorkingDirectory(dispatch));
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [TestMethod]
    public void RightPanelCollapsesExpandsNavigatesAndDragsFilesAndBrowserPages()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "kitchen-ws-test-" + Guid.NewGuid().ToString("N")[..8]);
        string subDir = Path.Combine(tempRoot, "sub");
        Directory.CreateDirectory(subDir);
        string rootFile = Path.Combine(tempRoot, "notes.txt");
        string subFile = Path.Combine(subDir, "inside.md");
        File.WriteAllText(rootFile, "hello kitchen");
        File.WriteAllText(subFile, "# sub doc");

        try
        {
            var desktop = new WorkspaceFakeDesktop();
            desktop.Windows.Add(new WindowSnapshot("hwnd-edge", "Msedge", "Design Spec", "https://example.org/spec", false, new nint(0x404), null, 1280, 800));

            var state = new AppState(desktop, seedMockData: false)
            {
                KitchenOpen = true,
                ProjectDirectory = tempRoot,
                WorkspaceBrowseDir = tempRoot,
            };
            state.RefreshDesktopWindows(includeThumbnails: false);
            state.RefreshWorkspaceFiles();

            using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
            ui.RunUntilIdle();

            // Expanded panel starts open on Files tab.
            Assert.IsTrue(state.RightPanelOpen);
            Assert.IsNotNull(ui.FindByTestId("right-workspace-panel"));
            Node fileRow = ui.FindByTestId("ws-file-notes.txt");
            Assert.IsNotNull(fileRow);

            // Drag notes.txt directly from the right workspace panel onto the countertop!
            ui.Drag(fileRow, new Point(360, 320));
            ui.RunUntilIdle();
            Assert.AreEqual(1, state.Cards.Count, "dragging a workspace file must drop a card on the countertop");
            Assert.AreEqual(rootFile, state.Cards[0].BodyPreview);

            // Navigate into subfolder and back up.
            ui.Click(ui.FindByTestId("ws-dir-sub"));
            ui.RunUntilIdle();
            Assert.AreEqual(Path.GetFullPath(subDir), state.WorkspaceBrowseDir);
            Assert.IsNotNull(ui.FindByTestId("ws-file-inside.md"));

            ui.Click(ui.FindByTestId("ws-parent"));
            ui.RunUntilIdle();
            Assert.AreEqual(Path.GetFullPath(tempRoot), state.WorkspaceBrowseDir);

            // Collapse right panel to compact dock, then expand directly into Browser tab.
            ui.Click(ui.FindByTestId("right-panel-toggle"));
            ui.RunUntilIdle();
            Assert.IsFalse(state.RightPanelOpen);
            Assert.IsNotNull(ui.FindByTestId("right-workspace-dock"));

            ui.Click(ui.FindByTestId("right-dock-tab-2"));
            ui.RunUntilIdle();
            Assert.IsTrue(state.RightPanelOpen);
            Assert.AreEqual(2, state.RightPanelTab);

            // Drag open browser page directly onto the countertop!
            Node browserCard = ui.FindByTestId("browser-win-hwnd-edge");
            ui.Drag(browserCard, new Point(540, 340));
            ui.RunUntilIdle();
            Assert.AreEqual(2, state.Cards.Count, "dragging a browser page must stage a card on the countertop");
            Assert.AreEqual("https://example.org/spec", state.Cards[1].BodyPreview);

            // Enter a custom URL in the Browser tab.
            ui.Click(ui.FindByTestId("browser-url-input"));
            ui.Type("example.com/guide");
            ui.Click(ui.FindByTestId("browser-url-add"));
            ui.RunUntilIdle();
            Assert.AreEqual(3, state.Cards.Count);
            Assert.AreEqual("https://example.com/guide", state.Cards[2].BodyPreview);

            // Switch to Tools hub and launch terminal in active workspace directory.
            ui.Click(ui.FindByTestId("right-tab-3"));
            ui.RunUntilIdle();
            ui.Click(ui.FindByTestId("tool-card-terminal"));
            ui.RunUntilIdle();
            Assert.AreEqual(Path.GetFullPath(tempRoot), desktop.LastTerminalDir);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }
    }

    [TestMethod]
    public void GitHistoryProbeReadsRealRepoAndStagesCommitPayloads()
    {
        string? repoDir = FindGitRoot(AppContext.BaseDirectory);
        if (repoDir is null)
            return;

        var state = new AppState(new WorkspaceFakeDesktop(), seedMockData: false)
        {
            ProjectDirectory = repoDir,
            WorkspaceBrowseDir = repoDir,
        };
        state.RefreshGitStatusSync();

        Assert.IsTrue(state.GitAvailable, "repo git root should be detected");
        Assert.IsFalse(string.IsNullOrWhiteSpace(state.GitBranch));
        Assert.IsTrue(state.GitCommits.Count > 0, "expected commit history entries");

        DragPayload commitPayload = AppState.CreateGitCommitPayload(state.GitCommits[0]);
        Assert.IsTrue(commitPayload.BodyPreview.Contains(state.GitCommits[0].Hash));
        Assert.IsTrue(commitPayload.Title.Contains(state.GitCommits[0].ShortHash));
    }

    [TestMethod]
    public void AgentPanelProjectDirectoryInputCanBeClearedAndEditedWithoutSnappingBack()
    {
        string tempA = Path.Combine(Path.GetTempPath(), "kitchen-proj-a-" + Guid.NewGuid().ToString("N")[..8]);
        string tempB = Path.Combine(Path.GetTempPath(), "kitchen-proj-b-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempA);
        Directory.CreateDirectory(tempB);

        try
        {
            if (OperatingSystem.IsWindows())
                Assert.IsTrue(AppState.IsWindowsSystemDirectory(Environment.SystemDirectory));

            var state = new AppState(new WorkspaceFakeDesktop(), seedMockData: false)
            {
                ActiveBackend = AgentBackendKind.ClaudeCode,
                KitchenOpen = true,
                AgentPanelOpen = true,
                ProjectDirectory = tempA,
                WorkspaceBrowseDir = tempA,
            };

            using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
            ui.RunUntilIdle();

            Node input = ui.FindByTestId("agent-project-input");
            ui.Click(input);
            // Clear existing path with Backspace down to empty, then type tempB character by character.
            ui.Press(Key.End);
            for (int k = 0; k < tempA.Length + 4; k++)
                ui.Press(Key.Backspace);
            ui.Type(tempB);
            ui.RunUntilIdle();

            Assert.AreEqual(Path.GetFullPath(tempB), Path.GetFullPath(state.ProjectDirectory));
            Assert.AreEqual(Path.GetFullPath(tempB), Path.GetFullPath(state.WorkspaceBrowseDir));
        }
        finally
        {
            try { if (Directory.Exists(tempA)) Directory.Delete(tempA, recursive: true); } catch { }
            try { if (Directory.Exists(tempB)) Directory.Delete(tempB, recursive: true); } catch { }
        }
    }

    [TestMethod]
    public async Task BindingSessionSyncsProjectDirectoryAndWorkspaceBrowser()
    {
        string tempStart = Path.Combine(Path.GetTempPath(), "kitchen-sess-start-" + Guid.NewGuid().ToString("N")[..8]);
        string tempTarget = Path.Combine(Path.GetTempPath(), "kitchen-sess-target-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempStart);
        Directory.CreateDirectory(tempTarget);

        try
        {
            var state = new AppState(new WorkspaceFakeDesktop(), seedMockData: false)
            {
                ActiveBackend = AgentBackendKind.ClaudeCode,
                ProjectDirectory = tempStart,
                WorkspaceBrowseDir = tempStart,
            };
            state.Sessions.Add(new AgentSessionSummary("mock-target", "Target Session", tempTarget, 1000, false));

            bool ok = await state.BindSessionAsync("mock-target");
            Assert.IsTrue(ok);
            Assert.AreEqual(tempTarget, state.ProjectDirectory);
            Assert.AreEqual(Path.GetFullPath(tempTarget), state.WorkspaceBrowseDir);
            Assert.AreEqual(tempTarget, state.Engine.WorkingDirectory);
        }
        finally
        {
            try { if (Directory.Exists(tempStart)) Directory.Delete(tempStart, recursive: true); } catch { }
            try { if (Directory.Exists(tempTarget)) Directory.Delete(tempTarget, recursive: true); } catch { }
        }
    }

    private static string? FindGitRoot(string startDir)
    {
        DirectoryInfo? dir = new(startDir);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, ".git")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }

    [TestMethod]
    public void FilesTabEditablePathAndControlOrderWorkWithoutLosingFocus()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "kitchen-ws-nav-" + Guid.NewGuid().ToString("N")[..6]);
        string subDir = Path.Combine(tempRoot, "Sub");
        Directory.CreateDirectory(subDir);

        try
        {
            var state = new AppState(new WorkspaceFakeDesktop(), seedMockData: false)
            {
                KitchenOpen = true,
                RightPanelOpen = true,
                RightPanelTab = 0,
                ProjectDirectory = tempRoot,
                WorkspaceBrowseDir = tempRoot,
            };
            state.RefreshWorkspaceFiles();

            using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
            ui.RunUntilIdle();

            Node pathInput = ui.FindByTestId("ws-path-input");
            Node filterInput = ui.FindByTestId("ws-filter-input");
            Node parentBtn = ui.FindByTestId("ws-parent");

            Assert.IsTrue(pathInput.BoundsInWindow.Y < filterInput.BoundsInWindow.Y, "Path input must be above search filter");
            Assert.IsTrue(filterInput.BoundsInWindow.Y < parentBtn.BoundsInWindow.Y, "Action buttons must be below search filter");

            state.WorkspacePathDraft = subDir;
            ui.RunUntilIdle();
            Assert.AreSame(pathInput, ui.FindByTestId("ws-path-input"), "Path TextField must keep identity on edit");

            ui.Click(ui.FindByTestId("ws-path-go"));
            ui.RunUntilIdle();
            Assert.AreEqual(Path.GetFullPath(subDir), state.WorkspaceBrowseDir);

            ui.Click(ui.FindByTestId("ws-parent"));
            ui.RunUntilIdle();
            Assert.AreEqual(Path.GetFullPath(tempRoot), state.WorkspaceBrowseDir);
        }
        finally
        {
            try { Directory.Delete(tempRoot, recursive: true); } catch { }
        }
    }
}
