using Fuju;
using Fuju.Imaging;
using Kitchen.Platform;

namespace Kitchen.Core;

/// <summary>An item being dragged from the top window bar or bottom snapshot drawer onto the countertop.</summary>
public sealed record DragPayload(
    CardSource Source,
    string SourceId,
    string Title,
    string Subtitle,
    SnapshotKind Kind,
    float AspectRatio,
    ImageSource? PreviewImage,
    string BodyPreview);

/// <summary>A pending bezier connection waiting for the user to pick a verb at its midpoint.</summary>
public sealed record PendingVerbChoice(string FromId, string ToId, float MidX, float MidY);

/// <summary>
/// Everything the two windows share: collected snapshots, open desktop windows, countertop cards &amp; verb edges,
/// live drag/wire gestures, and the running controller state.
/// </summary>
public sealed partial class AppState : Observable
{
    internal nint PetHandle { get; set; }
    internal SynchronizationContext? UiSync { get; set; }
    internal nint KitchenHandle { get; set; }
    internal Func<Task>? KitchenExitRequested { get; set; }

    /// <summary>Summons the kitchen overlay immediately, then lazily diffs external browser tabs in the background.</summary>
    public void OpenKitchen()
    {
        RefreshDesktopWindows(includeThumbnails: true);
        RefreshSystemSnapshots(includeClipboard: true);
        KitchenOpen = true;
        _ = RefreshCapturedBrowserTabsAsync(showLoading: RightPanelOpen && RightPanelTab == 2);
    }

    /// <summary>Closes the kitchen via its exit animation when hosted in a desktop window, or immediately in headless mode.</summary>
    public void RequestCloseKitchen()
    {
        if (!KitchenOpen)
            return;
        if (KitchenExitRequested is { } exit)
            _ = exit();
        else
            KitchenOpen = false;
    }

    private int _nextId;
    private int _zCounter;
    private uint _lastClipboardSeq;
    private CancellationTokenSource? _toastCts;

    /// <summary>Whether the kitchen curtain is down.</summary>
    [State] public partial bool KitchenOpen { get; set; }

    /// <summary>0 is the prep screen, 1 the flow screen.</summary>
    [State] public partial int ScreenIndex { get; set; }

    /// <summary>The verb picked from the rail, waiting for two cards.</summary>
    [State] public partial VerbKind? ActiveVerb { get; set; }

    /// <summary>The first card picked while a rail verb is active.</summary>
    [State] public partial string? PendingFromId { get; set; }

    /// <summary>Which tray filter is showing: 0 all, 1 time, 2 round, 3 kind, 4 proximity.</summary>
    [State] public partial int FilterIndex { get; set; }

    /// <summary>Optional short intent entered in the countertop's minimal intent bar.</summary>
    [State] public partial string ShortIntent { get; set; } = string.Empty;

    /// <summary>Whether the pet's inline steer input is expanded.</summary>
    [State] public partial bool SteerOpen { get; set; }

    /// <summary>Draft text in the pet's inline steer input.</summary>
    [State] public partial string SteerDraft { get; set; } = string.Empty;

    /// <summary>Whether a run is in flight.</summary>
    [State] public partial bool Running { get; set; }

    /// <summary>The traffic light the pet and the bubble show.</summary>
    [State] public partial TrafficLight Traffic { get; set; }

    /// <summary>Human-readable reason shown when waiting for red-light approval.</summary>
    [State] public partial string ApprovalReason { get; set; } = string.Empty;

    /// <summary>How far the yellow countdown has gone, 0 to 1.</summary>
    [State] public partial float YellowProgress { get; set; }

    /// <summary>The line the pet says now, already in the user's language.</summary>
    [State] public partial string Bubble { get; set; } = string.Empty;

    /// <summary>What the run is for, as one short line.</summary>
    [State] public partial string Goal { get; set; } = string.Empty;

    /// <summary>Whether the countertop is throwing its cards at the pet.</summary>
    [State] public partial bool Firing { get; set; }

    /// <summary>Transient status toast shown cleanly inside the kitchen curtain.</summary>
    [State] public partial string Toast { get; set; } = string.Empty;

    // ---- Model question & output display / reply state ----

    /// <summary>Pending question request from the active agent, awaiting user answer (can be temporarily collapsed).</summary>
    [State] public partial AgentQuestionRequest? PendingQuestion { get; set; }

    /// <summary>True when the user temporarily minimized the question card to finish other work first.</summary>
    [State] public partial bool QuestionCollapsed { get; set; }

    /// <summary>Bumped whenever draft answers for the pending question change.</summary>
    [State] public partial int QuestionDraftVersion { get; set; }

