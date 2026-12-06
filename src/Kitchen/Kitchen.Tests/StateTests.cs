using Fuju;
using Kitchen.Core;

namespace Kitchen.Tests;

/// <summary>The model's own rules, without a window: what a filter shows and what a line means.</summary>
[TestClass]
public sealed class StateTests
{
    [TestMethod]
    public void TheRoundFilterShowsOnlySteps()
    {
        var state = new AppState();
        state.AddSnapshot(SnapshotKind.Step, "step one", "detail");

        state.FilterIndex = 0;
        Assert.IsTrue(state.VisibleSnapshots().Any(s => s.Kind == SnapshotKind.Step), "all shows the step");

        state.FilterIndex = 2;
        Assert.IsTrue(state.VisibleSnapshots().All(s => s.Kind == SnapshotKind.Step), "round shows only steps");
        Assert.AreEqual(1, state.VisibleSnapshots().Count, "one step in the tray");
    }

    [TestMethod]
    public void UsedSnapshotsSinkToTheEndButStay()
    {
        var state = new AppState();
        SnapshotItem first = state.Snapshots[^1];
        first.Used = true;

        IReadOnlyList<SnapshotItem> shown = state.VisibleSnapshots();
        Assert.AreEqual(first.Id, shown[^1].Id, "the used one is last");
        Assert.IsTrue(shown.Any(s => s.Id == first.Id), "and it is still there");
    }

    [TestMethod]
    public void ALinesVerbIsItsPermission()
    {
        var state = new AppState();
        CountertopCard a = state.AddCard(CardSource.Snapshot, state.Snapshots[0].Id, "a", "text", 0, 0);
        CountertopCard b = state.AddCard(CardSource.Snapshot, state.Snapshots[1].Id, "b", "text", 0, 0);

        Assert.IsTrue(VerbKind.Read.IsReadOnly(), "read is read-only");
        Assert.IsTrue(VerbKind.Reference.IsReadOnly(), "reference is read-only");
        Assert.IsFalse(VerbKind.Edit.IsReadOnly(), "edit may write");
        Assert.IsFalse(VerbKind.Delete.IsReadOnly(), "delete may write");

        state.PickVerb(VerbKind.Read);
        state.ClickCard(a);
        state.ClickCard(b);
        Assert.AreEqual(1, state.Edges.Count);
        Assert.AreEqual(VerbKind.Read, state.Edges[0].Verb);
    }

    [TestMethod]
    public void OneCardCannotBeLinkedToItself()
    {
        var state = new AppState();
        CountertopCard card = state.AddCard(CardSource.Snapshot, state.Snapshots[0].Id, "a", "text", 0, 0);
        state.PickVerb(VerbKind.Do);
        state.ClickCard(card);
        state.ClickCard(card);
        Assert.AreEqual(0, state.Edges.Count, "a card linked to itself is no line");
    }
}
