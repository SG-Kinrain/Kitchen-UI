using System.Text;
using Fuju;
using Fuju.Input;
using Fuju.Platform;
using Fuju.Testing;
using Kitchen.Core;
using Kitchen.Platform;
using Kitchen.Views;

namespace Kitchen.Tests;

/// <summary>
/// Regression suite for SNSS Chromium tab capture, WebView2 graceful fallback &amp; multi-tab drag,
/// dynamic right-panel resizing, custom/plain/bidirectional loopback edges, code snippet drag, and canvas zoom/pan.
/// </summary>
[TestClass]
public sealed class AdvancedFeaturesTests
{
    [TestMethod]
    public void ChromiumSessionReaderParsesSnssTabsAndExcludesClosedTabs()
    {
        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true);
        bw.Write(Encoding.ASCII.GetBytes("SNSS"));
        bw.Write(3); // SNSS v3

        static void WriteCmd(BinaryWriter w, byte cmd, Action<BinaryWriter> writePayload)
        {
            using var pms = new MemoryStream();
            using (var pw = new BinaryWriter(pms, Encoding.UTF8, leaveOpen: true))
                writePayload(pw);
            byte[] payload = pms.ToArray();
            w.Write((ushort)(1 + payload.Length));
            w.Write(cmd);
            w.Write(payload);
        }

        static void WriteNav(BinaryWriter w, int tabId, int navIdx, string url, string title)
        {
            WriteCmd(w, 6, pw =>
            {
                byte[] urlBytes = Encoding.UTF8.GetBytes(url);
                byte[] titleBytes = Encoding.Unicode.GetBytes(title);
                int urlPad = (4 - (urlBytes.Length % 4)) % 4;
                int titlePad = (4 - (titleBytes.Length % 4)) % 4;
                int pickleSize = 12 + urlBytes.Length + urlPad + 4 + titleBytes.Length + titlePad;
                pw.Write(pickleSize);
                pw.Write(tabId);
                pw.Write(navIdx);
                pw.Write(urlBytes.Length);
                pw.Write(urlBytes);
                for (int i = 0; i < urlPad; i++) pw.Write((byte)0);
                pw.Write(title.Length);
                pw.Write(titleBytes);
                for (int i = 0; i < titlePad; i++) pw.Write((byte)0);
            });
        }

        // Window 10 -> Tab 1 (open)
        WriteCmd(bw, 1, pw => { pw.Write(10); pw.Write(1); });
        WriteNav(bw, 1, 0, "https://vivaldi.com/docs", "Vivaldi Docs");

        // Tab 2 (selected nav = 1)
        WriteCmd(bw, 1, pw => { pw.Write(10); pw.Write(2); });
        WriteNav(bw, 2, 0, "https://old.example.com", "Old Page");
        WriteNav(bw, 2, 1, "https://github.com/test/repo", "Test Repo");
        WriteCmd(bw, 14, pw => { pw.Write(2); pw.Write(1); });

        // Tab 3 (closed)
        WriteCmd(bw, 1, pw => { pw.Write(10); pw.Write(3); });
        WriteNav(bw, 3, 0, "https://closed.example.com", "Closed Tab");
        WriteCmd(bw, 8, pw => pw.Write(3));

        IReadOnlyList<ChromiumTabRecord> tabs = ChromiumSessionReader.ParseSnssBytes("Vivaldi", ms.ToArray());
        Assert.AreEqual(2, tabs.Count);
        Assert.IsTrue(tabs.Any(t => t.Url == "https://vivaldi.com/docs" && t.Title == "Vivaldi Docs"));
        Assert.IsTrue(tabs.Any(t => t.Url == "https://github.com/test/repo" && t.Title == "Test Repo"));
        Assert.IsFalse(tabs.Any(t => t.Url == "https://closed.example.com"));

