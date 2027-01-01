using System.Text;
using LanCamDesk.Desktop.Models;

namespace LanCamDesk.Desktop.Services;

/// <summary>Builds Tapo RTSP URIs with correctly percent-encoded credentials.</summary>
public static class RtspUriBuilder
{
    public const string RedactedCredential = "***";

    public static string Build(string host, int port, string? username, string? password, StreamProfile profile) =>
        BuildCore(host, port, username, password, profile, redact: false);

    /// <summary>Same URI with credentials replaced, safe for logs and UI.</summary>
    public static string BuildRedacted(string host, int port, string? username, string? password, StreamProfile profile) =>
        BuildCore(host, port, username, password, profile, redact: true);

    public static string Build(CameraSettings settings, StreamProfile profile) =>
        Build(settings.Host, settings.RtspPort, settings.RtspUsername, settings.RtspPassword, profile);

    public static string BuildRedacted(CameraSettings settings, StreamProfile profile) =>
        BuildRedacted(settings.Host, settings.RtspPort, settings.RtspUsername, settings.RtspPassword, profile);

    /// <summary>True if <paramref name="host"/> is a plain IPv4/IPv6 address or DNS name.</summary>
    public static bool IsValidHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        var trimmed = host.Trim();
        if (trimmed.StartsWith('[') && trimmed.EndsWith(']')) trimmed = trimmed[1..^1];
        if (System.Net.IPAddress.TryParse(trimmed, out _)) return true;
        return Uri.CheckHostName(trimmed) == UriHostNameType.Dns;
    }

    private static string BuildCore(string host, int port, string? username, string? password, StreamProfile profile, bool redact)
    {
        if (!IsValidHost(host))
            throw new ArgumentException("Camera host must be a valid IP address or host name.", nameof(host));
        if (port is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(port), port, "Port must be between 1 and 65535.");

        var builder = new StringBuilder("rtsp://");
        if (!string.IsNullOrEmpty(username))
        {
            builder.Append(redact ? RedactedCredential : Uri.EscapeDataString(username));
            if (!string.IsNullOrEmpty(password))
            {
                builder.Append(':').Append(redact ? RedactedCredential : Uri.EscapeDataString(password));
            }
            builder.Append('@');
        }

        builder.Append(FormatHost(host.Trim())).Append(':').Append(port).Append('/').Append(profile.PathSegment());
        return builder.ToString();
    }

    private static string FormatHost(string host)
    {
        if (host.StartsWith('[')) return host;
        return System.Net.IPAddress.TryParse(host, out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
            ? $"[{host}]"
            : host;
    }
}
