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

    [TestMethod]
    public void FiringWithOnlyIntentWorksAndEmptyFireShowsToast()
    {
        (AppState state, UITest ui) = Open();
        using (ui)
        {
            ui.Click(ui.FindByTestId("fire"));
            ui.RunUntilIdle();
            Assert.IsFalse(state.Running);
            Assert.IsTrue(state.Toast.Length > 0, "empty fire should prompt the user");

            state.ShortIntent = "Check logs";
            ui.RunUntilIdle();
            ui.Click(ui.FindByTestId("fire"));
            ui.RunUntil(() => state.Running, TimeSpan.FromSeconds(4));
            Assert.IsTrue(state.Running, "intent alone should allow firing");
        }
    }

    [TestMethod]
    public void FiringAfterEditingCardNoteWorksCleanly()
    {
        (AppState state, UITest ui) = Open();
        using (ui)
        {
            ui.Click(ui.FindByTestId("snap-" + state.Snapshots[0].Id));
            ui.RunUntilIdle();
            Node note = ui.FindByTestId("note-" + state.Cards[0].Id);
            ui.Click(note);
            ui.Type("hello");
            ui.RunUntilIdle();
            Node fire = ui.FindByTestId("fire");
            ui.Click(fire);
            ui.RunUntil(() => state.Running, TimeSpan.FromSeconds(4));
            Assert.IsTrue(state.Running);
        }
    }

    [TestMethod]
    public async Task AgentPanelSwitchesBackendsAndManagesSessions()
    {
        var state = new AppState() { KitchenOpen = true };
        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();

        ui.Click(ui.FindByTestId("agent-panel-toggle"));
        ui.RunUntilIdle();
        Assert.IsTrue(state.AgentPanelOpen);
        Assert.IsNotNull(ui.FindByTestId("agent-panel"));

        ui.Click(ui.FindByTestId("backend-tcode"));
        ui.RunUntilIdle();
        Assert.AreEqual(AgentBackendKind.Tcode, state.ActiveBackend);

        IAgentEngine? unavailable = state.Engines.FirstOrDefault(e => !e.Available && e.Kind != AgentBackendKind.Tcode);
        if (unavailable is not null)
        {
            ui.Click(ui.FindByTestId("backend-" + unavailable.Kind.ToString().ToLowerInvariant()));
            ui.RunUntilIdle();
            Assert.AreEqual(AgentBackendKind.Tcode, state.ActiveBackend, "Uninstalled CLI backend must stay disabled");
        }

        IAgentEngine? availableCli = state.Engines.FirstOrDefault(e => e.Available);
        if (availableCli is not null)
        {
            ui.Click(ui.FindByTestId("backend-" + availableCli.Kind.ToString().ToLowerInvariant()));
            ui.RunUntilIdle();
            Assert.AreEqual(availableCli.Kind, state.ActiveBackend);
        }
        state.TestEngineOverride = new FakeAgentEngine(state);
        await state.RefreshSessionsAsync();
        ui.RunUntilIdle();
        Assert.IsTrue(state.Sessions.Count >= 2);

        ui.Click(ui.FindByTestId("session-use-" + state.Sessions[0].Id));
        ui.RunUntilIdle();
        Assert.AreEqual(state.Sessions[0].Id, state.Engine.ActiveSessionId);

        ui.Click(ui.FindByTestId("session-new"));
        ui.RunUntilIdle();
        Assert.IsNull(state.Engine.ActiveSessionId);

        Assert.IsTrue(ui.Press(Key.Escape));
        Assert.IsFalse(state.AgentPanelOpen, "Esc closes agent panel first");
        Assert.IsTrue(state.KitchenOpen, "kitchen stays open after closing panel");
    }
}
