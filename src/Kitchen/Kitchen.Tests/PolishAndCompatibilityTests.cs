using Fuju;
using Fuju.Testing;
using Kitchen.Core;
using Kitchen.Platform;
using Kitchen.Views;

namespace Kitchen.Tests;

/// <summary>Covers i18n live switching, desktop adapter injection, countertop clear/remove, and multi-resolution mounts.</summary>
[TestClass]
public sealed class PolishAndCompatibilityTests
{
    private sealed class FakeDesktop : IDesktopAdapter
    {
        public ClipboardPayload? NextClipboard { get; set; }
        public List<WindowSnapshot> Windows { get; } = [];
        public List<RecentSnapshotSeed> RecentSnapshots { get; } = [];
        public uint ClipboardSequence { get; set; }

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
        public ClipboardPayload? ReadClipboard() => NextClipboard;
        public IReadOnlyList<WindowSnapshot> EnumerateWindows(bool includeThumbnails = true, int maxCount = 12) => Windows;
        public byte[]? CaptureWindowThumbnail(nint handle, int maxWidth = 240, int maxHeight = 135) => null;
        public byte[]? CaptureFileThumbnail(string path, int maxWidth = 240, int maxHeight = 160) => null;
        public uint GetClipboardSequenceNumber() => ClipboardSequence;
        public IReadOnlyList<RecentSnapshotSeed> CollectRecentSnapshots(int maxCount = 8) => RecentSnapshots.Take(maxCount).ToList();
        public List<UiaElementInfo> Elements { get; } = [];
        public UiaInspectResult InspectWindowElements(nint handle, string? parentElementId = null, string? controlTypeFilter = null, string? query = null, int maxDepth = 4, int limit = 40, int offset = 0)
            => new(handle, Elements.Where(e => e.WindowHandle == handle).Skip(offset).Take(limit).ToList(), Elements.Count, Elements.Count, false);
        public bool TryResolveElement(string elementId, out UiaElementInfo? element)
        { element = Elements.FirstOrDefault(e => e.ElementId == elementId); return element is not null; }
        public bool TryOpenTerminal(string workingDirectory) => !string.IsNullOrWhiteSpace(workingDirectory);
        public bool TryOpenUrl(string url) => !string.IsNullOrWhiteSpace(url);
        public bool TryRevealPath(string path) => !string.IsNullOrWhiteSpace(path);
    }

    [TestMethod]
    public void I18nSwitchesAtRuntimeAndFallsBackSafely()
    {
        string original = I18n.Culture;
        try
        {
            I18n.Use("en");
            Assert.AreEqual("Fire", I18n.T("kitchen.fire"));
            Assert.AreEqual("Open Windows", I18n.T("windows.title"));

            I18n.Use("zh-Hans");
            Assert.AreEqual("开火", I18n.T("kitchen.fire"));
            Assert.AreEqual("打开的窗口", I18n.T("windows.title"));

            Assert.AreEqual("missing.key.xyz", I18n.T("missing.key.xyz"));
        }
        finally
        {
            I18n.Use(original);
        }
    }

    [TestMethod]
    public void ClipboardCaptureTurnsLinksAndTextIntoSnapshots()
    {
        var desktop = new FakeDesktop
        {
            NextClipboard = new ClipboardPayload("link", "https://example.com", "https://example.com"),
        };
        var state = new AppState(desktop);
        int before = state.Snapshots.Count;

        SnapshotItem? added = state.CaptureClipboard();
        Assert.IsNotNull(added);
        Assert.AreEqual(SnapshotKind.Link, added.Kind);
        Assert.AreEqual(before + 1, state.Snapshots.Count);
    }

    [TestMethod]
    public void ClearingCountertopPreservesSnapshots()
    {
        var state = new AppState(new FakeDesktop());
        int snaps = state.Snapshots.Count;
        CountertopCard a = state.AddCard(CardSource.Snapshot, state.Snapshots[0].Id, "a", "t", 40, 40);
        CountertopCard b = state.AddCard(CardSource.Snapshot, state.Snapshots[1].Id, "b", "t", 260, 40);
        state.AddEdge(a.Id, b.Id, VerbKind.Do);

        state.ClearCountertop();

        Assert.AreEqual(0, state.Cards.Count);
        Assert.AreEqual(0, state.Edges.Count);
        Assert.AreEqual(snaps, state.Snapshots.Count, "snapshots in the tray must survive countertop clear");
    }

