using Fuju;

namespace Kitchen.Core;

/// <summary>
/// Everything the two windows share: what is collected, what is on the countertop, what is running, and where the
/// interface is. One instance per run of the application, handed to both windows' roots.
/// </summary>
public sealed partial class AppState : Observable
{
    private int _nextId;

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

    /// <summary>Bumped whenever the steps of the current round change, so views that read it are rebuilt.</summary>
    [State] public partial int StepsVersion { get; set; }

    /// <summary>Bumped when a card moves, so the lines redraw.</summary>
    [State] public partial int LayoutVersion { get; set; }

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

    /// <summary>The mock engine that stands in for tcode until it is wired in.</summary>
    public MockEngine Engine { get; }

    public AppState()
    {
        Engine = new MockEngine(this);
        SeedWindows();
    }

    /// <summary>Adds a snapshot at the front, unless an identical one is already there.</summary>
    public SnapshotItem AddSnapshot(SnapshotKind kind, string title, string body = "")
    {
        foreach (SnapshotItem existing in Snapshots)
        {
            if (existing.Kind == kind && existing.Title == title && existing.Body == body)
                return existing;
        }

        var item = new SnapshotItem
        {
            Id = NextId("snap"),
            Kind = kind,
            Title = title,
            Body = body,
        };
        Snapshots.Insert(0, item);
        return item;
    }

    /// <summary>Puts a card on the countertop at a point of its working area.</summary>
    public CountertopCard AddCard(CardSource source, string sourceId, string title, string subtitle, float x, float y, SnapshotKind kind = SnapshotKind.Text)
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
            X = x,
            Y = y,
        };
        Cards.Add(card);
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
        return item;
    }

    /// <summary>Removes a card and every line that touched it.</summary>
    public void RemoveCard(CountertopCard card)
    {
        for (int i = Edges.Count - 1; i >= 0; i--)
        {
            if (Edges[i].FromId == card.Id || Edges[i].ToId == card.Id)
                Edges.RemoveAt(i);
        }

        Cards.Remove(card);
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

        AddEdge(PendingFromId, card.Id, verb);
        PendingFromId = null;
        ActiveVerb = null;
    }

    /// <summary>Puts the model's context back to empty for the next round.</summary>
    public void MarkCardsUsed()
    {
        foreach (CountertopCard card in Cards)
        {
            if (card.Source != CardSource.Snapshot)
                continue;
            foreach (SnapshotItem snapshot in Snapshots)
            {
                if (snapshot.Id == card.SourceId)
                    snapshot.Used = true;
            }
        }
    }

    /// <summary>A fresh id for a new thing.</summary>
    public string NextId(string prefix) => prefix + "-" + (++_nextId).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The snapshots the tray shows under the filter picked, in the order the tray shows them.</summary>
    /// <remarks>
    /// The filters are about finding something again, not about hiding it: every one of them still shows the used
    /// snapshots at the end, so the tray always answers "what did the model see".
    /// </remarks>
    public IReadOnlyList<SnapshotItem> VisibleSnapshots()
    {
        IEnumerable<SnapshotItem> items = Snapshots;

        items = FilterIndex switch
        {
            // Round: the steps of the rounds, which is what "按轮次" means to a user looking for what happened.
            2 => items.Where(s => s.Kind == SnapshotKind.Step),
            // Kind: what came from outside, pictures and files, not text and steps.
            3 => items.Where(s => s.Kind is SnapshotKind.Image or SnapshotKind.File or SnapshotKind.Link),
            _ => items,
        };

        // Proximity: what is on the countertop right now is what the next round is nearest to.
        if (FilterIndex == 4)
        {
            var onCountertop = new HashSet<string>(StringComparer.Ordinal);
            foreach (CountertopCard card in Cards)
                onCountertop.Add(card.SourceId);
            return items.OrderByDescending(s => onCountertop.Contains(s.Id))
                .ThenByDescending(s => s.At)
                .ToList();
        }

        // Every filter keeps the used ones at the end: the tray reads as "what is left, then what went in".
        return items.OrderBy(s => s.Used).ThenByDescending(s => s.At).ToList();
    }

    private void SeedWindows()
    {
        Windows.Add(new WindowItem { Id = "win-1", App = "Explorer", Title = "Brutalist_Textures", Target = @"D:\assets\brutalist", WasActive = true });
        Windows.Add(new WindowItem { Id = "win-2", App = "Chrome", Title = "Reference board", Target = "https://example.com/board" });
        Windows.Add(new WindowItem { Id = "win-3", App = "Photoshop", Title = "poster.psd — 3000×4000" });
        Windows.Add(new WindowItem { Id = "win-4", App = "Code", Title = "kitchen-shell — src" });

        // A few snapshots so the tray has something to show before the first paste; all of them are replaced by
        // real ones once the desktop adapter reads the clipboard.
        AddSnapshot(SnapshotKind.Image, "brutalist/tex_04.png", "");
        AddSnapshot(SnapshotKind.Text, "报错：Cannot read texture", "NullReferenceException at Poster.Render()");
        AddSnapshot(SnapshotKind.Link, "Reference board", "https://example.com/board");
        AddSnapshot(SnapshotKind.File, "poster.psd", @"D:\assets\poster.psd");
    }
}