    /// <summary>Draft answers keyed by question item id.</summary>
    public Dictionary<string, string> QuestionAnswers { get; } = new(StringComparer.Ordinal);

    /// <summary>Full latest assistant output text (preserved after turn completion for review/reply).</summary>
    [State] public partial string LatestOutput { get; set; } = string.Empty;

    /// <summary>True while the latest assistant output is actively streaming.</summary>
    [State] public partial bool OutputStreaming { get; set; }

    /// <summary>True when the output card is active (either expanded or collapsed to its reopen pill).</summary>
    [State] public partial bool OutputCardOpen { get; set; }

    /// <summary>True when the user temporarily minimized the output card to a compact pill.</summary>
    [State] public partial bool OutputCollapsed { get; set; }

    /// <summary>True when the output card body is expanded to show full scrollable text.</summary>
    [State] public partial bool OutputExpanded { get; set; }

    /// <summary>True when the inline reply input inside the output card is open.</summary>
    [State] public partial bool OutputReplyOpen { get; set; }

    /// <summary>Draft follow-up reply text in the output card.</summary>
    [State] public partial string OutputReplyDraft { get; set; } = string.Empty;

    /// <summary>Draft quick-reply / prompt text in the FlowScreen bottom bar.</summary>
    [State] public partial string FlowReplyDraft { get; set; } = string.Empty;

    public string GetQuestionAnswer(string questionId) =>
        QuestionAnswers.TryGetValue(questionId, out string? v) ? v : string.Empty;

    public void SetQuestionAnswer(string questionId, string answer)
    {
        QuestionAnswers[questionId] = answer;
        QuestionDraftVersion++;
    }

    public void PresentQuestion(AgentQuestionRequest request)
    {
        QuestionAnswers.Clear();
        PendingQuestion = request;
        QuestionCollapsed = false;
        QuestionDraftVersion++;
    }

    public void SubmitPendingQuestion()
    {
        if (PendingQuestion is not { } req)
            return;

        var snapshot = new Dictionary<string, string>(QuestionAnswers, StringComparer.Ordinal);
        string reqId = req.RequestId;
        PendingQuestion = null;
        QuestionCollapsed = false;
        QuestionAnswers.Clear();
        QuestionDraftVersion++;
        Engine.AnswerQuestion(reqId, snapshot);
    }

    public void DismissPendingQuestion()
    {
        if (PendingQuestion is not { } req)
            return;

        string reqId = req.RequestId;
        PendingQuestion = null;
        QuestionCollapsed = false;
        QuestionAnswers.Clear();
        QuestionDraftVersion++;
        Engine.DismissQuestion(reqId);
    }

    public void UpdateLatestOutput(string text, bool streaming)
    {
        LatestOutput = text;
        OutputStreaming = streaming;
        if (!string.IsNullOrWhiteSpace(text))
            OutputCardOpen = true;
    }

    public void CloseOutputCard()
    {
        OutputCardOpen = false;
        OutputCollapsed = false;
        OutputExpanded = false;
        OutputReplyOpen = false;
        OutputReplyDraft = string.Empty;
    }

    public SnapshotItem? SaveOutputAsSnapshot()
    {
        string body = LatestOutput.Trim();
        if (body.Length == 0)
            return null;

        string firstLine = body.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? body;
        string title = firstLine.Length > 36 ? firstLine[..36] + "…" : firstLine;
        SnapshotItem item = AddSnapshot(SnapshotKind.Text, title, body);
        Notify(I18n.T("output.saved_snapshot"));
        return item;
    }

    public void SubmitOutputReply()
    {
        string text = OutputReplyDraft.Trim();
        if (text.Length == 0)
            return;

        OutputReplyDraft = string.Empty;
        OutputReplyOpen = false;
        OutputCollapsed = false;
        Engine.Reply(text);
    }

    public void SubmitFlowReply(string? preset = null)
    {
        string text = (preset ?? FlowReplyDraft).Trim();
        if (text.Length == 0)
            return;

        if (preset is null)
            FlowReplyDraft = string.Empty;
        Engine.Reply(text);
    }

    // ---- Cross-zone drag-to-countertop state ----

    /// <summary>Non-null while dragging a window or snapshot chip toward the countertop.</summary>
    [State] public partial DragPayload? ActiveDrag { get; set; }

    /// <summary>Current pointer X in kitchen window logical coordinates during a cross-zone drag.</summary>
    [State] public partial float DragWindowX { get; set; }

    /// <summary>Current pointer Y in kitchen window logical coordinates during a cross-zone drag.</summary>
    [State] public partial float DragWindowY { get; set; }

