using Fuju;

using Fuju.Input;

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

    [TestMethod]
    public void AdaptiveVisualStepsAndRedLightApprovalMountAndResolve()
    {
        var state = new AppState()
        {
            Running = true,
            Traffic = TrafficLight.Red,
            ApprovalReason = "Write external file",
        };
        var round = new RoundInfo { Index = 1, Goal = "adapt" };
        var scan = new StepNode { Id = "s1", Round = 1, Title = "Scan", Detail = @"D:\assets", Kind = StepKind.FileScan, ScannedCount = 142, HitCount = 3, Status = StepStatus.Done };
        scan.Artifacts.Add(new StepArtifact("tex_01.png", "4K", string.Empty, true));
        var code = new StepNode { Id = "s2", Round = 1, Title = "Edit", Detail = "diff", Kind = StepKind.CodeDiff, DiffSummary = "+8 -2", Status = StepStatus.Done };
        code.Artifacts.Add(new StepArtifact("App", "root", string.Empty, false));
        code.Artifacts.Add(new StepArtifact("View", "ui", string.Empty, true));
        var design = new StepNode { Id = "s3", Round = 1, Title = "Export", Detail = "ready", Kind = StepKind.Design, Status = StepStatus.Running };
        design.Artifacts.Add(new StepArtifact("Frame 01", "draft", string.Empty, true));
        round.Steps.AddRange([scan, code, design]);
        state.Rounds.Add(round);

        using UITest ui = UITest.Mount(() => new FlowScreen(state), new Size(1104, 548));
        ui.RunUntilIdle();

        Assert.IsNotNull(ui.FindByTestId("flow-approve"));
        Assert.IsNotNull(ui.FindByTestId("flow-deny"));

        ui.Click(ui.FindByTestId("flow-deny"));
        ui.RunUntilIdle();
        Assert.IsFalse(state.Running);
        Assert.AreEqual(TrafficLight.Green, state.Traffic);
    }

    [TestMethod]
    public void FlowScreenAutoFollowsLatestPausesOnScrollUpAndResumesAtBottom()
    {
        var state = new AppState(seedMockData: false);
        var round = new RoundInfo { Index = 1, Goal = "long run" };
        for (int i = 1; i <= 16; i++)
            round.Steps.Add(new StepNode { Id = "s" + i, Round = 1, Title = "Step " + i, Detail = "Detailed output line " + i, Status = StepStatus.Done });
        state.Rounds.Add(round);

        var flow = new FlowScreen(state);
        using UITest ui = UITest.Mount(() => flow, new Size(920, 420));
        ui.RunUntilIdle();

        var sv = (ScrollViewNode)ui.FindByTestId("flow-scroll");
        Assert.IsTrue(sv.MaxScrollOffset.Y > 60f, $"expected scrollable content, got maxY={sv.MaxScrollOffset.Y}");
        Assert.IsTrue(flow.IsAutoFollowActive);
        Assert.IsTrue(sv.ScrollOffset.Y >= sv.MaxScrollOffset.Y - 4f, $"initial mount should focus latest step (cur={sv.ScrollOffset.Y}, max={sv.MaxScrollOffset.Y})");

        // Adding a new step auto-follows to the new bottom instead of resetting to top (0).
        float prevMax = sv.MaxScrollOffset.Y;
        round.Steps.Add(new StepNode { Id = "s17", Round = 1, Title = "Step 17", Detail = "Newest line", Status = StepStatus.Running });
        state.StepsVersion++;
        ui.RunUntilIdle();
        Assert.IsTrue(sv.MaxScrollOffset.Y > prevMax);
        Assert.IsTrue(sv.ScrollOffset.Y >= sv.MaxScrollOffset.Y - 4f, $"new step must auto-scroll to latest (cur={sv.ScrollOffset.Y}, max={sv.MaxScrollOffset.Y})");

        // Manual scroll up pauses auto-follow and surfaces jump-to-latest pill.
        ui.Scroll(sv, 0f, -240f);
        ui.AdvanceTime(TimeSpan.FromMilliseconds(200));
        ui.RunUntilIdle();
        Assert.IsFalse(flow.IsAutoFollowActive, "scrolling up manually must pause auto-follow");
        float pausedOffset = sv.ScrollOffset.Y;
        Assert.IsNotNull(ui.FindByTestId("flow-jump-latest"));

        // New step while paused must NOT yank the user away from where they are reading.
        round.Steps.Add(new StepNode { Id = "s18", Round = 1, Title = "Step 18", Detail = "While reading", Status = StepStatus.Running });
        state.StepsVersion++;
        ui.RunUntilIdle();
        Assert.AreEqual(pausedOffset, sv.ScrollOffset.Y, 6f);

        // Scrolling back down to bottom (or clicking jump-latest) resumes auto-follow.
        sv.ScrollTo(0f, sv.MaxScrollOffset.Y, animate: false);
        ui.RunUntilIdle();
        Assert.IsTrue(flow.IsAutoFollowActive, "reaching bottom must resume auto-follow");
    }

    [TestMethod]
    public void PreviousRoundsAutoCollapseCanBeToggledAndLazyLoadSteps()
    {
        var state = new AppState(seedMockData: false);
        var r1 = new RoundInfo { Index = 1, Goal = "First round" };
        for (int i = 1; i <= 26; i++)
            r1.Steps.Add(new StepNode { Id = "r1s" + i, Round = 1, Title = "R1 Step " + i, Status = StepStatus.Done });

        var r2 = new RoundInfo { Index = 2, Goal = "Second round" };
        r2.Steps.Add(new StepNode { Id = "r2s1", Round = 2, Title = "R2 Active", Status = StepStatus.Running });

        state.Rounds.Add(r1);
        state.Rounds.Add(r2);

        using UITest ui = UITest.Mount(() => new FlowScreen(state), new Size(960, 600));
        ui.RunUntilIdle();

        // Round 1 auto-collapses, Round 2 stays expanded.
        Assert.IsFalse(HasNode(ui, "step-card-r1s26"), "previous round must auto-collapse");
        Assert.IsNotNull(ui.FindByTestId("step-card-r2s1"));

        // Manual expand reveals only the latest 18 steps first (lazy load).
        ui.Click(ui.FindByTestId("round-toggle-1"));
        ui.RunUntilIdle();
        Assert.IsNotNull(ui.FindByTestId("step-card-r1s26"));
        Assert.IsFalse(HasNode(ui, "step-card-r1s1"), "older steps beyond VisibleStepLimit should be lazy-loaded");

        // Clicking load-more materializes the earlier steps.
        ui.Click(ui.FindByTestId("round-load-more-1"));
        ui.RunUntilIdle();
        Assert.IsNotNull(ui.FindByTestId("step-card-r1s1"));

        // Manual collapse works too.
        ui.Click(ui.FindByTestId("round-toggle-1"));
        ui.RunUntilIdle();
        Assert.IsFalse(HasNode(ui, "step-card-r1s26"));
    }

    [TestMethod]
    public void StepCardsDifferentiateRunningDoneAndSensitiveVisualWeights()
    {
        (bool sensCmd, _) = CodexProtocol.ClassifySensitiveCommand("rm -rf ./dist");
        Assert.IsTrue(sensCmd);
        (bool sensPath, _) = CodexProtocol.ClassifySensitivePaths([@"D:\other\.env"], @"D:
epo", hasDelete: false);
        Assert.IsTrue(sensPath);

        var state = new AppState(seedMockData: false);
        var round = new RoundInfo { Index = 1, Goal = "weights" };
        round.Steps.Add(new StepNode { Id = "done-normal", Round = 1, Title = "Read file", Status = StepStatus.Done });
        round.Steps.Add(new StepNode { Id = "done-sens", Round = 1, Title = "rm -rf dist", Status = StepStatus.Done, IsSensitive = true, SensitivityReason = "rm" });
        round.Steps.Add(new StepNode { Id = "active-run", Round = 1, Title = "Running task", Status = StepStatus.Running });
        state.Rounds.Add(round);

        using UITest ui = UITest.Mount(() => new FlowScreen(state), new Size(960, 600));
        ui.RunUntilIdle();

        Assert.IsNotNull(ui.FindByTestId("step-card-done-normal"));
        Assert.IsNotNull(ui.FindByTestId("step-card-done-sens"));
        Assert.IsNotNull(ui.FindByTestId("step-card-active-run"));

        Assert.IsTrue(HasNode(ui, "step-running-active-run"), "running step must render running badge");
        Assert.IsTrue(HasNode(ui, "step-sensitive-done-sens"), "sensitive step must render sensitive badge even when done");
        Assert.IsFalse(HasNode(ui, "step-sensitive-done-normal"));

        float runOp = FlowScreen.ComputeStepOpacity(round.Steps[2]);
        float sensOp = FlowScreen.ComputeStepOpacity(round.Steps[1]);
        float doneOp = FlowScreen.ComputeStepOpacity(round.Steps[0]);
        Assert.IsTrue(runOp > doneOp && sensOp > doneOp);
    }

    private static bool HasNode(UITest ui, string testId)
    {
        try
        {
            _ = ui.FindByTestId(testId);
            return true;
        }
        catch (UITestException)
        {
            return false;
        }
    }
}
