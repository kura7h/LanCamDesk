using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LanCamDesk.Desktop.Models;
using LanCamDesk.Desktop.Services;
using LanCamDesk.Desktop.Services.Worker;

namespace LanCamDesk.Desktop.ViewModels;

public enum SettingsDialogResult
{
    SaveAndConnect,
    Disconnect,
}

/// <summary>View model for the Camera Setup &amp; Settings window.</summary>
public partial class SettingsWindowViewModel : ViewModelBase
{
    private readonly ICameraControl? _cameraControl;
    private CancellationTokenSource? _testCts;

    public SettingsWindowViewModel() : this(null, null, false) { } // designer

    public SettingsWindowViewModel(ICameraControl? cameraControl, CameraSettings? existing, bool isActive)
    {
        _cameraControl = cameraControl;
        IsActive = isActive;
        var s = existing ?? new CameraSettings();
        DisplayName = s.DisplayName;
        Host = s.Host;
        RtspPort = s.RtspPort;
        CloudPassword = s.CloudPassword;
        RtspUsername = s.RtspUsername;
        RtspPassword = s.RtspPassword;
        DefaultStreamIndex = (int)s.DefaultStream;
        PtzStep = s.PtzStep;
        _controlPort = s.ControlPort;
    }

    private readonly int _controlPort;

    /// <summary>Raised when the view should close with the given result (<c>null</c> = cancel).</summary>
    public event EventHandler<SettingsDialogResult?>? CloseRequested;

    /// <summary>True while a camera session or stream is active (enables Disconnect).</summary>
    public bool IsActive { get; }

    public CameraSettings? Result { get; private set; }

    [ObservableProperty] private string _displayName = string.Empty;
    [ObservableProperty] private string _host = string.Empty;
    [ObservableProperty] private decimal? _rtspPort;
    [ObservableProperty] private string _cloudPassword = string.Empty;
    [ObservableProperty] private string _rtspUsername = string.Empty;
    [ObservableProperty] private string _rtspPassword = string.Empty;
    [ObservableProperty] private int _defaultStreamIndex;
    [ObservableProperty] private decimal? _ptzStep;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasValidationError))]
    private string? _validationError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTestStatus))]
    private string? _testStatus;

    [ObservableProperty] private bool _testSucceeded;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestConnectionCommand))]
    private bool _isTesting;

    public bool HasValidationError => !string.IsNullOrEmpty(ValidationError);
    public bool HasTestStatus => !string.IsNullOrEmpty(TestStatus);

    public int MinPtzStep => CameraSettings.MinPtzStep;
    public int MaxPtzStep => CameraSettings.MaxPtzStep;

    /// <summary>Builds settings from the form, or returns an English validation message.</summary>
    internal (CameraSettings? Settings, string? Error) BuildSettings(bool requireStreamCredentials)
    {
        var host = (Host ?? string.Empty).Trim();
        if (host.Length == 0) return (null, "Enter the camera host or IP address.");
        if (!RtspUriBuilder.IsValidHost(host)) return (null, "The camera host must be a valid IP address or host name (no 'rtsp://' prefix or path).");
        if (string.IsNullOrEmpty(CloudPassword)) return (null, "Enter the TP-Link Cloud password used for camera control.");

        var port = RtspPort ?? CameraSettings.DefaultRtspPort;
        if (port is < 1 or > 65535 || port != decimal.Truncate(port)) return (null, "RTSP port must be a whole number between 1 and 65535.");

        var step = PtzStep ?? CameraSettings.DefaultPtzStep;
        if (step < CameraSettings.MinPtzStep || step > CameraSettings.MaxPtzStep || step != decimal.Truncate(step))
            return (null, $"PTZ step must be a whole number between {CameraSettings.MinPtzStep} and {CameraSettings.MaxPtzStep}.");

        if (requireStreamCredentials)
        {
            if (string.IsNullOrWhiteSpace(RtspUsername)) return (null, "Enter the Camera Account username for the live stream.");
            if (string.IsNullOrEmpty(RtspPassword)) return (null, "Enter the Camera Account password for the live stream.");
        }

        return (new CameraSettings
        {
            DisplayName = string.IsNullOrWhiteSpace(DisplayName) ? "Tapo camera" : DisplayName.Trim(),
            Host = host,
            RtspPort = (int)port,
            ControlPort = _controlPort,
            CloudPassword = CloudPassword,
            RtspUsername = (RtspUsername ?? string.Empty).Trim(),
            RtspPassword = RtspPassword ?? string.Empty,
            DefaultStream = DefaultStreamIndex == 1 ? StreamProfile.Standard : StreamProfile.High,
            PtzStep = (int)step,
        }, null);
    }

    private bool CanTestConnection() => !IsTesting && _cameraControl is not null;

    [RelayCommand(CanExecute = nameof(CanTestConnection))]
    private async Task TestConnectionAsync()
    {
        var (settings, error) = BuildSettings(requireStreamCredentials: false);
        ValidationError = error;
        if (settings is null || _cameraControl is null) return;

        AppLog.Redactor.RegisterSecret(settings.CloudPassword);
        _testCts?.Cancel();
        _testCts = new CancellationTokenSource();
        IsTesting = true;
        TestSucceeded = false;
        TestStatus = "Testing connection…";
        try
        {
            var info = await _cameraControl.TestConnectionAsync(settings, _testCts.Token);
            TestSucceeded = true;
            var name = string.IsNullOrWhiteSpace(info.Name) ? string.Empty : $"\"{info.Name}\" — ";
            TestStatus = $"Connection OK: {name}{info.Summary}";
        }
        catch (WorkerException ex)
        {
            TestStatus = "Connection failed: " + ex.Message;
        }
        catch (OperationCanceledException)
        {
            TestStatus = null;
        }
        catch (Exception ex)
        {
            AppLog.Error("Test connection failed unexpectedly.", ex);
            TestStatus = "Connection failed: " + AppLog.Redactor.Redact(ex.Message);
        }
        finally
        {
            IsTesting = false;
        }
    }

    [RelayCommand]
    private void SaveAndConnect()
    {
        var (settings, error) = BuildSettings(requireStreamCredentials: true);
        ValidationError = error;
        if (settings is null) return;
        Result = settings;
        Close(SettingsDialogResult.SaveAndConnect);
    }

    [RelayCommand]
    private void Disconnect() => Close(SettingsDialogResult.Disconnect);

    [RelayCommand]
    private void Cancel() => Close(null);

    public void CancelPendingTest()
    {
        _testCts?.Cancel();
        _testCts?.Dispose();
        _testCts = null;
    }

    private void Close(SettingsDialogResult? result)
    {
        CancelPendingTest();
        CloseRequested?.Invoke(this, result);
    }
}
