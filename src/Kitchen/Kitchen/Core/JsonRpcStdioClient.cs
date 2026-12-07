using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace Kitchen.Core;

/// <summary>
/// Reusable Native AOT-safe NDJSON JSON-RPC 2.0 stdio transport used by direct CLI adapters
/// (<see cref="CodexAppServerEngine"/> and <see cref="AcpAgentEngine"/>).
/// </summary>
internal sealed class JsonRpcStdioClient : IDisposable
{
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _pending = new();
    private readonly Action<JsonNode, string, JsonObject?> _onServerRequest;
    private readonly Action<string, JsonObject?> _onNotification;
    private readonly Action _onExited;

    private Process? _process;
    private StreamWriter? _stdin;
    private int _nextRpcId = 1;

    public JsonRpcStdioClient(
        Action<JsonNode, string, JsonObject?> onServerRequest,
        Action<string, JsonObject?> onNotification,
        Action onExited)
    {
        _onServerRequest = onServerRequest;
        _onNotification = onNotification;
        _onExited = onExited;
    }

    public bool IsConnected => _process is { HasExited: false };

    public void Start(string fileName, IReadOnlyList<string> args, string? workingDirectory = null)
    {
        Dispose();

        var utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = utf8NoBom,
            StandardOutputEncoding = utf8NoBom,
        };
        if (!string.IsNullOrWhiteSpace(workingDirectory) && Directory.Exists(workingDirectory))
            psi.WorkingDirectory = workingDirectory;

        foreach (string a in args)
            psi.ArgumentList.Add(a);

        _process = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to launch {fileName}");
        _stdin = _process.StandardInput;
        _ = Task.Run(() => ReadStdoutLoopAsync(_process.StandardOutput));
        _ = Task.Run(() => DrainStderrAsync(_process.StandardError));
    }

    public async Task<JsonObject> SendRequestAsync(string method, JsonObject? @params, int timeoutMs = 15000)
    {
        int id = Interlocked.Increment(ref _nextRpcId);
        var tcs = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        await SendLineAsync(CodexProtocol.BuildRequest(id, method, @params));
        using var cts = new CancellationTokenSource(timeoutMs);
        using CancellationTokenRegistration reg = cts.Token.Register(() =>
        {
            if (_pending.TryRemove(id, out TaskCompletionSource<JsonObject>? pending))
                pending.TrySetException(new TimeoutException($"JSON-RPC timed out on {method}"));
        });
        return await tcs.Task;
    }

    public Task SendNotificationAsync(string method, JsonObject? @params = null) =>
        SendLineAsync(CodexProtocol.BuildNotification(method, @params));

    public Task SendResponseAsync(JsonNode idNode, JsonObject result) =>
        SendLineAsync(CodexProtocol.BuildResponse(idNode, result));

    public async Task SendLineAsync(string json)
    {
        if (_stdin is null)
            return;

        await _writeLock.WaitAsync();
        try
        {
            await _stdin.WriteLineAsync(json);
            await _stdin.FlushAsync();
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public void HandleLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return;

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(line);
        }
        catch
        {
            return;
        }

        if (root is not JsonObject obj)
            return;

        JsonNode? idNode = obj["id"];
        string? method = obj["method"]?.GetValue<string>();

        if (idNode is not null && method is null)
        {
            int id = idNode.GetValue<int>();
            if (_pending.TryRemove(id, out TaskCompletionSource<JsonObject>? tcs))
            {
                if (obj["error"] is JsonObject err)
                    tcs.TrySetException(new InvalidOperationException(err["message"]?.GetValue<string>() ?? "RPC error"));
                else
                    tcs.TrySetResult(obj["result"] as JsonObject ?? new JsonObject());
            }

            return;
        }

        if (idNode is not null && method is not null)
        {
            _onServerRequest(idNode, method, obj["params"] as JsonObject);
            return;
        }

        if (method is not null)
            _onNotification(method, obj["params"] as JsonObject);
    }

    private async Task ReadStdoutLoopAsync(StreamReader reader)
    {
        try
        {
            while (await reader.ReadLineAsync() is { } line)
                HandleLine(line);
        }
        catch
        {
            // Stream closed on process exit.
        }
        finally
        {
            foreach (KeyValuePair<int, TaskCompletionSource<JsonObject>> kv in _pending)
            {
                if (_pending.TryRemove(kv.Key, out TaskCompletionSource<JsonObject>? tcs))
                    tcs.TrySetCanceled();
            }

            _onExited();
        }
    }

    private static async Task DrainStderrAsync(StreamReader reader)
    {
        try
        {
            while (await reader.ReadLineAsync() is not null) { }
        }
        catch
        {
            // Ignore stderr close.
        }
    }

    public void Dispose()
    {
        try
        {
            if (_process is { HasExited: false })
                _process.Kill(entireProcessTree: true);
            _process?.Dispose();
        }
        catch
        {
            // Ignore shutdown cleanup errors.
        }

        _process = null;
        _stdin = null;
    }

    public static string? FindOnPath(string exeName)
    {
        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv))
            return null;

        foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string full = Path.Combine(dir.Trim(), exeName);
                if (File.Exists(full))
                    return full;
            }
            catch
            {
                // Ignore invalid PATH segments.
            }
        }

        return null;
    }
}