    [TestMethod]
    public void EscapeClosesKitchenWithoutFocusingAControl()
    {
        var state = new AppState(new FakeDesktop()) { KitchenOpen = true };
        state.ShortIntent = "Keep this draft";
        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();

        Assert.IsNull(ui.FocusedNode);
        Assert.IsTrue(ui.Press(Key.Escape));
        Assert.IsFalse(state.KitchenOpen);
        Assert.AreEqual("Keep this draft", state.ShortIntent);
    }

    [TestMethod]
    public void EscapeCancelsVerbBeforeClosingKitchen()
    {
        var state = new AppState(new FakeDesktop()) { KitchenOpen = true };
        state.PickVerb(VerbKind.Reference);
        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();

        Assert.IsTrue(ui.Press(Key.Escape));
        Assert.IsTrue(state.KitchenOpen);
        Assert.IsNull(state.ActiveVerb);
        Assert.IsTrue(ui.Press(Key.Escape));
        Assert.IsFalse(state.KitchenOpen);
    }

    [TestMethod]
    public void ClosingKitchenPreservesDraftCardsAndEdges()
    {
        var state = new AppState(new FakeDesktop());
        state.KitchenOpen = true;
        CountertopCard a = state.AddCard(CardSource.Snapshot, state.Snapshots[0].Id, "a", "t", 40, 40);
        CountertopCard b = state.AddCard(CardSource.Snapshot, state.Snapshots[1].Id, "b", "t", 260, 40);
        state.AddEdge(a.Id, b.Id, VerbKind.Reference);

        state.KitchenOpen = false;
        state.KitchenOpen = true;

        Assert.AreEqual(2, state.Cards.Count);
        Assert.AreEqual(1, state.Edges.Count);
    }

    [TestMethod]
    public void KitchenMountsCleanlyAt720pAnd4KAndEnglish()
    {
        string original = I18n.Culture;
        try
        {
            I18n.Use("en");
            var state = new AppState(new FakeDesktop());
            using (UITest ui720 = UITest.Mount(() => new KitchenView(state), new Size(1280, 720)))
            {
                ui720.RunUntilIdle();
                Assert.IsNotNull(ui720.FindByTestId("fire"));
                Assert.IsNotNull(ui720.FindByTestId("toggle-lang"));
            }

            using (UITest ui4k = UITest.Mount(() => new KitchenView(state), new Size(3840, 2160)))
            {
                ui4k.RunUntilIdle();
                Assert.IsNotNull(ui4k.FindByTestId("fire"));
            }
        }
        finally
        {
            I18n.Use(original);
        }
    }

    [TestMethod]
    public void DesktopAdapterWindowsReplaceMockSeed()
    {
        var desktop = new FakeDesktop();
        desktop.Windows.Add(new WindowSnapshot("hwnd-1", "Code", "MainApp.cs", "Code", true));
        desktop.Windows.Add(new WindowSnapshot("hwnd-2", "Chrome", "Docs", "Chrome", false));

        var state = new AppState(desktop);
        int count = state.RefreshDesktopWindows(includeThumbnails: false);

        Assert.AreEqual(2, count);
        Assert.AreEqual("Code", state.Windows[0].App);
        Assert.IsTrue(state.Windows[0].WasActive);
    }

    [TestMethod]
    public void KitchenEntranceSettlesAllPanelsAndForegroundTile()
    {
        var desktop = new FakeDesktop();
        var state = new AppState(desktop) { KitchenOpen = true };
        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();

        Node fire = ui.FindByTestId("fire");
        Node verb = ui.FindByTestId("verb-do");
        Node snap = ui.FindByTestId("snap-" + state.Snapshots[0].Id);
        Assert.IsNotNull(fire);
        Assert.IsNotNull(verb);
        Assert.IsNotNull(snap);
    }

    [TestMethod]
    public void KitchenExitAnimationCompletesAndClosesWhenRequested()
    {
        var desktop = new FakeDesktop();
        var state = new AppState(desktop) { KitchenOpen = true };
        var view = new KitchenView(state);
        using UITest ui = UITest.Mount(() => view, new Size(1280, 820));
        ui.AdvanceTime(TimeSpan.FromMilliseconds(450));

        bool exitCompleted = false;
        state.KitchenExitRequested = async () =>
        {
            await view.ExitAsync();
            exitCompleted = true;
            state.KitchenOpen = false;
        };

        Assert.IsTrue(ui.Press(Key.Escape));
        for (int i = 0; i < 30 && !exitCompleted; i++) ui.AdvanceTime(TimeSpan.FromMilliseconds(20));
        Assert.IsTrue(exitCompleted);
        Assert.IsFalse(state.KitchenOpen);
    }

