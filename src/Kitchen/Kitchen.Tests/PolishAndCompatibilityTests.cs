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

        public bool TrySetClickThrough(nint handle, bool on) => true;
        public bool TrySetAlwaysOnTop(nint handle, bool on) => true;
        public bool TryEnableBlur(nint handle, uint tint) => true;
        public bool TryApplyFramelessOverlay(nint handle, bool hideFromTaskbar = false) => true;
        public bool TryGetCursorScreenPoint(out int x, out int y) { x = 0; y = 0; return false; }
        public bool TryGetWindowRect(nint handle, out int left, out int top, out int right, out int bottom) { left = top = right = bottom = 0; return false; }
        public bool TryMoveWindow(nint handle, int screenX, int screenY) => false;
        public float GetWindowScale(nint handle) => 1f;
        public (float X, float Y) GetPrimaryWorkAreaCorner(float windowWidth, float windowHeight, float margin = 24f) => (100f, 100f);
        public bool TryRegisterHotkey(string accelerator, Action callback) => false;
        public ClipboardPayload? ReadClipboard() => NextClipboard;
        public IReadOnlyList<WindowSnapshot> EnumerateWindows(bool includeThumbnails = true, int maxCount = 12) => Windows;
        public byte[]? CaptureWindowThumbnail(nint handle, int maxWidth = 240, int maxHeight = 135) => null;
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
}
