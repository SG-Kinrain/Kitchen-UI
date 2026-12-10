using System.Text;
using System.Text.Json.Nodes;

namespace Kitchen.Core;

/// <summary>
/// Modular ACP (Agent Client Protocol) JSON-RPC 2.0 stdio adapter (drives <c>opencode acp</c> or any ACP CLI).
/// </summary>
public sealed class AcpAgentEngine : IAgentEngine, IDisposable
{
    private readonly AppState _state;
    private readonly JsonRpcStdioClient _rpc;
    private readonly Dictionary<string, StepNode> _stepsByToolCallId = new(StringComparer.Ordinal);
    private readonly StringBuilder _msgBuffer = new();

    private SynchronizationContext? _uiSync;
    private bool _initialized;
    private string? _sessionId;
    private string? _sessionTitle;
    private RoundInfo? _activeRound;
    private JsonNode? _pendingPermissionId;
    private string? _pendingAllowOptionId;
    private string? _pendingDenyOptionId;

    public AcpAgentEngine(AppState state)
    {
        _state = state;
        _uiSync = SynchronizationContext.Current;
        _rpc = new JsonRpcStdioClient(HandleServerRequest, HandleNotification, OnExited);
    }

    public AgentBackendKind Kind => AgentBackendKind.OpenCode;
    public string DisplayName => "OpenCode";
    public bool Available => IsAvailable();
    public bool IsRunning => _state.Running;
    public string? ActiveSessionId => _sessionId;
    public string? ActiveSessionTitle => _sessionTitle;
    public string WorkingDirectory { get; set; } = Environment.CurrentDirectory;
    public AgentExecutionMode ExecutionMode { get; set; } = AgentExecutionMode.AskApproval;
    public string? SelectedModel { get; set; }
    public string? SelectedEffort { get; set; }
    public bool SupportsAutoReview => false;

    public async Task<IReadOnlyList<AgentModelInfo>> ListModelsAsync()
    {
        if (!IsAvailable())
            return [];
        return await Task.Run(ProbeOpenCodeModels).ConfigureAwait(false);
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
        string? sid = _sessionId;
        _pendingPermissionId = null;
        if (!string.IsNullOrEmpty(sid) && _rpc.IsConnected)
            _ = _rpc.SendNotificationAsync("session/cancel", new JsonObject { ["sessionId"] = sid });

        OnUi(() =>
        {
            _state.Running = false;
            _state.Traffic = TrafficLight.Green;
            _state.ApprovalReason = string.Empty;
            _state.Bubble = string.Empty;
        });
    }

    public void Steer(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        Dispatch(new KitchenDispatch(text, [], [], string.Empty));
    }

    public void ResolveYellow(bool allow)
    {
        if (allow)
        {
            OnUi(() => { _state.Traffic = TrafficLight.Green; _state.YellowProgress = 0f; });
            return;
        }

        Abort();
    }

    public void ResolveRed(bool allow)
    {
        CaptureUiContext();
        JsonNode? reqId = _pendingPermissionId;
        string? optionId = allow ? _pendingAllowOptionId : _pendingDenyOptionId;
        _pendingPermissionId = null;
        _pendingAllowOptionId = null;
        _pendingDenyOptionId = null;

        OnUi(() =>
        {
            _state.ApprovalReason = string.Empty;
            _state.Traffic = TrafficLight.Green;
        });

        if (reqId is not null)
        {
            var outcome = new JsonObject
            {
                ["outcome"] = allow && !string.IsNullOrEmpty(optionId)
                    ? new JsonObject { ["outcome"] = "selected", ["optionId"] = optionId }
                    : new JsonObject { ["outcome"] = "cancelled" },
            };
            _ = _rpc.SendResponseAsync(reqId, outcome);
        }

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
        var req = new JsonObject();
        if (!string.IsNullOrWhiteSpace(cwdFilter))
            req["cwd"] = cwdFilter;
        JsonObject res = await _rpc.SendRequestAsync("session/list", req);
        var list = new List<AgentSessionSummary>();
        if (res["sessions"] is not JsonArray arr)
            return list;

        foreach (JsonNode? item in arr)
        {
            if (item is not JsonObject obj)
                continue;
            string? id = obj["sessionId"]?.GetValue<string>() ?? obj["id"]?.GetValue<string>();
            if (string.IsNullOrEmpty(id))
                continue;
            string cwd = obj["cwd"]?.GetValue<string>() ?? string.Empty;
            string title = obj["title"]?.GetValue<string>() ?? id;
            if (title.Length > 52)
                title = title[..52] + "…";
            list.Add(new AgentSessionSummary(id, title, cwd, 0, id == _sessionId));
        }

        return list;
    }

