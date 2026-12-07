using System.Text;
using System.Text.Json.Nodes;
using Fuju;
using Fuju.Testing;
using Kitchen.Core;
using Kitchen.Platform;
using Kitchen.Views;

namespace Kitchen.Tests;

/// <summary>Covers full-text expandable FlowScreen replies, embedded Streamable HTTP MCP tools, and tiered Windows UIA inspection.</summary>
[TestClass]
public sealed class McpAndFlowExpandTests
{
    private sealed class McpFakeDesktop : IDesktopAdapter
    {
        public List<WindowSnapshot> Windows { get; } = [];
        public List<UiaElementInfo> Elements { get; } = [];

        public bool TrySetClickThrough(nint handle, bool on) => true;
        public bool TrySetAlwaysOnTop(nint handle, bool on) => true;
        public bool TryEnableBlur(nint handle, uint tint) => true;
        public bool TryApplyFramelessOverlay(nint handle, bool hideFromTaskbar = false, bool noActivate = false) => true;
        public bool TryDisableWindowTransitions(nint handle) => true;
        public bool TryEnsureWindowAbove(nint topHandle, nint belowHandle) => true;
        public bool TrySetEllipticRegion(nint handle, float logicalLeft, float logicalTop, float logicalRight, float logicalBottom, bool clear = false) => true;
        public bool TryGetCursorScreenPoint(out int x, out int y) { x = 0; y = 0; return false; }
        public bool TryGetWindowRect(nint handle, out int left, out int top, out int right, out int bottom)
        {
            left = 100; top = 80; right = 900; bottom = 680;
            return handle != 0;
        }
        public bool TryMoveWindow(nint handle, int screenX, int screenY) => false;
        public float GetWindowScale(nint handle) => 1f;
        public (float X, float Y) GetPrimaryWorkAreaCorner(float windowWidth, float windowHeight, float margin = 24f) => (100, 100);
        public bool TryRegisterHotkey(string accelerator, Action callback) => false;
        public ClipboardPayload? ReadClipboard() => null;
        public IReadOnlyList<WindowSnapshot> EnumerateWindows(bool includeThumbnails = true, int maxCount = 12) => Windows;
        public byte[]? CaptureWindowThumbnail(nint handle, int maxWidth = 240, int maxHeight = 135) => null;
        public byte[]? CaptureFileThumbnail(string path, int maxWidth = 240, int maxHeight = 160) => null;
        public uint GetClipboardSequenceNumber() => 0;
        public IReadOnlyList<RecentSnapshotSeed> CollectRecentSnapshots(int maxCount = 8) => [];
        public UiaInspectResult InspectWindowElements(nint handle, string? parentElementId = null, string? controlTypeFilter = null, string? query = null, int maxDepth = 4, int limit = 40, int offset = 0)
        {
            var filtered = Elements.Where(e => e.WindowHandle == handle).Skip(offset).Take(limit).ToList();
            return new UiaInspectResult(handle, filtered, Elements.Count, Elements.Count, false);
        }
        public bool TryResolveElement(string elementId, out UiaElementInfo? element)
        {
            element = Elements.FirstOrDefault(e => e.ElementId == elementId);
            return element is not null;
        }
        public bool TryOpenTerminal(string workingDirectory) => !string.IsNullOrWhiteSpace(workingDirectory);
        public bool TryOpenUrl(string url) => !string.IsNullOrWhiteSpace(url);
        public bool TryRevealPath(string path) => !string.IsNullOrWhiteSpace(path);
    }

    [TestMethod]
    public void LongAssistantReplyIsPreservedInFullAndExpandsFlowCard()
    {
        var state = new AppState(new McpFakeDesktop(), seedMockData: false);
        using var engine = new CodexAppServerEngine(state);
        var round = new RoundInfo { Index = 1, Goal = "Identify photo" };
        state.Rounds.Add(round);
        engine.AttachRoundForTest(round);

        string longReply = string.Join(" ", Enumerable.Range(1, 35).Select(i => $"Detail-segment-{i}-complete-text"));
        string jsonLine = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = "item/completed",
            ["params"] = new JsonObject
            {
                ["item"] = new JsonObject
                {
                    ["id"] = "msg-1",
                    ["type"] = "agentMessage",
                    ["text"] = longReply,
                },
            },
        }.ToJsonString();

