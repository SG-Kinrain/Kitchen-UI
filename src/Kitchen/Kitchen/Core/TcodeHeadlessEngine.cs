using System.Text;
using System.Text.Json.Nodes;

namespace Kitchen.Core;

/// <summary>
/// Modular HTTP/RPC adapter for <c>tcode-headless</c> (local controller server driving Claude Code / Codex / DSH / ACP).
/// </summary>
public sealed class TcodeHeadlessEngine : IAgentEngine, IDisposable
{
    private readonly AppState _state;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };

    private bool _reachable;
    private string? _sessionId;
    private string? _sessionTitle;
    private string? _runId;
    private string? _pendingApprovalId;
    private CancellationTokenSource? _pollCts;

    public TcodeHeadlessEngine(AppState state) => _state = state;

    public AgentBackendKind Kind => AgentBackendKind.Tcode;
    public string DisplayName => "tcode";
    public bool Available => _reachable;
    public bool IsRunning => _state.Running;
    public string? ActiveSessionId => _sessionId;
    public string? ActiveSessionTitle => _sessionTitle;
    public string WorkingDirectory { get; set; } = Environment.CurrentDirectory;
    public AgentExecutionMode ExecutionMode { get; set; } = AgentExecutionMode.AskApproval;
    public string? SelectedModel { get; set; }
    public string? SelectedEffort { get; set; }
    public bool SupportsAutoReview => true;

    public async Task<IReadOnlyList<AgentModelInfo>> ListModelsAsync()
    {
        try
        {
            string body = await _http.GetStringAsync(BaseUrl + "/models");
            if (JsonNode.Parse(body) is JsonObject obj && obj["data"] is JsonArray)
            {
                IReadOnlyList<AgentModelInfo> parsed = CodexProtocol.ParseModelList(obj);
                if (parsed.Count > 0)
                    return parsed;
            }
        }
        catch
        {
            // Fallback when tcode-headless is offline or /models is absent.
        }

        return
        [
            new("tcode-default", "tcode Default", "Remote controller default model", ["low", "medium", "high"], "medium", IsDefault: true),
            new("tcode-deep", "tcode Deep", "High-reasoning controller tier", ["low", "medium", "high", "xhigh"], "high"),
        ];
    }

    private string BaseUrl => _state.TcodeEndpoint.TrimEnd('/');

    public async Task<bool> CheckHealthAsync()
    {
        try
        {
            using var cts = new CancellationTokenSource(1200);
            using HttpResponseMessage res = await _http.GetAsync(BaseUrl + "/health", cts.Token);
            _reachable = res.IsSuccessStatusCode;
        }
        catch
        {
            _reachable = false;
        }

        return _reachable;
    }

    public void Start(string goalKey) => StartCustom(I18n.T(goalKey));

    public void StartCustom(string goalText) =>
        Dispatch(new KitchenDispatch(goalText, [], [], string.Empty));

    public void Dispatch(KitchenDispatch dispatch) => _ = DispatchAsync(dispatch);

    public void Abort()
    {
        _pollCts?.Cancel();
        string? rid = _runId;
        _pendingApprovalId = null;
        if (!string.IsNullOrEmpty(rid))
            _ = PostJsonAsync($"/runs/{Uri.EscapeDataString(rid)}/abort", new JsonObject());

        _state.Running = false;
        _state.Traffic = TrafficLight.Green;
        _state.ApprovalReason = string.Empty;
        _state.Bubble = string.Empty;
    }

    public void Steer(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        _state.Bubble = text;
        if (!string.IsNullOrEmpty(_runId))
            _ = PostJsonAsync($"/runs/{Uri.EscapeDataString(_runId)}/steer", new JsonObject { ["text"] = text });
    }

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

    public void ResolveRed(bool allow)
    {
        string? aid = _pendingApprovalId;
        _pendingApprovalId = null;
        _state.ApprovalReason = string.Empty;
        _state.Traffic = TrafficLight.Green;
        if (!string.IsNullOrEmpty(aid))
            _ = PostJsonAsync($"/approvals/{Uri.EscapeDataString(aid)}", new JsonObject { ["allow"] = allow });
        if (!allow)
            Abort();
    }

    public void Fork(StepNode step)
    {
        _state.ScreenIndex = 0;
        _state.AddSnapshot(SnapshotKind.Step, step.Title, step.Detail);
        _state.AddCard(CardSource.Step, step.Id, step.Title, I18n.T("common.round", step.Round), 320, 160);
        _ = ForkAndDispatchAsync(step);
    }

    public async Task<IReadOnlyList<AgentSessionSummary>> ListSessionsAsync(string? cwdFilter = null)
    {
        if (!await CheckHealthAsync())
            return [];

        try
        {
            string body = await _http.GetStringAsync(BaseUrl + "/sessions");
            if (JsonNode.Parse(body) is not JsonArray arr)
                return [];

            var list = new List<AgentSessionSummary>();
            foreach (JsonNode? item in arr)
            {
                if (item is not JsonObject obj)
                    continue;
                string? id = obj["id"]?.GetValue<string>();
                if (string.IsNullOrEmpty(id))
                    continue;
                string cwd = obj["cwd"]?.GetValue<string>() ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(cwdFilter) && !cwd.StartsWith(cwdFilter, StringComparison.OrdinalIgnoreCase))
                    continue;
                string title = obj["title"]?.GetValue<string>() ?? id;
                long updated = obj["updatedAt"]?.GetValue<long>() ?? 0;
                list.Add(new AgentSessionSummary(id, title, cwd, updated, id == _sessionId));
            }

            return list;
        }
        catch
        {
            return [];
        }
    }

    public async Task<bool> SelectSessionAsync(string sessionId, bool fork = false)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !await CheckHealthAsync())
            return false;

        if (!fork)
        {
            _sessionId = sessionId;
            _sessionTitle = sessionId.Length > 10 ? sessionId[..10] : sessionId;
            return true;
        }

        JsonObject? res = await PostJsonAsync($"/sessions/{Uri.EscapeDataString(sessionId)}/fork", new JsonObject());
        string? forkedId = res?["id"]?.GetValue<string>();
        if (string.IsNullOrEmpty(forkedId))
            return false;
        _sessionId = forkedId;
        _sessionTitle = "Fork " + (forkedId.Length > 8 ? forkedId[..8] : forkedId);
        return true;
    }

    public void CreateNewSession(string? cwd = null)
    {
        if (!string.IsNullOrWhiteSpace(cwd))
            WorkingDirectory = cwd;
        _sessionId = null;
        _sessionTitle = null;
        _runId = null;
    }

    private async Task DispatchAsync(KitchenDispatch dispatch)
    {
        string goal = dispatch.Goal;
        _state.Goal = goal;
        _state.Running = true;
        _state.Traffic = TrafficLight.Green;
        _state.Bubble = I18n.T("bubble.goal", goal);

        var round = new RoundInfo { Index = _state.Rounds.Count + 1, Goal = goal };
        _state.Rounds.Add(round);

        try
        {
            if (!await CheckHealthAsync())
                throw new InvalidOperationException(I18n.T("agent.tcode_offline", BaseUrl));

            if (string.IsNullOrEmpty(_sessionId))
            {
                string cwd = !string.IsNullOrWhiteSpace(WorkingDirectory) && Directory.Exists(WorkingDirectory)
                    ? WorkingDirectory
                    : CodexProtocol.ResolveWorkingDirectory(dispatch);
                JsonObject? created = await PostJsonAsync("/sessions", new JsonObject { ["cwd"] = cwd, ["title"] = goal });
                _sessionId = created?["id"]?.GetValue<string>();
                _sessionTitle = goal.Length > 32 ? goal[..32] + "…" : goal;
            }

            (string approval, string reviewer, string sandbox, _) = CodexProtocol.ResolveCodexPolicies(ExecutionMode);
            var payload = new JsonObject
            {
                ["sessionId"] = _sessionId,
                ["goal"] = goal,
                ["prompt"] = CodexProtocol.FormatDispatchPrompt(dispatch),
                ["cwd"] = WorkingDirectory,
                ["executionMode"] = ExecutionMode.ToString(),
                ["approvalPolicy"] = approval,
                ["approvalsReviewer"] = reviewer,
                ["sandbox"] = sandbox,
            };
            if (!string.IsNullOrWhiteSpace(SelectedModel))
                payload["model"] = SelectedModel;
            if (!string.IsNullOrWhiteSpace(SelectedEffort))
                payload["reasoningEffort"] = SelectedEffort;
            JsonObject? run = await PostJsonAsync("/dispatch", payload);
            _runId = run?["runId"]?.GetValue<string>() ?? run?["id"]?.GetValue<string>();
            _pollCts?.Cancel();
            _pollCts = new CancellationTokenSource();
            if (!string.IsNullOrEmpty(_runId))
                await PollRunAsync(_runId, round, _pollCts.Token);
            else
                _state.Running = false;
        }
        catch (Exception ex)
        {
            round.Steps.Add(new StepNode
            {
                Id = _state.NextId("step"),
                Round = round.Index,
                Title = "tcode-headless",
                Detail = ex.Message,
                Status = StepStatus.Blocked,
                Pacing = TrafficLight.Red,
            });
            _state.StepsVersion++;
            _state.Running = false;
            _state.Traffic = TrafficLight.Green;
            _state.Bubble = ex.Message;
        }
    }

    private async Task ForkAndDispatchAsync(StepNode step)
    {
        if (!string.IsNullOrEmpty(_sessionId))
            _ = await SelectSessionAsync(_sessionId, fork: true);
        await DispatchAsync(new KitchenDispatch(I18n.T("mock.goal.fix") + " (" + step.Title + ")", [], [], string.Empty));
    }

    private async Task PollRunAsync(string runId, RoundInfo round, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            await Task.Delay(350, token);
            string body = await _http.GetStringAsync(BaseUrl + "/runs/" + Uri.EscapeDataString(runId), token);
            if (JsonNode.Parse(body) is not JsonObject obj)
                continue;

            if (obj["bubble"]?.GetValue<string>() is { Length: > 0 } bubble)
                _state.Bubble = bubble;

            if (obj["output"]?.GetValue<string>() is { Length: > 0 } output)
                _state.UpdateLatestOutput(output, streaming: true);

            if (obj["approval"] is JsonObject appr)
            {
                _pendingApprovalId = appr["id"]?.GetValue<string>();
                _state.ApprovalReason = appr["reason"]?.GetValue<string>() ?? I18n.T("traffic.red_reason");
                _state.Traffic = TrafficLight.Red;
            }

            string status = obj["status"]?.GetValue<string>() ?? "running";
            if (status is "completed" or "failed" or "aborted")
            {
                _state.Running = false;
                _state.Traffic = TrafficLight.Green;
                _state.ApprovalReason = string.Empty;
                _state.Bubble = string.Empty;
                _state.OutputStreaming = false;
                _state.StepsVersion++;
                return;
            }
        }
    }

    private async Task<JsonObject?> PostJsonAsync(string path, JsonObject body)
    {
        using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        using HttpResponseMessage res = await _http.PostAsync(BaseUrl + path, content);
        if (!res.IsSuccessStatusCode)
            return null;
        string text = await res.Content.ReadAsStringAsync();
        return string.IsNullOrWhiteSpace(text) ? new JsonObject() : JsonNode.Parse(text) as JsonObject;
    }

    public void Dispose()
    {
        _pollCts?.Cancel();
        _http.Dispose();
    }
}
