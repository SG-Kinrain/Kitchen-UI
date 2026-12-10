using System.Reflection;
using System.Text.Json.Nodes;
using Fuju;
using Fuju.Testing;
using Kitchen.Core;
using Kitchen.Views;

namespace Kitchen.Tests;

[TestClass]
public sealed class QuestionAndOutputTests
{
    private static Node? TryFind(UITest ui, string id)
    {
        try { return ui.FindByTestId(id); }
        catch { return null; }
    }

    [TestMethod]
    public void PetQuestionCardCanMinimizeReopenAndSubmit()
    {
        var state = new AppState();
        state.TestEngineOverride = new FakeAgentEngine(state);
        using UITest ui = UITest.Mount(() => new PetView(state), new Size(Tokens.PetWindowWidth, Tokens.PetWindowHeight));
        ui.RunUntilIdle();

        ((FakeAgentEngine)state.Engine).SimulateQuestion("Choose target", "Which layout should we export?", "16:9", "9:16");
        ui.RunUntilIdle();

        Assert.IsNotNull(TryFind(ui, "question-card"));
        Assert.IsFalse(state.QuestionCollapsed);

        // Temporarily minimize to finish other work
        ui.Click(ui.FindByTestId("question-minimize"));
        ui.RunUntilIdle();

        Assert.IsTrue(state.QuestionCollapsed);
        Assert.IsNotNull(state.PendingQuestion);
        Assert.IsNull(TryFind(ui, "question-card"));
        Assert.IsNotNull(TryFind(ui, "question-reopen"));

        // Re-open and answer
        ui.Click(ui.FindByTestId("question-reopen"));
        ui.RunUntilIdle();

        Assert.IsFalse(state.QuestionCollapsed);
        Assert.IsNotNull(TryFind(ui, "question-card"));

        ui.Click(ui.FindByTestId("question-option-16:9"));
        ui.RunUntilIdle();
        ui.Click(ui.FindByTestId("question-submit"));
        ui.RunUntilIdle();

        Assert.IsNull(state.PendingQuestion);
        Assert.IsNull(TryFind(ui, "question-card"));
        Assert.IsNull(TryFind(ui, "question-reopen"));
    }

    [TestMethod]
    public void KitchenViewShowsQuestionAndOutputWithMinimizeAndSnapshot()
    {
        var state = new AppState();
        state.TestEngineOverride = new FakeAgentEngine(state);
        state.KitchenOpen = true;
        state.ScreenIndex = 0;

        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();

        // Question visible on PrepScreen
        ((FakeAgentEngine)state.Engine).SimulateQuestion("Confirm branch", "Create a new branch before editing?", "Yes", "No");
        ui.RunUntilIdle();

        Assert.IsNotNull(TryFind(ui, "question-card"));
        ui.Click(ui.FindByTestId("question-minimize"));
        ui.RunUntilIdle();
        Assert.IsNotNull(TryFind(ui, "question-reopen"));

        ui.Click(ui.FindByTestId("question-reopen"));
        ui.RunUntilIdle();
        ui.Click(ui.FindByTestId("question-skip"));
        ui.RunUntilIdle();
        Assert.IsNull(state.PendingQuestion);

        // Output card visible, can minimize, reopen, save snapshot, and close
        state.UpdateLatestOutput("Updated poster layout and verified contrast.", streaming: false);
        ui.RunUntilIdle();

        Assert.IsNotNull(TryFind(ui, "output-card"));
        ui.Click(ui.FindByTestId("output-minimize"));
        ui.RunUntilIdle();
        Assert.IsTrue(state.OutputCollapsed);
        Assert.IsNotNull(TryFind(ui, "output-reopen"));

        ui.Click(ui.FindByTestId("output-reopen"));
        ui.RunUntilIdle();
        Assert.IsFalse(state.OutputCollapsed);

        int beforeSnapshots = state.Snapshots.Count;
        ui.Click(ui.FindByTestId("output-save-snapshot"));
        ui.RunUntilIdle();
        Assert.AreEqual(beforeSnapshots + 1, state.Snapshots.Count);

        ui.Click(ui.FindByTestId("output-close"));
        ui.RunUntilIdle();
        Assert.IsFalse(state.OutputCardOpen);
    }

