using System.Text.Json.Nodes;
using Kitchen.Core;

namespace Kitchen.Tests;

/// <summary>Zero-cost verification of <see cref="CodexProtocol"/> and <see cref="CodexAppServerEngine"/> JSON-RPC handling.</summary>
[TestClass]
public sealed class CodexProtocolTests
{
    [TestMethod]
    public void FormatDispatchIncludesNotesAndPermissionGraph()
    {
        var dispatch = new KitchenDispatch(
            Goal: "Fix layout",
            Nodes:
            [
                new DispatchNode("c1", CardSource.Window, "MainApp.cs", "Code", "preserve theme", @"D:\repo\MainApp.cs"),
                new DispatchNode("c2", CardSource.Snapshot, "error.txt", "text", string.Empty, "NullRef"),
            ],
            Edges:
            [
                new DispatchEdge("c2", "c1", VerbKind.Reference),
            ],
            ActiveWindowTitle: "MainApp.cs");

        string prompt = CodexProtocol.FormatDispatchPrompt(dispatch);
        Assert.IsTrue(prompt.Contains("Fix layout"));
        Assert.IsTrue(prompt.Contains("preserve theme"));
        Assert.IsTrue(prompt.Contains("Reference [read-only]"));

        JsonObject turnParams = CodexProtocol.BuildTurnStartParams("thr-1", dispatch);
        Assert.AreEqual("thr-1", turnParams["threadId"]?.GetValue<string>());
        Assert.AreEqual(1, (turnParams["input"] as JsonArray)?.Count);
    }

    [TestMethod]
    public void EngineParsesServerStreamIntoStepsDiffsAndRedLightApproval()
    {
        var state = new AppState(seedMockData: false);
        using var engine = new CodexAppServerEngine(state);

        state.Running = true;
        var round = new RoundInfo { Index = 1, Goal = "Check diff" };
        state.Rounds.Add(round);

        engine.AttachRoundForTest(round);
        engine.HandleServerLine("""{"jsonrpc":"2.0","method":"item/started","params":{"item":{"id":"cmd-1","type":"commandExecution","command":"rg tokens","cwd":"D:\\repo","commandActions":[{"type":"search","query":"tokens","path":"D:\\repo"}]}}}""");
        Assert.AreEqual(1, round.Steps.Count);
        Assert.AreEqual(StepKind.FileScan, round.Steps[0].Kind);

        engine.HandleServerLine("""{"jsonrpc":"2.0","method":"item/completed","params":{"item":{"id":"fc-1","type":"fileChange","changes":[{"path":"D:\\repo\\Tokens.cs","kind":{"type":"update"},"diff":"--- a/Tokens.cs\n+++ b/Tokens.cs\n-a\n+b\n+c"}]}}}""");
        Assert.AreEqual(2, round.Steps.Count);
        Assert.AreEqual(StepKind.CodeDiff, round.Steps[1].Kind);
        Assert.AreEqual("+2 -1", round.Steps[1].DiffSummary);
        engine.HandleServerLine("""{"jsonrpc":"2.0","method":"turn/started","params":{"threadId":"t1","turn":{"id":"turn-1","items":[],"status":"inProgress"}}}""");
        engine.HandleServerLine("""{"jsonrpc":"2.0","method":"item/agentMessage/delta","params":{"delta":"Inspecting repo"}}""");
        Assert.AreEqual("Inspecting repo", state.Bubble);

        engine.HandleServerLine("""{"jsonrpc":"2.0","id":77,"method":"item/commandExecution/requestApproval","params":{"command":"rm -rf dist","reason":"Delete build output"}}""");
        Assert.AreEqual(TrafficLight.Red, state.Traffic);
        Assert.AreEqual("Delete build output", state.ApprovalReason);

        engine.ResolveRed(allow: true);
        Assert.AreEqual(TrafficLight.Green, state.Traffic);
        Assert.AreEqual(string.Empty, state.ApprovalReason);

        engine.HandleServerLine("""{"jsonrpc":"2.0","method":"turn/completed","params":{"threadId":"t1","turn":{"id":"turn-1","status":"completed"}}}""");
        Assert.IsFalse(state.Running);
    }

