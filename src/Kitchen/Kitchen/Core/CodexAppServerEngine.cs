using System.Text;
using System.Text.Json.Nodes;

namespace Kitchen.Core;

/// <summary>
/// Direct <see cref="IAgentEngine"/> adapter for <c>codex app-server --stdio</c>.
/// Supports session listing (<c>thread/list</c>), resuming (<c>thread/resume</c>), forking (<c>thread/fork</c>),
/// mid-run steering (<c>turn/steer</c>), diffs, and red-light approval gates.
/// </summary>
public sealed class CodexAppServerEngine : IAgentEngine, IDisposable
{
    private readonly AppState _state;
    private readonly JsonRpcStdioClient _rpc;
    private readonly Dictionary<string, StepNode> _stepsByItemId = new(StringComparer.Ordinal);
    private readonly HashSet<string> _lockedSessionIds = new(StringComparer.Ordinal);
    private readonly StringBuilder _agentDeltaBuffer = new();

    private SynchronizationContext? _uiSync;
    private bool _initialized;
    private string? _threadId;
    private string? _threadTitle;
    private string? _turnId;
    private RoundInfo? _activeRound;
    private JsonNode? _pendingApprovalId;
    private JsonNode? _pendingQuestionId;
    private string? _pendingQuestionRequestId;

    private long _lastDeltaFlushMs;

    public CodexAppServerEngine(AppState state)
    {
        _state = state;
        _uiSync = SynchronizationContext.Current;
        _rpc = new JsonRpcStdioClient(HandleServerRequest, HandleNotification, OnRpcExited);
    }

    public AgentBackendKind Kind => AgentBackendKind.Codex;
    public string DisplayName => "Codex";
    public bool Available => IsAvailable();
    public bool IsRunning => _state.Running;
    public string? ActiveSessionId => _threadId;
    public string? ActiveSessionTitle => _threadTitle;
    public string WorkingDirectory { get; set; } = Environment.CurrentDirectory;
    public AgentExecutionMode ExecutionMode { get; set; } = AgentExecutionMode.AskApproval;
    public string? SelectedModel { get; set; }
    public string? SelectedEffort { get; set; }
    public bool SupportsAutoReview => true;

    public async Task<IReadOnlyList<AgentModelInfo>> ListModelsAsync()
    {
        if (!IsAvailable())
            return [];
        await EnsureConnectedAsync();
        JsonObject res = await _rpc.SendRequestAsync("model/list", new JsonObject());
        return CodexProtocol.ParseModelList(res);
    }

    public static bool IsAvailable() => ResolveLaunchTarget() is not null;

    public void Start(string goalKey) => StartCustom(I18n.T(goalKey));

    public void StartCustom(string goalText) =>
        Dispatch(new KitchenDispatch(goalText, [], [], string.Empty));

    public void Dispatch(KitchenDispatch dispatch)
    {
        CaptureUiContext();
        _ = DispatchAsync(dispatch);
    }

    public void Abort()
    {
        CaptureUiContext();
        string? tid = _threadId;
        string? turn = _turnId;
        _pendingApprovalId = null;

        if (!string.IsNullOrEmpty(tid) && !string.IsNullOrEmpty(turn) && _rpc.IsConnected)
            _ = _rpc.SendRequestAsync("turn/interrupt", CodexProtocol.BuildTurnInterruptParams(tid, turn));

        OnUi(() =>
        {
            _state.Running = false;
            _state.Traffic = TrafficLight.Green;
            _state.YellowProgress = 0f;
            _state.ApprovalReason = string.Empty;
            _state.Bubble = string.Empty;
            _state.OutputStreaming = false;
            if (_pendingQuestionId is not null)
            {
                JsonNode qId = _pendingQuestionId;
                _pendingQuestionId = null;
                _pendingQuestionRequestId = null;
                _ = _rpc.SendResponseAsync(qId, new JsonObject { ["answers"] = new JsonObject() });
            }
            _state.PendingQuestion = null;
        });
    }