    /// <summary>Current countertop bounds in kitchen window coordinates, updated by PrepScreen.</summary>
    public Rect CountertopBoundsInWindow { get; set; }
    internal Func<Rect>? LiveCountertopBounds { get; set; }
    internal Func<(Rect ViewportBounds, Rect SurfaceBounds)>? LiveCanvasGeometry { get; set; }
    internal Action? ResetCanvasViewRequested { get; set; }
    internal Action? FireRequested { get; set; }

    /// <summary>Countertop canvas zoom factor (0.35..2.4).</summary>
    [State] public partial float CanvasZoom { get; set; } = 1f;

    /// <summary>Countertop canvas pan X offset.</summary>
    [State] public partial float CanvasPanX { get; set; }

    /// <summary>Countertop canvas pan Y offset.</summary>
    [State] public partial float CanvasPanY { get; set; }

    /// <summary>True while Space is held over the canvas for drag-panning.</summary>
    [State] public partial bool CanvasSpacePanning { get; set; }

    /// <summary>User-adjustable height of the embedded WebView viewport in the right Browser tab.</summary>
    [State] public partial float WebViewHeight { get; set; } = 168f;

    /// <summary>Whether the embedded WebView viewport is expanded to take most of the Browser tab height.</summary>
    [State] public partial bool WebViewExpanded { get; set; }

    /// <summary>True while dragging a panel or WebView resize splitter so native child HWNDs yield immediately.</summary>
    [State] public partial bool PanelResizing { get; set; }

    /// <summary>Optional custom verb text when VerbKind.Custom is picked on the left rail.</summary>
    [State] public partial string CustomRailVerb { get; set; } = string.Empty;

    /// <summary>Edge id currently being renamed inline via double-click, or null.</summary>
    [State] public partial string? EditingEdgeId { get; set; }

    /// <summary>Draft text while double-click editing an edge verb.</summary>
    [State] public partial string EditingEdgeDraft { get; set; } = string.Empty;

    /// <summary>Draft custom verb text inside the inline midpoint wire popover.</summary>
    [State] public partial string InlinePopoverCustomDraft { get; set; } = string.Empty;

    /// <summary>Resets countertop zoom to 100% and pan back to origin.</summary>
    public void ResetCanvasView()
    {
        CanvasZoom = 1f;
        CanvasPanX = 0f;
        CanvasPanY = 0f;
        ResetCanvasViewRequested?.Invoke();
    }

    // ---- Direct edge-port bezier wiring state ----

    /// <summary>Non-null while dragging a live wire out from a card's port.</summary>
    [State] public partial string? WiringFromCardId { get; set; }

    /// <summary>Current wire tip X in countertop local coordinates.</summary>
    [State] public partial float WiringTipX { get; set; }

    /// <summary>Current wire tip Y in countertop local coordinates.</summary>
    [State] public partial float WiringTipY { get; set; }

    /// <summary>Target card currently hovered &amp; magnetized under a dragged wire.</summary>
    [State] public partial string? WiringHoverCardId { get; set; }

    /// <summary>Non-null after releasing a wire on a target card: shows the inline verb popover at midpoint.</summary>
    [State] public partial PendingVerbChoice? PendingVerbPopover { get; set; }

    // ---- Version signals ----

    /// <summary>Bumped whenever the steps of the current round change.</summary>
    [State] public partial int StepsVersion { get; set; }

    /// <summary>Bumped whenever card positions, z-order, or edges change.</summary>
    [State] public partial int LayoutVersion { get; set; }

    /// <summary>Bumped when snapshot metadata (like Used) mutates so tray order refreshes.</summary>
    [State] public partial int SnapshotsVersion { get; set; }

    /// <summary>Snapshots collected so far, newest first.</summary>
    public StateList<SnapshotItem> Snapshots { get; } = [];

    /// <summary>Windows the machine has open.</summary>
    public StateList<WindowItem> Windows { get; } = [];

    /// <summary>Cards on the countertop.</summary>
    public StateList<CountertopCard> Cards { get; } = [];

    /// <summary>Lines between cards.</summary>
    public StateList<VerbEdge> Edges { get; } = [];

    /// <summary>Every round fired so far.</summary>
    public StateList<RoundInfo> Rounds { get; } = [];

    /// <summary>The round in flight, or null.</summary>
    public RoundInfo? CurrentRound => Rounds.Count == 0 ? null : Rounds[^1];

    /// <summary>The desktop adapter that enumerates real windows, thumbnails, and clipboard.</summary>
    public IDesktopAdapter Desktop { get; }

