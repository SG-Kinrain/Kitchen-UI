using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kitchen.Core;

/// <summary>
/// Pure Native AOT-safe JSON-RPC 2.0 builders and parsers for <c>codex app-server --stdio</c>.
/// Uses <see cref="JsonObject"/> and <see cref="JsonDocument"/> directly with zero reflection.
/// </summary>
internal static class CodexProtocol
{
    public static string BuildRequest(int id, string method, JsonObject? @params)
    {
        var obj = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = id,
            ["method"] = method,
            ["params"] = @params ?? new JsonObject(),
        };
        return obj.ToJsonString();
    }

    public static string BuildNotification(string method, JsonObject? @params = null)
    {
        var obj = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["method"] = method,
            ["params"] = @params ?? new JsonObject(),
        };
        return obj.ToJsonString();
    }

    public static string BuildResponse(JsonNode idNode, JsonObject result)
    {
        var obj = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = idNode.DeepClone(),
            ["result"] = result,
        };
        return obj.ToJsonString();
    }

    public static JsonObject BuildInitializeParams() => new()
    {
        ["clientInfo"] = new JsonObject
        {
            ["name"] = "kitchen",
            ["version"] = "1.0.0",
        },
        ["capabilities"] = new JsonObject
        {
            ["experimentalApi"] = true,
        },
    };

    public static (string ApprovalPolicy, string ApprovalsReviewer, string Sandbox, string SandboxPolicyType) ResolveCodexPolicies(AgentExecutionMode mode) => mode switch
    {
        AgentExecutionMode.AutoReview => ("on-request", "auto_review", "workspace-write", "workspaceWrite"),
        AgentExecutionMode.FullAccess => ("never", "user", "danger-full-access", "dangerFullAccess"),
        _ => ("on-request", "user", "workspace-write", "workspaceWrite"),
    };

    public static JsonObject BuildThreadStartParams(string cwd, AgentExecutionMode mode = AgentExecutionMode.AskApproval, string? model = null)
    {
        (string approval, string reviewer, string sandbox, _) = ResolveCodexPolicies(mode);
        var obj = new JsonObject
        {
            ["cwd"] = cwd,
            ["approvalPolicy"] = approval,
            ["approvalsReviewer"] = reviewer,
            ["sandbox"] = sandbox,
            ["ephemeral"] = false,
        };
        if (!string.IsNullOrWhiteSpace(model))
            obj["model"] = model.Trim();
        return obj;
    }

    public static JsonObject BuildThreadResumeParams(string threadId, bool fork = false, AgentExecutionMode mode = AgentExecutionMode.AskApproval, string? model = null)
    {
        (string approval, string reviewer, string sandbox, _) = ResolveCodexPolicies(mode);
        var obj = new JsonObject
        {
            ["threadId"] = threadId,
            ["approvalPolicy"] = approval,
            ["approvalsReviewer"] = reviewer,
            ["sandbox"] = sandbox,
        };
        if (!fork)
            obj["excludeTurns"] = false;
        if (!string.IsNullOrWhiteSpace(model))
            obj["model"] = model.Trim();
        return obj;
    }

    public static JsonObject BuildTurnStartParams(
        string threadId,
        KitchenDispatch dispatch,
        AgentExecutionMode mode = AgentExecutionMode.AskApproval,
        string? model = null,
        string? effort = null)
    {
        var input = new JsonArray();
        input.Add((JsonNode)new JsonObject
        {
            ["type"] = "text",
            ["text"] = FormatDispatchPrompt(dispatch),
            ["text_elements"] = new JsonArray(),
        });

        var seenImages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DispatchNode node in dispatch.Nodes)
        {
            string path = node.BodyPreview.Trim();
            if (path.Length > 0 && IsLocalImageFile(path) && File.Exists(path) && seenImages.Add(path))
            {
                input.Add((JsonNode)new JsonObject
                {
                    ["type"] = "localImage",
                    ["path"] = path,
                });
            }
        }

        (string approval, string reviewer, _, string sandboxType) = ResolveCodexPolicies(mode);
        var obj = new JsonObject
        {
            ["threadId"] = threadId,
            ["input"] = input,
            ["approvalPolicy"] = approval,
            ["approvalsReviewer"] = reviewer,
            ["sandboxPolicy"] = new JsonObject { ["type"] = sandboxType },
        };
        if (!string.IsNullOrWhiteSpace(model))
            obj["model"] = model.Trim();
        if (!string.IsNullOrWhiteSpace(effort))
            obj["effort"] = effort.Trim();
        return obj;
    }

    public static IReadOnlyList<AgentModelInfo> ParseModelList(JsonObject response)
    {
        var list = new List<AgentModelInfo>();
        if (response["data"] is not JsonArray arr)
            return list;

        foreach (JsonNode? node in arr)
        {
            if (node is not JsonObject obj)
                continue;
            bool hidden = obj["hidden"]?.GetValue<bool>() ?? false;
            if (hidden)
                continue;

            string id = obj["model"]?.GetValue<string>() ?? obj["id"]?.GetValue<string>() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(id))
                continue;

            string displayName = obj["displayName"]?.GetValue<string>() is { Length: > 0 } dn ? dn : id;
            string desc = obj["description"]?.GetValue<string>() ?? string.Empty;
            string defaultEffort = obj["defaultReasoningEffort"]?.GetValue<string>() ?? string.Empty;
            bool isDefault = obj["isDefault"]?.GetValue<bool>() ?? false;

            var efforts = new List<string>();
            if (obj["supportedReasoningEfforts"] is JsonArray effArr)
            {
                foreach (JsonNode? eNode in effArr)
                {
                    string? eff = eNode?["reasoningEffort"]?.GetValue<string>();
                    if (!string.IsNullOrWhiteSpace(eff) && !efforts.Contains(eff, StringComparer.OrdinalIgnoreCase))
                        efforts.Add(eff);
                }
            }

            if (string.IsNullOrWhiteSpace(defaultEffort) && efforts.Count > 0)
                defaultEffort = efforts[0];

            list.Add(new AgentModelInfo(id, displayName, desc, efforts, defaultEffort, isDefault));
        }

        return list;
    }

    public static JsonObject BuildTurnSteerParams(string threadId, string expectedTurnId, string text) => new()
    {
        ["threadId"] = threadId,
        ["expectedTurnId"] = expectedTurnId,
        ["input"] = CreateSingleTextInput(text),
    };

    private static JsonArray CreateSingleTextInput(string text)
    {
        var arr = new JsonArray();
        arr.Add((JsonNode)new JsonObject
        {
            ["type"] = "text",
            ["text"] = text,
            ["text_elements"] = new JsonArray(),
        });
        return arr;
    }

    public static JsonObject BuildTurnInterruptParams(string threadId, string turnId) => new()
    {
        ["threadId"] = threadId,
        ["turnId"] = turnId,
    };

    public static JsonObject BuildThreadForkParams(string threadId) => new()
    {
        ["threadId"] = threadId,
    };

    public static JsonObject BuildApprovalDecision(bool allow) => new()
    {
        ["decision"] = allow ? "accept" : "decline",
    };

    public static string FormatDispatchPrompt(KitchenDispatch dispatch)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Goal: {dispatch.Goal}");
        if (!string.IsNullOrWhiteSpace(dispatch.ActiveWindowTitle))
            sb.AppendLine($"Active Window: {dispatch.ActiveWindowTitle}");

        if (dispatch.Nodes.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Staged Context Nodes:");
            foreach (DispatchNode node in dispatch.Nodes)
            {
                sb.Append($"- [{node.Id}] ({node.Source}) {node.Title}");
                if (!string.IsNullOrWhiteSpace(node.Subtitle))
                    sb.Append($" [{node.Subtitle}]");
                sb.AppendLine();
                if (!string.IsNullOrWhiteSpace(node.Note))
                    sb.AppendLine($"  Note: {node.Note.Trim()}");
                if (!string.IsNullOrWhiteSpace(node.BodyPreview))
                {
                    string body = node.BodyPreview.Trim();
                    if (body.Length > 600)
                        body = body[..600] + "...";
                    sb.AppendLine($"  Content: {body}");
                }
            }
        }

        if (dispatch.Edges.Count > 0)
        {
            var titleById = dispatch.Nodes.ToDictionary(n => n.Id, n => n.Title, StringComparer.Ordinal);
            sb.AppendLine();
            sb.AppendLine("Permissioned Verb Graph:");
            foreach (DispatchEdge edge in dispatch.Edges)
            {
                string from = titleById.GetValueOrDefault(edge.FromId, edge.FromId);
                string to = titleById.GetValueOrDefault(edge.ToId, edge.ToId);
                if (!string.IsNullOrWhiteSpace(edge.CustomLabel))
                {
                    sb.AppendLine($"- {from} --({edge.CustomLabel.Trim()})--> {to}");
                }
                else if (edge.Verb == VerbKind.Link)
                {
                    sb.AppendLine($"- {from} --> {to}");
                }
                else
                {
                    string scope = edge.Verb.IsReadOnly() ? "read-only" : "writable";
                    sb.AppendLine($"- {from} --({edge.Verb} [{scope}])--> {to}");
                }
            }
        }

        return sb.ToString().Trim();
    }

    public static string ResolveWorkingDirectory(KitchenDispatch dispatch)
    {
        foreach (DispatchNode node in dispatch.Nodes)
        {
            string candidate = node.BodyPreview.Trim();
            if (candidate.Length == 0)
                continue;
            if (Directory.Exists(candidate))
                return candidate;
            if (File.Exists(candidate) && Path.GetDirectoryName(candidate) is { Length: > 0 } dir)
                return dir;
        }

        return Environment.CurrentDirectory;
    }

    public static (int Added, int Removed) CountUnifiedDiffLines(string diff)
    {
        if (string.IsNullOrEmpty(diff))
            return (0, 0);

        int added = 0;
        int removed = 0;
        foreach (string line in diff.Split('\n'))
        {
            if (line.StartsWith("+++", StringComparison.Ordinal) || line.StartsWith("---", StringComparison.Ordinal))
                continue;
            if (line.StartsWith('+'))
                added++;
            else if (line.StartsWith('-'))
                removed++;
        }

        return (added, removed);
    }

    private static readonly string[] SensitiveCommandTokens =
    [
        "rm ", "rm	", "rmdir", "del ", "erase ", "remove-item", "format ", "mkfs",
        "git push", "git reset --hard", "git clean", "npm publish", "nuget push",
        "chmod ", "chown ", "sudo ", "reg ", "sc ", "netsh ", "taskkill", "stop-process",
        "drop table", "drop database", "truncate ", "curl ", "wget ", "invoke-webrequest", "iwr ", "irm ",
    ];

    public static (bool IsSensitive, string Reason) ClassifySensitiveCommand(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
            return (false, string.Empty);

        string lower = command.ToLowerInvariant();
        foreach (string token in SensitiveCommandTokens)
        {
            if (lower.Contains(token, StringComparison.Ordinal))
                return (true, token.Trim());
        }
        return (false, string.Empty);
    }

    public static (bool IsSensitive, string Reason) ClassifySensitivePaths(
        IEnumerable<string> paths,
        string? workingDirectory,
        bool hasDelete)
    {
        if (hasDelete)
            return (true, "delete");

        string? rootNorm = null;
        if (!string.IsNullOrWhiteSpace(workingDirectory))
        {
            try { rootNorm = Path.GetFullPath(workingDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
            catch { }
        }

        foreach (string raw in paths)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;
            string lower = raw.ToLowerInvariant();
            if (lower.Contains(".env") || lower.Contains("credentials") || lower.Contains("secret")
                || lower.EndsWith(".pem", StringComparison.Ordinal) || lower.EndsWith(".key", StringComparison.Ordinal)
                || lower.Contains("id_rsa") || lower.Contains("config.toml") || lower.Contains(".git\\config")
                || lower.Contains(".git/config"))
                return (true, Path.GetFileName(raw));

            if (rootNorm is not null && Path.IsPathRooted(raw))
            {
                try
                {
                    string full = Path.GetFullPath(raw);
                    if (!full.StartsWith(rootNorm, StringComparison.OrdinalIgnoreCase))
                        return (true, "outside workspace");
                }
                catch { }
            }
        }

        return (false, string.Empty);
    }

    private static bool IsLocalImageFile(string path)
    {
        string ext = Path.GetExtension(path);
        return ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".webp", StringComparison.OrdinalIgnoreCase)
            || ext.Equals(".bmp", StringComparison.OrdinalIgnoreCase);
    }
}
