namespace Kitchen.Core;

/// <summary>Modular execution backends selectable in the Kitchen Agent panel.</summary>
public enum AgentBackendKind
{
    Codex,
    ClaudeCode,
    OpenCode,
    GeminiCli,
    Pi,
    Tcode,
}

/// <summary>Execution safety &amp; approval routing mode for agent runs.</summary>
public enum AgentExecutionMode
{
    AskApproval,
    AutoReview,
    FullAccess,
}

/// <summary>One selectable LLM model exposed by an agent backend, along with its supported reasoning efforts.</summary>
public sealed record AgentModelInfo(
    string Id,
    string DisplayName,
    string Description,
    IReadOnlyList<string> SupportedEfforts,
    string DefaultEffort,
    bool IsDefault = false);

/// <summary>One project session exposed by an agent backend or tcode controller.</summary>
public sealed record AgentSessionSummary(
    string Id,
    string Title,
    string Cwd,
    long UpdatedAtUnix = 0,
    bool IsActive = false,
    bool IsForked = false,
    bool IsLocked = false);

/// <summary>Structured task dispatch built from the countertop cards, optional notes, verb links, and intent.</summary>
public sealed record DispatchNode(
    string Id,
    CardSource Source,
    string Title,
    string Subtitle,
    string Note,
    string BodyPreview);

/// <summary>One permissioned verb link between two dispatched countertop cards.</summary>
public sealed record DispatchEdge(string FromId, string ToId, VerbKind Verb, string CustomLabel = "");

/// <summary>Complete structured context payload sent from PrepScreen to the underlying agent engine on Fire.</summary>
public sealed record KitchenDispatch(
    string Goal,
    IReadOnlyList<DispatchNode> Nodes,
    IReadOnlyList<DispatchEdge> Edges,
    string ActiveWindowTitle);

/// <summary>
/// Modular contract between the Kitchen UI shell and any execution backend
/// (<see cref="CodexAppServerEngine"/>, <see cref="ClaudeCodeEngine"/>, <see cref="AcpAgentEngine"/>, or <see cref="TcodeHeadlessEngine"/>).
/// </summary>
public interface IAgentEngine
{
    AgentBackendKind Kind { get; }
    string DisplayName { get; }
    bool Available { get; }
    bool IsRunning { get; }
    string? ActiveSessionId { get; }
    string? ActiveSessionTitle { get; }
    string WorkingDirectory { get; set; }

    void Start(string goalKey);
    void StartCustom(string goalText);
    void Dispatch(KitchenDispatch dispatch);
    void Abort();
    void Steer(string text);
    void ResolveYellow(bool allow);
    void ResolveRed(bool allow);
    void Fork(StepNode step);
    void AnswerQuestion(string requestId, IReadOnlyDictionary<string, string> answers) { }
    void DismissQuestion(string requestId) { }
    void Reply(string text)
    {
        if (IsRunning)
            Steer(text);
        else
            StartCustom(text);
    }

    AgentExecutionMode ExecutionMode { get => AgentExecutionMode.AskApproval; set { } }
    string? SelectedModel { get => null; set { } }
    string? SelectedEffort { get => null; set { } }
    bool SupportsAutoReview => false;
    IReadOnlyList<AgentExecutionMode> SupportedExecutionModes => SupportsAutoReview
        ? [AgentExecutionMode.AskApproval, AgentExecutionMode.AutoReview, AgentExecutionMode.FullAccess]
        : [AgentExecutionMode.AskApproval, AgentExecutionMode.FullAccess];

    Task<IReadOnlyList<AgentModelInfo>> ListModelsAsync() => Task.FromResult<IReadOnlyList<AgentModelInfo>>([]);
    Task<IReadOnlyList<AgentSessionSummary>> ListSessionsAsync(string? cwdFilter = null);
    Task<bool> SelectSessionAsync(string sessionId, bool fork = false);
    void CreateNewSession(string? cwd = null);
}