    public AppState(IDesktopAdapter? desktop = null, bool seedMockData = true)
    {
        Desktop = desktop ?? WindowsDesktop.Instance;
        InitializeEngines(seedMockData);
        if (seedMockData)
            SeedInitialData();
    }

    /// <summary>Refreshes the top bar from real desktop windows when available; preserves aspect ratio per window.</summary>
    public int RefreshDesktopWindows(bool includeThumbnails = true)
    {
        IReadOnlyList<WindowSnapshot> real = Desktop.EnumerateWindows(includeThumbnails, maxCount: 18);
        if (real.Count == 0)
            return Windows.Count;

        var items = new List<WindowItem>(real.Count);
        foreach (WindowSnapshot w in real)
        {
            ImageSource? preview = w.ThumbnailPng is { Length: > 0 } bytes
                ? ImageSource.FromBytes(bytes, "win-" + w.Id)
                : null;
            float ratio = w.PixelHeight > 0
                ? Math.Clamp((float)w.PixelWidth / w.PixelHeight, 0.72f, 2.6f)
                : 16f / 9f;

            items.Add(new WindowItem
            {
                Id = w.Id,
                App = w.App,
                Title = w.Title,
                Target = w.Target,
                WasActive = w.IsActive,
                Handle = w.Handle,
                AspectRatio = ratio,
                PreviewImage = preview,
            });
        }

        Windows.ReplaceAll(items);
        return items.Count;
    }

