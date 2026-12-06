using Fuju;
using Fuju.Testing;
using Kitchen.Core;
using Kitchen.Views;

namespace Kitchen.Tests;

/// <summary>The flow screen: a step goes back to the countertop, or a round forks from it.</summary>
[TestClass]
public sealed class FlowScreenTests
{
    private static (AppState State, UITest Ui) OpenWithRound()
    {
        var state = new AppState();
        var round = new RoundInfo { Index = 1, Goal = "goal" };
        round.Steps.Add(new StepNode { Id = "s1", Round = 1, Title = "step one", Detail = "detail", Status = StepStatus.Done });
        state.Rounds.Add(round);
        UITest ui = UITest.Mount(() => new FlowScreen(state), new Size(1104, 548));
        ui.RunUntilIdle();
        return (state, ui);
    }

    [TestMethod]
    public void SendingAStepBackPutsItOnTheCountertop()
    {
        (AppState state, UITest ui) = OpenWithRound();
        using (ui)
        {
            ui.Click(ui.FindByTestId("send-s1"));
            ui.RunUntilIdle();

            Assert.AreEqual(1, state.Cards.Count, "the step is a card now");
            Assert.IsTrue(state.Snapshots.Any(s => s.Kind == SnapshotKind.Step), "and a snapshot in the tray");
            Assert.AreEqual(0, state.ScreenIndex, "the prep screen is showing");
        }
    }

    [TestMethod]
    public void ForkingAStepStartsANewRound()
    {
        (AppState state, UITest ui) = OpenWithRound();
        using (ui)
        {
            ui.Click(ui.FindByTestId("fork-s1"));
            ui.RunUntilIdle();

            Assert.IsTrue(state.Running, "a forked round is running");
            Assert.AreEqual(2, state.Rounds.Count, "the fork is its own round");
        }
    }
}
