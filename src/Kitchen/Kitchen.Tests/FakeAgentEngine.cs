using Kitchen.Core;

namespace Kitchen.Tests;

/// <summary>In-memory test double for <see cref="IAgentEngine"/> used only inside <c>Kitchen.Tests</c>.</summary>
internal sealed class FakeAgentEngine : IAgentEngine
{
    private readonly AppState _state;

    public FakeAgentEngine(AppState state) => _state = state;

    public AgentBackendKind Kind => AgentBackendKind.Codex;
    public string DisplayName => "FakeTest";
    public bool Available => true;
    public bool IsRunning => _state.Running;
    public string? ActiveSessionId { get; private set; }
    public string? ActiveSessionTitle { get; private set; }
    public string WorkingDirectory { get; set; } = Environment.CurrentDirectory;
    public AgentExecutionMode ExecutionMode { get; set; } = AgentExecutionMode.AskApproval;
    public string? SelectedModel { get; set; }
    public string? SelectedEffort { get; set; }
    public bool SupportsAutoReview => true;

    public Task<IReadOnlyList<AgentModelInfo>> ListModelsAsync() =>
        Task.FromResult<IReadOnlyList<AgentModelInfo>>(
        [
            new("mock-fast", "Fake Fast", "Fast model", ["low", "medium"], "low", IsDefault: true),
            new("mock-deep", "Fake Pro", "Deep model", ["low", "medium", "high", "xhigh"], "high"),
            new("mock-mini", "Fake Mini", "Light model", ["minimal", "low"], "minimal"),
        ]);

    public void Start(string goalKey) => StartCustom(I18n.T(goalKey));

    public void StartCustom(string goalText) => Dispatch(new KitchenDispatch(goalText, [], [], string.Empty));

    public void Dispatch(KitchenDispatch dispatch)
    {
        _state.Goal = dispatch.Goal;
        _state.Running = false;
        var round = new RoundInfo { Index = _state.Rounds.Count + 1, Goal = dispatch.Goal };
        round.Steps.Add(new StepNode
        {
            Id = _state.NextId("step"),
            Round = round.Index,
            IsReply = true,
            Title = I18n.T("flow.assistant_reply"),
            Detail = $"Handled: {dispatch.Goal}",
            Status = StepStatus.Done,
        });
        _state.Rounds.Add(round);
        _state.StepsVersion++;
        _state.UpdateLatestOutput($"Handled: {dispatch.Goal}", streaming: false);
    }

    public void Abort()
    {
        _state.Running = false;
        _state.PendingQuestion = null;
        _state.Bubble = string.Empty;
    }

    public void Steer(string text) => _state.Bubble = text;
    public void ResolveYellow(bool allow) { if (!allow) Abort(); }
    public void ResolveRed(bool allow) { if (!allow) Abort(); }

    public void AnswerQuestion(string requestId, IReadOnlyDictionary<string, string> answers)
    {
        if (_state.Rounds.Count > 0)
        {
            string summary = string.Join("; ", answers.Values);
            _state.Rounds[^1].Steps.Add(new StepNode
            {
                Id = _state.NextId("step"),
                Round = _state.Rounds[^1].Index,
                Title = I18n.T("question.answered"),
                Detail = summary,
                Status = StepStatus.Done,
            });
            _state.StepsVersion++;
        }
    }

    public void Fork(StepNode step)
    {
        _state.ScreenIndex = 0;
        _state.AddSnapshot(SnapshotKind.Step, step.Title, step.Detail);
        _state.AddCard(CardSource.Step, step.Id, step.Title, I18n.T("common.round", step.Round), 320, 160);
    }

    public void SimulateQuestion(string header, string question, params string[] options)
    {
        var opts = options.Select(o => new AgentQuestionOption(o)).ToList();
        var item = new AgentQuestionItem(_state.NextId("q"), header, question, opts, IsOther: true);
        _state.PresentQuestion(new AgentQuestionRequest(_state.NextId("qreq"), [item]));
    }

    public Task<IReadOnlyList<AgentSessionSummary>> ListSessionsAsync(string? cwdFilter = null) =>
        Task.FromResult<IReadOnlyList<AgentSessionSummary>>(
        [
            new("s1", "Session 1", WorkingDirectory, 200, IsActive: ActiveSessionId == "s1"),
            new("s2", "Session 2", WorkingDirectory, 100, IsActive: ActiveSessionId == "s2"),
        ]);

    public Task<bool> SelectSessionAsync(string sessionId, bool fork = false)
    {
        ActiveSessionId = sessionId;
        ActiveSessionTitle = $"Test #{sessionId}";
        return Task.FromResult(true);
    }

    public void CreateNewSession(string? cwd = null)
    {
        ActiveSessionId = null;
        ActiveSessionTitle = null;
        _state.Rounds.Clear();
        _state.StepsVersion++;
    }
}
