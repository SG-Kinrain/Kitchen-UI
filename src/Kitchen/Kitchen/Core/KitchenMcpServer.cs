using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using Kitchen.Platform;

namespace Kitchen.Core;

/// <summary>
/// Embedded local Streamable HTTP MCP server (<c>kitchen_desktop</c>) exposing progressive desktop UIA inspection
/// (<c>desktop_list_windows</c> -> <c>desktop_inspect_window</c>) and spatial screen guidance (<c>spotlight_show</c>, <c>spotlight_clear</c>).
/// Runs in-process over loopback TCP with zero admin URLACL setup and full Native AOT safety.
/// </summary>
public sealed class KitchenMcpServer : IDisposable
{
    private readonly AppState _state;
    private readonly string _sessionId = Guid.NewGuid().ToString("N");
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;

    public KitchenMcpServer(AppState state) => _state = state;

    public string? EndpointUrl { get; private set; }

    public string EnsureStarted()
    {
        if (EndpointUrl is not null && _listener is not null)
            return EndpointUrl;

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _listener = listener;
        _cts = new CancellationTokenSource();
        EndpointUrl = $"http://127.0.0.1:{port}/mcp";
        _ = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
        return EndpointUrl;
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                TcpClient client = await listener.AcceptTcpClientAsync(token);
                _ = Task.Run(() => HandleClientAsync(client, token), token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                if (token.IsCancellationRequested)
                    break;
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken token)
    {
        using (client)
        await using (NetworkStream stream = client.GetStream())
        {
            try
            {
                (string method, int contentLength) = await ReadHeadersAsync(stream, token);
                if (method.Length == 0)
                    return;

                string body = contentLength > 0 ? await ReadExactUtf8Async(stream, contentLength, token) : string.Empty;
                if (string.Equals(method, "DELETE", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteHttpAsync(stream, 204, "No Content", string.Empty, token);
                    return;
                }

                if (string.Equals(method, "GET", StringComparison.OrdinalIgnoreCase))
                {
                    await WriteHttpAsync(stream, 405, "Method Not Allowed", string.Empty, token);
                    return;
                }

                string? reply = HandleJsonRpc(body);
                if (reply is null)
                    await WriteHttpAsync(stream, 202, "Accepted", string.Empty, token);
                else
                    await WriteHttpAsync(stream, 200, "OK", reply, token);
            }
            catch
            {
                // Ignore malformed or aborted client connections.
            }
        }
    }

    /// <summary>Processes a single MCP JSON-RPC 2.0 request and returns the serialized response (or null for notifications).</summary>
    internal string? HandleJsonRpc(string requestJson)
    {
        if (string.IsNullOrWhiteSpace(requestJson))
            return null;

        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(requestJson);
        }
        catch
        {
            return BuildError(null, -32700, "Parse error");
        }

        if (parsed is not JsonObject obj)
            return BuildError(null, -32600, "Invalid Request");

        JsonNode? idNode = obj["id"];
        string? method = obj["method"]?.GetValue<string>();
        JsonObject? @params = obj["params"] as JsonObject;

        if (idNode is null || string.IsNullOrEmpty(method))
            return null;

        try
        {
            JsonObject result = method switch
            {
                "initialize" => BuildInitializeResult(),
                "ping" => new JsonObject(),
                "tools/list" => BuildToolsListResult(),
                "tools/call" => ExecuteToolCall(@params),
                _ => throw new InvalidOperationException($"Unsupported method: {method}"),
            };
            return CodexProtocol.BuildResponse(idNode, result);
        }
        catch (Exception ex)
        {
            return BuildError(idNode, -32602, ex.Message);
        }
    }

    private JsonObject BuildInitializeResult() => new()
    {
        ["protocolVersion"] = "2024-11-05",
        ["capabilities"] = new JsonObject
        {
            ["tools"] = new JsonObject { ["listChanged"] = false },
        },
        ["serverInfo"] = new JsonObject
        {
            ["name"] = "kitchen_desktop",
            ["version"] = "1.0.0",
        },
    };

    private JsonObject BuildToolsListResult()
    {
        var tools = new JsonArray();

        tools.Add((JsonNode)MakeToolSpec(
            "desktop_list_windows",
            "Step 1 of desktop exploration: list visible/background desktop windows (app, title, window_id, bounds) WITHOUT dumping UI trees.",
            new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["max_count"] = new JsonObject { ["type"] = "integer", ["description"] = "Maximum windows to return (default 12)." },
                },
            }));

