namespace LanCamDesk.Desktop.Models;

/// <summary>Tapo RTSP stream profiles.</summary>
public enum StreamProfile
{
    /// <summary>High quality main stream (<c>/stream1</c>).</summary>
    High = 0,

    /// <summary>Standard quality sub stream (<c>/stream2</c>).</summary>
    Standard = 1,
}

public static class StreamProfileExtensions
{
    public static string PathSegment(this StreamProfile profile) => profile switch
    {
        StreamProfile.High => "stream1",
        StreamProfile.Standard => "stream2",
        _ => throw new ArgumentOutOfRangeException(nameof(profile), profile, null),
    };

    public static string ShortLabel(this StreamProfile profile) =>
        profile == StreamProfile.High ? "HD" : "SD";
}

public enum PtzDirection
{
    Up,
    Down,
    Left,
    Right,
}

public enum ConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Error,
}

public enum StreamState
{
    Stopped,
    Opening,
    Playing,
    Error,
}

/// <summary>
/// Runtime camera configuration. Secrets are kept in plain text only in memory;
/// <see cref="Services.SettingsStore"/> encrypts them with DPAPI at rest.
/// </summary>
public sealed record CameraSettings
{
    public const int DefaultRtspPort = 554;
    public const int DefaultControlPort = 443;
    public const int DefaultPtzStep = 15;
    public const int MinPtzStep = 1;
    public const int MaxPtzStep = 180;

    public string DisplayName { get; init; } = "Tapo C520WS";
    public string Host { get; init; } = string.Empty;
    public int RtspPort { get; init; } = DefaultRtspPort;
    public int ControlPort { get; init; } = DefaultControlPort;

    /// <summary>TP-Link Cloud password used for local control (user is always "admin").</summary>
    public string CloudPassword { get; init; } = string.Empty;

    /// <summary>Camera Account username (Tapo app: Advanced Settings &gt; Camera Account).</summary>
    public string RtspUsername { get; init; } = string.Empty;

    public string RtspPassword { get; init; } = string.Empty;
    public StreamProfile DefaultStream { get; init; } = StreamProfile.High;
    public int PtzStep { get; init; } = DefaultPtzStep;

    public bool IsComplete =>
        !string.IsNullOrWhiteSpace(Host) &&
        !string.IsNullOrEmpty(CloudPassword) &&
        !string.IsNullOrEmpty(RtspUsername) &&
        !string.IsNullOrEmpty(RtspPassword);

    // Never print secrets, even accidentally via string interpolation.
    public override string ToString() =>
        $"CameraSettings {{ DisplayName = {DisplayName}, RtspPort = {RtspPort}, DefaultStream = {DefaultStream}, PtzStep = {PtzStep} }}";
}

/// <summary>Basic device information reported by the worker's <c>getBasicInfo()</c>.</summary>
public sealed record DeviceInfo(string? Model, string? Name, string? Firmware, string? Hardware, string? DeviceType)
{
    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Model)) parts.Add(Model!);
            if (!string.IsNullOrWhiteSpace(Hardware)) parts.Add($"HW {Hardware}");
            if (!string.IsNullOrWhiteSpace(Firmware)) parts.Add($"FW {Firmware}");
            return parts.Count == 0 ? "Unknown device" : string.Join(" · ", parts);
        }
    }
}
