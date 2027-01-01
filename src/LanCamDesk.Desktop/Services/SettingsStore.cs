using System.Text.Json;
using System.Text.Json.Serialization;
using LanCamDesk.Desktop.Models;

namespace LanCamDesk.Desktop.Services;

public interface ISettingsStore
{
    /// <summary>Loads the saved camera; <c>null</c> when nothing is configured yet.</summary>
    SettingsLoadResult Load();

    void Save(CameraSettings settings);
}

/// <param name="Settings">Loaded settings or <c>null</c>.</param>
/// <param name="Warning">User-facing warning (e.g. passwords could not be decrypted).</param>
public sealed record SettingsLoadResult(CameraSettings? Settings, string? Warning = null);

/// <summary>
/// Persists settings to %APPDATA%\LanCamDesk\settings.json. Passwords are stored
/// only as DPAPI (CurrentUser) encrypted blobs.
/// </summary>
public sealed class SettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public SettingsStore(string filePath) => FilePath = filePath;

    public static string DefaultPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LanCamDesk", "settings.json");

    public string FilePath { get; }

    public SettingsLoadResult Load()
    {
        if (!File.Exists(FilePath)) return new SettingsLoadResult(null);

        StoredSettings? stored;
        try
        {
            stored = JsonSerializer.Deserialize<StoredSettings>(File.ReadAllText(FilePath), JsonOptions);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            AppLog.Warn("Settings file could not be read.", ex);
            return new SettingsLoadResult(null, "Saved settings could not be read. Please configure the camera again.");
        }

        var camera = stored?.Camera;
        if (camera is null) return new SettingsLoadResult(null);

        var cloudOk = SecretProtector.TryUnprotect(camera.CloudPasswordProtected, out var cloudPassword);
        var rtspOk = SecretProtector.TryUnprotect(camera.RtspPasswordProtected, out var rtspPassword);

        var settings = new CameraSettings
        {
            DisplayName = string.IsNullOrWhiteSpace(camera.DisplayName) ? "Tapo camera" : camera.DisplayName,
            Host = camera.Host ?? string.Empty,
            RtspPort = camera.RtspPort is >= 1 and <= 65535 ? camera.RtspPort : CameraSettings.DefaultRtspPort,
            ControlPort = camera.ControlPort is >= 1 and <= 65535 ? camera.ControlPort : CameraSettings.DefaultControlPort,
            CloudPassword = cloudPassword,
            RtspUsername = camera.RtspUsername ?? string.Empty,
            RtspPassword = rtspPassword,
            DefaultStream = camera.DefaultStream,
            PtzStep = Math.Clamp(camera.PtzStep, CameraSettings.MinPtzStep, CameraSettings.MaxPtzStep),
        };

        var warning = cloudOk && rtspOk
            ? null
            : "Saved passwords could not be decrypted for this Windows user. Please re-enter them in Settings.";
        return new SettingsLoadResult(settings, warning);
    }

    public void Save(CameraSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var stored = new StoredSettings
        {
            Camera = new StoredCamera
            {
                DisplayName = settings.DisplayName,
                Host = settings.Host,
                RtspPort = settings.RtspPort,
                ControlPort = settings.ControlPort,
                CloudPasswordProtected = SecretProtector.Protect(settings.CloudPassword),
                RtspUsername = settings.RtspUsername,
                RtspPasswordProtected = SecretProtector.Protect(settings.RtspPassword),
                DefaultStream = settings.DefaultStream,
                PtzStep = settings.PtzStep,
            },
        };

        var directory = Path.GetDirectoryName(FilePath)!;
        Directory.CreateDirectory(directory);
        var tempPath = FilePath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(stored, JsonOptions));
        File.Move(tempPath, FilePath, overwrite: true);
    }

    private sealed class StoredSettings
    {
        public int Version { get; set; } = 1;
        public StoredCamera? Camera { get; set; }
    }

    private sealed class StoredCamera
    {
        public string? DisplayName { get; set; }
        public string? Host { get; set; }
        public int RtspPort { get; set; } = CameraSettings.DefaultRtspPort;
        public int ControlPort { get; set; } = CameraSettings.DefaultControlPort;
        public string? CloudPasswordProtected { get; set; }
        public string? RtspUsername { get; set; }
        public string? RtspPasswordProtected { get; set; }
        public StreamProfile DefaultStream { get; set; } = StreamProfile.High;
        public int PtzStep { get; set; } = CameraSettings.DefaultPtzStep;
    }
}
