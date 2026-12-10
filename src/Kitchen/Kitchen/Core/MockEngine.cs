using Fuju;

namespace Kitchen.Core;

/// <summary>
/// The stand-in for tcode: runs a scripted round covering folder-scan waterfall, code dependency diff,
/// yellow-light 3s buffer, red-light approval gate, and design keyframes so the entire frontend shell
/// can be exercised end-to-end before wiring live paid sessions.
/// </summary>
public sealed class MockEngine : IAgentEngine
{
    private readonly AppState _state;
    private CancellationTokenSource? _cts;
    private TaskCompletionSource<bool>? _redGate;
    private TaskCompletionSource<IReadOnlyDictionary<string, string>?>? _questionGate;
    private string? _sessionId;
    private string? _sessionTitle;

    public MockEngine(AppState state) => _state = state;

    public AgentBackendKind Kind => AgentBackendKind.Mock;
    public string DisplayName => "Mock";
    public bool Available => true;
    public string? ActiveSessionId => _sessionId;
    public string? ActiveSessionTitle => _sessionTitle;
    public string WorkingDirectory { get; set; } = Environment.CurrentDirectory;
    public AgentExecutionMode ExecutionMode { get; set; } = AgentExecutionMode.AskApproval;
    public string? SelectedModel { get; set; } = "mock-balanced";
    public string? SelectedEffort { get; set; } = "medium";
    public bool SupportsAutoReview => true;

    public Task<IReadOnlyList<AgentModelInfo>> ListModelsAsync()
    {
        IReadOnlyList<AgentModelInfo> models =
        [
            new("mock-fast", "Mock Fast · Flash", "Lightweight mock runner", ["low", "medium"], "low"),
            new("mock-balanced", "Mock Balanced · Pro", "Default balanced mock runner", ["low", "medium", "high"], "medium", IsDefault: true),
            new("mock-deep", "Mock Deep · Architect", "Deep reasoning mock runner", ["low", "medium", "high", "xhigh"], "high"),
        ];
        return Task.FromResult(models);
    }

    /// <inheritdoc/>
    public bool IsRunning => _cts is not null && !_cts.IsCancellationRequested;

