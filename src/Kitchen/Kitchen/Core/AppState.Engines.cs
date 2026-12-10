using Fuju;

namespace Kitchen.Core;

public sealed partial class AppState
{
    private CodexAppServerEngine _codexEngine = null!;
    private ClaudeCodeEngine _claudeCodeEngine = null!;
    private AcpAgentEngine _openCodeEngine = null!;
    private AcpAgentEngine _geminiEngine = null!;
    private AcpAgentEngine _piEngine = null!;
    private TcodeHeadlessEngine _tcodeEngine = null!;
    private KitchenMcpServer? _mcpServer;

    /// <summary>All registered modular execution backends in display order.</summary>
    public IReadOnlyList<IAgentEngine> Engines { get; private set; } = [];

    /// <summary>Active backend kind selected by the user.</summary>
    [State] public partial AgentBackendKind ActiveBackend { get; set; }

    /// <summary>Whether the floating Agent &amp; Session picker panel is open inside Kitchen.</summary>
    [State] public partial bool AgentPanelOpen { get; set; }

    /// <summary>True while querying sessions from the selected backend.</summary>
    [State] public partial bool SessionsLoading { get; set; }

    /// <summary>Current project working directory bound to the active session.</summary>
    [State] public partial string ProjectDirectory { get; set; } = ResolveDefaultProjectDirectory();

    /// <summary>Endpoint URL used when <see cref="AgentBackendKind.Tcode"/> is selected.</summary>
    [State] public partial string TcodeEndpoint { get; set; } =
        Environment.GetEnvironmentVariable("KITCHEN_TCODE_URL") ?? "http://127.0.0.1:4310";

    /// <summary>Short status label rendered on the TopBar Agent pill and inside the panel.</summary>
    [State] public partial string SessionStatusNote { get; set; } = string.Empty;

    /// <summary>Bumped whenever active session binding changes.</summary>
    [State] public partial int SessionVersion { get; set; }

    /// <summary>Execution safety &amp; approval mode (AskApproval / AutoReview / FullAccess).</summary>
    [State] public partial AgentExecutionMode ExecutionMode { get; set; } = AgentExecutionMode.AskApproval;

    /// <summary>Model identifier currently selected for the active agent backend.</summary>
    [State] public partial string SelectedModel { get; set; } = string.Empty;

    /// <summary>Reasoning effort currently selected for the active model.</summary>
    [State] public partial string SelectedEffort { get; set; } = string.Empty;

    /// <summary>True while fetching available models from the active agent backend.</summary>
    [State] public partial bool ModelsLoading { get; set; }

    /// <summary>Bumped whenever available models or model/effort selection change.</summary>
    [State] public partial int ModelsVersion { get; set; }

    /// <summary>Models supported by the currently selected agent backend.</summary>
    public StateList<AgentModelInfo> AvailableModels { get; } = [];

    /// <summary>Cached project sessions from the active engine.</summary>
    public StateList<AgentSessionSummary> Sessions { get; } = [];

    private readonly Dictionary<AgentBackendKind, IReadOnlyList<AgentModelInfo>> _modelsByBackend = new();
    private readonly Dictionary<AgentBackendKind, string> _modelSelectionByBackend = new();
    private readonly Dictionary<AgentBackendKind, string> _effortSelectionByBackend = new();

    internal IAgentEngine? TestEngineOverride { get; set; }

    /// <summary>Currently active execution engine.</summary>
    public IAgentEngine Engine => TestEngineOverride ?? ActiveBackend switch
    {
        AgentBackendKind.Codex => _codexEngine,
        AgentBackendKind.ClaudeCode => _claudeCodeEngine,
        AgentBackendKind.OpenCode => _openCodeEngine,
        AgentBackendKind.GeminiCli => _geminiEngine,
        AgentBackendKind.Pi => _piEngine,
        AgentBackendKind.Tcode => _tcodeEngine,
        _ => _codexEngine,
    };

    /// <summary>True in production (all registered backends are live).</summary>
    public bool UseLiveEngine => TestEngineOverride is null;