        tools.Add((JsonNode)MakeToolSpec(
            "desktop_inspect_window",
            "Step 2: focus on ONE window_id via Windows UIA with strict depth/type/query filters and pagination to avoid context overflow. Returns compact element_id handles usable in spotlight_show.",
            new JsonObject
            {
                ["type"] = "object",
                ["required"] = CreateStringArray("window_id"),
                ["properties"] = new JsonObject
                {
                    ["window_id"] = new JsonObject { ["type"] = "string", ["description"] = "Window id from desktop_list_windows (e.g. hwnd-1A2B)." },
                    ["parent_element_id"] = new JsonObject { ["type"] = "string", ["description"] = "Optional element_id from an earlier inspect call to drill into a specific pane/subtree." },
                    ["control_type"] = new JsonObject { ["type"] = "string", ["description"] = "Filter: 'interactive' (all clickable/editable controls), 'button', 'edit', 'menu_item', 'tab_item', 'tree_item', 'list_item', 'checkbox', 'combobox', 'hyperlink', 'text'." },
                    ["query"] = new JsonObject { ["type"] = "string", ["description"] = "Case-insensitive substring filter on element name, automation_id, or control_type." },
                    ["max_depth"] = new JsonObject { ["type"] = "integer", ["description"] = "UIA tree depth from root/parent (1..6, default 4)." },
                    ["limit"] = new JsonObject { ["type"] = "integer", ["description"] = "Page size (1..100, default 40)." },
                    ["offset"] = new JsonObject { ["type"] = "integer", ["description"] = "Pagination offset (default 0)." },
                },
            }));

        tools.Add((JsonNode)MakeToolSpec(
            "spotlight_show",
            "Display non-blocking click-through red highlight boxes + arrows over the real desktop. Prefer element_id (from desktop_inspect_window) or window_id so coordinates resolve cleanly.",
            new JsonObject
            {
                ["type"] = "object",
                ["required"] = CreateStringArray("targets"),
                ["properties"] = new JsonObject
                {
                    ["targets"] = new JsonObject
                    {
                        ["type"] = "array",
                        ["items"] = new JsonObject
                        {
                            ["type"] = "object",
                            ["required"] = CreateStringArray("title", "instruction"),
                            ["properties"] = new JsonObject
                            {
                                ["element_id"] = new JsonObject { ["type"] = "string", ["description"] = "Recommended: element_id returned by desktop_inspect_window." },
                                ["window_id"] = new JsonObject { ["type"] = "string", ["description"] = "Optional fallback: window_id to highlight if no element_id." },
                                ["title"] = new JsonObject { ["type"] = "string" },
                                ["instruction"] = new JsonObject { ["type"] = "string" },
                                ["x"] = new JsonObject { ["type"] = "number", ["description"] = "Optional fallback screen X in physical pixels." },
                                ["y"] = new JsonObject { ["type"] = "number", ["description"] = "Optional fallback screen Y in physical pixels." },
                                ["width"] = new JsonObject { ["type"] = "number" },
                                ["height"] = new JsonObject { ["type"] = "number" },
                            },
                        },
                    },
                },
            }));

        tools.Add((JsonNode)MakeToolSpec(
            "spotlight_clear",
            "Dismiss the active screen spotlight annotation overlay.",
            new JsonObject
            {
                ["type"] = "object",
                ["properties"] = new JsonObject(),
            }));