    public Task<IReadOnlyList<AgentSessionSummary>> ListSessionsAsync(string? cwdFilter = null)
    {
        var list = new List<AgentSessionSummary>()
        {
            new("mock-01", I18n.T("mock.goal.tidy"), WorkingDirectory, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), _sessionId == "mock-01"),
            new("mock-02", I18n.T("mock.goal.poster"), WorkingDirectory, DateTimeOffset.UtcNow.AddMinutes(-12).ToUnixTimeSeconds(), _sessionId == "mock-02"),
        };
        return Task.FromResult<IReadOnlyList<AgentSessionSummary>>(list);
    }

    public Task<bool> SelectSessionAsync(string sessionId, bool fork = false)
    {
        _sessionId = fork ? sessionId + "-fork" : sessionId;
        _sessionTitle = fork ? "Fork " + sessionId : sessionId;
        var r1 = new RoundInfo { Index = 1, Goal = I18n.T("mock.goal.tidy") };
        r1.Steps.Add(new StepNode { Id = _state.NextId("step"), Round = 1, Title = I18n.T("step.think"), Detail = "session history", Status = StepStatus.Done });
        r1.Steps.Add(new StepNode { Id = _state.NextId("step"), Round = 1, Title = I18n.T("step.scan", 48, 2), Detail = WorkingDirectory, Status = StepStatus.Done });

        var r2 = new RoundInfo { Index = 2, Goal = I18n.T("mock.goal.poster") };
        r2.Steps.Add(new StepNode { Id = _state.NextId("step"), Round = 2, Title = I18n.T("step.edit", "Theme.cs"), Detail = "+12 -4", Kind = StepKind.CodeDiff, DiffSummary = "+12 -4", Status = StepStatus.Done });
        r2.Steps.Add(new StepNode { Id = _state.NextId("step"), Round = 2, IsReply = true,
                            Title = I18n.T("flow.assistant_reply"), Detail = $"Attached session #{_sessionId}", Status = StepStatus.Done });
        _state.Rounds.ReplaceAll([r1, r2]);
        _state.StepsVersion++;
        return Task.FromResult(true);
    }

    public void CreateNewSession(string? cwd = null)
    {
        if (!string.IsNullOrWhiteSpace(cwd))
            WorkingDirectory = cwd;
        _sessionId = null;
        _sessionTitle = null;
    }

    /// <inheritdoc/>
    public void Start(string goalKey) => StartCustom(I18n.T(goalKey));

    /// <inheritdoc/>
    public void StartCustom(string goalText) =>
        Dispatch(new KitchenDispatch(goalText, [], [], string.Empty));

    /// <inheritdoc/>
    public void Dispatch(KitchenDispatch dispatch)
    {
        Abort();
        var cts = new CancellationTokenSource();
        _cts = cts;
        _ = RunAsync(dispatch, cts.Token);
    }

    /// <inheritdoc/>
    public void Abort()
    {
        _cts?.Cancel();
        _cts = null;
        _redGate?.TrySetResult(false);
        _redGate = null;
        _questionGate?.TrySetResult(null);
        _questionGate = null;
        _state.PendingQuestion = null;
        _state.OutputStreaming = false;
        _state.Running = false;
        _state.Traffic = TrafficLight.Green;
        _state.YellowProgress = 0f;
        _state.ApprovalReason = string.Empty;
        _state.Bubble = string.Empty;
    }

    /// <inheritdoc/>
    public void Steer(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        _state.Bubble = text;
    }

    /// <inheritdoc/>
    public void AnswerQuestion(string requestId, IReadOnlyDictionary<string, string> answers)
    {
        _questionGate?.TrySetResult(answers);
        _questionGate = null;
        if (_state.Rounds.Count > 0)
        {
            RoundInfo round = _state.Rounds[^1];
            string summary = string.Join("; ", answers.Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).Select(kv => kv.Value.Trim()));
            if (summary.Length > 0)
            {
                round.Steps.Add(new StepNode
                {
                    Id = _state.NextId("step"),
                    Round = round.Index,
                    Title = I18n.T("question.answered"),
                    Detail = summary,
                    Status = StepStatus.Done,
                });
                _state.StepsVersion++;
            }
        }
    }

    /// <inheritdoc/>
    public void DismissQuestion(string requestId)
    {
        _questionGate?.TrySetResult(null);
        _questionGate = null;
    }

    /// <summary>Raises a sample question prompt for UI testing and interactive flows.</summary>
    public void SimulateQuestion(string header, string question, params string[] options)
    {
        var opts = options.Select(o => new AgentQuestionOption(o)).ToList();
        var item = new AgentQuestionItem(_state.NextId("q"), header, question, opts, IsOther: true);
        _state.PresentQuestion(new AgentQuestionRequest(_state.NextId("qreq"), [item]));
    }

    /// <inheritdoc/>
    public void ResolveYellow(bool allow)
    {
        if (allow)
        {
            _state.Traffic = TrafficLight.Green;
            _state.YellowProgress = 0f;
            return;
        }

        Abort();
    }

    /// <inheritdoc/>
    public void ResolveRed(bool allow)
    {
        TaskCompletionSource<bool>? gate = _redGate;
        _redGate = null;
        _state.ApprovalReason = string.Empty;
        if (allow)
        {
            _state.Traffic = TrafficLight.Green;
            gate?.TrySetResult(true);
            return;
        }

        gate?.TrySetResult(false);
        Abort();
    }

    /// <inheritdoc/>
    public void Fork(StepNode step)
    {
        _state.ScreenIndex = 0;
        _state.AddSnapshot(SnapshotKind.Step, step.Title, step.Detail);
        _state.AddCard(CardSource.Step, step.Id, step.Title, I18n.T("common.round", step.Round), 320, 160);
        Start("mock.goal.fix");
    }

    private async Task RunAsync(KitchenDispatch dispatch, CancellationToken token)
    {
        string goal = dispatch.Goal;
        _state.Goal = goal;
        _state.Running = true;
        _state.Traffic = TrafficLight.Green;
        _state.ApprovalReason = string.Empty;
        _state.Bubble = I18n.T("bubble.goal", goal);

        var round = new RoundInfo { Index = _state.Rounds.Count + 1, Goal = goal };
        _state.Rounds.Add(round);

        try
        {
            await EmitAsync(round, I18n.T("step.think"), "planner", token, 650);

            _state.Bubble = I18n.T("bubble.sub", I18n.T("step.scan", 142, 3));
            var scanStep = new StepNode
            {
                Id = _state.NextId("step"),
                Round = round.Index,
                Title = I18n.T("step.scan", 142, 3),
                Detail = @"D:\assets\brutalist",
                Status = StepStatus.Running,
                Kind = StepKind.FileScan,
                ScannedCount = 142,
                HitCount = 3,
            };
            if (dispatch.Nodes.Count > 0)
            {
                foreach (DispatchNode n in dispatch.Nodes.Take(3))
                    scanStep.Artifacts.Add(new StepArtifact(n.Title, n.Note.Length > 0 ? n.Note : n.Subtitle, n.BodyPreview, true));
            }
            else
            {
                scanStep.Artifacts.Add(new StepArtifact("tex_01.png", "2048×2048", string.Empty, true));
                scanStep.Artifacts.Add(new StepArtifact("tex_04.png", "4096×4096", string.Empty, true));
                scanStep.Artifacts.Add(new StepArtifact("mask_02.png", "alpha", string.Empty, false));
            }
            await RunStepAsync(round, scanStep, token, 950);

            var codeStep = new StepNode
            {
                Id = _state.NextId("step"),
                Round = round.Index,
                Title = I18n.T("step.edit", "PosterView.cs"),
                Detail = "diff +12 -4",
                DiffSummary = "+12 -4",
                Status = StepStatus.Running,
                Kind = StepKind.CodeDiff,
            };
            codeStep.Artifacts.Add(new StepArtifact("MainApp", "entry", string.Empty, false));
            codeStep.Artifacts.Add(new StepArtifact("PosterView", "render", string.Empty, true));
            codeStep.Artifacts.Add(new StepArtifact("TokenStore", "theme", string.Empty, false));
            await RunStepAsync(round, codeStep, token, 750);

            if (ExecutionMode == AgentExecutionMode.AskApproval)
            {
                // Yellow-light scope drift: 3s buffer countdown.
                StepNode yellow = new()
                {
                    Id = _state.NextId("step"),
                    Round = round.Index,
                    Title = I18n.T("step.drift"),
                    Detail = I18n.T("traffic.yellow"),
                    Status = StepStatus.Running,
                    Pacing = TrafficLight.Yellow,
                };
                round.Steps.Add(yellow);
                _state.StepsVersion++;
                _state.Traffic = TrafficLight.Yellow;
                _state.Bubble = I18n.T("bubble.blocker", I18n.T("step.drift"));
                if (!await CountdownAsync(token))
                    return;
                yellow.Status = StepStatus.Done;
                _state.StepsVersion++;

                // Red-light approval gate: waits for human confirmation.
                var redStep = new StepNode
                {
                    Id = _state.NextId("step"),
                    Round = round.Index,
                    Title = I18n.T("step.edit", "poster.psd"),
                    Detail = I18n.T("traffic.red"),
                    Status = StepStatus.Blocked,
                    Pacing = TrafficLight.Red,
                };
                round.Steps.Add(redStep);
                _state.StepsVersion++;
                _state.Traffic = TrafficLight.Red;
                _state.ApprovalReason = I18n.T("traffic.red_reason");
                _state.Bubble = I18n.T("bubble.blocker", _state.ApprovalReason);

                var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                _redGate = gate;
                using CancellationTokenRegistration reg = token.Register(() => gate.TrySetCanceled(token));
                Task completed = await Task.WhenAny(gate.Task, Task.Delay(12000, token));
                bool allowed = completed == gate.Task ? await gate.Task : true;
                _redGate = null;
                _state.ApprovalReason = string.Empty;
                if (!allowed || token.IsCancellationRequested)
                    return;

                redStep.Pacing = TrafficLight.Green;
                redStep.Status = StepStatus.Done;
                _state.Traffic = TrafficLight.Green;
                _state.StepsVersion++;
            }
            else if (ExecutionMode == AgentExecutionMode.AutoReview)
            {
                await EmitAsync(round, I18n.T("agent.mode.auto_review"), I18n.T("agent.mode.auto_review_step"), token, 450);
            }

            _state.Bubble = I18n.T("bubble.plan", I18n.T("step.run", "export preview"));
            var designStep = new StepNode
            {
                Id = _state.NextId("step"),
                Round = round.Index,
                Title = I18n.T("step.run", "export preview"),
                Detail = "exit 0",
                Status = StepStatus.Running,
                Kind = StepKind.Design,
            };
            designStep.Artifacts.Add(new StepArtifact("Frame 01", "layout", string.Empty, false));
            designStep.Artifacts.Add(new StepArtifact("Frame 02", "contrast", string.Empty, false));
            designStep.Artifacts.Add(new StepArtifact("Export", "ready", string.Empty, true));
            await RunStepAsync(round, designStep, token, 700);

            string summary = I18n.T("mock.output_summary", goal);
            round.Steps.Add(new StepNode
            {
                Id = _state.NextId("step"),
                Round = round.Index,
                IsReply = true,
                            Title = I18n.T("flow.assistant_reply"),
                Detail = summary,
                Status = StepStatus.Done,
            });
            _state.StepsVersion++;
            _state.UpdateLatestOutput(summary, streaming: false);
        }
        catch (OperationCanceledException)
        {
            _state.Bubble = string.Empty;
            _state.ApprovalReason = string.Empty;
        }
        finally
        {
            if (_state.Running && !token.IsCancellationRequested)
            {
                _state.Bubble = string.Empty;
                _state.ApprovalReason = string.Empty;
                _state.Running = false;
                _state.Traffic = TrafficLight.Green;
                if (_cts is not null && _cts.Token == token)
                    _cts = null;
            }
        }
    }

    private async Task<bool> CountdownAsync(CancellationToken token)
    {
        const int Steps = 30;
        for (int i = 0; i <= Steps; i++)
        {
            token.ThrowIfCancellationRequested();
            _state.YellowProgress = i / (float)Steps;
            await Task.Delay(100, token);
            if (_state.Traffic != TrafficLight.Yellow)
                return _state.Running;
        }

        _state.YellowProgress = 0f;
        return _state.Running;
    }

    private Task<StepNode> EmitAsync(RoundInfo round, string title, string detail, CancellationToken token, int milliseconds)
    {
        var step = new StepNode
        {
            Id = _state.NextId("step"),
            Round = round.Index,
            Title = title,
            Detail = detail,
            Status = StepStatus.Running,
        };
        return RunStepAsync(round, step, token, milliseconds);
    }

    private async Task<StepNode> RunStepAsync(RoundInfo round, StepNode step, CancellationToken token, int milliseconds)
    {
        round.Steps.Add(step);
        _state.StepsVersion++;
        await Task.Delay(milliseconds, token);
        step.Status = StepStatus.Done;
        _state.StepsVersion++;
        return step;
    }
}
