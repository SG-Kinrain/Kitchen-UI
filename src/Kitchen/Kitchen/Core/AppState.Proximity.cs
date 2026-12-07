namespace Kitchen.Core;

public sealed partial class AppState
{
    private static readonly char[] TokenSeparators = [' ', '\t', '\r', '\n', '/', '\\', '.', '-', '_', ':', ';', ',', '(', ')', '[', ']', '—', '·'];

    /// <summary>
    /// Computes semantic and spatial proximity of <paramref name="snapshot"/> relative to the active desktop window
    /// and the cards/notes currently staged on the countertop.
    /// </summary>
    public int ComputeProximityScore(SnapshotItem snapshot)
    {
        int score = 0;
        var contextTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var contextDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var countertopKinds = new HashSet<SnapshotKind>();

        if (Windows.FirstOrDefault(w => w.WasActive) is { } activeWin)
        {
            CollectTokens(activeWin.App, contextTokens);
            CollectTokens(activeWin.Title, contextTokens);
            CollectTokens(activeWin.Target, contextTokens);
            CollectDirectory(activeWin.Target, contextDirs);
        }

        foreach (CountertopCard card in Cards)
        {
            if (card.SourceId == snapshot.Id)
                score += 120;

            countertopKinds.Add(card.Kind);
            CollectTokens(card.Title, contextTokens);
            CollectTokens(card.Subtitle, contextTokens);
            CollectTokens(card.Note, contextTokens);
            CollectTokens(card.BodyPreview, contextTokens);
            CollectDirectory(card.BodyPreview, contextDirs);
        }

        if (countertopKinds.Contains(snapshot.Kind))
            score += 12;

        if (snapshot.Body.Length > 0)
        {
            string? snapDir = TryGetDirectoryName(snapshot.Body);
            if (!string.IsNullOrEmpty(snapDir) && contextDirs.Contains(snapDir))
                score += 55;
        }

        var snapTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectTokens(snapshot.Title, snapTokens);
        CollectTokens(snapshot.Body, snapTokens);
        foreach (string token in snapTokens)
        {
            if (contextTokens.Contains(token))
                score += 22;
        }

        return score;
    }

    /// <summary>Assembles the structured dispatch payload (cards, optional card notes, verb edges, intent, active window).</summary>
    public KitchenDispatch BuildDispatch()
    {
        string activeTitle = Windows.FirstOrDefault(w => w.WasActive)?.Title ?? string.Empty;
        var nodes = Cards
            .Select(c => new DispatchNode(c.Id, c.Source, c.Title, c.Subtitle, c.Note, c.BodyPreview))
            .ToList();
        var edges = Edges
            .Select(e => new DispatchEdge(e.FromId, e.ToId, e.Verb, e.CustomLabel))
            .ToList();

        string goal = ShortIntent.Trim();
        if (goal.Length == 0)
        {
            CountertopCard? annotated = Cards.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.Note));
            goal = annotated is not null
                ? $"{annotated.Title}: {annotated.Note.Trim()}"
                : I18n.T("mock.goal.tidy");
        }

        return new KitchenDispatch(goal, nodes, edges, activeTitle);
    }

    private static void CollectTokens(string text, HashSet<string> target)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        foreach (string part in text.Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (part.Length >= 2)
                target.Add(part);
        }
    }

    private static void CollectDirectory(string text, HashSet<string> dirs)
    {
        string? dir = TryGetDirectoryName(text);
        if (!string.IsNullOrEmpty(dir))
            dirs.Add(dir);
    }

    private static string? TryGetDirectoryName(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || (!path.Contains('\\') && !path.Contains('/')))
            return null;
        try
        {
            return Path.GetDirectoryName(path);
        }
        catch
        {
            return null;
        }
    }
}