    private void InitializeEngines(bool seedMockData)
    {
        _ = seedMockData;
        _codexEngine = new CodexAppServerEngine(this);
        _claudeCodeEngine = new ClaudeCodeEngine(this);
        _openCodeEngine = new AcpAgentEngine(this, AcpBackendProfile.OpenCode);
        _geminiEngine = new AcpAgentEngine(this, AcpBackendProfile.GeminiCli);
        _piEngine = new AcpAgentEngine(this, AcpBackendProfile.Pi);
        _tcodeEngine = new TcodeHeadlessEngine(this);
        Engines = [_codexEngine, _claudeCodeEngine, _openCodeEngine, _geminiEngine, _piEngine, _tcodeEngine];
        foreach (IAgentEngine engine in Engines)
            engine.WorkingDirectory = ProjectDirectory;

        string? engineMode = Environment.GetEnvironmentVariable("KITCHEN_ENGINE");
        if (string.Equals(engineMode, "claude", StringComparison.OrdinalIgnoreCase) || string.Equals(engineMode, "claudecode", StringComparison.OrdinalIgnoreCase))
            ActiveBackend = AgentBackendKind.ClaudeCode;
        else if (string.Equals(engineMode, "opencode", StringComparison.OrdinalIgnoreCase) || string.Equals(engineMode, "acp", StringComparison.OrdinalIgnoreCase))
            ActiveBackend = AgentBackendKind.OpenCode;
        else if (string.Equals(engineMode, "gemini", StringComparison.OrdinalIgnoreCase) || string.Equals(engineMode, "geminicli", StringComparison.OrdinalIgnoreCase))
            ActiveBackend = AgentBackendKind.GeminiCli;
        else if (string.Equals(engineMode, "pi", StringComparison.OrdinalIgnoreCase))
            ActiveBackend = AgentBackendKind.Pi;
        else if (string.Equals(engineMode, "tcode", StringComparison.OrdinalIgnoreCase))
            ActiveBackend = AgentBackendKind.Tcode;
        else if (string.Equals(engineMode, "codex", StringComparison.OrdinalIgnoreCase))
            ActiveBackend = AgentBackendKind.Codex;
        else if (_codexEngine.Available)
            ActiveBackend = AgentBackendKind.Codex;
        else if (_claudeCodeEngine.Available)
            ActiveBackend = AgentBackendKind.ClaudeCode;
        else if (_openCodeEngine.Available)
            ActiveBackend = AgentBackendKind.OpenCode;
        else
            ActiveBackend = AgentBackendKind.Codex;

        Engine.ExecutionMode = ExecutionMode;
    }

    /// <summary>Selects a modular backend (<c>Codex</c>, <c>OpenCode</c>, <c>tcode</c>, or <c>Mock</c>) and refreshes its models &amp; sessions.</summary>
    public void SelectBackend(AgentBackendKind kind)
    {
        TestEngineOverride = null;
        ActiveBackend = kind;
        Engine.WorkingDirectory = ProjectDirectory;

        if (!Engine.SupportsAutoReview && ExecutionMode == AgentExecutionMode.AutoReview)
            ExecutionMode = AgentExecutionMode.AskApproval;
        Engine.ExecutionMode = ExecutionMode;

        if (_modelsByBackend.TryGetValue(kind, out IReadOnlyList<AgentModelInfo>? cached))
            ApplyAvailableModels(kind, cached);
        else
        {
            AvailableModels.Clear();
            SelectedModel = _modelSelectionByBackend.GetValueOrDefault(kind, Engine.SelectedModel ?? string.Empty);
            SelectedEffort = _effortSelectionByBackend.GetValueOrDefault(kind, Engine.SelectedEffort ?? string.Empty);
            Engine.SelectedModel = string.IsNullOrWhiteSpace(SelectedModel) ? null : SelectedModel;
            Engine.SelectedEffort = string.IsNullOrWhiteSpace(SelectedEffort) ? null : SelectedEffort;
            ModelsVersion++;
        }

        SessionVersion++;
        Notify(I18n.T("toast.engine_selected", Engine.DisplayName));
        if (AgentPanelOpen)
        {
            _ = RefreshModelsAsync();
            _ = RefreshSessionsAsync();
        }
    }

