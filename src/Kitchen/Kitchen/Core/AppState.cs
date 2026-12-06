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
    private int _nextId;
    private int _zCounter;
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

    // ---- Cross-zone drag-to-countertop state ----

    /// <summary>Non-null while dragging a window or snapshot chip toward the countertop.</summary>
    [State] public partial DragPayload? ActiveDrag { get; set; }

    /// <summary>Current pointer X in kitchen window logical coordinates during a cross-zone drag.</summary>
    [State] public partial float DragWindowX { get; set; }

    /// <summary>Current pointer Y in kitchen window logical coordinates during a cross-zone drag.</summary>
    [State] public partial float DragWindowY { get; set; }

    /// <summary>Current countertop bounds in kitchen window coordinates, updated by PrepScreen.</summary>
    public Rect CountertopBoundsInWindow { get; set; }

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

    /// <summary>The mock engine that stands in for tcode until it is wired in.</summary>
    public MockEngine Engine { get; }

    public AppState(IDesktopAdapter? desktop = null, bool seedMockData = true)
    {
        Desktop = desktop ?? WindowsDesktop.Instance;
        Engine = new MockEngine(this);
        if (seedMockData)
            SeedInitialData();
    }

    /// <summary>Refreshes the top bar from real desktop windows when available; preserves aspect ratio per window.</summary>
    public int RefreshDesktopWindows(bool includeThumbnails = true)
    {
        IReadOnlyList<WindowSnapshot> real = Desktop.EnumerateWindows(includeThumbnails, maxCount: 12);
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
    public SnapshotItem? CaptureClipboard()
    {
        ClipboardPayload? payload = Desktop.ReadClipboard();
        if (payload is null)
        {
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
        Notify(I18n.T("pet.pasted", snap.Title));
        return snap;
    }

    /// <summary>Adds a snapshot at the front, unless an identical one is already there.</summary>
    public SnapshotItem AddSnapshot(SnapshotKind kind, string title, string body = "", ImageSource? preview = null)
    {
        foreach (SnapshotItem existing in Snapshots)
        {
            if (existing.Kind == kind && existing.Title == title && existing.Body == body && preview is null)
                return existing;
        }

        var item = new SnapshotItem
        {
            Id = NextId("snap"),
            Kind = kind,
            Title = title,
            Body = body,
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
                existing.X = Math.Max(12f, x);
                existing.Y = Math.Max(12f, y);
                existing.ZOrder = ++_zCounter;
                LayoutVersion++;
                return existing;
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
        float y = 44f + ((index / 4) * 184f);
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

        Rect area = CountertopBoundsInWindow;
        bool inside = area.Width > 0 && area.Height > 0
            && windowPosition.X >= area.X && windowPosition.X <= area.X + area.Width
            && windowPosition.Y >= area.Y && windowPosition.Y <= area.Y + area.Height;

        if (!inside)
            return false;

        ScreenIndex = 0;
        float cardW = ComputeCardWidth(payload.AspectRatio);
        const float CardH = 148f;
        float localX = Math.Clamp(windowPosition.X - area.X - (cardW * 0.5f), 12f, Math.Max(12f, area.Width - cardW - 12f));
        float localY = Math.Clamp(windowPosition.Y - area.Y - (CardH * 0.5f), 12f, Math.Max(12f, area.Height - CardH - 12f));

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
            if (AddEdge(fromId, target.Id, railVerb) is not null)
                Notify(I18n.T("toast.linked", I18n.T("verbs." + railVerb.ToString().ToLowerInvariant())));
            ActiveVerb = null;
            LayoutVersion++;
            return;
        }

        CountertopCard? fromCard = FindCard(fromId);
        if (fromCard is null)
            return;

        float fromW = ComputeCardWidth(fromCard.AspectRatio);
        float toW = ComputeCardWidth(target.AspectRatio);
        float midX = ((fromCard.X + fromW) + target.X) * 0.5f;
        float midY = ((fromCard.Y + 74f) + (target.Y + 74f)) * 0.5f;
        PendingVerbPopover = new PendingVerbChoice(fromId, target.Id, midX, midY);
        LayoutVersion++;
    }

    /// <summary>Applies the verb picked from the inline midpoint popover.</summary>
    public void CommitPendingWire(VerbKind verb)
    {
        PendingVerbChoice? pending = PendingVerbPopover;
        PendingVerbPopover = null;
        if (pending is null)
            return;

        if (AddEdge(pending.FromId, pending.ToId, verb) is not null)
            Notify(I18n.T("toast.linked", I18n.T("verbs." + verb.ToString().ToLowerInvariant())));
        LayoutVersion++;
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

    /// <summary>Links two cards with a verb; replaces an existing edge between the same pair or refuses exact duplicates.</summary>
    public VerbEdge? AddEdge(string fromId, string toId, VerbKind verb)
    {
        if (fromId == toId)
            return null;
        foreach (VerbEdge edge in Edges)
        {
            if (edge.FromId == fromId && edge.ToId == toId && edge.Verb == verb)
                return null;
        }

        var item = new VerbEdge { Id = NextId("edge"), FromId = fromId, ToId = toId, Verb = verb };
        Edges.Add(item);
        LayoutVersion++;
        return item;
    }

    /// <summary>Removes one edge from the countertop.</summary>
    public void RemoveEdge(VerbEdge edge)
    {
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

        if (AddEdge(PendingFromId, card.Id, verb) is not null)
            Notify(I18n.T("toast.linked", I18n.T("verbs." + verb.ToString().ToLowerInvariant())));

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
            3 => items.Where(s => s.Kind is SnapshotKind.Image or SnapshotKind.File or SnapshotKind.Link),
            _ => items,
        };

        if (FilterIndex == 4)
        {
            var onCountertop = new HashSet<string>(StringComparer.Ordinal);
            foreach (CountertopCard card in Cards)
                onCountertop.Add(card.SourceId);
            return items.OrderByDescending(s => onCountertop.Contains(s.Id))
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