    [TestMethod]
    public void CountUnifiedDiffLinesParsesAddedAndRemovedCounts()
    {
        string diff = """
            --- a/File.cs
            +++ b/File.cs
            @@ -1,3 +1,4 @@
             unchanged
            -oldLine
            +newLine1
            +newLine2
            """;
        (int added, int removed) = CodexProtocol.CountUnifiedDiffLines(diff);
        Assert.AreEqual(2, added);
        Assert.AreEqual(1, removed);
    }

    [TestMethod]
    public async Task LiveCodexAppServerHandshakeAndThreadListSucceedWithoutBom()
    {
        if (!CodexAppServerEngine.IsAvailable())
            return;
        var state = new AppState(seedMockData: false);
        using var engine = new CodexAppServerEngine(state);
        bool ok = await engine.ProbeHandshakeAsync();
        Assert.IsTrue(ok, "codex app-server initialize + thread/list must respond without hanging on BOM");
        IReadOnlyList<AgentSessionSummary> sessions = await engine.ListSessionsAsync();
        Assert.IsTrue(sessions.Count >= 1, "expected at least one local Codex session");

        IReadOnlyList<AgentModelInfo> models = await engine.ListModelsAsync();
        Assert.IsTrue(models.Count >= 1, "expected live Codex model/list to return selectable models");
        Assert.IsTrue(models.Any(m => m.SupportedEfforts.Count >= 2), "expected models to carry supportedReasoningEfforts");
    }