    [TestMethod]
    public void WindowsDesktopEnumeratesBackgroundWindowsWhenAvailable()
    {
        if (!OperatingSystem.IsWindows())
            return;
        IReadOnlyList<WindowSnapshot> wins = WindowsDesktop.Instance.EnumerateWindows(includeThumbnails: true, maxCount: 12);
        Assert.IsTrue(wins.Count >= 1, "expected at least one desktop window");
        int withThumb = wins.Count(w => w.ThumbnailPng is { Length: > 54 });
        int minExpected = Math.Max(1, (int)Math.Ceiling(wins.Count * 0.75));
        string missing = string.Join(", ", wins.Where(w => w.ThumbnailPng is not { Length: > 54 }).Select(w => $"{w.App}:{w.Title}({w.PixelWidth}x{w.PixelHeight})"));
        Assert.IsTrue(withThumb >= minExpected, $"expected at least {minExpected}/{wins.Count} windows (including background/minimized) to have live thumbnails, got {withThumb}. Missing: {missing}");
    }

    [TestMethod]
    public void MouseWheelScrollsTopWindowStripAndBottomTrayHorizontally()
    {
        var desktop = new FakeDesktop();
        for (int i = 0; i < 12; i++)
            desktop.Windows.Add(new WindowSnapshot("hwnd-" + i, "App" + i, "Window " + i, "App" + i, i == 0));

        var state = new AppState(desktop) { KitchenOpen = true };
        state.RefreshDesktopWindows(includeThumbnails: false);
        for (int i = 0; i < 10; i++)
            state.AddSnapshot(SnapshotKind.Text, "Extra Snap " + i, "body");

        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();

        var topScroll = (ScrollViewNode)ui.FindByTestId("top-windows-scroll");
        Assert.IsTrue(topScroll.MaxScrollOffset.X > 0f, "top window list should overflow horizontally");
        ui.Scroll(topScroll, 0f, 160f);
        ui.AdvanceTime(TimeSpan.FromMilliseconds(300));
        Assert.IsTrue(topScroll.ScrollOffset.X > 0f, "vertical wheel should scroll top window strip horizontally");

        var trayScroll = (ScrollViewNode)ui.FindByTestId("tray-snapshots-scroll");
        Assert.IsTrue(trayScroll.MaxScrollOffset.X > 0f, "bottom tray should overflow horizontally");
        ui.Scroll(trayScroll, 0f, 160f);
        ui.AdvanceTime(TimeSpan.FromMilliseconds(300));
        Assert.IsTrue(trayScroll.ScrollOffset.X > 0f, "vertical wheel should scroll bottom tray horizontally");
    }

    [TestMethod]
    public void ClickingTileOnFlowScreenReturnsToPrepScreenWithCard()
    {
        var state = new AppState(new FakeDesktop()) { KitchenOpen = true, ScreenIndex = 1 };
        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();

        ui.Click(ui.FindByTestId("window-" + state.Windows[0].Id));
        ui.RunUntilIdle();

        Assert.AreEqual(0, state.ScreenIndex);
        Assert.AreEqual(1, state.Cards.Count);
    }

    [TestMethod]
    public void ShellFileThumbnailAndDroppedFilePopulatePreviewImage()
    {
        if (!OperatingSystem.IsWindows())
            return;
        string petAsset = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Kitchen", "Assets", "pet.png"));
        if (!File.Exists(petAsset))
            return;
        byte[]? thumb = WindowsDesktop.Instance.CaptureFileThumbnail(petAsset, 240, 160);
        Assert.IsNotNull(thumb, "expected Shell thumbnail for image file");
        Assert.IsTrue(thumb.Length > 54);
    }