    /// <summary>Updates the execution safety/approval mode across UI state and active engine.</summary>
    public void SetExecutionMode(AgentExecutionMode mode)
    {
        if (!Engine.SupportsAutoReview && mode == AgentExecutionMode.AutoReview)
            mode = AgentExecutionMode.AskApproval;
        ExecutionMode = mode;
        Engine.ExecutionMode = mode;
        SessionVersion++;
    }

    /// <summary>Selects a model for the active backend and clamps reasoning effort to its supported values.</summary>
    public void SelectModel(string modelId)
    {
        string trimmed = modelId.Trim();
        SelectedModel = trimmed;
        _modelSelectionByBackend[ActiveBackend] = trimmed;
        Engine.SelectedModel = string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;

        AgentModelInfo? info = AvailableModels.FirstOrDefault(m => string.Equals(m.Id, trimmed, StringComparison.OrdinalIgnoreCase));
        if (info is not null)
        {
            if (info.SupportedEfforts.Count == 0)
            {
                SelectEffort(string.Empty);
                return;
            }

            if (string.IsNullOrWhiteSpace(SelectedEffort)
                || !info.SupportedEfforts.Contains(SelectedEffort, StringComparer.OrdinalIgnoreCase))
            {
                string nextEffort = !string.IsNullOrWhiteSpace(info.DefaultEffort)
                    && info.SupportedEfforts.Contains(info.DefaultEffort, StringComparer.OrdinalIgnoreCase)
                    ? info.DefaultEffort
                    : info.SupportedEfforts[0];
                SelectEffort(nextEffort);
                return;
            }
        }

        ModelsVersion++;
    }

    /// <summary>Selects reasoning effort for the active model.</summary>
    public void SelectEffort(string effort)
    {
        string trimmed = effort.Trim();
        SelectedEffort = trimmed;
        _effortSelectionByBackend[ActiveBackend] = trimmed;
        Engine.SelectedEffort = string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
        ModelsVersion++;
    }

    /// <summary>Returns metadata for the currently selected model on the active backend, if loaded.</summary>
    public AgentModelInfo? SelectedModelInfo()
    {
        if (AvailableModels.Count == 0)
            return null;
        return AvailableModels.FirstOrDefault(m => string.Equals(m.Id, SelectedModel, StringComparison.OrdinalIgnoreCase))
            ?? AvailableModels.FirstOrDefault(m => m.IsDefault)
            ?? AvailableModels[0];
    }

    /// <summary>Queries available models &amp; reasoning tiers for the active agent backend.</summary>
    public async Task RefreshModelsAsync(bool force = false)
    {
        AgentBackendKind backend = ActiveBackend;
        if (!force && _modelsByBackend.TryGetValue(backend, out IReadOnlyList<AgentModelInfo>? cached) && cached.Count > 0)
        {
            ApplyAvailableModels(backend, cached);
            return;
        }

        ModelsLoading = true;
        try
        {
            IReadOnlyList<AgentModelInfo> models = await Engine.ListModelsAsync();
            _modelsByBackend[backend] = models;
            if (ActiveBackend == backend)
                ApplyAvailableModels(backend, models);
        }
        catch (Exception ex)
        {
            KitchenLog.Warn("AgentModels", $"ListModelsAsync failed for {backend}: {ex.Message}");
        }
        finally
        {
            ModelsLoading = false;
        }
    }

    private void ApplyAvailableModels(AgentBackendKind backend, IReadOnlyList<AgentModelInfo> models)
    {
        AvailableModels.ReplaceAll(models);
        if (models.Count == 0)
        {
            ModelsVersion++;
            return;
        }

        string preferred = _modelSelectionByBackend.GetValueOrDefault(backend, SelectedModel);
        AgentModelInfo chosen = models.FirstOrDefault(m => string.Equals(m.Id, preferred, StringComparison.OrdinalIgnoreCase))
            ?? models.FirstOrDefault(m => m.IsDefault)
            ?? models[0];

        SelectedModel = chosen.Id;
        _modelSelectionByBackend[backend] = chosen.Id;
        Engine.SelectedModel = chosen.Id;

        string preferredEffort = _effortSelectionByBackend.GetValueOrDefault(backend, SelectedEffort);
        string resolvedEffort = string.Empty;
        if (chosen.SupportedEfforts.Count > 0)
        {
            resolvedEffort = chosen.SupportedEfforts.FirstOrDefault(e => string.Equals(e, preferredEffort, StringComparison.OrdinalIgnoreCase))
                ?? chosen.SupportedEfforts.FirstOrDefault(e => string.Equals(e, chosen.DefaultEffort, StringComparison.OrdinalIgnoreCase))
                ?? chosen.SupportedEfforts[0];
        }

        SelectedEffort = resolvedEffort;
        _effortSelectionByBackend[backend] = resolvedEffort;
        Engine.SelectedEffort = string.IsNullOrWhiteSpace(resolvedEffort) ? null : resolvedEffort;
        ModelsVersion++;
    }