    /// <summary>Reads the system clipboard and turns whatever is on it into a snapshot card.</summary>
    public SnapshotItem? CaptureClipboard(bool notify = true)
    {
        uint seq = Desktop.GetClipboardSequenceNumber();
        if (seq != 0)
            _lastClipboardSeq = seq;

        ClipboardPayload? payload = Desktop.ReadClipboard();
        if (payload is null)
        {
            if (notify)
                Notify(I18n.T("toast.clipboard_empty"));
            return null;
        }

        SnapshotKind kind = payload.Kind switch
        {
            "image" => SnapshotKind.Image,
            "file" => SnapshotKind.File,
            "link" => SnapshotKind.Link,
            _ => SnapshotKind.Text,
        };

        ImageSource? preview = payload.ImagePng is { Length: > 0 } bytes
            ? ImageSource.FromBytes(bytes, "clip-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())
            : null;

        SnapshotItem snap = AddSnapshot(kind, payload.Title, payload.TextBody, preview);
        if (notify)
            Notify(I18n.T("pet.pasted", snap.Title));
        return snap;
    }

    /// <summary>Captures the clipboard only if the OS clipboard sequence counter changed since the last read.</summary>
    public SnapshotItem? CaptureClipboardIfChanged(bool notify = false)
    {
        uint seq = Desktop.GetClipboardSequenceNumber();
        if (seq == 0 || seq == _lastClipboardSeq)
            return null;
        _lastClipboardSeq = seq;
        return CaptureClipboard(notify);
    }

    /// <summary>Refreshes the snapshot tray from real OS screenshots, recent files, and latest clipboard changes.</summary>
    public int RefreshSystemSnapshots(bool includeClipboard = true)
    {
        if (includeClipboard)
            _ = CaptureClipboardIfChanged(notify: false);

        foreach (RecentSnapshotSeed seed in Desktop.CollectRecentSnapshots(8))
        {
            SnapshotKind kind = seed.Kind == "image" ? SnapshotKind.Image : SnapshotKind.File;
            ImageSource? preview = seed.ThumbnailBytes is { Length: > 0 } bytes
                ? ImageSource.FromBytes(bytes, "recent-" + seed.Title + "-" + seed.At.ToUnixTimeMilliseconds())
                : (kind == SnapshotKind.Image && File.Exists(seed.Path) ? ImageSource.File(seed.Path) : null);
            AddSnapshot(kind, seed.Title, seed.Path, preview, seed.At);
        }

        return Snapshots.Count;
    }

    /// <summary>Turns a dropped or pasted file path into a snapshot with a real image or OS Shell thumbnail.</summary>
    public SnapshotItem AddDroppedFile(string path, string name)
    {
        bool isImg = name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".webp", StringComparison.OrdinalIgnoreCase);

        ImageSource? preview = isImg && File.Exists(path) ? ImageSource.File(path) : null;
        if (preview is null && Desktop.CaptureFileThumbnail(path) is { Length: > 0 } thumb)
            preview = ImageSource.FromBytes(thumb, "file-" + name + "-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

        SnapshotKind kind = Directory.Exists(path) ? SnapshotKind.Folder : (isImg ? SnapshotKind.Image : SnapshotKind.File);

        return AddSnapshot(kind, name, path, preview);
    }

    /// <summary>Adds a snapshot at the front, unless an identical one is already there.</summary>
    public SnapshotItem AddSnapshot(SnapshotKind kind, string title, string body = "", ImageSource? preview = null, DateTimeOffset? at = null)
    {
        foreach (SnapshotItem existing in Snapshots)
        {
            if (existing.Kind == kind && existing.Title == title && existing.Body == body && (preview is null || body.Length > 0))
                return existing;
        }

        var item = new SnapshotItem
        {
            Id = NextId("snap"),
            Kind = kind,
            Title = title,
            Body = body,
            At = at ?? DateTimeOffset.Now,
            PreviewImage = preview,
        };
        Snapshots.Insert(0, item);
        SnapshotsVersion++;
        return item;
    }

    /// <summary>Puts a card on the countertop at a point of its working area (or repositions it if already present).</summary>
    public CountertopCard AddCard(
        CardSource source,
        string sourceId,
        string title,
        string subtitle,
        float x,
        float y,
        SnapshotKind kind = SnapshotKind.Text,
        ImageSource? preview = null,
        float aspectRatio = 1.6f,
        string bodyPreview = "")
    {
        foreach (CountertopCard existing in Cards)
        {
            if (existing.Source == source && existing.SourceId == sourceId)
            {
                bool sameContent = kind != SnapshotKind.Link
                    || (string.Equals(existing.Title, title, StringComparison.Ordinal)
                        && string.Equals(existing.BodyPreview, bodyPreview, StringComparison.Ordinal));
                if (sameContent)
                {
                    existing.X = Math.Max(12f, x);
                    existing.Y = Math.Max(12f, y);
                    existing.ZOrder = ++_zCounter;
                    if (preview is not null && existing.PreviewImage is null)
                        existing.PreviewImage = preview;
                    LayoutVersion++;
                    return existing;
                }
            }
        }

        var card = new CountertopCard
        {
            Id = NextId("card"),
            Source = source,
            SourceId = sourceId,
            Title = title,
            Subtitle = subtitle,
            BodyPreview = bodyPreview,
            Kind = kind,
            AspectRatio = Math.Clamp(aspectRatio, 0.85f, 2.3f),
            PreviewImage = preview,
            X = Math.Max(12f, x),
            Y = Math.Max(12f, y),
            ZOrder = ++_zCounter,
        };
        Cards.Add(card);
        LayoutVersion++;
        return card;
    }

    /// <summary>Brings a card to the front of the countertop z-stack.</summary>
    public void BringToFront(CountertopCard card)
    {
        card.ZOrder = ++_zCounter;
        LayoutVersion++;
    }

    /// <summary>Computes a clean non-overlapping placement for click-to-add.</summary>
    public (float X, float Y) NextCardPosition()
    {
        int index = Cards.Count;
        float x = 56f + ((index % 4) * 236f);
        float y = 36f + ((index / 4) * 204f);
        return (x, y);
    }

    /// <summary>Starts a cross-zone drag from a top window chip or bottom snapshot tile.</summary>
    public void BeginExternalDrag(DragPayload payload, Point windowPosition)
    {
        ActiveDrag = payload;
        DragWindowX = windowPosition.X;
        DragWindowY = windowPosition.Y;
    }

    /// <summary>Updates the floating drag ghost coordinate.</summary>
    public void UpdateExternalDrag(Point windowPosition)
    {
        DragWindowX = windowPosition.X;
        DragWindowY = windowPosition.Y;
    }

    /// <summary>Finishes a cross-zone drag: drops the card at the exact pointer position if inside the countertop.</summary>
    public bool EndExternalDrag(Point windowPosition)
    {
        DragPayload? payload = ActiveDrag;
        ActiveDrag = null;
        if (payload is null)
            return false;

        Rect viewport = LiveCountertopBounds?.Invoke() is { Width: > 0, Height: > 0 } live
            ? live
            : CountertopBoundsInWindow;
        Rect surface = viewport;
        if (LiveCanvasGeometry is { } geomFn)
        {
            (Rect vp, Rect surf) = geomFn();
            if (vp.Width > 0 && vp.Height > 0)
                viewport = vp;
            if (surf.Width > 0 && surf.Height > 0)
                surface = surf;
        }

        bool inside = viewport.Width > 0 && viewport.Height > 0
            && windowPosition.X >= viewport.X && windowPosition.X <= viewport.X + viewport.Width
            && windowPosition.Y >= viewport.Y && windowPosition.Y <= viewport.Y + viewport.Height;

        if (!inside)
            return false;

        ScreenIndex = 0;
        float zoom = Math.Clamp(CanvasZoom, 0.35f, 2.4f);
        float cardW = ComputeCardWidth(payload.AspectRatio);
        const float CardH = 186f;
        float worldW = Math.Max(viewport.Width / zoom, surface.Width / zoom);
        float worldH = Math.Max(viewport.Height / zoom, surface.Height / zoom);
        float localX = Math.Clamp(((windowPosition.X - surface.X) / zoom) - (cardW * 0.5f), 12f, Math.Max(12f, worldW - cardW - 12f));
        float localY = Math.Clamp(((windowPosition.Y - surface.Y) / zoom) - (CardH * 0.5f), 12f, Math.Max(12f, worldH - CardH - 12f));

        AddCard(payload.Source, payload.SourceId, payload.Title, payload.Subtitle, localX, localY, payload.Kind, payload.PreviewImage, payload.AspectRatio, payload.BodyPreview);
        Notify(I18n.T("toast.added_card", payload.Title));
        return true;
    }

    /// <summary>Computes a countertop card's logical width from its preview aspect ratio (height stays uniform).</summary>
    public static float ComputeCardWidth(float aspectRatio) =>
        Math.Clamp((96f * Math.Clamp(aspectRatio, 0.85f, 2.2f)) + 16f, 156f, 248f);

    /// <summary>Starts dragging a bezier wire from a card's connection port.</summary>
    public void BeginWire(CountertopCard fromCard, float tipX, float tipY)
    {
        PendingVerbPopover = null;
        PendingFromId = null;
        WiringFromCardId = fromCard.Id;
        WiringTipX = tipX;
        WiringTipY = tipY;
        WiringHoverCardId = null;
        LayoutVersion++;
    }

    /// <summary>Updates the live wire tip and detects magnetized target cards under the pointer.</summary>
    public void UpdateWire(float tipX, float tipY)
    {
        WiringTipX = tipX;
        WiringTipY = tipY;
        WiringHoverCardId = HitTestCardAt(tipX, tipY, excludeId: WiringFromCardId)?.Id;
        LayoutVersion++;
    }

    /// <summary>Completes a wire drag: if released over another card, either links directly (if a rail verb is active) or opens the inline verb picker at the midpoint.</summary>
    public void EndWire(float tipX, float tipY)
    {
        string? fromId = WiringFromCardId;
        WiringFromCardId = null;
        WiringHoverCardId = null;

        if (fromId is null)
            return;

        CountertopCard? target = HitTestCardAt(tipX, tipY, excludeId: fromId);
        if (target is null)
        {
            LayoutVersion++;
            return;
        }

        if (ActiveVerb is { } railVerb)
        {
            string label = railVerb == VerbKind.Custom ? CustomRailVerb.Trim() : string.Empty;
            VerbKind effective = railVerb == VerbKind.Custom && label.Length == 0 ? VerbKind.Link : railVerb;
            if (AddEdge(fromId, target.Id, effective, label) is not null)
                Notify(I18n.T("toast.linked", FormatEdgeLabel(effective, label)));
            ActiveVerb = null;
            LayoutVersion++;
            return;
        }

        CountertopCard? fromCard = FindCard(fromId);
        if (fromCard is null)
            return;

        float fromW = ComputeCardWidth(fromCard.AspectRatio);
        float midX = ((fromCard.X + fromW) + target.X) * 0.5f;
        float midY = ((fromCard.Y + 74f) + (target.Y + 74f)) * 0.5f;
        InlinePopoverCustomDraft = string.Empty;
        PendingVerbPopover = new PendingVerbChoice(fromId, target.Id, midX, midY);
        LayoutVersion++;
    }

    /// <summary>Applies the verb (or optional custom text / plain arrow) picked from the inline midpoint popover.</summary>
    public void CommitPendingWire(VerbKind verb, string customLabel = "")
    {
        PendingVerbChoice? pending = PendingVerbPopover;
        PendingVerbPopover = null;
        InlinePopoverCustomDraft = string.Empty;
        if (pending is null)
            return;

        string trimmed = customLabel.Trim();
        VerbKind effective = verb == VerbKind.Custom && trimmed.Length == 0 ? VerbKind.Link : verb;
        if (AddEdge(pending.FromId, pending.ToId, effective, trimmed) is not null)
            Notify(I18n.T("toast.linked", FormatEdgeLabel(effective, trimmed)));
        LayoutVersion++;
    }

    public static string FormatEdgeLabel(VerbKind verb, string customLabel)
    {
        if (!string.IsNullOrWhiteSpace(customLabel))
            return customLabel.Trim();
        if (verb == VerbKind.Link)
            return "->";
        return I18n.T("verbs." + verb.ToString().ToLowerInvariant());
    }

    /// <summary>Finds the topmost card whose bounding box contains (x, y) in countertop local coordinates.</summary>
    public CountertopCard? HitTestCardAt(float x, float y, string? excludeId = null)
    {
        CountertopCard? best = null;
        int bestZ = int.MinValue;
        const float CardH = 148f;

        foreach (CountertopCard card in Cards)
        {
            if (card.Id == excludeId)
                continue;
            float w = ComputeCardWidth(card.AspectRatio);
            if (x >= card.X - 10f && x <= card.X + w + 10f && y >= card.Y - 10f && y <= card.Y + CardH + 10f)
            {
                if (card.ZOrder >= bestZ)
                {
                    best = card;
                    bestZ = card.ZOrder;
                }
            }
        }

        return best;
    }

    /// <summary>Looks up a countertop card by id.</summary>
    public CountertopCard? FindCard(string id)
    {
        foreach (CountertopCard card in Cards)
        {
            if (card.Id == id)
                return card;
        }

        return null;
    }

    /// <summary>Links two cards with a directional verb or plain arrow (supports bidirectional A->B and B->A).</summary>
    public VerbEdge? AddEdge(string fromId, string toId, VerbKind verb, string customLabel = "")
    {
        if (fromId == toId)
            return null;
        string trimmed = customLabel.Trim();
        VerbKind effective = verb == VerbKind.Custom && trimmed.Length == 0 ? VerbKind.Link : verb;
        foreach (VerbEdge edge in Edges)
        {
            if (edge.FromId == fromId
                && edge.ToId == toId
                && edge.Verb == effective
                && string.Equals(edge.CustomLabel, trimmed, StringComparison.Ordinal))
            {
                return null;
            }
        }

        var item = new VerbEdge
        {
            Id = NextId("edge"),
            FromId = fromId,
            ToId = toId,
            Verb = effective,
            CustomLabel = trimmed,
        };
        Edges.Add(item);
        LayoutVersion++;
        return item;
    }

    /// <summary>Opens inline verb text editing on an existing edge.</summary>
    public void BeginEditEdge(VerbEdge edge)
    {
        EditingEdgeId = edge.Id;
        EditingEdgeDraft = !string.IsNullOrWhiteSpace(edge.CustomLabel)
            ? edge.CustomLabel
            : (edge.Verb == VerbKind.Link ? string.Empty : I18n.T("verbs." + edge.Verb.ToString().ToLowerInvariant()));
        LayoutVersion++;
    }

    /// <summary>Commits an edited edge label; empty text turns the edge into a plain directional arrow (->).</summary>
    public void CommitEditEdge(VerbEdge edge, string text)
    {
        string trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            edge.Verb = VerbKind.Link;
            edge.CustomLabel = string.Empty;
        }
        else
        {
            edge.Verb = VerbKind.Custom;
            edge.CustomLabel = trimmed;
        }

        EditingEdgeId = null;
        EditingEdgeDraft = string.Empty;
        LayoutVersion++;
    }

