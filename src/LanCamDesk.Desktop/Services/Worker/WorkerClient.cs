using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LanCamDesk.Desktop.Services.Worker;

/// <summary>Information from the worker's <c>ready</c> event.</summary>
public sealed record WorkerReadyInfo(string? WorkerVersion, int Protocol, string? PytapoVersion, string? PythonVersion);

/// <summary>
/// Owns the Python worker child process and speaks the JSON Lines protocol over
/// its stdin/stdout. One instance = one process; create a new one to restart.
/// </summary>
public sealed class WorkerClient : IAsyncDisposable
{
    public const int SupportedProtocol = 1;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly WorkerLaunchInfo _launch;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly TaskCompletionSource<WorkerReadyInfo> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Process? _process;
    private JobObject? _job;
    private long _nextId;
    private volatile bool _stopping;
    private int _disposed;

    public WorkerClient(WorkerLaunchInfo launch) => _launch = launch;

    /// <summary>Raised (on a background thread) when the process exits without being asked to.</summary>
    public event EventHandler<int>? UnexpectedExit;

    /// <summary>Raised for worker events other than <c>ready</c> (reserved for Phase 2 progress updates).</summary>
    public event EventHandler<(string Name, JsonElement Data)>? EventReceived;

    public bool IsRunning
    {
        get
        {
            try { return _process is { HasExited: false } && !_stopping; }
            catch (InvalidOperationException) { return false; }
        }
    }

    public int? ProcessId => _process?.Id;

    public async Task<WorkerReadyInfo> StartAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (_process is not null) throw new InvalidOperationException("Worker already started.");