    public void Steer(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        CaptureUiContext();
        string? tid = _threadId;
        string? turn = _turnId;
        OnUi(() => _state.Bubble = text);

        if (!string.IsNullOrEmpty(tid) && !string.IsNullOrEmpty(turn) && _rpc.IsConnected)
            _ = _rpc.SendRequestAsync("turn/steer", CodexProtocol.BuildTurnSteerParams(tid, turn, text));
    }

    public void AnswerQuestion(string requestId, IReadOnlyDictionary<string, string> answers)
    {
        if (_pendingQuestionId is not { } reqId || !string.Equals(_pendingQuestionRequestId, requestId, StringComparison.Ordinal))
            return;

        _pendingQuestionId = null;
        _pendingQuestionRequestId = null;
        var answersObj = new JsonObject();
        foreach ((string qId, string val) in answers)
        {
            if (string.IsNullOrWhiteSpace(val))
                continue;
            answersObj[qId] = new JsonObject
            {
                ["answers"] = new JsonArray(JsonValue.Create(val.Trim()))
            };
        }

        _ = _rpc.SendResponseAsync(reqId, new JsonObject { ["answers"] = answersObj });
    }

    public void DismissQuestion(string requestId)
    {
        if (_pendingQuestionId is not { } reqId || !string.Equals(_pendingQuestionRequestId, requestId, StringComparison.Ordinal))
            return;

        _pendingQuestionId = null;
        _pendingQuestionRequestId = null;
        _ = _rpc.SendResponseAsync(reqId, new JsonObject { ["answers"] = new JsonObject() });
    }

    public void ResolveYellow(bool allow)
    {
        if (allow)
        {
            OnUi(() =>
            {
                _state.Traffic = TrafficLight.Green;
                _state.YellowProgress = 0f;
            });
            return;
        }

        Abort();
    }

    public void ResolveRed(bool allow)
    {
        CaptureUiContext();
        JsonNode? reqId = _pendingApprovalId;
        _pendingApprovalId = null;

        OnUi(() =>
        {
            _state.ApprovalReason = string.Empty;
            _state.Traffic = TrafficLight.Green;
        });

        if (reqId is not null)
            _ = _rpc.SendResponseAsync(reqId, CodexProtocol.BuildApprovalDecision(allow));

        if (!allow)
            Abort();
    }

    public void Fork(StepNode step)
    {
        CaptureUiContext();
        _state.ScreenIndex = 0;
        _state.AddSnapshot(SnapshotKind.Step, step.Title, step.Detail);
        _state.AddCard(CardSource.Step, step.Id, step.Title, I18n.T("common.round", step.Round), 320, 160);
        _ = ForkAndRunAsync(step);
    }

    public async Task<IReadOnlyList<AgentSessionSummary>> ListSessionsAsync(string? cwdFilter = null)
    {
        if (!IsAvailable())
            return [];

        await EnsureConnectedAsync();
        JsonObject res = await _rpc.SendRequestAsync("thread/list", new JsonObject { ["limit"] = 20 });
        var result = new List<AgentSessionSummary>();
        if (res["data"] is not JsonArray arr)
            return result;

        foreach (JsonNode? item in arr)
        {
            if (item is not JsonObject obj)
                continue;
            string? id = obj["id"]?.GetValue<string>();
            if (string.IsNullOrEmpty(id))
                continue;
            string cwd = obj["cwd"]?.GetValue<string>() ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(cwdFilter)
                && !cwd.StartsWith(cwdFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            string? name = obj["name"]?.GetValue<string>();
            string? preview = obj["preview"]?.GetValue<string>();
            string title = !string.IsNullOrWhiteSpace(name)
                ? name
                : (!string.IsNullOrWhiteSpace(preview) ? preview : id);
            title = title.Replace('\r', ' ').Replace('\n', ' ').Trim();
            if (title.Length > 52)
                title = title[..52] + "…";

            long updated = obj["updatedAt"]?.GetValue<long>() ?? 0;
            bool isForked = obj["forkedFromId"] is JsonValue;
            bool isLocked = _lockedSessionIds.Contains(id);
            result.Add(new AgentSessionSummary(id, title, cwd, updated, id == _threadId, isForked, isLocked));
        }

        return result;
    }

    public async Task<bool> SelectSessionAsync(string sessionId, bool fork = false)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !IsAvailable())
            return false;

