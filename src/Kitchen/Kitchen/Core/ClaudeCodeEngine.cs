using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Kitchen.Platform;

namespace Kitchen.Core;

/// <summary>
/// Headless Claude Code adapter communicating over <c>claude -p --output-format stream-json --input-format stream-json</c>.
/// Supports streaming assistant replies, tool-call visualization, interactive <c>AskUserQuestion</c> prompts,
/// and tool-permission approval gates via <c>--permission-prompt-tool stdio</c>.
/// </summary>
public sealed class ClaudeCodeEngine : IAgentEngine, IDisposable
{
    private readonly AppState _state;
    private readonly StringBuilder _msgBuffer = new();
    private readonly Dictionary<string, StepNode> _toolSteps = new(StringComparer.Ordinal);
    private SynchronizationContext? _uiSync;

    private Process? _process;
    private StreamWriter? _stdin;
    private CancellationTokenSource? _runCts;
    private RoundInfo? _activeRound;
    private string? _sessionId;
    private string? _sessionTitle;
    private string? _pendingControlRequestId;
    private JsonObject? _pendingQuestionInput;
    private string? _pendingQuestionRequestId;

    public ClaudeCodeEngine(AppState state)
    {
        _state = state;
        _uiSync = SynchronizationContext.Current;
    }

    public AgentBackendKind Kind => AgentBackendKind.ClaudeCode;
    public string DisplayName => "Claude Code";
    public bool Available => IsAvailable();
    public bool IsRunning => _state.Running;
    public string? ActiveSessionId => _sessionId;
    public string? ActiveSessionTitle => _sessionTitle;
    public string WorkingDirectory { get; set; } = Environment.CurrentDirectory;
    public AgentExecutionMode ExecutionMode { get; set; } = AgentExecutionMode.AskApproval;
    public string? SelectedModel { get; set; }
    public string? SelectedEffort { get; set; }

    public static bool IsAvailable() => ResolveExecutable() is not null;