        // Probing system Chromium paths must never throw even if some browsers are missing.
        _ = ChromiumSessionReader.ReadOpenTabs(maxTabsPerBrowser: 4);
    }

    [TestMethod]
    public void CustomPlainAndBidirectionalLoopbackEdgesWorkAndFormatPrompt()
    {
        var state = new AppState(seedMockData: false) { KitchenOpen = true };
        CountertopCard a = state.AddCard(CardSource.Snapshot, "f1", "ServiceA.cs", "CS", 60, 120, SnapshotKind.File, null, 1.5f, @"D:\repo\ServiceA.cs");
        CountertopCard b = state.AddCard(CardSource.Snapshot, "f2", "ServiceB.cs", "CS", 420, 140, SnapshotKind.File, null, 1.5f, @"D:\repo\ServiceB.cs");

        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.AdvanceTime(TimeSpan.FromMilliseconds(450));
        ui.RunUntilIdle();

        // 1. Plain directional link ("->") via rail Link button
        ui.Click(ui.FindByTestId("verb-link"));
        ui.Click(ui.FindByTestId("card-" + a.Id));
        ui.Click(ui.FindByTestId("card-" + b.Id));
        ui.RunUntilIdle();
        Assert.AreEqual(1, state.Edges.Count);
        Assert.AreEqual(VerbKind.Link, state.Edges[0].Verb);

        // 2. Bidirectional loopback B -> A via wire popover custom verb input
        state.BeginWire(b, 420, 210);
        state.UpdateWire(120, 180);
        state.EndWire(120, 180);
        ui.RunUntilIdle();
        Assert.IsNotNull(state.PendingVerbPopover);

        ui.Click(ui.FindByTestId("inline-verb-custom-input"));
        ui.Type("depends on");
        ui.Click(ui.FindByTestId("inline-verb-custom-commit"));
        ui.RunUntilIdle();

        Assert.AreEqual(2, state.Edges.Count, "bidirectional loopback A->B and B->A must both exist");
        Assert.AreEqual(VerbKind.Custom, state.Edges[1].Verb);
        Assert.AreEqual("depends on", state.Edges[1].CustomLabel);

        string prompt = CodexProtocol.FormatDispatchPrompt(state.BuildDispatch());
        Assert.IsTrue(prompt.Contains("ServiceA.cs --> ServiceB.cs"), "plain link formats as ->");
        Assert.IsTrue(prompt.Contains("ServiceB.cs --(depends on)--> ServiceA.cs"), "custom loopback formats cleanly");

        // 3. Double-click edge body to edit custom verb, and empty commit converts back to plain "->"
        VerbEdge firstEdge = state.Edges[0];
        ui.DoubleClick(ui.FindByTestId("edge-body-" + firstEdge.Id));
        ui.RunUntilIdle();
        Assert.AreEqual(firstEdge.Id, state.EditingEdgeId);

        ui.Click(ui.FindByTestId("edge-edit-input-" + firstEdge.Id));
        ui.Type("calls");
        ui.Click(ui.FindByTestId("edge-edit-commit-" + firstEdge.Id));
        ui.RunUntilIdle();
        Assert.IsNull(state.EditingEdgeId);
        Assert.AreEqual("calls", firstEdge.CustomLabel);

        state.BeginEditEdge(firstEdge);
        state.CommitEditEdge(firstEdge, "   ");
        Assert.AreEqual(VerbKind.Link, firstEdge.Verb);
        Assert.AreEqual(string.Empty, firstEdge.CustomLabel);
    }

    [TestMethod]
    public void RightPanelResizesDynamicallyAndCodeSnippetDragsToCountertop()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "kitchen-code-snip-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        string codeFile = Path.Combine(tempDir, "Demo.cs");
        string codeText = "public class Demo\n{\n    public int ComputeTotal(int a, int b) => a + b;\n}\n";
        File.WriteAllText(codeFile, codeText);

        try
        {
            var state = new AppState(seedMockData: false)
            {
                ActiveBackend = AgentBackendKind.ClaudeCode,
                KitchenOpen = true,
                ProjectDirectory = tempDir,
                WorkspaceBrowseDir = tempDir,
            };
            state.RefreshWorkspaceFiles();

            using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
            ui.RunUntilIdle();

            // 1. Resize right panel dynamically via resizer handle
            float widthBefore = state.RightPanelWidth;
            Node resizer = ui.FindByTestId("right-panel-resizer");
            ui.Drag(resizer, new Point(resizer.BoundsInWindow.X - 90, resizer.BoundsInWindow.Y + 120));
            ui.RunUntilIdle();
            Assert.IsTrue(state.RightPanelWidth > widthBefore + 40f, $"expected wider right panel (before={widthBefore}, after={state.RightPanelWidth})");

            // 2. Click Demo.cs to open inline read-only code viewer
            ui.Click(ui.FindByTestId("ws-file-Demo.cs"));
            ui.RunUntilIdle();
            Assert.AreEqual(codeFile, state.ViewingFilePath);

            var editor = (TextEditorNode)ui.FindByTestId("ws-code-editor");
            Assert.IsTrue(editor.IsReadOnly);
            int idx = codeText.IndexOf("public int ComputeTotal", StringComparison.Ordinal);
            string snippet = "public int ComputeTotal(int a, int b) => a + b;";
            editor.Select(idx, idx + snippet.Length);
            ui.Click(editor); // focus & trigger selection sync; re-select cleanly
            editor.Select(idx, idx + snippet.Length);
            // Simulate pointer release or selection sync via drag payload helper and UI drag handle
            state.SelectedCodeSnippet = snippet;
            ui.RunUntilIdle();

            Node dragSnippetChip = ui.FindByTestId("ws-viewer-drag-snippet");
            ui.Drag(dragSnippetChip, new Point(320, 320));
            ui.RunUntilIdle();

            Assert.AreEqual(1, state.Cards.Count);
            Assert.IsTrue(state.Cards[0].Title.Length <= 35, "snippet card title must be truncated");
            Assert.IsTrue(state.Cards[0].BodyPreview.Contains("ComputeTotal(int a, int b)"));
            Assert.IsTrue(state.Cards[0].BodyPreview.Contains(codeFile));
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }

    [TestMethod]
    public void CanvasZoomAltWheelAndPanDragWorkAndCardsStayDraggable()
    {
        var state = new AppState(seedMockData: false) { KitchenOpen = true };
        CountertopCard card = state.AddCard(CardSource.Snapshot, "s1", "ZoomCard", "text", 420, 220, SnapshotKind.Text);

        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();

        Node scroll = ui.FindByTestId("prep-scroll");
        Point center = new(scroll.BoundsInWindow.X + scroll.BoundsInWindow.Width / 2, scroll.BoundsInWindow.Y + scroll.BoundsInWindow.Height / 2);

        // Alt + wheel up zooms in
        ui.Window.Scroll(new ScrollEvent(center, 0, -120) { Modifiers = KeyModifiers.Alt });
        ui.Window.Scroll(new ScrollEvent(center, 0, -120) { Modifiers = KeyModifiers.Alt });
        ui.RunUntilIdle();
        Assert.IsTrue(state.CanvasZoom > 1.15f, $"Alt+Wheel must zoom canvas in (zoom={state.CanvasZoom})");

        // Space + drag pans the viewport (click countertop first so window has focus like real usage)
        ui.Window.Pointer(new PointerEvent(PointerEventKind.Down, new Point(center.X - 100, center.Y - 100), PointerButton.Primary));
        ui.Window.Pointer(new PointerEvent(PointerEventKind.Up, new Point(center.X - 100, center.Y - 100), PointerButton.Primary));
        ui.RunUntilIdle();
        ui.Window.Key(new KeyEvent(KeyEventKind.Down, KeyCode.Space, Key.Space, KeyModifiers.None, false));
        ui.RunUntilIdle();
        Assert.IsTrue(state.CanvasSpacePanning);
        ui.Window.Pointer(new PointerEvent(PointerEventKind.Down, new Point(center.X + 80, center.Y + 60), PointerButton.Primary));
        ui.Window.Pointer(new PointerEvent(PointerEventKind.Move, new Point(center.X - 40, center.Y - 20), PointerButton.None));
        ui.Window.Pointer(new PointerEvent(PointerEventKind.Up, new Point(center.X - 40, center.Y - 20), PointerButton.Primary));
        ui.Window.Key(new KeyEvent(KeyEventKind.Up, KeyCode.Space, Key.Space, KeyModifiers.None, false));
        ui.RunUntilIdle();
        Assert.IsFalse(state.CanvasSpacePanning);
        Assert.IsTrue(state.CanvasPanX > 30f || state.CanvasPanY > 20f, $"Space+Drag must pan (panX={state.CanvasPanX}, panY={state.CanvasPanY})");

        // Middle mouse drag also pans
        float panXBefore = state.CanvasPanX;
        ui.Window.Pointer(new PointerEvent(PointerEventKind.Down, new Point(center.X + 40, center.Y + 40), PointerButton.Middle));
        ui.Window.Pointer(new PointerEvent(PointerEventKind.Move, new Point(center.X - 20, center.Y - 10), PointerButton.None));
        ui.Window.Pointer(new PointerEvent(PointerEventKind.Up, new Point(center.X - 20, center.Y - 10), PointerButton.Middle));
        ui.RunUntilIdle();
        Assert.IsTrue(state.CanvasPanX > panXBefore + 20f, $"middle-mouse drag must also pan (before={panXBefore}, after={state.CanvasPanX}, zoom={state.CanvasZoom})");

        // Cards remain draggable in world coordinates while zoomed & panned
        Node cardNode = ui.FindByTestId("card-" + card.Id);
        float x0 = card.X;
        ui.Drag(cardNode, new Point(cardNode.BoundsInWindow.X + cardNode.BoundsInWindow.Width / 2 + 80, cardNode.BoundsInWindow.Y + cardNode.BoundsInWindow.Height / 2 + 30));
        ui.RunUntilIdle();
        Assert.IsTrue(card.X > x0 + 20f, $"card must still drag accurately while zoomed (x0={x0}, x={card.X})");

        // Reset view restores 100% zoom and origin pan
        ui.Click(ui.FindByTestId("canvas-reset-view"));
        ui.RunUntilIdle();
        Assert.AreEqual(1f, state.CanvasZoom, 0.01f);
        Assert.AreEqual(0f, state.CanvasPanX, 1f);
        Assert.AreEqual(0f, state.CanvasPanY, 1f);
    }

    [TestMethod]
    public void EmbeddedBrowserMultiTabCreatesSwitchesDragsAndClosesGracefully()
    {
        var state = new AppState(seedMockData: false) { KitchenOpen = true };
        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();

        ui.Click(ui.FindByTestId("right-tab-2"));
        ui.RunUntilIdle();
        Assert.AreEqual(1, state.EmbeddedTabs.Count);

        ui.Click(ui.FindByTestId("browser-emb-new"));
        ui.RunUntilIdle();
        Assert.AreEqual(2, state.EmbeddedTabs.Count);

        EmbeddedBrowserTab secondTab = state.EmbeddedTabs[1];
        secondTab.Title = "Fuju Guide";
        secondTab.Url = "https://fuju.dev/guide";
        state.BrowserVersion++;
        ui.RunUntilIdle();

        Node tabPill = ui.FindByTestId("browser-emb-tab-" + secondTab.Id);
        ui.Drag(tabPill, new Point(340, 320));
        ui.RunUntilIdle();
        Assert.AreEqual(1, state.Cards.Count);
        Assert.AreEqual("https://fuju.dev/guide", state.Cards[0].BodyPreview);
        Assert.AreEqual(SnapshotKind.Link, state.Cards[0].Kind);

        ui.Click(ui.FindByTestId("browser-emb-close-" + secondTab.Id));
        ui.RunUntilIdle();
        Assert.AreEqual(1, state.EmbeddedTabs.Count);
    }

    private sealed class BrowserTestFakeDesktop : IDesktopAdapter
    {
        public List<WindowSnapshot> Windows { get; } = [];
        public List<LiveBrowserTab> LiveTabs { get; } = [];
        public bool FocusedWindow { get; private set; }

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
        public bool TryOpenTerminal(string workingDirectory) => true;
        public bool TryOpenUrl(string url) => true;
        public bool TryRevealPath(string path) => true;
        public bool TryFocusWindow(nint handle) { FocusedWindow = true; return true; }
        public IReadOnlyList<LiveBrowserTab> EnumerateBrowserTabs(nint windowHandle, string windowTitle, string appName, int maxTabs = 24) => LiveTabs;
    }

    [TestMethod]
    public void MultipleExternalAndEmbeddedBrowserTabsDragOntoCountertopAsDistinctCards()
    {
        var desktop = new BrowserTestFakeDesktop();
        desktop.Windows.Add(new WindowSnapshot("hwnd-v1", "Vivaldi", "Tab One - Vivaldi", "https://one.example.com", true, new nint(0x1111), null, 1440, 900));
        desktop.LiveTabs.Add(new LiveBrowserTab("Tab One", "tab-1", "https://one.example.com", true));
        desktop.LiveTabs.Add(new LiveBrowserTab("Tab Two", "tab-2", "https://two.example.com", false));
        desktop.LiveTabs.Add(new LiveBrowserTab("Tab Three", "tab-3", string.Empty, false));

        var state = new AppState(desktop, seedMockData: false)
        {
            KitchenOpen = true,
            KitchenHandle = new nint(0x2222),
        };
        state.RefreshDesktopWindows(includeThumbnails: false);

        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1440, 1080));
        ui.RunUntilIdle();

        ui.Click(ui.FindByTestId("right-tab-2"));
        if (state.PendingBrowserRefreshTask is { } refreshTask)
            refreshTask.GetAwaiter().GetResult();
        ui.RunUntilIdle();
        Assert.AreEqual(3, state.CapturedBrowserTabs.Count, "all 3 live UIA browser tabs must be listed");

        // Drag all 3 external browser tabs onto the countertop.
        for (int i = 0; i < 3; i++)
        {
            ExternalBrowserTab ext = state.CapturedBrowserTabs[i];
            Node cardNode = ui.FindByTestId("browser-" + ext.Id);
            ui.Drag(cardNode, new Point(220 + (i * 140), 260 + (i * 50)));
            ui.RunUntilIdle();
        }

        Assert.AreEqual(3, state.Cards.Count, "dragging 3 external browser tabs must create 3 distinct cards");

        // Create and drag 2 embedded WebView tabs too.
        EmbeddedBrowserTab emb1 = state.EmbeddedTabs[0];
        emb1.Title = "Emb One";
        emb1.Url = "https://emb1.example.com";
        EmbeddedBrowserTab emb2 = state.AddEmbeddedTab("https://emb2.example.com");
        emb2.Title = "Emb Two";
        state.BrowserVersion++;
        ui.RunUntilIdle();

        ui.Drag(ui.FindByTestId("browser-emb-tab-" + emb1.Id), new Point(260, 440));
        ui.RunUntilIdle();
        ui.Drag(ui.FindByTestId("browser-emb-tab-" + emb2.Id), new Point(460, 440));
        ui.RunUntilIdle();

        Assert.AreEqual(5, state.Cards.Count, "dragging embedded tabs must add distinct cards alongside external tabs");
    }

    [TestMethod]
    public void BrowserUrlBarCanBeEditedAndNavigatedWithoutLosingDraft()
    {
        var desktop = new BrowserTestFakeDesktop();
        var state = new AppState(desktop, seedMockData: false)
        {
            KitchenOpen = true,
            KitchenHandle = new nint(0x3333),
        };

        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();

        ui.Click(ui.FindByTestId("right-tab-2"));
        ui.RunUntilIdle();

        Node urlInput = ui.FindByTestId("browser-url-input");
        ui.Click(urlInput);
        ui.RunUntilIdle();
        Assert.IsTrue(desktop.FocusedWindow, "clicking URL bar must reclaim Win32 window focus from child WebView");

        // Clear existing draft and type a new URL.
        ui.Press(Key.End);
        for (int i = 0; i < 40; i++)
            ui.Press(Key.Backspace);
        ui.Type("github.com/dotnet");
        // Simulate background BrowserVersion update while user is typing.
        state.BrowserVersion++;
        ui.RunUntilIdle();

        Assert.IsTrue(state.EmbeddedUrlDraft.Contains("github.com/dotnet"), $"draft={state.EmbeddedUrlDraft}");

        ui.Click(ui.FindByTestId("browser-url-go"));
        ui.RunUntilIdle();
        Assert.AreEqual("https://github.com/dotnet", state.EnsureEmbeddedTabExists().Url);
    }

    [TestMethod]
    public void BrowserViewHeightAndRightPanelWidthAreAdjustable()
    {
        var desktop = new BrowserTestFakeDesktop();
        var state = new AppState(desktop, seedMockData: false)
        {
            KitchenOpen = true,
            KitchenHandle = new nint(0x4444),
        };

        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1440, 900));
        ui.RunUntilIdle();

        // Widen right panel past old 740 cap via drag.
        Node panelResizer = ui.FindByTestId("right-panel-resizer");
        float initialW = state.RightPanelWidth;
        Point p0 = new(panelResizer.BoundsInWindow.X + panelResizer.BoundsInWindow.Width / 2,
            panelResizer.BoundsInWindow.Y + panelResizer.BoundsInWindow.Height / 2);
        ui.Drag(panelResizer, new Point(p0.X - 560f, p0.Y));
        ui.RunUntilIdle();
        Assert.IsTrue(state.RightPanelWidth > Math.Max(initialW + 200f, 750f),
            $"right panel should resize smoothly above 750px (w={state.RightPanelWidth})");

        ui.Click(ui.FindByTestId("right-tab-2"));
        ui.RunUntilIdle();

        // Toggle expand/compact button.
        ui.Click(ui.FindByTestId("browser-webview-expand"));
        ui.RunUntilIdle();
        Assert.IsTrue(state.WebViewExpanded);
        ui.Click(ui.FindByTestId("browser-webview-expand"));
        ui.RunUntilIdle();
        Assert.IsFalse(state.WebViewExpanded);

        // On Windows with WebView2 Runtime present, verify vertical height splitter resizes WebView viewport.
        if (WebView2EnvironmentHost.IsAvailableOnSystem())
        {
            Node wvResizer = ui.FindByTestId("browser-webview-resizer");
            float h0 = state.WebViewHeight;
            Point r0 = new(wvResizer.BoundsInWindow.X + wvResizer.BoundsInWindow.Width / 2,
                wvResizer.BoundsInWindow.Y + wvResizer.BoundsInWindow.Height / 2);
            ui.Drag(wvResizer, new Point(r0.X, r0.Y + 110f));
            ui.RunUntilIdle();
            Assert.IsTrue(state.WebViewHeight > h0 + 60f, $"WebView height must grow on drag (h0={h0}, h={state.WebViewHeight})");
        }
    }

    [TestMethod]
    public void WebViewComRefCountingAndKitchenLogWorkSafely()
    {
        Assert.IsTrue(WebView2EnvironmentHost.SelfTestComRefCount(), "COM refcounting & QueryInterface contract failed");

        // Verify OpenKitchen() triggers lazy diff refresh and Browser tab click surfaces & clears BrowserTabsLoading.
        var desktop = new BrowserTestFakeDesktop();
        desktop.Windows.Add(new WindowSnapshot("hwnd-v9", "Vivaldi", "Tab A - Vivaldi", "https://a.example.com", true, new nint(0x9999), null, 1280, 800));
        desktop.LiveTabs.Add(new LiveBrowserTab("Tab A", "t-a", "https://a.example.com", true));
        desktop.LiveTabs.Add(new LiveBrowserTab("Tab B", "t-b", string.Empty, false));

        var lazyState = new AppState(desktop, seedMockData: false);
        lazyState.OpenKitchen();
        Assert.IsTrue(lazyState.KitchenOpen);
        if (lazyState.PendingBrowserRefreshTask is { } t1)
            t1.GetAwaiter().GetResult();
        Assert.AreEqual(2, lazyState.CapturedBrowserTabs.Count);

        // Diff update when a 3rd tab is added later via lazy Browser tab click.
        desktop.LiveTabs.Add(new LiveBrowserTab("Tab C", "t-c", string.Empty, false));
        lazyState.OpenRightPanelTab(2);
        if (lazyState.PendingBrowserRefreshTask is { } t2)
            t2.GetAwaiter().GetResult();
        Assert.IsFalse(lazyState.BrowserTabsLoading);
        Assert.AreEqual(3, lazyState.CapturedBrowserTabs.Count);

        string logDir = Path.Combine(Path.GetTempPath(), "kitchen-log-test-" + Guid.NewGuid().ToString("N")[..8]);
        string? prevEnv = Environment.GetEnvironmentVariable("KITCHEN_LOG_DIR");
        try
        {
            Environment.SetEnvironmentVariable("KITCHEN_LOG_DIR", logDir);
            KitchenLog.Info("Test", "Hello log");
            KitchenLog.Error("Test", "Sample error", new InvalidOperationException("boom"));

            string logFile = Path.Combine(logDir, "kitchen.log");
            Assert.IsTrue(File.Exists(logFile));
            string content = File.ReadAllText(logFile);
            Assert.IsTrue(content.Contains("Hello log"));
            Assert.IsTrue(content.Contains("Sample error"));
            Assert.IsTrue(content.Contains("InvalidOperationException"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("KITCHEN_LOG_DIR", prevEnv);
            try { if (Directory.Exists(logDir)) Directory.Delete(logDir, recursive: true); } catch { }
        }
    }

    [TestMethod]
    public void DirectoryDragUsesFolderKindAndAgentPanelSwitchesModesModelsAndEfforts()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "kitchen-folder-drag-" + Guid.NewGuid().ToString("N")[..8]);
        string subDir = Path.Combine(tempDir, "Assets");
        Directory.CreateDirectory(subDir);

        try
        {
            var state = new AppState(new BrowserTestFakeDesktop(), seedMockData: false)
            {
                KitchenOpen = true,
                ActiveBackend = AgentBackendKind.Codex,
                ProjectDirectory = tempDir,
                WorkspaceBrowseDir = tempDir,
            };
            state.RefreshWorkspaceFiles();

            // 1. Directory payload from right panel must carry SnapshotKind.Folder (not File)
            WorkspaceEntry? folderEntry = state.WorkspaceEntries.FirstOrDefault(e => e.IsDirectory && e.Name == "Assets");
            Assert.IsNotNull(folderEntry);
            DragPayload folderPayload = state.CreateWorkspaceEntryPayload(folderEntry);
            Assert.AreEqual(SnapshotKind.Folder, folderPayload.Kind);

            CountertopCard staged = state.AddCard(folderPayload.Source, folderPayload.SourceId, folderPayload.Title, folderPayload.Subtitle, 140, 140, folderPayload.Kind, folderPayload.PreviewImage, folderPayload.AspectRatio, folderPayload.BodyPreview);
            Assert.AreEqual(SnapshotKind.Folder, staged.Kind);

            // 2. AgentPanel exposes AskApproval / AutoReview / FullAccess modes, models, and effort tiers
            state.TestEngineOverride = new FakeAgentEngine(state);
            state.AgentPanelOpen = true;
            using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1380, 920));
            ui.RunUntilIdle();

            Assert.IsTrue(state.AvailableModels.Count >= 3, "Mock backend models should populate in AgentPanel");
            ui.Click(ui.FindByTestId("mode-autoreview"));
            ui.RunUntilIdle();
            Assert.AreEqual(AgentExecutionMode.AutoReview, state.ExecutionMode);
            Assert.AreEqual(AgentExecutionMode.AutoReview, state.Engine.ExecutionMode);

            ui.Click(ui.FindByTestId("mode-fullaccess"));
            ui.RunUntilIdle();
            Assert.AreEqual(AgentExecutionMode.FullAccess, state.ExecutionMode);
            Assert.AreEqual(AgentExecutionMode.FullAccess, state.Engine.ExecutionMode);

            // Selecting a deep model unlocks xhigh effort; switching to fast clamps back to supported effort
            ui.Click(ui.FindByTestId("model-mock-deep"));
            ui.RunUntilIdle();
            Assert.AreEqual("mock-deep", state.SelectedModel);
            ui.Click(ui.FindByTestId("effort-xhigh"));
            ui.RunUntilIdle();
            Assert.AreEqual("xhigh", state.SelectedEffort);

            ui.Click(ui.FindByTestId("model-mock-fast"));
            ui.RunUntilIdle();
            Assert.AreEqual("mock-fast", state.SelectedModel);
            Assert.IsTrue(state.SelectedEffort is "low" or "medium", $"Effort must clamp to mock-fast's supported list, got {state.SelectedEffort}");

            // Switching to OpenCode (where AutoReview is unsupported) falls back from AutoReview safely
            state.SetExecutionMode(AgentExecutionMode.AutoReview);
            ui.Click(ui.FindByTestId("backend-opencode"));
            ui.RunUntilIdle();
            Assert.AreEqual(AgentBackendKind.OpenCode, state.ActiveBackend);
            Assert.AreEqual(AgentExecutionMode.AskApproval, state.ExecutionMode);
        }
        finally
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
        }
    }
}