        return new JsonObject { ["tools"] = tools };
    }

    private JsonObject ExecuteToolCall(JsonObject? @params)
    {
        string name = @params?["name"]?.GetValue<string>() ?? string.Empty;
        JsonObject args = @params?["arguments"] as JsonObject ?? new JsonObject();

        JsonObject payload = name switch
        {
            "desktop_list_windows" => RunListWindows(args),
            "desktop_inspect_window" => RunInspectWindow(args),
            "spotlight_show" => RunSpotlightShow(args),
            "spotlight_clear" => RunSpotlightClear(),
            _ => throw new InvalidOperationException($"Unknown tool: {name}"),
        };

        var content = new JsonArray();
        content.Add((JsonNode)new JsonObject
        {
            ["type"] = "text",
            ["text"] = payload.ToJsonString(),
        });

        return new JsonObject
        {
            ["content"] = content,
            ["isError"] = false,
        };
    }

    private JsonObject RunListWindows(JsonObject args)
    {
        int maxCount = Math.Clamp(args["max_count"]?.GetValue<int>() ?? 12, 1, 24);
        IReadOnlyList<WindowSnapshot> wins = _state.Desktop.EnumerateWindows(includeThumbnails: false, maxCount: maxCount);
        var arr = new JsonArray();

        foreach (WindowSnapshot w in wins)
        {
            var item = new JsonObject
            {
                ["window_id"] = w.Id,
                ["app"] = w.App,
                ["title"] = w.Title,
                ["is_active"] = w.IsActive,
            };

            if (w.Handle != 0 && _state.Desktop.TryGetWindowRect(w.Handle, out int l, out int t, out int r, out int b))
            {
                item["rect"] = new JsonObject
                {
                    ["x"] = l,
                    ["y"] = t,
                    ["width"] = Math.Max(0, r - l),
                    ["height"] = Math.Max(0, b - t),
                };
            }
            else
            {
                item["rect"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["width"] = w.PixelWidth, ["height"] = w.PixelHeight };
            }

            arr.Add((JsonNode)item);
        }

        return new JsonObject
        {
            ["count"] = arr.Count,
            ["windows"] = arr,
        };
    }

    private JsonObject RunInspectWindow(JsonObject args)
    {
        string windowId = args["window_id"]?.GetValue<string>() ?? string.Empty;
        nint hwnd = ParseWindowHandle(windowId);
        if (hwnd == 0)
            throw new InvalidOperationException($"Invalid or unknown window_id: {windowId}");

        string? parentElId = args["parent_element_id"]?.GetValue<string>();
        string? controlType = args["control_type"]?.GetValue<string>();
        string? query = args["query"]?.GetValue<string>();
        int maxDepth = args["max_depth"]?.GetValue<int>() ?? 4;
        int limit = args["limit"]?.GetValue<int>() ?? 40;
        int offset = args["offset"]?.GetValue<int>() ?? 0;

        UiaInspectResult res = _state.Desktop.InspectWindowElements(hwnd, parentElId, controlType, query, maxDepth, limit, offset);
        var arr = new JsonArray();
        foreach (UiaElementInfo el in res.Elements)
        {
            arr.Add((JsonNode)new JsonObject
            {
                ["element_id"] = el.ElementId,
                ["control_type"] = el.ControlType,
                ["name"] = el.Name,
                ["automation_id"] = el.AutomationId,
                ["enabled"] = el.Enabled,
                ["depth"] = el.Depth,
                ["has_children"] = el.HasChildren,
                ["rect"] = new JsonObject
                {
                    ["x"] = el.X,
                    ["y"] = el.Y,
                    ["width"] = el.Width,
                    ["height"] = el.Height,
                },
            });
        }

        return new JsonObject
        {
            ["window_id"] = windowId,
            ["returned"] = arr.Count,
            ["total_matched"] = res.TotalMatched,
            ["total_visited"] = res.TotalVisited,
            ["truncated"] = res.Truncated,
            ["elements"] = arr,
        };
    }

    private JsonObject RunSpotlightShow(JsonObject args)
    {
        if (args["targets"] is not JsonArray rawTargets || rawTargets.Count == 0)
            throw new InvalidOperationException("spotlight_show requires at least one target");

        var list = new List<SpotlightTarget>(rawTargets.Count);
        int idx = 0;
        foreach (JsonNode? node in rawTargets)
        {
            if (node is not JsonObject obj)
                continue;
            idx++;
            string title = obj["title"]?.GetValue<string>() ?? $"Step {idx}";
            string instruction = obj["instruction"]?.GetValue<string>() ?? string.Empty;
            string? elementId = obj["element_id"]?.GetValue<string>();
            string? windowId = obj["window_id"]?.GetValue<string>();

            float x = 0f, y = 0f, w = 0f, h = 0f;
            bool resolved = false;

            if (!string.IsNullOrWhiteSpace(elementId) && _state.Desktop.TryResolveElement(elementId, out UiaElementInfo? el) && el is not null)
            {
                x = el.X;
                y = el.Y;
                w = el.Width;
                h = el.Height;
                resolved = true;
            }
            else if (!string.IsNullOrWhiteSpace(windowId))
            {
                nint hwnd = ParseWindowHandle(windowId);
                if (hwnd != 0 && _state.Desktop.TryGetWindowRect(hwnd, out int l, out int t, out int r, out int b))
                {
                    x = l;
                    y = t;
                    w = Math.Max(40, r - l);
                    h = Math.Max(40, b - t);
                    resolved = true;
                }
            }

            if (!resolved)
            {
                x = (float)(obj["x"]?.GetValue<double>() ?? 200d);
                y = (float)(obj["y"]?.GetValue<double>() ?? 140d);
                w = (float)(obj["width"]?.GetValue<double>() ?? 220d);
                h = (float)(obj["height"]?.GetValue<double>() ?? 60d);
            }

            list.Add(new SpotlightTarget($"mcp-{idx}", title, instruction, x, y, w, h, IsScreenPixels: true));
        }

        OnUi(() => _state.ShowSpotlight(list));
        return new JsonObject { ["shown"] = list.Count };
    }

    private JsonObject RunSpotlightClear()
    {
        OnUi(() => _state.DismissSpotlight());
        return new JsonObject { ["cleared"] = true };
    }

    private nint ParseWindowHandle(string windowId)
    {
        if (windowId.StartsWith("hwnd-", StringComparison.OrdinalIgnoreCase)
            && long.TryParse(windowId[5..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long hex))
            return (nint)hex;

        WindowItem? match = _state.Windows.FirstOrDefault(w => string.Equals(w.Id, windowId, StringComparison.OrdinalIgnoreCase));
        if (match is not null && match.Handle != 0)
            return match.Handle;

        foreach (WindowSnapshot snap in _state.Desktop.EnumerateWindows(includeThumbnails: false, maxCount: 24))
        {
            if (string.Equals(snap.Id, windowId, StringComparison.OrdinalIgnoreCase))
                return snap.Handle;
        }

        return 0;
    }

    private void OnUi(Action action)
    {
        if (_state.UiSync is { } sync && SynchronizationContext.Current != sync)
            sync.Post(_ => action(), null);
        else
            action();
    }

    private static JsonObject MakeToolSpec(string name, string description, JsonObject schema) => new()
    {
        ["name"] = name,
        ["description"] = description,
        ["inputSchema"] = schema,
    };

    private static JsonArray CreateStringArray(params string[] items)
    {
        var arr = new JsonArray();
        foreach (string item in items)
            arr.Add((JsonNode)JsonValue.Create(item)!);
        return arr;
    }

    private static string BuildError(JsonNode? idNode, int code, string message)
    {
        var err = new JsonObject
        {
            ["jsonrpc"] = "2.0",
            ["id"] = idNode?.DeepClone(),
            ["error"] = new JsonObject
            {
                ["code"] = code,
                ["message"] = message,
            },
        };
        return err.ToJsonString();
    }

    private static async Task<(string Method, int ContentLength)> ReadHeadersAsync(NetworkStream stream, CancellationToken token)
    {
        var headerBytes = new List<byte>(512);
        byte[] one = new byte[1];
        while (headerBytes.Count < 16384)
        {
            int read = await stream.ReadAsync(one, token);
            if (read == 0)
                return (string.Empty, 0);
            headerBytes.Add(one[0]);
            int n = headerBytes.Count;
            if (n >= 4 && headerBytes[n - 4] == '\r' && headerBytes[n - 3] == '\n' && headerBytes[n - 2] == '\r' && headerBytes[n - 1] == '\n')
                break;
        }

        string headerText = Encoding.ASCII.GetString(headerBytes.ToArray());
        string[] lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0)
            return (string.Empty, 0);

        string method = lines[0].Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        int contentLength = 0;
        for (int i = 1; i < lines.Length; i++)
        {
            int colon = lines[i].IndexOf(':');
            if (colon <= 0)
                continue;
            string key = lines[i][..colon].Trim();
            if (key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(lines[i][(colon + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int len))
                contentLength = len;
        }

        return (method, contentLength);
    }

    private static async Task<string> ReadExactUtf8Async(NetworkStream stream, int length, CancellationToken token)
    {
        byte[] buf = new byte[length];
        int offset = 0;
        while (offset < length)
        {
            int read = await stream.ReadAsync(buf.AsMemory(offset, length - offset), token);
            if (read == 0)
                break;
            offset += read;
        }

        return Encoding.UTF8.GetString(buf, 0, offset);
    }

    private async Task WriteHttpAsync(NetworkStream stream, int code, string reason, string jsonBody, CancellationToken token)
    {
        byte[] bodyBytes = string.IsNullOrEmpty(jsonBody) ? [] : Encoding.UTF8.GetBytes(jsonBody);
        string headers =
            $"HTTP/1.1 {code} {reason}\r\n"
            + $"Mcp-Session-Id: {_sessionId}\r\n"
            + "Content-Type: application/json; charset=utf-8\r\n"
            + $"Content-Length: {bodyBytes.Length}\r\n"
            + "Connection: close\r\n\r\n";
        byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
        await stream.WriteAsync(headerBytes, token);
        if (bodyBytes.Length > 0)
            await stream.WriteAsync(bodyBytes, token);
        await stream.FlushAsync(token);
    }

    public void Dispose()
    {
        _cts?.Cancel();
        _listener?.Stop();
        _listener = null;
        EndpointUrl = null;
    }
}
