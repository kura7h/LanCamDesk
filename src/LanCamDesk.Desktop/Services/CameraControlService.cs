using System.Text.Json;
using System.Text.Json.Nodes;
using LanCamDesk.Desktop.Models;
using LanCamDesk.Desktop.Services.Worker;

namespace LanCamDesk.Desktop.Services;

/// <summary>Camera control operations backed by the Python pytapo worker.</summary>
public interface ICameraControl : IAsyncDisposable
{
    /// <summary>Raised on a background thread when the worker dies unexpectedly.</summary>
    event EventHandler? WorkerStopped;

    Task<DeviceInfo> ConnectAsync(CameraSettings settings, CancellationToken cancellationToken = default);

    /// <summary>Verifies credentials without replacing the active session.</summary>
    Task<DeviceInfo> TestConnectionAsync(CameraSettings settings, CancellationToken cancellationToken = default);

    Task MoveAsync(PtzDirection direction, int step, CancellationToken cancellationToken = default);

    Task DisconnectAsync();
}

public sealed class CameraControlService : ICameraControl
{
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(35);
    private static readonly TimeSpan MoveTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DisconnectTimeout = TimeSpan.FromSeconds(5);

    private readonly Func<WorkerLaunchInfo> _launchResolver;
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private WorkerClient? _client;
    private bool _disposed;

    public CameraControlService() : this(WorkerLocator.Resolve) { }

    public CameraControlService(Func<WorkerLaunchInfo> launchResolver) => _launchResolver = launchResolver;

    public event EventHandler? WorkerStopped;

    /// <summary>PID of the current worker process (for diagnostics/tests).</summary>
    public int? WorkerProcessId => _client?.ProcessId;

    public async Task<DeviceInfo> ConnectAsync(CameraSettings settings, CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync("connect", TargetParams(settings), ConnectTimeout, cancellationToken).ConfigureAwait(false);
        return ParseDeviceInfo(result);
    }

    public async Task<DeviceInfo> TestConnectionAsync(CameraSettings settings, CancellationToken cancellationToken = default)
    {
        var result = await InvokeAsync("test_connection", TargetParams(settings), ConnectTimeout, cancellationToken).ConfigureAwait(false);
        return ParseDeviceInfo(result);
    }

    public Task MoveAsync(PtzDirection direction, int step, CancellationToken cancellationToken = default)
    {
        var parameters = new JsonObject
        {
            ["direction"] = direction.ToString().ToLowerInvariant(),
            ["step"] = step,
        };
        return InvokeAsync("move", parameters, MoveTimeout, cancellationToken, startIfNeeded: false);
    }

    public async Task DisconnectAsync()
    {
        var client = _client;
        if (client is null || !client.IsRunning) return;
        try
        {
            await client.InvokeAsync("disconnect", null, DisconnectTimeout).ConfigureAwait(false);
        }
        catch (WorkerException ex)
        {
            AppLog.Warn($"Disconnect failed ({ex.Code}); restarting worker on next use.");
            await ResetWorkerAsync().ConfigureAwait(false);
        }
    }

    private static JsonObject TargetParams(CameraSettings settings) => new()
    {
        ["host"] = settings.Host.Trim(),
        ["cloudPassword"] = settings.CloudPassword,
        ["controlPort"] = settings.ControlPort,
    };

    private async Task<JsonElement> InvokeAsync(string method, JsonObject parameters, TimeSpan timeout,
        CancellationToken cancellationToken, bool startIfNeeded = true)
    {
        WorkerClient client;
        if (startIfNeeded)
        {
            client = await EnsureWorkerAsync(cancellationToken).ConfigureAwait(false);
        }
        else
        {
            client = _client is { IsRunning: true } running
                ? running
                : throw new WorkerException(WorkerErrorCodes.NotConnected, "Not connected to the camera. Press Reconnect.");
        }

        try
        {
            return await client.InvokeAsync(method, parameters, timeout, cancellationToken).ConfigureAwait(false);
        }
        catch (WorkerException ex) when (ex.Code == WorkerErrorCodes.Timeout)
        {
            // A request that never returns may leave pytapo blocked; start fresh next time.
            AppLog.Warn($"Worker request '{method}' timed out; the worker will be restarted.");
            await ResetWorkerAsync().ConfigureAwait(false);
            throw;
        }
    }

    private async Task<WorkerClient> EnsureWorkerAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _lifecycleLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_client is { IsRunning: true }) return _client;

            if (_client is not null)
            {
                await DisposeClientAsync(_client).ConfigureAwait(false);
                _client = null;
            }

            var client = new WorkerClient(_launchResolver());
            client.UnexpectedExit += OnUnexpectedExit;
            try
            {
                var ready = await client.StartAsync(StartTimeout, cancellationToken).ConfigureAwait(false);
                AppLog.Info($"Worker ready: worker {ready.WorkerVersion}, Python {ready.PythonVersion}, pytapo {ready.PytapoVersion ?? "NOT INSTALLED"}.");
                if (ready.PytapoVersion is null)
                {
                    throw new WorkerException(WorkerErrorCodes.DependencyMissing,
                        "The 'pytapo' package is not installed for the worker's Python. " +
                        "Run: python -m pip install -r src/worker/requirements.txt");
                }
            }
            catch
            {
                await DisposeClientAsync(client).ConfigureAwait(false);
                throw;
            }

            _client = client;
            return client;
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private void OnUnexpectedExit(object? sender, int exitCode)
    {
        if (ReferenceEquals(sender, _client)) WorkerStopped?.Invoke(this, EventArgs.Empty);
    }

    private async Task ResetWorkerAsync()
    {
        await _lifecycleLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_client is not null)
            {
                await DisposeClientAsync(_client).ConfigureAwait(false);
                _client = null;
            }
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    private async Task DisposeClientAsync(WorkerClient client)
    {
        client.UnexpectedExit -= OnUnexpectedExit;
        await client.DisposeAsync().ConfigureAwait(false);
    }

    internal static DeviceInfo ParseDeviceInfo(JsonElement element)
    {
        string? Get(string name) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString()
                : null;

        return new DeviceInfo(Get("model"), Get("name"), Get("firmware"), Get("hardware"), Get("deviceType"));
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await ResetWorkerAsync().ConfigureAwait(false);
        _lifecycleLock.Dispose();
    }
}