    [TestMethod]
    public void ScreenSwitchButtonsAnimateBetweenPrepAndFlow()
    {
        var state = new AppState(new FakeDesktop()) { KitchenOpen = true };
        var view = new KitchenView(state);
        using UITest ui = UITest.Mount(() => view, new Size(1280, 820));
        ui.RunUntilIdle();

        Assert.AreEqual(0, view.CurrentDisplayedScreen);
        ui.Click(ui.FindByTestId("screen-1"));
        for (int i = 0; i < 25; i++)
            ui.AdvanceTime(TimeSpan.FromMilliseconds(20));
        Assert.AreEqual(1, state.ScreenIndex);
        Assert.AreEqual(1, view.CurrentDisplayedScreen);

        ui.Click(ui.FindByTestId("screen-0"));
        for (int i = 0; i < 25; i++)
            ui.AdvanceTime(TimeSpan.FromMilliseconds(20));
        Assert.AreEqual(0, state.ScreenIndex);
        Assert.AreEqual(0, view.CurrentDisplayedScreen);
    }

    [TestMethod]
    public void CountertopCardHasOptionalRoundedNoteField()
    {
        var state = new AppState(new FakeDesktop()) { KitchenOpen = true };
        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();

        ui.Click(ui.FindByTestId("snap-" + state.Snapshots[0].Id));
        ui.RunUntilIdle();

        CountertopCard card = state.Cards[0];
        Assert.AreEqual(string.Empty, card.Note);
        Node noteField = ui.FindByTestId("note-" + card.Id);
        Assert.IsNotNull(noteField);

        ui.Click(noteField);
        ui.Type("keep palette");
        ui.RunUntilIdle();
        Assert.AreEqual("keep palette", card.Note);
    }

    [TestMethod]
    public void RefreshSystemSnapshotsCollectsRealItemsAndDeduplicatesWithoutMockSeeds()
    {
        var desktop = new FakeDesktop
        {
            ClipboardSequence = 1,
            NextClipboard = new ClipboardPayload("text", "Copied error", "NullRef at Line 12"),
        };
        desktop.RecentSnapshots.Add(new RecentSnapshotSeed("image", "Screenshot_01.png", @"C:\Users\test\Pictures\Screenshots\Screenshot_01.png", DateTimeOffset.Now));
        desktop.RecentSnapshots.Add(new RecentSnapshotSeed("file", "brief.pdf", @"C:\Users\test\Documents\brief.pdf", DateTimeOffset.Now.AddMinutes(-5)));

        var state = new AppState(desktop, seedMockData: false);
        Assert.AreEqual(0, state.Snapshots.Count, "no placeholder mock seeds in production mode");

        state.RefreshSystemSnapshots(includeClipboard: true);
        Assert.AreEqual(3, state.Snapshots.Count);

        // Re-refreshing with same sequence & paths must not duplicate items.
        state.RefreshSystemSnapshots(includeClipboard: true);
        Assert.AreEqual(3, state.Snapshots.Count);

        // New clipboard sequence captures automatically.
        desktop.ClipboardSequence = 2;
        desktop.NextClipboard = new ClipboardPayload("link", "https://example.org", "https://example.org");
        Assert.IsNotNull(state.CaptureClipboardIfChanged(notify: false));
        Assert.AreEqual(4, state.Snapshots.Count);
    }

    [TestMethod]
    public void ContextProximityFilterRanksActiveWindowAndCardNoteMatchesFirst()
    {
        var state = new AppState(new FakeDesktop(), seedMockData: false);
        state.Windows.Add(new WindowItem { Id = "w1", App = "Code", Title = "PosterRenderer.cs", Target = @"D:\repo\poster\PosterRenderer.cs", WasActive = true });
        SnapshotItem unrelated = state.AddSnapshot(SnapshotKind.Text, "Shopping list", "milk and bread");
        SnapshotItem matching = state.AddSnapshot(SnapshotKind.File, "PosterRenderer.tokens.json", @"D:\repo\poster\PosterRenderer.tokens.json");
        CountertopCard card = state.AddCard(CardSource.Window, "w1", "PosterRenderer.cs", "Code", 20, 20);
        card.Note = "check tokens";

        state.FilterIndex = 4;
        IReadOnlyList<SnapshotItem> ordered = state.VisibleSnapshots();
        Assert.AreEqual(matching.Id, ordered[0].Id, "proximity filter must float matching context snapshot first");

        KitchenDispatch dispatch = state.BuildDispatch();
        Assert.AreEqual(1, dispatch.Nodes.Count);
        Assert.AreEqual("check tokens", dispatch.Nodes[0].Note);
        Assert.AreEqual("PosterRenderer.cs", dispatch.ActiveWindowTitle);
    }
}