    /// <summary>Cycles between live Codex (when available) and local Mock engine from the tray icon.</summary>
    public void ToggleEngine()
    {
        IAgentEngine? next = Engines.FirstOrDefault(e => e.Kind != ActiveBackend && e.Available)
            ?? Engines.FirstOrDefault(e => e.Kind != ActiveBackend);
        if (next is not null)
            SelectBackend(next.Kind);
    }

    /// <summary>Updates the working directory for the active engine and refreshes matching sessions.</summary>
    public void SetProjectDirectory(string path)
    {
        string trimmed = path.Trim();
        if (trimmed.Length == 0)
            return;
        ProjectDirectory = trimmed;
        Engine.WorkingDirectory = trimmed;
        ProjectDirectoryChanged?.Invoke(trimmed);
        if (Directory.Exists(trimmed))
        {
            WorkspaceBrowseDir = Path.GetFullPath(trimmed);
            WorkspacePathDraft = WorkspaceBrowseDir;
            RefreshWorkspaceFiles();
        }
        SessionVersion++;
        if (AgentPanelOpen)
            _ = RefreshSessionsAsync();
    }

    /// <summary>Refreshes available project sessions from the selected backend.</summary>
    public async Task RefreshSessionsAsync()
    {
        SessionsLoading = true;
        SessionStatusNote = string.Empty;
        try
        {
            if (ActiveBackend == AgentBackendKind.Tcode && !await _tcodeEngine.CheckHealthAsync())
                SessionStatusNote = I18n.T("agent.tcode_offline", TcodeEndpoint);

            IReadOnlyList<AgentSessionSummary> list = await Engine.ListSessionsAsync();
            Sessions.ReplaceAll(list);
            SessionVersion++;
        }
        catch (Exception ex)
        {
            Sessions.Clear();
            SessionStatusNote = ex.Message;
        }
        finally
        {
            SessionsLoading = false;
        }
    }

    /// <summary>Binds or forks an existing session onto the active engine.</summary>
    public async Task<bool> BindSessionAsync(string sessionId, bool fork = false)
    {
        SessionsLoading = true;
        SessionStatusNote = string.Empty;
        AgentSessionSummary? targetSession = Sessions.FirstOrDefault(s => string.Equals(s.Id, sessionId, StringComparison.Ordinal));
        string previousEngineCwd = Engine.WorkingDirectory;
        try
        {
            bool ok = await Engine.SelectSessionAsync(sessionId, fork);
            if (ok)
            {
                string? sessionCwd = !string.Equals(Engine.WorkingDirectory, previousEngineCwd, StringComparison.Ordinal)
                    ? Engine.WorkingDirectory
                    : (!string.IsNullOrWhiteSpace(targetSession?.Cwd) ? targetSession.Cwd : Engine.WorkingDirectory);
                if (!string.IsNullOrWhiteSpace(sessionCwd))
                    SyncProjectDirectoryFromEngine(sessionCwd);
            }
            SessionVersion++;
            if (ok)
            {
                string shortId = Engine.ActiveSessionId is { Length: > 8 } s ? s[..8] : (Engine.ActiveSessionId ?? sessionId);
                Notify(I18n.T(fork ? "agent.session_forked" : "agent.session_attached", shortId));
                await RefreshSessionsAsync();
            }
            else
            {
                SessionStatusNote = I18n.T("agent.session_bind_failed");
            }

            return ok;
        }
        catch (Exception ex)
        {
            string msg = ex.Message;
            await RefreshSessionsAsync();
            SessionStatusNote = msg;
            return false;
        }
        finally
        {
            SessionsLoading = false;
        }
    }

