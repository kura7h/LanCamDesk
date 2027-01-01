namespace LanCamDesk.Desktop.Services.Worker;

/// <summary>Stable error codes shared with the Python worker (see docs/IPC.md).</summary>
public static class WorkerErrorCodes
{
    public const string NotConnected = "not_connected";
    public const string AuthFailed = "auth_failed";
    public const string AccountLocked = "account_locked";
    public const string PrivacyMode = "privacy_mode";
    public const string Network = "network";
    public const string DependencyMissing = "dependency_missing";
    public const string InvalidParams = "invalid_params";

    // Client-side codes (never sent by the worker).
    public const string Timeout = "timeout";
    public const string WorkerExited = "worker_exited";
    public const string WorkerUnavailable = "worker_unavailable";
    public const string PythonMissing = "python_missing";

    /// <summary>Errors after which the worker/session should be considered unhealthy.</summary>
    public static bool RequiresReconnect(string code) =>
        code is Timeout or WorkerExited or WorkerUnavailable or PythonMissing or NotConnected;
}

/// <summary>An error with a stable code and a user-facing English message.</summary>
public sealed class WorkerException : Exception
{
    public WorkerException(string code, string message, int? deviceCode = null, Exception? inner = null)
        : base(message, inner)
    {
        Code = code;
        DeviceCode = deviceCode;
    }

    public string Code { get; }
    public int? DeviceCode { get; }
}