        await EnsureConnectedAsync();
        string method = fork ? "thread/fork" : "thread/resume";
        JsonObject res;
        try
        {
            JsonObject reqParams = CodexProtocol.BuildThreadResumeParams(sessionId, fork, ExecutionMode, SelectedModel);
            res = await _rpc.SendRequestAsync(method, reqParams);
        }
        catch (InvalidOperationException ex) when (!fork && ex.Message.Contains("active writer", StringComparison.OrdinalIgnoreCase))
        {
            _lockedSessionIds.Add(sessionId);
            throw new InvalidOperationException(I18n.T("agent.session_locked_hint"), ex);
        }
        JsonObject? thread = res["thread"] as JsonObject;
        string? resolvedId = thread?["id"]?.GetValue<string>() ?? (fork ? null : sessionId);
        if (string.IsNullOrEmpty(resolvedId))
            return false;

        _threadId = resolvedId;
        string? name = thread?["name"]?.GetValue<string>() ?? thread?["preview"]?.GetValue<string>();
        _threadTitle = string.IsNullOrWhiteSpace(name) ? resolvedId[..Math.Min(8, resolvedId.Length)] : name.Trim();
        if (thread?["cwd"]?.GetValue<string>() is { Length: > 0 } cwd)
            WorkingDirectory = cwd;

        JsonArray? turns = thread?["turns"] as JsonArray;
        if (turns is null || turns.Count == 0)
        {
            try
            {
                JsonObject readRes = await _rpc.SendRequestAsync("thread/read", new JsonObject
                {
                    ["threadId"] = resolvedId,
                    ["includeTurns"] = true,
                });
                turns = readRes["thread"]?["turns"] as JsonArray;
            }
            catch
            {
                // Ignore if server doesn't expose historical turns on read.
            }
        }