        var psi = new ProcessStartInfo
        {
            FileName = _launch.PythonPath,
            WorkingDirectory = _launch.WorkerDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8NoBom,
            StandardOutputEncoding = Utf8NoBom,
            StandardErrorEncoding = Utf8NoBom,
        };
        // Credentials are only ever sent over stdin - never on the command line.
        psi.ArgumentList.Add("-u");
        psi.ArgumentList.Add("-m");
        psi.ArgumentList.Add("lancamdesk_worker");
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment["PYTHONUNBUFFERED"] = "1";
        psi.Environment["PYTHONDONTWRITEBYTECODE"] = "1";

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.Exited += OnProcessExited;

        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            process.Dispose();
            throw new WorkerException(WorkerErrorCodes.PythonMissing,
                "Python could not be started. Install Python 3.10+ and set up the worker as described in README.md " +
                $"(or set {WorkerLocator.PythonEnvVar}).", inner: ex);
        }

        _process = process;
        _job = JobObject.TryCreateKillOnClose();
        if (_job is null || !_job.TryAssign(process))
        {
            AppLog.Warn("Worker process could not be assigned to a kill-on-close job object.");
        }

        process.StandardInput.AutoFlush = false;
        process.StandardInput.NewLine = "\n";
        _ = Task.Run(() => ReadStdoutAsync(process));
        _ = Task.Run(() => ReadStderrAsync(process));

        AppLog.Info($"Worker process started (pid {process.Id}).");

        try
        {
            var ready = await _ready.Task.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
            if (ready.Protocol != SupportedProtocol)
            {
                throw new WorkerException(WorkerErrorCodes.WorkerUnavailable,
                    $"Worker protocol {ready.Protocol} is not supported (expected {SupportedProtocol}).");
            }
            return ready;
        }
        catch (TimeoutException ex)
        {
            throw new WorkerException(WorkerErrorCodes.WorkerUnavailable,
                "The camera worker did not start in time. Check the Python setup in README.md.", inner: ex);
        }
    }

    /// <summary>Sends a request and waits for its response <c>result</c>.</summary>
    public async Task<JsonElement> InvokeAsync(string method, JsonObject? parameters, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var process = _process;
        if (process is null || HasExited(process))
        {
            throw new WorkerException(WorkerErrorCodes.WorkerUnavailable, "The camera worker is not running.");
        }

        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;

        var request = new JsonObject
        {
            ["id"] = id,
            ["method"] = method,
            ["params"] = parameters ?? new JsonObject(),
        };

        try
        {
            await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await process.StandardInput.WriteLineAsync(request.ToJsonString()).ConfigureAwait(false);
                await process.StandardInput.FlushAsync(cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _writeLock.Release();
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            _pending.TryRemove(id, out _);
            throw new WorkerException(WorkerErrorCodes.WorkerExited, "The camera worker is no longer running.", inner: ex);
        }

        try
        {
            return await tcs.Task.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException ex)
        {
            throw new WorkerException(WorkerErrorCodes.Timeout,
                "The camera did not respond in time. Check the network connection and try again.", inner: ex);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    private async Task ReadStdoutAsync(Process process)
    {
        try
        {
            string? line;
            while ((line = await process.StandardOutput.ReadLineAsync().ConfigureAwait(false)) is not null)
            {
                HandleLine(line);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // Pipe closed.
        }
        finally
        {
            FailAllPending();
        }
    }

    private async Task ReadStderrAsync(Process process)
    {
        try
        {
            string? line;
            while ((line = await process.StandardError.ReadLineAsync().ConfigureAwait(false)) is not null)
            {
                if (!string.IsNullOrWhiteSpace(line)) AppLog.Debug("[worker] " + line);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }
    }

    internal void HandleLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            AppLog.Warn("Ignoring malformed worker output line.");
            return;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;

            if (root.TryGetProperty("event", out var eventName) && eventName.ValueKind == JsonValueKind.String)
            {
                var data = root.TryGetProperty("data", out var d) ? d.Clone() : default;
                if (eventName.GetString() == "ready")
                {
                    _ready.TrySetResult(new WorkerReadyInfo(
                        GetString(data, "workerVersion"),
                        data.ValueKind == JsonValueKind.Object && data.TryGetProperty("protocol", out var p) && p.TryGetInt32(out var proto) ? proto : 0,
                        GetString(data, "pytapoVersion"),
                        GetString(data, "python")));
                }
                else
                {
                    EventReceived?.Invoke(this, (eventName.GetString()!, data));
                }
                return;
            }

            if (!root.TryGetProperty("id", out var idElement) || !idElement.TryGetInt64(out var id)) return;
            if (!_pending.TryRemove(id, out var tcs)) return;

            if (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
            {
                tcs.TrySetResult(root.TryGetProperty("result", out var result) ? result.Clone() : default);
            }
            else
            {
                var error = root.TryGetProperty("error", out var e) ? e : default;
                var code = GetString(error, "code") ?? "internal";
                var message = GetString(error, "message") ?? "The camera worker reported an unknown error.";
                int? deviceCode = error.ValueKind == JsonValueKind.Object && error.TryGetProperty("deviceCode", out var dc) && dc.TryGetInt32(out var dci) ? dci : null;
                tcs.TrySetException(new WorkerException(code, message, deviceCode));
            }
        }
    }

    private static bool HasExited(Process process)
    {
        try { return process.HasExited; }
        catch (InvalidOperationException) { return true; }
    }

    private static string? GetString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private void FailAllPending()
    {
        _ready.TrySetException(new WorkerException(WorkerErrorCodes.WorkerExited,
            "The camera worker exited during startup. Make sure Python and pytapo are installed (see README.md)."));
        foreach (var key in _pending.Keys)
        {
            if (_pending.TryRemove(key, out var tcs))
            {
                tcs.TrySetException(new WorkerException(WorkerErrorCodes.WorkerExited,
                    "The camera worker stopped unexpectedly. Press Reconnect to restart it."));
            }
        }
    }

    private void OnProcessExited(object? sender, EventArgs e)
    {
        var exitCode = -1;
        try { exitCode = _process?.ExitCode ?? -1; } catch (InvalidOperationException) { }

        if (_stopping)
        {
            AppLog.Info($"Worker process exited (code {exitCode}).");
            return;
        }

        AppLog.Warn($"Worker process exited unexpectedly (code {exitCode}).");
        UnexpectedExit?.Invoke(this, exitCode);
    }

    /// <summary>Asks the worker to shut down, then guarantees the process is gone.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;

        var process = _process;
        if (process is not null)
        {
            try
            {
                _stopping = true;
                if (!process.HasExited)
                {
                    try
                    {
                        await InvokeAsync("shutdown", null, TimeSpan.FromSeconds(1.5)).ConfigureAwait(false);
                    }
                    catch (WorkerException)
                    {
                        // Fall through to closing stdin / killing.
                    }

                    try { process.StandardInput.Close(); } catch (Exception ex) when (ex is IOException or InvalidOperationException) { }

                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    try
                    {
                        await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        AppLog.Warn("Worker did not exit in time; killing it.");
                        try { process.Kill(entireProcessTree: true); } catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { }
                    }
                }
            }
            catch (InvalidOperationException)
            {
                // Never started / already gone.
            }
            finally
            {
                _stopping = true;
                FailAllPending();
                process.Exited -= OnProcessExited;
                process.Dispose();
            }
        }

        // Closing the job handle terminates anything still left in the job.
        _job?.Dispose();
        _writeLock.Dispose();
    }
}