    /// <summary>Clears any bound session so the next Fire starts a fresh session in <see cref="ProjectDirectory"/>.</summary>
    public void StartFreshSession()
    {
        Engine.CreateNewSession(ProjectDirectory);
        Rounds.Clear();
        StepsVersion++;
        SessionVersion++;
        Notify(I18n.T("agent.session_new_ready"));
    }

    /// <summary>Updates <see cref="ProjectDirectory"/> and the workspace browser when an attached/created agent session provides its cwd.</summary>
    internal event Action<string>? ProjectDirectoryChanged;

    internal void SyncProjectDirectoryFromEngine(string cwd)
    {
        string trimmed = cwd.Trim();
        if (trimmed.Length == 0)
            return;

        ProjectDirectory = trimmed;
        Engine.WorkingDirectory = trimmed;
        ProjectDirectoryChanged?.Invoke(trimmed);
        if (Directory.Exists(trimmed))
        {
            WorkspaceBrowseDir = Path.GetFullPath(trimmed);
            WorkspacePathDraft = WorkspaceBrowseDir;
            RefreshWorkspaceFiles();
            if (RightPanelTab == 1)
                _ = RefreshGitStatusAsync();
        }
        SessionVersion++;
    }


    /// <summary>Resolves a sensible initial project directory, never defaulting to Windows System32 when launched from Shell.</summary>
    public static string ResolveDefaultProjectDirectory()
    {
        string? envDir = Environment.GetEnvironmentVariable("KITCHEN_PROJECT_DIR");
        if (!string.IsNullOrWhiteSpace(envDir) && Directory.Exists(envDir))
            return Path.GetFullPath(envDir);

        string cwd = Environment.CurrentDirectory;
        if (!IsWindowsSystemDirectory(cwd) && Directory.Exists(cwd))
            return Path.GetFullPath(cwd);

        string baseDir = AppContext.BaseDirectory;
        if (!IsWindowsSystemDirectory(baseDir) && Directory.Exists(baseDir))
        {
            DirectoryInfo? probe = new(baseDir);
            while (probe is not null)
            {
                if (Directory.Exists(Path.Combine(probe.FullName, ".git")))
                    return probe.FullName;
                probe = probe.Parent;
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile) && Directory.Exists(userProfile))
            return userProfile;

        return cwd;
    }

    internal static bool IsWindowsSystemDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        try
        {
            string full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string sysDir = Environment.SystemDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (!string.IsNullOrEmpty(sysDir) && full.StartsWith(sysDir, StringComparison.OrdinalIgnoreCase))
                return true;
            if (!string.IsNullOrEmpty(winDir) && full.StartsWith(winDir, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        catch
        {
            // Ignore malformed path strings.
        }

        return false;
    }

    /// <summary>Collects candidate workspace folder paths from staged cards and open Explorer/IDE windows.</summary>
    public IReadOnlyList<string> CandidateProjectDirectories()
    {
        var dirs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(string raw, bool allowSystemDir = false)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return;
            string? d = Directory.Exists(raw) ? raw : (File.Exists(raw) ? Path.GetDirectoryName(raw) : null);
            if (string.IsNullOrEmpty(d))
                return;
            if (!allowSystemDir && IsWindowsSystemDirectory(d))
                return;
            if (seen.Add(d))
                dirs.Add(d);
        }

        TryAdd(ProjectDirectory, allowSystemDir: true);
        TryAdd(Environment.CurrentDirectory);
        foreach (CountertopCard c in Cards)
            TryAdd(c.BodyPreview);
        foreach (WindowItem w in Windows)
            TryAdd(w.Target);
        return dirs;
    }

    /// <summary>Starts the embedded loopback MCP server if needed and returns its Streamable HTTP URL.</summary>
    internal string EnsureMcpStarted()
    {
        _mcpServer ??= new KitchenMcpServer(this);
        return _mcpServer.EnsureStarted();
    }

    public void DisposeEngines()
    {
        _codexEngine.Dispose();
        _openCodeEngine.Dispose();
        _tcodeEngine.Dispose();
        _mcpServer?.Dispose();
    }
}