    [TestMethod]
    public void CodexProtocolEncodesExecutionModesModelsAndReasoningEfforts()
    {
        JsonObject askStart = CodexProtocol.BuildThreadStartParams(@"D:
epo", AgentExecutionMode.AskApproval, "gemini-4-hydrogen");
        Assert.AreEqual("on-request", askStart["approvalPolicy"]?.GetValue<string>());
        Assert.AreEqual("user", askStart["approvalsReviewer"]?.GetValue<string>());
        Assert.AreEqual("workspace-write", askStart["sandbox"]?.GetValue<string>());
        Assert.AreEqual("gemini-4-hydrogen", askStart["model"]?.GetValue<string>());

        JsonObject autoStart = CodexProtocol.BuildThreadStartParams(@"D:
epo", AgentExecutionMode.AutoReview, null);
        Assert.AreEqual("on-request", autoStart["approvalPolicy"]?.GetValue<string>());
        Assert.AreEqual("auto_review", autoStart["approvalsReviewer"]?.GetValue<string>());
        Assert.AreEqual("workspace-write", autoStart["sandbox"]?.GetValue<string>());

        JsonObject fullStart = CodexProtocol.BuildThreadStartParams(@"D:
epo", AgentExecutionMode.FullAccess, "gemini-4-carbon");
        Assert.AreEqual("never", fullStart["approvalPolicy"]?.GetValue<string>());
        Assert.AreEqual("danger-full-access", fullStart["sandbox"]?.GetValue<string>());

        var dispatch = new KitchenDispatch("Test", [], [], string.Empty);
        JsonObject fullTurn = CodexProtocol.BuildTurnStartParams("thr-2", dispatch, AgentExecutionMode.FullAccess, "gemini-4-neon", "xhigh");
        Assert.AreEqual("never", fullTurn["approvalPolicy"]?.GetValue<string>());
        Assert.AreEqual("dangerFullAccess", fullTurn["sandboxPolicy"]?["type"]?.GetValue<string>());
        Assert.AreEqual("gemini-4-neon", fullTurn["model"]?.GetValue<string>());
        Assert.AreEqual("xhigh", fullTurn["effort"]?.GetValue<string>());

        JsonObject rawModels = new()
        {
            ["data"] = new JsonArray(
                new JsonObject
                {
                    ["id"] = "m-visible",
                    ["model"] = "m-visible",
                    ["displayName"] = "Visible Model",
                    ["hidden"] = false,
                    ["defaultReasoningEffort"] = "medium",
                    ["supportedReasoningEfforts"] = new JsonArray(
                        new JsonObject { ["reasoningEffort"] = "low" },
                        new JsonObject { ["reasoningEffort"] = "medium" },
                        new JsonObject { ["reasoningEffort"] = "xhigh" }),
                },
                new JsonObject
                {
                    ["id"] = "m-hidden",
                    ["model"] = "m-hidden",
                    ["hidden"] = true,
                })
        };
        IReadOnlyList<AgentModelInfo> parsed = CodexProtocol.ParseModelList(rawModels);
        Assert.AreEqual(1, parsed.Count);
        Assert.AreEqual("m-visible", parsed[0].Id);
        Assert.AreEqual(3, parsed[0].SupportedEfforts.Count);
        Assert.AreEqual("xhigh", parsed[0].SupportedEfforts[2]);
    }

    [TestMethod]
    public async Task AttachingSessionHydratesHistoricalTurnsIntoRoundsAndSteps()
    {
        var state = new AppState(seedMockData: false);
        using var engine = new CodexAppServerEngine(state);

        JsonArray turns = new(
            new JsonObject
            {
                ["id"] = "t-1",
                ["status"] = "completed",
                ["items"] = new JsonArray(
                    new JsonObject
                    {
                        ["type"] = "userMessage",
                        ["id"] = "u-1",
                        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "Goal: Inspect theme tokens\nActive Window: VSCode" }),
                    },
                    new JsonObject
                    {
                        ["type"] = "commandExecution",
                        ["id"] = "c-1",
                        ["command"] = "git reset --hard HEAD",
                        ["cwd"] = @"D:
epo",
                        ["status"] = "completed",
                    },
                    new JsonObject
                    {
                        ["type"] = "agentMessage",
                        ["id"] = "a-1",
                        ["text"] = "Historical reply restored.",
                    }),
            },
            new JsonObject
            {
                ["id"] = "t-2",
                ["status"] = "completed",
                ["items"] = new JsonArray(
                    new JsonObject
                    {
                        ["type"] = "userMessage",
                        ["id"] = "u-2",
                        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = "Goal: Follow up check" }),
                    },
                    new JsonObject
                    {
                        ["type"] = "agentMessage",
                        ["id"] = "a-2",
                        ["text"] = "Second round reply.",
                    }),
            });

        engine.HydrateTurnsIntoRounds(turns);
        Assert.AreEqual(2, state.Rounds.Count);
        Assert.AreEqual("Inspect theme tokens", state.Rounds[0].Goal);
        Assert.AreEqual(2, state.Rounds[0].Steps.Count);
        Assert.IsTrue(state.Rounds[0].Steps[0].IsSensitive);
        Assert.AreEqual("Historical reply restored.", state.Rounds[0].Steps[1].Detail);
        Assert.AreEqual("Follow up check", state.Rounds[1].Goal);
        Assert.AreEqual("Second round reply.", state.Rounds[1].Steps[0].Detail);

        // MockEngine attach also populates historical rounds, and StartFreshSession clears them.
        state.TestEngineOverride = new FakeAgentEngine(state);
        state.Sessions.Add(new AgentSessionSummary("mock-01", "Tidy", state.ProjectDirectory));
        bool bound = await state.BindSessionAsync("mock-01");
        Assert.IsTrue(bound);
        Assert.IsTrue(state.Rounds.Count >= 2, "attaching mock session should hydrate history rounds");

        state.StartFreshSession();
        Assert.AreEqual(0, state.Rounds.Count, "starting fresh session should clear previous session rounds");
    }
}