        engine.HandleServerLine(jsonLine);
        Assert.AreEqual(1, round.Steps.Count);
        Assert.AreEqual(longReply, round.Steps[0].Detail, "assistant reply must never be truncated");

        using UITest ui = UITest.Mount(() => new FlowScreen(state), new Size(920, 620));
        ui.RunUntilIdle();

        Node sendBtn = ui.FindByTestId("send-" + round.Steps[0].Id);
        // Walk up to the StepRow card container (Header Row -> StepRow Column)
        Node? card = sendBtn.Parent?.Parent?.Parent;
        Assert.IsNotNull(card);
        Assert.IsTrue(card.Bounds.Height > 85f, $"expected wrapped multi-line card to expand vertically, got height={card.Bounds.Height}");
    }

    [TestMethod]
    public async Task McpServerExposesTieredDesktopInspectionAndResolvesElementIntoSpotlight()
    {
        var desktop = new McpFakeDesktop();
        nint winHwnd = new(0x1A2B);
        desktop.Windows.Add(new WindowSnapshot("hwnd-1A2B", "Photoshop", "poster.psd", "Photoshop", true, winHwnd, null, 1600, 900));
        desktop.Elements.Add(new UiaElementInfo("el-99", winHwnd, "button", "Layer Mask", "btnMask", true, 2, 412, 620, 36, 32, false));

        var state = new AppState(desktop, seedMockData: false);
        using var mcp = new KitchenMcpServer(state);
        string url = mcp.EnsureStarted();

        using var http = new HttpClient();
        var initReq = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = 1,
            ["method"] = "initialize",
            ["params"] = new JsonObject(),
        };
        using var initResp = await http.PostAsync(url, new StringContent(initReq.ToJsonString(), Encoding.UTF8, "application/json"));
        Assert.AreEqual(System.Net.HttpStatusCode.OK, initResp.StatusCode);
        string initText = await initResp.Content.ReadAsStringAsync();
        Assert.IsTrue(initText.Contains("kitchen_desktop"));

        string? listReply = mcp.HandleJsonRpc("""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");
        Assert.IsNotNull(listReply);
        Assert.IsTrue(listReply.Contains("desktop_list_windows"));
        Assert.IsTrue(listReply.Contains("desktop_inspect_window"));
        Assert.IsTrue(listReply.Contains("spotlight_show"));

        string? winsReply = mcp.HandleJsonRpc("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"desktop_list_windows","arguments":{}}}""");
        Assert.IsNotNull(winsReply);
        Assert.IsTrue(winsReply.Contains("hwnd-1A2B"));

        string? inspectReply = mcp.HandleJsonRpc("""{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"desktop_inspect_window","arguments":{"window_id":"hwnd-1A2B","control_type":"button"}}}""");
        Assert.IsNotNull(inspectReply);
        Assert.IsTrue(inspectReply.Contains("el-99"));
        Assert.IsTrue(inspectReply.Contains("Layer Mask"));

        string? spotReply = mcp.HandleJsonRpc("""{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"spotlight_show","arguments":{"targets":[{"element_id":"el-99","title":"Click Mask","instruction":"Click the Layer Mask icon"}]}}}""");
        Assert.IsNotNull(spotReply);
        Assert.IsTrue(state.SpotlightOpen);
        Assert.AreEqual(1, state.Spotlights.Count);
        Assert.AreEqual(412f, state.Spotlights[0].X);
        Assert.AreEqual(620f, state.Spotlights[0].Y);
        Assert.IsTrue(state.Spotlights[0].IsScreenPixels);

        _ = mcp.HandleJsonRpc("""{"jsonrpc":"2.0","id":6,"method":"tools/call","params":{"name":"spotlight_clear","arguments":{}}}""");
        Assert.IsFalse(state.SpotlightOpen);
    }

    [TestMethod]
    public void LiveWindowsUiaInspectReturnsBoundedElementsWithoutThrowing()
    {
        if (!OperatingSystem.IsWindows())
            return;

        IReadOnlyList<WindowSnapshot> wins = WindowsDesktop.Instance.EnumerateWindows(includeThumbnails: false, maxCount: 4);
        if (wins.Count == 0 || wins[0].Handle == 0)
            return;

        UiaInspectResult res = WindowsDesktop.Instance.InspectWindowElements(wins[0].Handle, maxDepth: 2, limit: 10);
        Assert.IsTrue(res.Elements.Count <= 10);
    }
}