    private static string? ResolveExecutable()
    {
        string? custom = Environment.GetEnvironmentVariable("KITCHEN_CLAUDE_PATH");
        if (!string.IsNullOrWhiteSpace(custom) && File.Exists(custom))
            return custom;

        string[] candidates = OperatingSystem.IsWindows()
            ? ["claude.exe", "claude.cmd", "claude"]
            : ["claude"];

        foreach (string name in candidates)
        {
            if (FindOnPath(name) is { } found)
                return found;
        }

        if (OperatingSystem.IsWindows())
        {
            string localBin = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".local", "bin", "claude.exe");
            if (File.Exists(localBin))
                return localBin;

            string npmCmd = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "npm", "claude.cmd");
            if (File.Exists(npmCmd))
                return npmCmd;
        }

        return null;
    }

    private static string? FindOnPath(string fileName)
    {
        string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string full = Path.Combine(dir.Trim(), fileName);
                if (File.Exists(full))
                    return full;
            }
            catch
            {
                // Ignore malformed PATH entries.
            }
        }
        return null;
    }

    public Task<IReadOnlyList<AgentModelInfo>> ListModelsAsync()
    {
        if (!Available)
            return Task.FromResult<IReadOnlyList<AgentModelInfo>>([]);

        try
        {
            string settingsPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".claude", "settings.json");
            if (File.Exists(settingsPath) &&
                JsonNode.Parse(File.ReadAllText(settingsPath)) is JsonObject obj &&
                obj["model"]?.GetValue<string>() is { Length: > 0 } configured)
            {
                return Task.FromResult<IReadOnlyList<AgentModelInfo>>(
                    [new(configured, configured, "Claude Code settings.json", [], string.Empty, IsDefault: true)]);
            }
        }
        catch
        {
            // Ignore unreadable settings.json.
        }

        return Task.FromResult<IReadOnlyList<AgentModelInfo>>([]);
    }

    public Task<IReadOnlyList<AgentSessionSummary>> ListSessionsAsync(string? cwdFilter = null)
    {
        var list = new List<AgentSessionSummary>();
        try
        {
            string projectsRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                ".claude", "projects");
            if (!Directory.Exists(projectsRoot))
                return Task.FromResult<IReadOnlyList<AgentSessionSummary>>(list);

            foreach (string dir in Directory.EnumerateDirectories(projectsRoot))
            {
                foreach (string jsonl in Directory.EnumerateFiles(dir, "*.jsonl"))
                {
                    var fi = new FileInfo(jsonl);
                    string id = Path.GetFileNameWithoutExtension(jsonl);
                    long updated = new DateTimeOffset(fi.LastWriteTimeUtc).ToUnixTimeSeconds();
                    list.Add(new AgentSessionSummary(
                        id,
                        $"Claude #{id[..Math.Min(8, id.Length)]}",
                        WorkingDirectory,
                        updated,
                        IsActive: string.Equals(id, _sessionId, StringComparison.Ordinal)));
                }
            }

            list.Sort((a, b) => b.UpdatedAtUnix.CompareTo(a.UpdatedAtUnix));
            if (list.Count > 24)
                list.RemoveRange(24, list.Count - 24);
        }
        catch (Exception ex)
        {
            KitchenLog.Warn("ClaudeCode", $"ListSessionsAsync failed: {ex.Message}");
        }

        return Task.FromResult<IReadOnlyList<AgentSessionSummary>>(list);
    }

    public Task<bool> SelectSessionAsync(string sessionId, bool fork = false)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return Task.FromResult(false);

        _sessionId = sessionId;
        _sessionTitle = $"Claude #{sessionId[..Math.Min(8, sessionId.Length)]}";
        _state.Toast = I18n.T("agent.session_attached", _sessionTitle);
        return Task.FromResult(true);
    }

    public void CreateNewSession(string? cwd = null)
    {
        if (!string.IsNullOrWhiteSpace(cwd))
            WorkingDirectory = cwd;
        Abort();
        _sessionId = null;
        _sessionTitle = null;
        _state.Rounds.Clear();
        _state.StepsVersion++;
    }

    public void Start(string goalKey) => StartCustom(I18n.T(goalKey));

    public void StartCustom(string goalText)
    {
        var dispatch = new KitchenDispatch(goalText, [], [], string.Empty);
        Dispatch(dispatch);
    }

    public void Dispatch(KitchenDispatch dispatch)
    {
        CaptureUiContext();
        if (!Available)
        {
            _state.Notify(I18n.T("agent.backend_offline", DisplayName));
            return;
        }

        _ = RunTurnAsync(dispatch.Goal, CodexProtocol.FormatDispatchPrompt(dispatch));
    }

    public void Steer(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;
        CaptureUiContext();
        if (_stdin is not null && _state.Running)
        {
            SendUserMessage(text);
            OnUi(() => _state.Bubble = text);
        }
        else
        {
            StartCustom(text);
        }
    }

    public void Abort()
    {
        _runCts?.Cancel();
        _runCts = null;
        KillProcess();
        _pendingControlRequestId = null;
        _pendingQuestionRequestId = null;
        _pendingQuestionInput = null;
        OnUi(() =>
        {
            _state.Running = false;
            _state.Traffic = TrafficLight.Green;
            _state.ApprovalReason = string.Empty;
            _state.Bubble = string.Empty;
            _state.OutputStreaming = false;
            _state.PendingQuestion = null;
        });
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
        string? reqId = _pendingControlRequestId;
        _pendingControlRequestId = null;
        OnUi(() =>
        {
            _state.ApprovalReason = string.Empty;
            _state.Traffic = TrafficLight.Green;
        });

        if (reqId is not null)
        {
            SendControlResponse(reqId, allow
                ? new JsonObject { ["behavior"] = "allow" }
                : new JsonObject { ["behavior"] = "deny", ["message"] = "Denied by user in Kitchen UI" });
        }

        if (!allow)
            Abort();
    }

    public void AnswerQuestion(string requestId, IReadOnlyDictionary<string, string> answers)
    {
        if (!string.Equals(_pendingQuestionRequestId, requestId, StringComparison.Ordinal))
            return;

        string? ctrlId = _pendingControlRequestId;
        JsonObject updatedInput = _pendingQuestionInput?.DeepClone().AsObject() ?? new JsonObject();
        _pendingControlRequestId = null;
        _pendingQuestionRequestId = null;
        _pendingQuestionInput = null;

        var ansObj = new JsonObject();
        foreach ((string k, string v) in answers)
        {
            if (!string.IsNullOrWhiteSpace(v))
                ansObj[k] = v.Trim();
        }
        updatedInput["answers"] = ansObj;

        if (ctrlId is not null)
        {
            SendControlResponse(ctrlId, new JsonObject
            {
                ["behavior"] = "allow",
                ["updatedInput"] = updatedInput,
            });
        }
    }

    public void DismissQuestion(string requestId)
    {
        if (!string.Equals(_pendingQuestionRequestId, requestId, StringComparison.Ordinal))
            return;

        string? ctrlId = _pendingControlRequestId;
        _pendingControlRequestId = null;
        _pendingQuestionRequestId = null;
        _pendingQuestionInput = null;

        if (ctrlId is not null)
        {
            SendControlResponse(ctrlId, new JsonObject
            {
                ["behavior"] = "deny",
                ["message"] = "Skipped by user",
            });
        }
    }

    public void Fork(StepNode step)
    {
        _state.ScreenIndex = 0;
        _state.AddSnapshot(SnapshotKind.Step, step.Title, step.Detail);
        _state.AddCard(CardSource.Step, step.Id, step.Title, I18n.T("common.round", step.Round), 320, 160);
    }

    private async Task RunTurnAsync(string goal, string prompt)
    {
        Abort();
        _msgBuffer.Clear();
        _toolSteps.Clear();

        var round = new RoundInfo { Index = _state.Rounds.Count + 1, Goal = goal };
        _activeRound = round;
        OnUi(() =>
        {
            _state.Goal = goal;
            _state.Running = true;
            _state.Traffic = TrafficLight.Green;
            _state.ApprovalReason = string.Empty;
            _state.Bubble = I18n.T("bubble.goal", goal);
            _state.Rounds.Add(round);
            _state.StepsVersion++;
        });

        string? exe = ResolveExecutable();
        if (exe is null)
        {
            OnUi(() =>
            {
                _state.Running = false;
                _state.Bubble = string.Empty;
                _state.Notify(I18n.T("agent.backend_offline", DisplayName));
            });
            return;
        }

        _runCts = new CancellationTokenSource();
        CancellationToken token = _runCts.Token;

        try
        {
            var args = new List<string>
            {
                "-p",
                "--output-format", "stream-json",
                "--input-format", "stream-json",
                "--verbose",
                "--include-partial-messages",
            };

            if (!string.IsNullOrWhiteSpace(SelectedModel) && !string.Equals(SelectedModel, "default", StringComparison.OrdinalIgnoreCase))
            {
                args.Add("--model");
                args.Add(SelectedModel!);
            }

            if (!string.IsNullOrWhiteSpace(_sessionId))
            {
                args.Add("--resume");
                args.Add(_sessionId!);
            }

            if (ExecutionMode == AgentExecutionMode.FullAccess)
            {
                args.Add("--permission-mode");
                args.Add("bypassPermissions");
            }
            else if (ExecutionMode == AgentExecutionMode.AskApproval)
            {
                args.Add("--permission-prompt-tool");
                args.Add("stdio");
            }

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                WorkingDirectory = Directory.Exists(WorkingDirectory) ? WorkingDirectory : Environment.CurrentDirectory,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };

            if (exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || exe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
            {
                psi.FileName = "cmd.exe";
                psi.ArgumentList.Add("/c");
                psi.ArgumentList.Add(exe);
            }

            foreach (string a in args)
                psi.ArgumentList.Add(a);

            _process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start Claude Code.");
            _stdin = _process.StandardInput;
            SendUserMessage(prompt);

            while (!token.IsCancellationRequested)
            {
                string? line = await _process.StandardOutput.ReadLineAsync(token).ConfigureAwait(false);
                if (line is null)
                    break;
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                HandleJsonLine(line);
            }

            await _process.WaitForExitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Cancelled via Abort().
        }
        catch (Exception ex)
        {
            KitchenLog.Error("ClaudeCode", "RunTurnAsync failed", ex);
            OnUi(() =>
            {
                round.Steps.Add(new StepNode
                {
                    Id = _state.NextId("step"),
                    Round = round.Index,
                    Title = "Claude Code Error",
                    Detail = ex.Message,
                    Status = StepStatus.Blocked,
                    Pacing = TrafficLight.Red,
                });
                _state.StepsVersion++;
            });
        }
        finally
        {
            KillProcess();
            OnUi(() =>
            {
                foreach (StepNode s in round.Steps)
                {
                    if (s.Status == StepStatus.Running)
                        s.Status = StepStatus.Done;
                }
                _state.Running = false;
                _state.Traffic = TrafficLight.Green;
                _state.Bubble = string.Empty;
                _state.OutputStreaming = false;
                _state.StepsVersion++;
            });
        }
    }

    private void HandleJsonLine(string line)
    {
        JsonObject? obj;
        try
        {
            obj = JsonNode.Parse(line) as JsonObject;
        }
        catch
        {
            return;
        }
        if (obj is null)
            return;

        string type = obj["type"]?.GetValue<string>() ?? string.Empty;
        switch (type)
        {
            case "system":
                if (obj["session_id"]?.GetValue<string>() is { Length: > 0 } sid)
                {
                    _sessionId = sid;
                    _sessionTitle = $"Claude #{sid[..Math.Min(8, sid.Length)]}";
                }
                break;

            case "stream_event":
                if (obj["event"] is JsonObject ev &&
                    ev["type"]?.GetValue<string>() == "content_block_delta" &&
                    ev["delta"] is JsonObject delta &&
                    delta["type"]?.GetValue<string>() == "text_delta" &&
                    delta["text"]?.GetValue<string>() is { Length: > 0 } chunk)
                {
                    _msgBuffer.Append(chunk);
                    string full = _msgBuffer.ToString().Trim();
                    string snippet = full.Length > 84 ? "…" + full[^84..] : full;
                    OnUi(() =>
                    {
                        _state.Bubble = snippet;
                        _state.UpdateLatestOutput(full, streaming: true);
                    });
                }
                break;

            case "assistant":
                if (obj["message"]?["content"] is JsonArray blocks)
                    HandleAssistantBlocks(blocks);
                break;

            case "user":
                if (obj["message"]?["content"] is JsonArray uBlocks)
                {
                    foreach (JsonNode? n in uBlocks)
                    {
                        if (n is JsonObject uo && uo["type"]?.GetValue<string>() == "tool_result")
                        {
                            string? toolUseId = uo["tool_use_id"]?.GetValue<string>();
                            if (toolUseId is not null && _toolSteps.TryGetValue(toolUseId, out StepNode? step))
                            {
                                OnUi(() =>
                                {
                                    step.Status = StepStatus.Done;
                                    step.Touch();
                                    _state.StepsVersion++;
                                });
                            }
                        }
                    }
                }
                break;

            case "control_request":
                HandleControlRequest(obj);
                break;

            case "result":
                if (obj["result"]?.GetValue<string>() is { Length: > 0 } resultText && _msgBuffer.Length == 0)
                    OnUi(() => _state.UpdateLatestOutput(resultText.Trim(), streaming: false));
                break;
        }
    }

    private void HandleAssistantBlocks(JsonArray blocks)
    {
        var textParts = new List<string>();
        foreach (JsonNode? n in blocks)
        {
            if (n is not JsonObject b)
                continue;
            string bType = b["type"]?.GetValue<string>() ?? string.Empty;
            if (bType == "text")
            {
                string t = b["text"]?.GetValue<string>()?.Trim() ?? string.Empty;
                if (t.Length > 0)
                    textParts.Add(t);
            }
            else if (bType == "tool_use")
            {
                string toolId = b["id"]?.GetValue<string>() ?? _state.NextId("cc");
                string name = b["name"]?.GetValue<string>() ?? "tool";
                string detail = b["input"]?.ToJsonString() ?? string.Empty;
                StepKind kind = name is "Read" or "Glob" or "Grep" ? StepKind.FileScan
                    : name is "Edit" or "Write" or "MultiEdit" ? StepKind.CodeDiff
                    : StepKind.Generic;

                OnUi(() =>
                {
                    if (_activeRound is not { } round)
                        return;
                    var step = new StepNode
                    {
                        Id = _state.NextId("step"),
                        Round = round.Index,
                        Title = name,
                        Detail = detail,
                        Status = StepStatus.Running,
                        Kind = kind,
                    };
                    _toolSteps[toolId] = step;
                    round.Steps.Add(step);
                    _state.Bubble = I18n.T("bubble.sub", name);
                    _state.StepsVersion++;
                });
            }
        }

        if (textParts.Count > 0)
        {
            string full = string.Join("\n\n", textParts);
            OnUi(() =>
            {
                if (_activeRound is { } round)
                {
                    round.Steps.Add(new StepNode
                    {
                        Id = _state.NextId("step"),
                        Round = round.Index,
                        IsReply = true,
                        Title = I18n.T("flow.assistant_reply"),
                        Detail = full,
                        Status = StepStatus.Done,
                    });
                    _state.StepsVersion++;
                }
                _state.UpdateLatestOutput(full, streaming: false);
            });
        }
    }

    private void HandleControlRequest(JsonObject obj)
    {
        string? ctrlId = obj["request_id"]?.GetValue<string>();
        JsonObject? req = obj["request"] as JsonObject;
        if (ctrlId is null || req is null)
            return;

        string toolName = req["tool_name"]?.GetValue<string>() ?? "Tool";
        JsonObject? input = req["input"] as JsonObject;

        if (string.Equals(toolName, "AskUserQuestion", StringComparison.OrdinalIgnoreCase) &&
            input?["questions"] is JsonArray qArr && qArr.Count > 0)
        {
            var items = new List<AgentQuestionItem>();
            foreach (JsonNode? qn in qArr)
            {
                if (qn is not JsonObject qo)
                    continue;
                string prompt = qo["question"]?.GetValue<string>() ?? string.Empty;
                string header = qo["header"]?.GetValue<string>() ?? I18n.T("question.title");
                string qId = qo["id"]?.GetValue<string>() ?? prompt;
                var opts = new List<AgentQuestionOption>();
                if (qo["options"] is JsonArray oArr)
                {
                    foreach (JsonNode? on in oArr)
                    {
                        if (on is JsonObject oo && oo["label"]?.GetValue<string>() is { Length: > 0 } lbl)
                            opts.Add(new AgentQuestionOption(lbl, oo["description"]?.GetValue<string>() ?? string.Empty));
                    }
                }
                items.Add(new AgentQuestionItem(qId, header, prompt, opts));
            }

            if (items.Count > 0)
            {
                _pendingControlRequestId = ctrlId;
                _pendingQuestionRequestId = ctrlId;
                _pendingQuestionInput = input?.DeepClone().AsObject();
                var qReq = new AgentQuestionRequest(ctrlId, items);
                OnUi(() =>
                {
                    _state.PresentQuestion(qReq);
                    _state.Bubble = items[0].Question;
                });
                return;
            }
        }

        _pendingControlRequestId = ctrlId;
        string reason = $"{toolName}: {input?.ToJsonString() ?? string.Empty}";
        if (reason.Length > 140)
            reason = reason[..140] + "…";

        OnUi(() =>
        {
            _state.Traffic = TrafficLight.Red;
            _state.ApprovalReason = reason;
            _state.Bubble = I18n.T("bubble.blocker", reason);
        });
    }

    private void SendUserMessage(string text)
    {
        if (_stdin is null)
            return;

        var payload = new JsonObject
        {
            ["type"] = "user",
            ["message"] = new JsonObject
            {
                ["role"] = "user",
                ["content"] = new JsonArray((JsonNode)new JsonObject { ["type"] = "text", ["text"] = text }),
            },
        };
        WriteLineSafe(payload.ToJsonString());
    }

    private void SendControlResponse(string requestId, JsonObject responseBody)
    {
        var payload = new JsonObject
        {
            ["type"] = "control_response",
            ["response"] = new JsonObject
            {
                ["subtype"] = "success",
                ["request_id"] = requestId,
                ["response"] = responseBody,
            },
        };
        WriteLineSafe(payload.ToJsonString());
    }

    private void WriteLineSafe(string json)
    {
        try
        {
            _stdin?.WriteLine(json);
            _stdin?.Flush();
        }
        catch (Exception ex)
        {
            KitchenLog.Warn("ClaudeCode", $"WriteLineSafe failed: {ex.Message}");
        }
    }

    private void KillProcess()
    {
        try
        {
            _stdin?.Dispose();
        }
        catch { }
        _stdin = null;

        if (_process is not null)
        {
            try
            {
                if (!_process.HasExited)
                    _process.Kill(entireProcessTree: true);
            }
            catch { }
            _process.Dispose();
            _process = null;
        }
    }

    private void CaptureUiContext() => _uiSync ??= SynchronizationContext.Current;

    private void OnUi(Action action)
    {
        if (_uiSync is null || SynchronizationContext.Current == _uiSync)
            action();
        else
            _uiSync.Post(_ => action(), null);
    }

    public void Dispose()
    {
        _runCts?.Cancel();
        KillProcess();
    }
}