    public void CancelEditEdge()
    {
        EditingEdgeId = null;
        EditingEdgeDraft = string.Empty;
        LayoutVersion++;
    }

    /// <summary>Removes one edge from the countertop.</summary>
    public void RemoveEdge(VerbEdge edge)
    {
        if (EditingEdgeId == edge.Id)
            EditingEdgeId = null;
        Edges.Remove(edge);
        LayoutVersion++;
    }

    /// <summary>Removes a card and every line that touched it.</summary>
    public void RemoveCard(CountertopCard card)
    {
        for (int i = Edges.Count - 1; i >= 0; i--)
        {
            if (Edges[i].FromId == card.Id || Edges[i].ToId == card.Id)
                Edges.RemoveAt(i);
        }

        if (PendingFromId == card.Id)
            PendingFromId = null;
        if (PendingVerbPopover is { } pop && (pop.FromId == card.Id || pop.ToId == card.Id))
            PendingVerbPopover = null;

        Cards.Remove(card);
        LayoutVersion++;
    }

    /// <summary>Clears every card and edge from the countertop without deleting snapshots.</summary>
    public void ClearCountertop()
    {
        Edges.Clear();
        Cards.Clear();
        PendingFromId = null;
        PendingVerbPopover = null;
        ActiveVerb = null;
        LayoutVersion++;
    }