    [TestMethod]
    public void CodexProtocolRequestUserInputAndTurnCompletedPreserveOutput()
    {
        var state = new AppState();
        var engine = new CodexAppServerEngine(state);

        MethodInfo? handleReq = typeof(CodexAppServerEngine).GetMethod("HandleServerRequest", BindingFlags.Instance | BindingFlags.NonPublic);
        MethodInfo? handleNotif = typeof(CodexAppServerEngine).GetMethod("HandleNotification", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(handleReq);
        Assert.IsNotNull(handleNotif);

        var reqParams = JsonNode.Parse("""{"questions":[{"id":"q_format","header":"Format","question":"Pick output format","options":[{"label":"PNG","description":"Lossless"},{"label":"WebP","description":"Compact"}]}]}""")!.AsObject();

        handleReq.Invoke(engine, [JsonValue.Create(42)!, "item/tool/requestUserInput", reqParams]);
        Assert.IsNotNull(state.PendingQuestion);
        Assert.AreEqual("Format", state.PendingQuestion.Items[0].Header);
        Assert.AreEqual(2, state.PendingQuestion.Items[0].Options.Count);

        handleNotif.Invoke(engine, ["item/agentMessage/delta", new JsonObject { ["delta"] = "Final summary ready.", ["itemId"] = "m1" }]);
        handleNotif.Invoke(engine, ["turn/completed", new JsonObject()]);

        Assert.AreEqual("Final summary ready.", state.LatestOutput);
        Assert.IsTrue(state.OutputCardOpen);
        Assert.IsFalse(state.OutputStreaming);
        Assert.AreEqual(string.Empty, state.Bubble);
    }

    [TestMethod]
    public void LongStreamingAndCompletedOutputDoesNotCrashLayout()
    {
        var state = new AppState();
        state.TestEngineOverride = new FakeAgentEngine(state);
        string longText = string.Join("\n", Enumerable.Range(1, 20).Select(i => $"Line {i}: Detailed model output explaining code changes and verification steps."));
        using (UITest petUi = UITest.Mount(() => new PetView(state), new Size(Tokens.PetWindowWidth, Tokens.PetWindowHeight)))
        {
            petUi.RunUntilIdle();
            state.UpdateLatestOutput(longText, streaming: true);
            petUi.RunUntilIdle();
            state.UpdateLatestOutput(longText, streaming: false);
            petUi.RunUntilIdle();
            Assert.IsNotNull(TryFind(petUi, "output-card"));
        }

        state.KitchenOpen = true;
        using UITest kitchenUi = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        kitchenUi.RunUntilIdle();
        Assert.IsNotNull(TryFind(kitchenUi, "output-card"));
    }

    [TestMethod]
    public void FlowScreenCompactStepsExpandCollapseAndReplyMarkdownAndQuickBarWork()
    {
        var state = new AppState();
        state.TestEngineOverride = new FakeAgentEngine(state);
        state.KitchenOpen = true;
        state.ScreenIndex = 1;

        var round = new RoundInfo { Index = 1, Goal = "Test" };
        var workStep = new StepNode
        {
            Id = "s_work",
            Round = 1,
            Title = "Run dotnet test",
            Detail = "dotnet test src/Kitchen/Kitchen.slnx",
            Status = StepStatus.Done,
        };
        var replyStep = new StepNode
        {
            Id = "s_reply",
            Round = 1,
            IsReply = true,
            Title = I18n.T("flow.assistant_reply"),
            Detail = "## Done\n- All tests passed\n```sh\ndotnet test\n```",
            Status = StepStatus.Done,
        };
        round.Steps.Add(workStep);
        round.Steps.Add(replyStep);
        state.Rounds.Add(round);

        Assert.AreEqual(1f, FlowScreen.ComputeStepOpacity(replyStep));
        Assert.IsTrue(FlowScreen.ComputeStepOpacity(workStep) < 1f);

        using (UITest ui = UITest.Mount(() => new FlowScreen(state), new Size(920, 700)))
        {
            ui.RunUntilIdle();

            Assert.IsFalse(workStep.IsExpanded);
            ui.Click(ui.FindByTestId("step-toggle-s_work"));
            ui.RunUntilIdle();
            Assert.IsTrue(workStep.IsExpanded);

            ui.Click(ui.FindByTestId("step-toggle-s_work"));
            ui.RunUntilIdle();
            Assert.IsFalse(workStep.IsExpanded);
        }

        // Shared bottom prompt bar in KitchenView switches to quick-reply mode on Screen 1
        using (UITest kUi = UITest.Mount(() => new KitchenView(state), new Size(1280, 820)))
        {
            kUi.RunUntilIdle();
            Assert.IsNotNull(TryFind(kUi, "flow-reply-input"));
            Assert.IsNotNull(TryFind(kUi, "flow-reply-send"));
            state.FlowReplyDraft = "Continue";
            kUi.RunUntilIdle();
            kUi.Click(kUi.FindByTestId("flow-reply-send"));
            kUi.RunUntilIdle();
            Assert.AreEqual("Continue", state.Goal);
        }
    }

    [TestMethod]
    public void CodexReasoningExtractsRealSummaryHeadingWhenAvailable()
    {
        var state = new AppState();
        var engine = new CodexAppServerEngine(state);
        state.Rounds.Add(new RoundInfo { Index = 1, Goal = "Check" });
        typeof(CodexAppServerEngine).GetField("_activeRound", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(engine, state.Rounds[0]);

        MethodInfo? handleNotif = typeof(CodexAppServerEngine).GetMethod("HandleNotification", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(handleNotif);

        var item = JsonNode.Parse("""{"id":"r1","type":"reasoning","summary":["**Inspecting chart layout**\nChecking legacy charts."]}""")!.AsObject();
        handleNotif.Invoke(engine, ["item/completed", new JsonObject { ["item"] = item }]);

        StepNode added = state.Rounds[0].Steps[^1];
        Assert.AreEqual("Inspecting chart layout", added.Title);
        Assert.IsTrue(added.Detail.Contains("Checking legacy charts."));
    }

    [TestMethod]
    public void TypingInFlowReplyAndQuestionInputsPreservesTextFieldInstanceAndFocus()
    {
        var state = new AppState();
        state.TestEngineOverride = new FakeAgentEngine(state);
        state.KitchenOpen = true;
        state.ScreenIndex = 1;
        ((FakeAgentEngine)state.Engine).SimulateQuestion("Confirm", "Proceed?", "Yes", "No");

        using UITest ui = UITest.Mount(() => new KitchenView(state), new Size(1280, 820));
        ui.RunUntilIdle();

        Node flowInputBefore = ui.FindByTestId("flow-reply-input");
        ui.Click(flowInputBefore);
        ui.Type("abc");
        ui.RunUntilIdle();
        Node flowInputAfter = ui.FindByTestId("flow-reply-input");
        Assert.AreSame(flowInputBefore, flowInputAfter, "Flow reply TextField must not be recreated on keystrokes");
        Assert.AreEqual("abc", state.FlowReplyDraft);

        Node qInputBefore = ui.FindByTestId("question-input");
        ui.Click(qInputBefore);
        ui.Type("xyz");
        ui.RunUntilIdle();
        Node qInputAfter = ui.FindByTestId("question-input");
        Assert.AreSame(qInputBefore, qInputAfter, "Question TextField must not be recreated on keystrokes");
        Assert.AreEqual("xyz", state.GetQuestionAnswer(state.PendingQuestion!.Items[0].Id));
    }

    [TestMethod]
    public async Task ProductionEnginesIncludeCodexClaudeCodeParameterizedAcpAndTcodeWithoutMock()
    {
        var state = new AppState(seedMockData: false);
        AgentBackendKind[] kinds = state.Engines.Select(e => e.Kind).ToArray();
        CollectionAssert.AreEqual(
            new[]
            {
                AgentBackendKind.Codex,
                AgentBackendKind.ClaudeCode,
                AgentBackendKind.OpenCode,
                AgentBackendKind.GeminiCli,
                AgentBackendKind.Pi,
                AgentBackendKind.Tcode,
            },
            kinds);

        Assert.IsTrue(state.Engines.All(e => !string.Equals(e.DisplayName, "Mock", StringComparison.OrdinalIgnoreCase)));

        IAgentEngine gemini = state.Engines.First(e => e.Kind == AgentBackendKind.GeminiCli);
        Assert.AreEqual("Gemini CLI", gemini.DisplayName);
        if (!gemini.Available)
            Assert.AreEqual(0, (await gemini.ListModelsAsync()).Count);

        IAgentEngine pi = state.Engines.First(e => e.Kind == AgentBackendKind.Pi);
        Assert.AreEqual("Pi", pi.DisplayName);
        if (!pi.Available)
            Assert.AreEqual(0, (await pi.ListModelsAsync()).Count);
    }
}
