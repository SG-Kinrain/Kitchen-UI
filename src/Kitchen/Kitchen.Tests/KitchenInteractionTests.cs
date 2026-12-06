using Fuju;
using Fuju.Testing;
using Kitchen.Core;
using Kitchen.Views;

namespace Kitchen.Tests;

/// <summary>The interactions of the kitchen, driven without a window: what a click on each part does to the state.</summary>
[TestClass]
public sealed class KitchenInteractionTests
{
    private static (AppState State, UITest Ui) Open()
    {
        var state = new AppState();
        UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();
        return (state, ui);
    }

    [TestMethod]
    public void ClickingASnapshotPutACardOnTheCountertop()
    {
        (AppState state, UITest ui) = Open();
        using (ui)
        {
            Assert.AreEqual(0, state.Cards.Count, "the countertop starts empty");

            Node chip = ui.FindByTestId("snap-" + state.Snapshots[0].Id);
            ui.Click(chip);
            ui.RunUntilIdle();

            Assert.AreEqual(1, state.Cards.Count, "one card after one click");
            Assert.AreEqual(state.Snapshots[0].Id, state.Cards[0].SourceId, "the card points at the snapshot clicked");
        }
    }

    [TestMethod]
    public void PickingAVerbAndTwoCardsMakesOneEdge()
    {
        (AppState state, UITest ui) = Open();
        using (ui)
        {
            ui.Click(ui.FindByTestId("snap-" + state.Snapshots[0].Id));
            ui.Click(ui.FindByTestId("snap-" + state.Snapshots[1].Id));
            ui.RunUntilIdle();
            Assert.AreEqual(2, state.Cards.Count, "two cards on the countertop");

            ui.Click(ui.FindByTestId("verb-read"));
            ui.RunUntilIdle();
            Assert.AreEqual(VerbKind.Read, state.ActiveVerb, "the rail picked read");

            ui.Click(ui.FindByTestId("card-" + state.Cards[0].Id));
            ui.Click(ui.FindByTestId("card-" + state.Cards[1].Id));
            ui.RunUntilIdle();

            Assert.AreEqual(1, state.Edges.Count, "one line between the two cards");
            Assert.AreEqual(VerbKind.Read, state.Edges[0].Verb, "the line carries the verb picked");
            Assert.IsNull(state.ActiveVerb, "the verb is spent after one line");
        }
    }

    [TestMethod]
    public void FiringThrowsTheCardsAndStartsTheRound()
    {
        (AppState state, UITest ui) = Open();
        using (ui)
        {
            ui.Click(ui.FindByTestId("snap-" + state.Snapshots[0].Id));
            ui.RunUntilIdle();

            ui.Click(ui.FindByTestId("fire"));
            Assert.IsTrue(state.Firing, "the countertop is throwing its cards");

            ui.RunUntil(() => state.Running, TimeSpan.FromSeconds(4));

            Assert.IsTrue(state.Running, "the mock round is running");
            Assert.IsFalse(state.KitchenOpen, "the curtain went up");
            Assert.AreEqual(1, state.Rounds.Count, "one round has started");
        }
    }

    [TestMethod]
    public void TheScreenDotsFlipTheTwoScreens()
    {
        (AppState state, UITest ui) = Open();
        using (ui)
        {
            Assert.AreEqual(0, state.ScreenIndex);
            ui.Click(ui.FindByTestId("screen-1"));
            ui.RunUntilIdle();
            Assert.AreEqual(1, state.ScreenIndex, "the flow screen is showing");
            ui.Click(ui.FindByTestId("screen-0"));
            ui.RunUntilIdle();
            Assert.AreEqual(0, state.ScreenIndex, "back on the prep screen");
        }
    }
}