    /// <summary>Picks a verb from the rail; picking the same one again drops it.</summary>
    public void PickVerb(VerbKind verb)
    {
        ActiveVerb = ActiveVerb == verb ? null : verb;
        PendingFromId = null;
        PendingVerbPopover = null;
    }

    /// <summary>A card was clicked: while a rail verb waits, this is the first or the second end of a line.</summary>
    public void ClickCard(CountertopCard card)
    {
        BringToFront(card);
        PendingVerbPopover = null;
        if (ActiveVerb is not { } verb)
            return;
        if (PendingFromId is null)
        {
            PendingFromId = card.Id;
            return;
        }

        if (PendingFromId == card.Id)
        {
            PendingFromId = null;
            return;
        }

        string label = verb == VerbKind.Custom ? CustomRailVerb.Trim() : string.Empty;
        VerbKind effective = verb == VerbKind.Custom && label.Length == 0 ? VerbKind.Link : verb;
        if (AddEdge(PendingFromId, card.Id, effective, label) is not null)
            Notify(I18n.T("toast.linked", FormatEdgeLabel(effective, label)));

        PendingFromId = null;
        ActiveVerb = null;
    }

    /// <summary>Marks every snapshot currently on the countertop as used so it sinks to the end of the tray.</summary>
    public void MarkCardsUsed()
    {
        bool changed = false;
        foreach (CountertopCard card in Cards)
        {
            if (card.Source != CardSource.Snapshot)
                continue;
            foreach (SnapshotItem snapshot in Snapshots)
            {
                if (snapshot.Id == card.SourceId && !snapshot.Used)
                {
                    snapshot.Used = true;
                    changed = true;
                }
            }
        }

        if (changed)
            SnapshotsVersion++;
    }

