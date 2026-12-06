using Fuju;
using Fuju.Imaging;
using Kitchen.Platform;

namespace Kitchen.Core;

/// <summary>
/// Everything the two windows share: what is collected, what is on the countertop, what is running, and where the
/// interface is. One instance per run of the application, handed to both windows' roots.
/// </summary>
public sealed partial class AppState : Observable
{
    private int _nextId;
    private CancellationTokenSource? _toastCts;

    /// <summary>Whether the kitchen curtain is down.</summary>
    [State] public partial bool KitchenOpen { get; set; }

    /// <summary>0 is the prep screen, 1 the flow screen.</summary>
    [State] public partial int ScreenIndex { get; set; }

    /// <summary>The verb picked from the rail, waiting for two cards.</summary>
    [State] public partial VerbKind? ActiveVerb { get; set; }

    /// <summary>The first card picked while a verb is active.</summary>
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

    /// <summary>Bumped whenever the steps of the current round change, so views that read it are rebuilt.</summary>
    [State] public partial int StepsVersion { get; set; }

    /// <summary>Bumped when a card moves, so the lines redraw.</summary>
    [State] public partial int LayoutVersion { get; set; }

    /// <summary>Bumped when snapshot metadata (like Used) mutates so tray order refreshes.</summary>
    [State] public partial int SnapshotsVersion { get; set; }

    /// <summary>The snapshot being dragged out of the tray, if any.</summary>
    [State] public partial string? DraggingSnapshotId { get; set; }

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

    /// <summary>Refreshes the top bar from real desktop windows when available; falls back to mock windows in headless/test runs.</summary>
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
            items.Add(new WindowItem
            {
                Id = w.Id,
                App = w.App,
                Title = w.Title,
                Target = w.Target,
                WasActive = w.IsActive,
                Handle = w.Handle,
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

    /// <summary>Puts a card on the countertop at a point of its working area.</summary>
    public CountertopCard AddCard(
        CardSource source,
        string sourceId,
        string title,
        string subtitle,
        float x,
        float y,
        SnapshotKind kind = SnapshotKind.Text,
        ImageSource? preview = null)
    {
        foreach (CountertopCard existing in Cards)
        {
            if (existing.Source == source && existing.SourceId == sourceId)
                return existing;
        }

        var card = new CountertopCard
        {
            Id = NextId("card"),
            Source = source,
            SourceId = sourceId,
            Title = title,
            Subtitle = subtitle,
            Kind = kind,
            PreviewImage = preview,
            X = x,
            Y = y,
        };
        Cards.Add(card);
        LayoutVersion++;
        return card;
    }

    /// <summary>Links two cards with a verb; a second identical edge is refused.</summary>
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

        Cards.Remove(card);
        LayoutVersion++;
    }

    /// <summary>Clears every card and edge from the countertop without deleting snapshots.</summary>
    public void ClearCountertop()
    {
        Edges.Clear();
        Cards.Clear();
        PendingFromId = null;
        ActiveVerb = null;
        LayoutVersion++;
    }

    /// <summary>Picks a verb from the rail; picking the same one again drops it.</summary>
    public void PickVerb(VerbKind verb)
    {
        ActiveVerb = ActiveVerb == verb ? null : verb;
        PendingFromId = null;
    }

    /// <summary>A card was clicked: while a verb waits, this is the first or the second end of a line.</summary>
    public void ClickCard(CountertopCard card)
    {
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
            // Time: newest first regardless of kind (used still sink).
            1 => items.OrderByDescending(s => s.At),
            // Round: the steps of the rounds.
            2 => items.Where(s => s.Kind == SnapshotKind.Step),
            // Kind: visual and file assets.
            3 => items.Where(s => s.Kind is SnapshotKind.Image or SnapshotKind.File or SnapshotKind.Link),
            _ => items,
        };

        // Proximity: what is on the countertop right now floats to the front.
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

        // Every filter keeps the used ones at the end: "what is left, then what went in".
        return items.OrderBy(s => s.Used).ThenByDescending(s => s.At).ToList();
    }

    private void SeedInitialData()
    {
        Windows.Add(new WindowItem { Id = "win-1", App = "Explorer", Title = "Brutalist_Textures", Target = @"D:\assets\brutalist", WasActive = true });
        Windows.Add(new WindowItem { Id = "win-2", App = "Chrome", Title = "Reference board", Target = "https://example.com/board" });
        Windows.Add(new WindowItem { Id = "win-3", App = "Photoshop", Title = "poster.psd — 3000×4000" });
        Windows.Add(new WindowItem { Id = "win-4", App = "Code", Title = "kitchen-shell — src" });

        AddSnapshot(SnapshotKind.Image, "brutalist/tex_04.png", string.Empty);
        AddSnapshot(SnapshotKind.Text, "NullReferenceException at Poster.Render()", "NullReferenceException at Poster.Render()");
        AddSnapshot(SnapshotKind.Link, "Reference board", "https://example.com/board");
        AddSnapshot(SnapshotKind.File, "poster.psd", @"D:\assets\poster.psd");
    }
}