    public async Task<bool> SelectSessionAsync(string sessionId, bool fork = false)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || !IsAvailable())
            return false;

        await EnsureConnectedAsync();
        string method = fork ? "session/fork" : "session/resume";
        JsonObject res = await _rpc.SendRequestAsync(method, new JsonObject
        {
            ["sessionId"] = sessionId,
            ["cwd"] = WorkingDirectory,
            ["mcpServers"] = BuildMcpServersArray(),
        });
        string? resolved = res["sessionId"]?.GetValue<string>() ?? (fork ? null : sessionId);
        if (string.IsNullOrEmpty(resolved))
            return false;

        _sessionId = resolved;
        _sessionTitle = resolved.Length > 10 ? resolved[..10] : resolved;
        if (res["cwd"]?.GetValue<string>() is { Length: > 0 } sessionCwd)
            WorkingDirectory = sessionCwd;
        return true;
    }

    public void CreateNewSession(string? cwd = null)
    {
        if (!string.IsNullOrWhiteSpace(cwd))
            WorkingDirectory = cwd;
        _sessionId = null;
        _sessionTitle = null;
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

    private void OnExited()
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
            if (string.IsNullOrEmpty(_sessionId))
            {
                string cwd = !string.IsNullOrWhiteSpace(WorkingDirectory) && Directory.Exists(WorkingDirectory)
                    ? WorkingDirectory
                    : CodexProtocol.ResolveWorkingDirectory(dispatch);
                JsonObject sres = await _rpc.SendRequestAsync("session/new", new JsonObject
                {
                    ["cwd"] = cwd,
                    ["mcpServers"] = BuildMcpServersArray(),
                });
                _sessionId = sres["sessionId"]?.GetValue<string>();
                _sessionTitle = goal.Length > 36 ? goal[..36] + "…" : goal;
            }

            if (string.IsNullOrEmpty(_sessionId))
                throw new InvalidOperationException("ACP server returned no sessionId");

            string shortId = _sessionId.Length > 8 ? _sessionId[..8] : _sessionId;
            OnUi(() => _state.Bubble = I18n.T("bubble.sub", $"acp #{shortId}"));
            _msgBuffer.Clear();

            var promptBlocks = new JsonArray();
            promptBlocks.Add((JsonNode)new JsonObject
            {
                ["type"] = "text",
                ["text"] = CodexProtocol.FormatDispatchPrompt(dispatch),
            });

            if (!string.IsNullOrWhiteSpace(SelectedModel))
            {
                try
                {
                    _ = await _rpc.SendRequestAsync("session/set_model", new JsonObject
                    {
                        ["sessionId"] = _sessionId,
                        ["modelId"] = SelectedModel,
                    });
                }
                catch
                {
                    // Server may not implement session/set_model; continue gracefully.
                }
            }

            _ = await _rpc.SendRequestAsync("session/prompt", new JsonObject
            {
                ["sessionId"] = _sessionId,
                ["prompt"] = promptBlocks,
            }, timeoutMs: 300000);

            string fullReply = _msgBuffer.ToString().Trim();
            OnUi(() =>
            {
                if (_activeRound is { } round)
                {
                    foreach (StepNode s in round.Steps)
                    {
                        if (s.Status == StepStatus.Running)
                            s.Status = StepStatus.Done;
                    }
                    if (fullReply.Length > 0)
                    {
                        round.Steps.Add(new StepNode
                        {
                            Id = _state.NextId("step"),
                            Round = round.Index,
                            IsReply = true,
                            Title = I18n.T("flow.assistant_reply"),
                            Detail = fullReply,
                            Status = StepStatus.Done,
                        });
                        _state.UpdateLatestOutput(fullReply, streaming: false);
                    }

                    _state.StepsVersion++;
                }

                _state.Running = false;
                _state.Traffic = TrafficLight.Green;
                _state.Bubble = string.Empty;
                _state.OutputStreaming = false;
            });
        }
        catch (Exception ex)
        {
            OnUi(() =>
            {
                _state.Running = false;
                _state.Traffic = TrafficLight.Green;
                _state.Bubble = ex.Message;
            });
        }
    }

    private async Task ForkAndRunAsync(StepNode step)
    {
        if (!string.IsNullOrEmpty(_sessionId))
            _ = await SelectSessionAsync(_sessionId, fork: true);
        Dispatch(new KitchenDispatch(I18n.T("mock.goal.fix") + " (" + step.Title + ")", [], [], string.Empty));
    }

    private async Task EnsureConnectedAsync()
    {
        if (_rpc.IsConnected && _initialized)
            return;

        (string fileName, string[] args) = ResolveLaunchTarget()
            ?? throw new InvalidOperationException("opencode CLI not found in PATH or %APPDATA%\\npm");

        _rpc.Start(fileName, args, WorkingDirectory);
        _ = await _rpc.SendRequestAsync("initialize", new JsonObject
        {
            ["protocolVersion"] = 1,
            ["clientCapabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "kitchen", ["version"] = "1.0.0" },
        });
        _initialized = true;
    }

    private void HandleServerRequest(JsonNode idNode, string method, JsonObject? @params)
    {
        if (method == "session/request_permission")
        {
            string title = @params?["toolCall"]?["title"]?.GetValue<string>() ?? I18n.T("traffic.red_reason");
            _pendingPermissionId = idNode.DeepClone();
            _pendingAllowOptionId = null;
            _pendingDenyOptionId = null;

            if (@params?["options"] is JsonArray options)
            {
                foreach (JsonNode? opt in options)
                {
                    string? kind = opt?["kind"]?.GetValue<string>();
                    string? optId = opt?["optionId"]?.GetValue<string>();
                    if (kind is "allow_once" or "allow_always" && _pendingAllowOptionId is null)
                        _pendingAllowOptionId = optId;
                    else if (kind is "reject_once" or "reject_always" && _pendingDenyOptionId is null)
                        _pendingDenyOptionId = optId;
                }
            }

            if (ExecutionMode == AgentExecutionMode.FullAccess && !string.IsNullOrEmpty(_pendingAllowOptionId))
            {
                JsonNode reqId = _pendingPermissionId;
                string optId = _pendingAllowOptionId;
                _pendingPermissionId = null;
                _pendingAllowOptionId = null;
                _pendingDenyOptionId = null;
                _ = _rpc.SendResponseAsync(reqId, new JsonObject
                {
                    ["outcome"] = new JsonObject { ["outcome"] = "selected", ["optionId"] = optId },
                });
                return;
            }

            OnUi(() =>
            {
                _state.Traffic = TrafficLight.Red;
                _state.ApprovalReason = title;
                _state.Bubble = I18n.T("bubble.blocker", title);
            });
            return;
        }

        _ = _rpc.SendResponseAsync(idNode, new JsonObject());
    }

    private void HandleNotification(string method, JsonObject? @params)
    {
        if (method != "session/update" || @params?["update"] is not JsonObject update)
            return;

        string? kind = update["sessionUpdate"]?.GetValue<string>();
        if (kind == "agent_message_chunk")
        {
            string? text = update["content"]?["text"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(text))
            {
                _msgBuffer.Append(text);
                string snippet = _msgBuffer.ToString().Trim();
                if (snippet.Length > 72)
                    snippet = "…" + snippet[^72..];
                string full = _msgBuffer.ToString().Trim();
                OnUi(() =>
                {
                    _state.Bubble = snippet;
                    _state.UpdateLatestOutput(full, streaming: true);
                });
            }
        }
        else if (kind is "tool_call" or "tool_call_update")
        {
            string id = update["toolCallId"]?.GetValue<string>() ?? _state.NextId("acp");
            string title = update["title"]?.GetValue<string>() ?? "tool";
            string status = update["status"]?.GetValue<string>() ?? "in_progress";
            OnUi(() =>
            {
                if (_activeRound is not { } round)
                    return;
                if (!_stepsByToolCallId.TryGetValue(id, out StepNode? step))
                {
                    step = new StepNode { Id = _state.NextId("step"), Round = round.Index, Title = title, Detail = kind };
                    _stepsByToolCallId[id] = step;
                    round.Steps.Add(step);
                }
                else
                {
                    step.Title = title;
                }

                (bool sens, string sensReason) = CodexProtocol.ClassifySensitiveCommand(title);
                if (sens)
                {
                    step.IsSensitive = true;
                    step.SensitivityReason = sensReason;
                }
                step.Status = status == "completed" ? StepStatus.Done : StepStatus.Running;
                step.Touch();
                _state.Bubble = I18n.T("bubble.sub", title);
                _state.StepsVersion++;
            });
        }
    }

    private JsonArray BuildMcpServersArray()
    {
        var arr = new JsonArray();
        arr.Add((JsonNode)new JsonObject
        {
            ["type"] = "http",
            ["name"] = "kitchen_desktop",
            ["url"] = _state.EnsureMcpStarted(),
            ["headers"] = new JsonArray(),
        });
        return arr;
    }

    private static IReadOnlyList<AgentModelInfo> ProbeOpenCodeModels()
    {
        (string fileName, string[] baseArgs)? target = ResolveLaunchTarget();
        if (target is null)
            return [];

        try
        {
            string args = target.Value.baseArgs.Length >= 2 ? $"\"{target.Value.baseArgs[0]}\" models" : "models";
            using var proc = new System.Diagnostics.Process
            {
                StartInfo = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = target.Value.fileName,
                    Arguments = args,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                },
            };
            if (!proc.Start())
                return [];

            string output = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(3500))
            {
                try { proc.Kill(entireProcessTree: true); } catch { }
                return [];
            }

            var models = new List<AgentModelInfo>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                string id = raw.Trim();
                if (id.Length == 0 || id.Contains(' ') || !id.Contains('/'))
                    continue;
                if (!seen.Add(id))
                    continue;

                string shortName = id[(id.IndexOf('/') + 1)..];
                IReadOnlyList<string> efforts = InferOpenCodeEfforts(shortName);
                string defEffort = efforts.Count > 0 ? efforts[Math.Min(1, efforts.Count - 1)] : string.Empty;
                models.Add(new AgentModelInfo(id, shortName, "OpenCode ACP", efforts, defEffort, models.Count == 0));
            }
            return models;
        }
        catch
        {
            return [];
        }
    }

    internal static IReadOnlyList<string> InferOpenCodeEfforts(string modelId)
    {
        if (modelId.Contains("savant", StringComparison.OrdinalIgnoreCase)
            || modelId.Contains("r1", StringComparison.OrdinalIgnoreCase)
            || modelId.Contains("thinking", StringComparison.OrdinalIgnoreCase)
            || modelId.Contains("reasoning", StringComparison.OrdinalIgnoreCase))
            return ["low", "medium", "high"];
        if (modelId.Contains("flash", StringComparison.OrdinalIgnoreCase)
            || modelId.Contains("lightning", StringComparison.OrdinalIgnoreCase))
            return ["minimal", "low", "medium"];
        return ["low", "medium"];
    }

    private static (string FileName, string[] Args)? ResolveLaunchTarget()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        string opencodeCmd = Path.Combine(appData, "npm", "opencode.cmd");
        if (File.Exists(opencodeCmd))
            return ("cmd.exe", ["/c", opencodeCmd, "acp"]);

        string? exe = JsonRpcStdioClient.FindOnPath("opencode.exe");
        return exe is not null ? (exe, ["acp"]) : null;
    }

    public void Dispose() => _rpc.Dispose();
}