    /// <summary>Shows a short ephemeral toast that fades out on its own.</summary>
    public void Notify(string message, int durationMs = 2200)
    {
        _toastCts?.Cancel();
        var cts = new CancellationTokenSource();
        _toastCts = cts;
        Toast = message;
        _ = ClearToastLaterAsync(cts.Token, durationMs);
    }

    private async Task ClearToastLaterAsync(CancellationToken token, int durationMs)
    {
        try
        {
            await Task.Delay(durationMs, token);
            if (!token.IsCancellationRequested)
                Toast = string.Empty;
        }
        catch (OperationCanceledException)
        {
            // Replaced by a newer toast.
        }
    }

    /// <summary>A fresh id for a new thing.</summary>
    public string NextId(string prefix) => prefix + "-" + (++_nextId).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The snapshots the tray shows under the filter picked, in the order the tray shows them.</summary>
    public IReadOnlyList<SnapshotItem> VisibleSnapshots()
    {
        _ = SnapshotsVersion;
        IEnumerable<SnapshotItem> items = Snapshots;

        items = FilterIndex switch
        {
            1 => items.OrderByDescending(s => s.At),
            2 => items.Where(s => s.Kind == SnapshotKind.Step),
            3 => items.Where(s => s.Kind is SnapshotKind.Image or SnapshotKind.File or SnapshotKind.Folder or SnapshotKind.Link),
            _ => items,
        };

        if (FilterIndex == 4)
        {
            return items.OrderByDescending(ComputeProximityScore)
                .ThenBy(s => s.Used)
                .ThenByDescending(s => s.At)
                .ToList();
        }

        return items.OrderBy(s => s.Used).ThenByDescending(s => s.At).ToList();
    }

    private void SeedInitialData()
    {
        Windows.Add(new WindowItem { Id = "win-1", App = "Explorer", Title = "Brutalist_Textures", Target = @"D:\assets\brutalist", WasActive = true, AspectRatio = 1.6f });
        Windows.Add(new WindowItem { Id = "win-2", App = "Chrome", Title = "Reference board", Target = "https://example.com/board", AspectRatio = 1.78f });
        Windows.Add(new WindowItem { Id = "win-3", App = "Photoshop", Title = "poster.psd — 3000×4000", AspectRatio = 1.25f });
        Windows.Add(new WindowItem { Id = "win-4", App = "Code", Title = "kitchen-shell — src", AspectRatio = 1.78f });

        AddSnapshot(SnapshotKind.Image, "brutalist/tex_04.png", string.Empty);
        AddSnapshot(SnapshotKind.Text, "Poster.Render() Stacktrace", "NullReferenceException: Object reference not set\n  at Poster.Render(Canvas ctx)\n  at Pipeline.Export(String path)");
        AddSnapshot(SnapshotKind.Link, "Reference board", "https://are.na/brutalist-posters/layout-study");
        AddSnapshot(SnapshotKind.File, "poster.psd", @"D:\assets\poster.psd");
    }
}