        HydrateTurnsIntoRounds(turns);
        return true;
    }

    public void CreateNewSession(string? cwd = null)
    {
        if (!string.IsNullOrWhiteSpace(cwd))
            WorkingDirectory = cwd;
        _threadId = null;
        _threadTitle = null;
        _turnId = null;
    }

    internal void AttachRoundForTest(RoundInfo round) => _activeRound = round;

    internal void HandleServerLine(string line) => _rpc.HandleLine(line);

    internal async Task<bool> ProbeHandshakeAsync()
    {
        await EnsureConnectedAsync();
        JsonObject list = await _rpc.SendRequestAsync("thread/list", new JsonObject { ["limit"] = 1 });
        return list["data"] is JsonArray;
    }

    private void CaptureUiContext()
    {
        if (_state.UiSync is { } appSync)
            _uiSync = appSync;
        else if (_uiSync is null && SynchronizationContext.Current is { } ctx)
            _uiSync = ctx;
    }

    private void OnUi(Action action)
    {
        SynchronizationContext? sync = _state.UiSync ?? _uiSync;
        if (sync is not null && SynchronizationContext.Current != sync)
            sync.Post(_ => action(), null);
        else
            action();
    }

    private void OnRpcExited()
    {
        _initialized = false;
        OnUi(() =>
        {
            if (_state.Running)
            {
                _state.Running = false;
                _state.Traffic = TrafficLight.Green;
                _state.ApprovalReason = string.Empty;
            }
        });
    }

    private async Task DispatchAsync(KitchenDispatch dispatch)
    {
        string goal = dispatch.Goal;
        OnUi(() =>
        {
            _state.Goal = goal;
            _state.Running = true;
            _state.Traffic = TrafficLight.Green;
            _state.ApprovalReason = string.Empty;
            _state.Bubble = I18n.T("bubble.goal", goal);
            _activeRound = new RoundInfo { Index = _state.Rounds.Count + 1, Goal = goal };
            _state.Rounds.Add(_activeRound);
        });

        try
        {
            await EnsureConnectedAsync();
            if (string.IsNullOrEmpty(_threadId))
            {
                string cwd = !string.IsNullOrWhiteSpace(WorkingDirectory) && Directory.Exists(WorkingDirectory)
                    ? WorkingDirectory
                    : CodexProtocol.ResolveWorkingDirectory(dispatch);
                JsonObject res = await _rpc.SendRequestAsync("thread/start", CodexProtocol.BuildThreadStartParams(cwd, ExecutionMode, SelectedModel));
                _threadId = res["thread"]?["id"]?.GetValue<string>();
                _threadTitle = goal.Length > 36 ? goal[..36] + "…" : goal;
                string resolvedCwd = res["thread"]?["cwd"]?.GetValue<string>() ?? cwd;
                if (!string.IsNullOrWhiteSpace(resolvedCwd))
                {
                    WorkingDirectory = resolvedCwd;
                    OnUi(() => _state.SyncProjectDirectoryFromEngine(resolvedCwd));
                }
            }

            if (string.IsNullOrEmpty(_threadId))
                throw new InvalidOperationException("codex app-server returned no thread id");

            string shortThread = _threadId.Length > 8 ? _threadId[..8] : _threadId;
            OnUi(() => _state.Bubble = I18n.T("bubble.sub", $"codex #{shortThread}"));
            _agentDeltaBuffer.Clear();
            JsonObject turnRes = await _rpc.SendRequestAsync("turn/start", CodexProtocol.BuildTurnStartParams(_threadId, dispatch, ExecutionMode, SelectedModel, SelectedEffort));
            _turnId = turnRes["turn"]?["id"]?.GetValue<string>();
        }
        catch (Exception ex)
        {
            OnUi(() =>
            {
                if (_activeRound is { } round)
                {
                    round.Steps.Add(new StepNode
                    {
                        Id = _state.NextId("step"),
                        Round = round.Index,
                        Title = "Codex Engine Error",
                        Detail = ex.Message,
                        Status = StepStatus.Blocked,
                        Pacing = TrafficLight.Red,
                    });
                    _state.StepsVersion++;
                }

                _state.Running = false;
                _state.Traffic = TrafficLight.Green;
                _state.Bubble = ex.Message;
            });
        }
    }

    private async Task ForkAndRunAsync(StepNode step)
    {
        if (string.IsNullOrEmpty(_threadId))
        {
            Start("mock.goal.fix");
            return;
        }

        try
        {
            if (await SelectSessionAsync(_threadId, fork: true))
                Dispatch(new KitchenDispatch(I18n.T("mock.goal.fix") + " (" + step.Title + ")", [], [], string.Empty));
        }
        catch (Exception ex)
        {
            OnUi(() => _state.Notify(ex.Message));
        }
    }

    private async Task EnsureConnectedAsync()
    {
        if (_rpc.IsConnected && _initialized)
            return;

        string mcpUrl = _state.EnsureMcpStarted();
        (string fileName, string[] baseArgs) = ResolveLaunchTarget()
            ?? throw new InvalidOperationException("codex CLI not found in PATH or %APPDATA%\\npm");

        string[] args = [baseArgs[0], "app-server", "-c", $"mcp_servers.kitchen_desktop.url=\"{mcpUrl}\"", "--stdio"];
        if (baseArgs.Length == 2)
            args = ["app-server", "-c", $"mcp_servers.kitchen_desktop.url=\"{mcpUrl}\"", "--stdio"];

        _rpc.Start(fileName, args, WorkingDirectory);
        _ = await _rpc.SendRequestAsync("initialize", CodexProtocol.BuildInitializeParams());
        await _rpc.SendNotificationAsync("initialized");
        _initialized = true;
    }

    private void HandleServerRequest(JsonNode idNode, string method, JsonObject? @params)
    {
        if (method is "item/commandExecution/requestApproval" or "item/fileChange/requestApproval"
            or "execCommandApproval" or "applyPatchApproval")
        {
            string? reason = @params?["reason"]?.GetValue<string>()
                ?? @params?["command"]?.GetValue<string>()
                ?? @params?["grantRoot"]?.GetValue<string>();
            string displayReason = string.IsNullOrWhiteSpace(reason) ? I18n.T("traffic.red_reason") : reason;
            _pendingApprovalId = idNode.DeepClone();

            OnUi(() =>
            {
                _state.Traffic = TrafficLight.Red;
                _state.ApprovalReason = displayReason;
                _state.Bubble = I18n.T("bubble.blocker", displayReason);
                if (_activeRound is { } round)
                {
                    round.Steps.Add(new StepNode
                    {
                        Id = _state.NextId("step"),
                        Round = round.Index,
                        Title = I18n.T("traffic.red"),
                        Detail = displayReason,
                        Status = StepStatus.Blocked,
                        Pacing = TrafficLight.Red,
                    });
                    _state.StepsVersion++;
                }
            });
            return;
        }

        if (method == "item/tool/requestUserInput")
        {
            var items = new List<AgentQuestionItem>();
            if (@params?["questions"] is JsonArray qArr)
            {
                foreach (JsonNode? qNode in qArr)
                {
                    if (qNode is not JsonObject qObj)
                        continue;

                    string qId = qObj["id"]?.GetValue<string>() ?? _state.NextId("q");
                    string header = qObj["header"]?.GetValue<string>() ?? I18n.T("question.title");
                    string prompt = qObj["question"]?.GetValue<string>() ?? string.Empty;
                    bool isOther = qObj["isOther"]?.GetValue<bool>() ?? true;
                    bool isSecret = qObj["isSecret"]?.GetValue<bool>() ?? false;

                    var opts = new List<AgentQuestionOption>();
                    if (qObj["options"] is JsonArray optArr)
                    {
                        foreach (JsonNode? optNode in optArr)
                        {
                            if (optNode is not JsonObject optObj)
                                continue;
                            string label = optObj["label"]?.GetValue<string>() ?? string.Empty;
                            string desc = optObj["description"]?.GetValue<string>() ?? string.Empty;
                            if (!string.IsNullOrWhiteSpace(label))
                                opts.Add(new AgentQuestionOption(label, desc));
                        }
                    }

                    items.Add(new AgentQuestionItem(qId, header, prompt, opts, isOther, isSecret));
                }
            }

            if (items.Count > 0)
            {
                string reqId = idNode.ToJsonString();
                _pendingQuestionId = idNode.DeepClone();
                _pendingQuestionRequestId = reqId;
                var req = new AgentQuestionRequest(reqId, items);

                OnUi(() =>
                {
                    _state.PresentQuestion(req);
                    _state.Bubble = items[0].Question.Length > 0 ? items[0].Question : items[0].Header;
                    if (_activeRound is { } round)
                    {
                        round.Steps.Add(new StepNode
                        {
                            Id = _state.NextId("step"),
                            Round = round.Index,
                            Title = items[0].Header,
                            Detail = items[0].Question,
                            Status = StepStatus.Blocked,
                        });
                        _state.StepsVersion++;
                    }
                });
                return;
            }
        }

        _ = _rpc.SendResponseAsync(idNode, new JsonObject());
    }

    private void HandleNotification(string method, JsonObject? @params)
    {
        if (@params is null)
            return;

        switch (method)
        {
            case "turn/started":
                _turnId = @params["turn"]?["id"]?.GetValue<string>() ?? _turnId;
                break;

            case "item/started":
            case "item/completed":
                if (@params["item"] is JsonObject item)
                    UpsertStepFromItem(item, completed: method == "item/completed");
                break;

            case "item/agentMessage/delta":
                string? delta = @params["delta"]?.GetValue<string>();
                if (!string.IsNullOrEmpty(delta))
                {
                    _agentDeltaBuffer.Append(delta);
                    long nowMs = Environment.TickCount64;
                    if (nowMs - _lastDeltaFlushMs < 45)
                        break;
                    _lastDeltaFlushMs = nowMs;

                    string fullText = _agentDeltaBuffer.ToString().Trim();
                    string? itemId = @params["itemId"]?.GetValue<string>();
                    string snippet = fullText.Length > 84 ? "…" + fullText[^84..] : fullText;
                    OnUi(() =>
                    {
                        _state.Bubble = snippet;
                        _state.UpdateLatestOutput(fullText, streaming: true);
                        if (!string.IsNullOrEmpty(itemId) && _stepsByItemId.TryGetValue(itemId, out StepNode? liveStep))
                        {
                            liveStep.Title = I18n.T("flow.assistant_reply");
                            liveStep.Detail = fullText;
                            liveStep.Touch();
                        }
                    });
                }

                break;

            case "item/reasoning/summaryTextDelta":
                string? sum = @params["delta"]?.GetValue<string>();
                if (!string.IsNullOrWhiteSpace(sum))
                    OnUi(() => _state.Bubble = I18n.T("bubble.sub", sum.Trim()));
                break;

            case "turn/completed":
                OnUi(() =>
                {
                    if (_activeRound is { } round)
                    {
                        foreach (StepNode s in round.Steps)
                        {
                            if (s.Status == StepStatus.Running)
                            {
                                s.Status = StepStatus.Done;
                                s.Touch();
                            }
                        }

                        _state.StepsVersion++;
                    }

                    _state.Running = false;
                    _state.Traffic = TrafficLight.Green;
                    _state.ApprovalReason = string.Empty;
                    _state.Bubble = string.Empty;
                    _state.OutputStreaming = false;
                    if (_agentDeltaBuffer.Length > 0 && string.IsNullOrWhiteSpace(_state.LatestOutput))
                        _state.UpdateLatestOutput(_agentDeltaBuffer.ToString().Trim(), streaming: false);
                });
                break;
        }
    }

    private void UpsertStepFromItem(JsonObject item, bool completed)
    {
        string? itemId = item["id"]?.GetValue<string>();
        string? type = item["type"]?.GetValue<string>();
        if (string.IsNullOrEmpty(itemId) || string.IsNullOrEmpty(type) || type == "userMessage")
            return;

        OnUi(() =>
        {
            if (_activeRound is not { } round)
                return;

            if (!_stepsByItemId.TryGetValue(itemId, out StepNode? step))
            {
                step = new StepNode
                {
                    Id = _state.NextId("step"),
                    Round = round.Index,
                    Title = type,
                };
                _stepsByItemId[itemId] = step;
                round.Steps.Add(step);
            }

            bool wasNew = step.Status == StepStatus.Pending;
            step.Status = completed ? StepStatus.Done : StepStatus.Running;
            PopulateStepDetails(step, type, item);
            step.Touch();
            if (wasNew || completed)
                _state.StepsVersion++;
        });
    }

    internal void HydrateTurnsIntoRounds(JsonArray? turns)
    {
        if (turns is null)
            return;

        var rounds = new List<RoundInfo>(turns.Count);
        int roundIdx = 1;
        foreach (JsonNode? turnNode in turns)
        {
            if (turnNode is not JsonObject turnObj)
                continue;

            string turnStatus = turnObj["status"]?.GetValue<string>() ?? "completed";
            bool turnActive = string.Equals(turnStatus, "inProgress", StringComparison.OrdinalIgnoreCase);
            string goal = string.Empty;
            var steps = new List<StepNode>();

            if (turnObj["items"] is JsonArray items)
            {
                foreach (JsonNode? itemNode in items)
                {
                    if (itemNode is not JsonObject item)
                        continue;

                    string type = item["type"]?.GetValue<string>() ?? string.Empty;
                    if (type == "userMessage")
                    {
                        if (string.IsNullOrEmpty(goal))
                            goal = ExtractUserGoalFromMessage(item);
                        continue;
                    }

                    if (string.IsNullOrEmpty(type))
                        continue;

                    string itemId = item["id"]?.GetValue<string>() ?? _state.NextId("step");
                    string itemStatus = item["status"]?.GetValue<string>() ?? (turnActive ? "inProgress" : "completed");
                    var step = new StepNode
                    {
                        Id = itemId,
                        Round = roundIdx,
                        Title = type,
                        Status = string.Equals(itemStatus, "inProgress", StringComparison.OrdinalIgnoreCase)
                            ? StepStatus.Running
                            : (string.Equals(itemStatus, "declined", StringComparison.OrdinalIgnoreCase) || string.Equals(itemStatus, "failed", StringComparison.OrdinalIgnoreCase)
                                ? StepStatus.Blocked
                                : StepStatus.Done),
                    };
                    if (step.Status == StepStatus.Blocked)
                        step.Pacing = TrafficLight.Red;

                    PopulateStepDetails(step, type, item);
                    _stepsByItemId[itemId] = step;
                    steps.Add(step);
                }
            }

            if (string.IsNullOrWhiteSpace(goal))
                goal = _threadTitle ?? I18n.T("common.round", roundIdx);

            var round = new RoundInfo { Index = roundIdx, Goal = goal };
            round.Steps.AddRange(steps);
            rounds.Add(round);
            roundIdx++;
        }

        OnUi(() =>
        {
            _state.Rounds.ReplaceAll(rounds);
            _activeRound = rounds.Count > 0 ? rounds[^1] : null;
            _state.StepsVersion++;
        });
    }

    private static string ExtractUserGoalFromMessage(JsonObject item)
    {
        if (item["content"] is not JsonArray arr)
            return string.Empty;

        foreach (JsonNode? c in arr)
        {
            if (c is not JsonObject obj)
                continue;
            if (!string.Equals(obj["type"]?.GetValue<string>(), "text", StringComparison.OrdinalIgnoreCase))
                continue;
            string raw = obj["text"]?.GetValue<string>()?.Trim() ?? string.Empty;
            if (raw.Length == 0)
                continue;

            string firstLine = raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? raw;
            if (firstLine.StartsWith("Goal:", StringComparison.OrdinalIgnoreCase))
                firstLine = firstLine[5..].Trim();
            return firstLine.Length > 68 ? firstLine[..68] + "…" : firstLine;
        }

        return string.Empty;
    }

    private void PopulateStepDetails(StepNode step, string type, JsonObject item)
    {
        switch (type)
        {
            case "commandExecution":
                string cmd = item["command"]?.GetValue<string>() ?? "command";
                step.Title = cmd.Length > 48 ? cmd[..48] + "…" : cmd;
                step.Detail = item["cwd"]?.GetValue<string>() ?? string.Empty;
                (bool cmdSensitive, string cmdReason) = CodexProtocol.ClassifySensitiveCommand(cmd);
                if (cmdSensitive)
                {
                    step.IsSensitive = true;
                    step.SensitivityReason = cmdReason;
                }
                if (item["commandActions"] is JsonArray actions && actions.Count > 0)
                {
                    step.Artifacts.Clear();
                    int hits = 0;
                    foreach (JsonNode? act in actions)
                    {
                        string? actType = act?["type"]?.GetValue<string>();
                        if (actType is "read" or "listFiles" or "search")
                        {
                            step.Kind = StepKind.FileScan;
                            string label = act?["path"]?.GetValue<string>() ?? act?["query"]?.GetValue<string>() ?? actType;
                            step.Artifacts.Add(new StepArtifact(Path.GetFileName(label) is { Length: > 0 } f ? f : label, actType, label, true));
                            hits++;
                        }
                    }

                    if (step.Kind == StepKind.FileScan)
                    {
                        step.HitCount = hits;
                        step.ScannedCount = Math.Max(hits, step.ScannedCount);
                    }
                }

                _state.Bubble = I18n.T("bubble.sub", step.Title);
                break;

            case "fileChange":
                step.Kind = StepKind.CodeDiff;
                step.Title = I18n.T("step.edit", "files");
                int add = 0;
                int rem = 0;
                step.Artifacts.Clear();
                if (item["changes"] is JsonArray changes)
                {
                    var changedPaths = new List<string>(changes.Count);
                    bool hasDelete = false;
                    foreach (JsonNode? ch in changes)
                    {
                        string filePath = ch?["path"]?.GetValue<string>() ?? string.Empty;
                        string diff = ch?["diff"]?.GetValue<string>() ?? string.Empty;
                        string kindType = ch?["kind"]?["type"]?.GetValue<string>() ?? "edit";
                        if (string.Equals(kindType, "delete", StringComparison.OrdinalIgnoreCase))
                            hasDelete = true;
                        changedPaths.Add(filePath);
                        (int a, int r) = CodexProtocol.CountUnifiedDiffLines(diff);
                        add += a;
                        rem += r;
                        string name = Path.GetFileName(filePath);
                        step.Artifacts.Add(new StepArtifact(name.Length > 0 ? name : filePath, kindType, filePath, true));
                    }

                    (bool pathSensitive, string pathReason) = CodexProtocol.ClassifySensitivePaths(changedPaths, WorkingDirectory, hasDelete);
                    if (pathSensitive)
                    {
                        step.IsSensitive = true;
                        step.SensitivityReason = pathReason;
                    }

                    if (step.Artifacts.Count > 0)
                        step.Title = I18n.T("step.edit", step.Artifacts[0].Label);
                }

                step.DiffSummary = $"+{add} -{rem}";
                step.Detail = step.DiffSummary;
                _state.Bubble = I18n.T("bubble.plan", step.Title);
                break;

            case "reasoning":
                step.Title = I18n.T("step.think");
                if (item["summary"] is JsonArray sum && sum.Count > 0)
                {
                    var parts = new List<string>(sum.Count);
                    foreach (JsonNode? p in sum)
                    {
                        if (p?.GetValue<string>() is { Length: > 0 } line)
                            parts.Add(line.Trim());
                    }
                    if (parts.Count > 0)
                    {
                        string joined = string.Join("\n", parts);
                        string firstLine = joined.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
                        string cleanTitle = firstLine.Trim().Trim('*').Trim('#').Trim();
                        if (cleanTitle.Length > 0)
                            step.Title = cleanTitle.Length > 64 ? cleanTitle[..64] + "…" : cleanTitle;
                        step.Detail = joined;
                    }
                }
                break;

            case "agentMessage":
                string msg = item["text"]?.GetValue<string>()?.Trim() ?? string.Empty;
                string fullReply = msg.Length > 0 ? msg : _agentDeltaBuffer.ToString().Trim();
                step.IsReply = true;
                step.Title = I18n.T("flow.assistant_reply");
                step.Detail = fullReply;
                if (step.Status == StepStatus.Done && fullReply.Length > 0)
                    _state.UpdateLatestOutput(fullReply, streaming: false);
                break;

            case "mcpToolCall":
                string srv = item["server"]?.GetValue<string>() ?? "mcp";
                string tool = item["tool"]?.GetValue<string>() ?? "call";
                step.Title = $"{srv}.{tool}";
                step.Detail = item["status"]?.GetValue<string>() ?? string.Empty;
                break;

            case "webSearch":
                string query = item["query"]?.GetValue<string>() ?? "web";
                step.Title = "Search: " + query;
                break;
        }
    }

    private static (string FileName, string[] Args)? ResolveLaunchTarget()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string codexJs = Path.Combine(appData, "npm", "node_modules", "@openai", "codex", "bin", "codex.js");
        if (File.Exists(codexJs))
        {
            string? nodeExe = JsonRpcStdioClient.FindOnPath("node.exe");
            if (nodeExe is not null)
                return (nodeExe, [codexJs, "app-server", "--stdio"]);
        }

        string? codexExe = JsonRpcStdioClient.FindOnPath("codex.exe");
        if (codexExe is not null)
            return (codexExe, ["app-server", "--stdio"]);

        return null;
    }

    public void Dispose() => _rpc.Dispose();
}
