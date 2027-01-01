using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LanCamDesk.Desktop.Models;
using LanCamDesk.Desktop.Services;
using LanCamDesk.Desktop.Services.Worker;
using LibVLCSharp.Shared;

namespace LanCamDesk.Desktop.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    public const string DownloadsComingSoonMessage = "Video downloads — coming in Phase 2";

    private static readonly IBrush ConnectedBrush = new SolidColorBrush(Color.Parse("#3FB950"));
    private static readonly IBrush ConnectingBrush = new SolidColorBrush(Color.Parse("#D29922"));
    private static readonly IBrush DisconnectedBrush = new SolidColorBrush(Color.Parse("#6E7681"));
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#F85149"));

    private readonly ISettingsStore _settingsStore;
    private readonly ICameraControl _cameraControl;
    private readonly IStreamPlayer _streamPlayer;
    private CameraSettings? _settings;
    private CancellationTokenSource _lifetimeCts = new();
    private CancellationTokenSource? _infoCts;
    private int _connectGeneration;
    private bool _isShuttingDown;
    private bool _suppressProfileRestart;

    public MainWindowViewModel(ISettingsStore settingsStore, ICameraControl cameraControl, IStreamPlayer streamPlayer)
    {
        _settingsStore = settingsStore;
        _cameraControl = cameraControl;
        _streamPlayer = streamPlayer;

        _cameraControl.WorkerStopped += OnWorkerStopped;
        _streamPlayer.StateChanged += OnStreamStateChanged;
        _mediaPlayer = streamPlayer.MediaPlayer;

        var load = _settingsStore.Load();
        if (load.Settings is not null) ApplySettings(load.Settings);
        if (load.Warning is not null) LastError = load.Warning;
        if (streamPlayer.InitializationError is not null) LastError = streamPlayer.InitializationError;
    }

    /// <summary>Set by the view: shows the settings dialog and returns its result.</summary>
    public Func<SettingsWindowViewModel, Task<SettingsDialogResult?>>? ShowSettingsDialog { get; set; }

    // ------------------------------------------------------------ state

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConnected), nameof(CanUsePtz), nameof(ConnectionStatusText), nameof(ConnectionIndicatorBrush))]
    [NotifyCanExecuteChangedFor(nameof(MoveCommand))]
    private ConnectionState _connectionState = ConnectionState.Disconnected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StreamStatusText), nameof(StreamIndicatorBrush), nameof(IsStreamActive), nameof(PlaceholderTitle), nameof(PlaceholderMessage))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    private StreamState _streamState = StreamState.Stopped;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveCommand))]
    [NotifyPropertyChangedFor(nameof(CanUsePtz))]
    private bool _isPtzBusy;

    [ObservableProperty] private string _cameraTitle = "No camera configured";
    [ObservableProperty] private string _deviceDetails = "Open Settings to add a camera.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _lastError;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInfoMessage))]
    private string? _infoMessage;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MuteGlyph), nameof(MuteToolTip))]
    private bool _isMuted = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHdSelected), nameof(IsSdSelected))]
    private StreamProfile _selectedProfile = StreamProfile.High;

    [ObservableProperty] private bool _isVideoVisible;

    [ObservableProperty] private MediaPlayer? _mediaPlayer;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlaceholderTitle), nameof(PlaceholderMessage), nameof(IsConfigured))]
    [NotifyCanExecuteChangedFor(nameof(PlayCommand), nameof(ReconnectCommand))]
    private bool _hasSettings;

    public bool IsConfigured => HasSettings;
    public bool IsConnected => ConnectionState == ConnectionState.Connected;
    public bool CanUsePtz => IsConnected && !IsPtzBusy;
    public bool HasError => !string.IsNullOrEmpty(LastError);
    public bool HasInfoMessage => !string.IsNullOrEmpty(InfoMessage);
    public bool IsStreamActive => StreamState is StreamState.Opening or StreamState.Playing;

    public bool IsHdSelected
    {
        get => SelectedProfile == StreamProfile.High;
        set { if (value) SelectedProfile = StreamProfile.High; }
    }

    public bool IsSdSelected
    {
        get => SelectedProfile == StreamProfile.Standard;
        set { if (value) SelectedProfile = StreamProfile.Standard; }
    }

    public string MuteGlyph => IsMuted ? "\uE74F" : "\uE767";
    public string MuteToolTip => IsMuted ? "Unmute audio" : "Mute audio";

    public string ConnectionStatusText => ConnectionState switch
    {
        ConnectionState.Connected => "Connected",
        ConnectionState.Connecting => "Connecting…",
        ConnectionState.Error => "Error",
        _ => "Disconnected",
    };

    public IBrush ConnectionIndicatorBrush => ConnectionState switch
    {
        ConnectionState.Connected => ConnectedBrush,
        ConnectionState.Connecting => ConnectingBrush,
        ConnectionState.Error => ErrorBrush,
        _ => DisconnectedBrush,
    };

    public string StreamStatusText => StreamState switch
    {
        StreamState.Opening => $"Connecting to {SelectedProfile.ShortLabel()} stream…",
        StreamState.Playing => $"Live · {SelectedProfile.ShortLabel()} ({SelectedProfile.PathSegment()})",
        StreamState.Error => "Stream error",
        _ => "Stream stopped",
    };

    public IBrush StreamIndicatorBrush => StreamState switch
    {
        StreamState.Playing => ConnectedBrush,
        StreamState.Opening => ConnectingBrush,
        StreamState.Error => ErrorBrush,
        _ => DisconnectedBrush,
    };

    public string PlaceholderTitle => !HasSettings
        ? "No camera configured"
        : StreamState == StreamState.Error ? "Live stream unavailable" : "Live stream stopped";

    public string PlaceholderMessage => !HasSettings
        ? "Open Settings (gear icon) to add your Tapo camera's IP address and credentials."
        : StreamState == StreamState.Error
            ? "Check the camera and press Reconnect, or review the stream credentials in Settings."
            : "Press Play to connect to the camera and start the live stream.";

    // ------------------------------------------------------------ commands

    private bool CanPlay() => HasSettings;

    [RelayCommand(CanExecute = nameof(CanPlay))]
    private async Task PlayAsync()
    {
        if (_settings is null) return;
        var tasks = new List<Task> { StartStreamAsync() };
        if (ConnectionState is ConnectionState.Disconnected or ConnectionState.Error) tasks.Add(ConnectControlAsync());
        await Task.WhenAll(tasks);
    }

    private bool CanStop() => StreamState != StreamState.Stopped;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private async Task StopAsync() => await StopStreamAsync();

    [RelayCommand(CanExecute = nameof(CanPlay))]
    private async Task ReconnectAsync()
    {
        if (_settings is null) return;
        LastError = null;
        await StopStreamAsync();
        await _cameraControl.DisconnectAsync();
        ConnectionState = ConnectionState.Disconnected;
        await Task.WhenAll(StartStreamAsync(), ConnectControlAsync());
    }

    [RelayCommand(CanExecute = nameof(CanUsePtz))]
    private async Task MoveAsync(string? direction)
    {
        if (_settings is null || IsPtzBusy || !Enum.TryParse<PtzDirection>(direction, ignoreCase: true, out var dir)) return;

        IsPtzBusy = true;
        try
        {
            await _cameraControl.MoveAsync(dir, _settings.PtzStep, _lifetimeCts.Token);
            if (LastError is not null && LastError.StartsWith("Privacy Mode", StringComparison.Ordinal)) LastError = null;
        }
        catch (WorkerException ex)
        {
            LastError = ex.Message;
            if (WorkerErrorCodes.RequiresReconnect(ex.Code)) ConnectionState = ConnectionState.Error;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            AppLog.Error("Move failed unexpectedly.", ex);
            LastError = "Camera movement failed: " + AppLog.Redactor.Redact(ex.Message);
        }
        finally
        {
            IsPtzBusy = false;
        }
    }

    [RelayCommand]
    private void ToggleMute() => IsMuted = !IsMuted;

    [RelayCommand]
    private void ShowDownloadsInfo() => ShowInfo(DownloadsComingSoonMessage);

    [RelayCommand]
    private void DismissError() => LastError = null;

    [RelayCommand]
    private async Task OpenSettingsAsync()
    {
        if (ShowSettingsDialog is null) return;
        var isActive = ConnectionState != ConnectionState.Disconnected || StreamState != StreamState.Stopped;
        var dialogVm = new SettingsWindowViewModel(_cameraControl, _settings, isActive);
        var result = await ShowSettingsDialog(dialogVm);

        switch (result)
        {
            case SettingsDialogResult.SaveAndConnect when dialogVm.Result is not null:
                try
                {
                    _settingsStore.Save(dialogVm.Result);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
                {
                    AppLog.Error("Saving settings failed.", ex);
                    LastError = "Settings could not be saved: " + ex.Message;
                }

                ApplySettings(dialogVm.Result);
                await ReconnectAsync();
                break;

            case SettingsDialogResult.Disconnect:
                await DisconnectAllAsync();
                ShowInfo("Disconnected from the camera.");
                break;
        }
    }

    // ------------------------------------------------------------ behavior

    partial void OnIsMutedChanged(bool value) => _streamPlayer.Mute = value;

    partial void OnSelectedProfileChanged(StreamProfile value)
    {
        OnPropertyChanged(nameof(StreamStatusText));
        if (IsStreamActive && !_suppressProfileRestart) _ = StartStreamAsync();
    }

    private void ApplySettings(CameraSettings settings)
    {
        _settings = settings;
        AppLog.Redactor.RegisterSecret(settings.CloudPassword);
        AppLog.Redactor.RegisterSecret(settings.RtspPassword);
        HasSettings = true;
        CameraTitle = settings.DisplayName;
        DeviceDetails = settings.Host;
        _suppressProfileRestart = true; // the caller decides whether to (re)start the stream
        try { SelectedProfile = settings.DefaultStream; }
        finally { _suppressProfileRestart = false; }
    }

    private async Task ConnectControlAsync()
    {
        if (_settings is null || _isShuttingDown) return;
        var generation = Interlocked.Increment(ref _connectGeneration);
        ConnectionState = ConnectionState.Connecting;
        try
        {
            var info = await _cameraControl.ConnectAsync(_settings, _lifetimeCts.Token);
            if (generation != _connectGeneration) return;
            ConnectionState = ConnectionState.Connected;
            DeviceDetails = info.Summary;
            AppLog.Info($"Connected to camera: {info.Summary}.");
        }
        catch (OperationCanceledException)
        {
        }
        catch (WorkerException ex)
        {
            if (generation != _connectGeneration) return;
            ConnectionState = ConnectionState.Error;
            LastError = ex.Message;
            AppLog.Warn($"Camera connection failed ({ex.Code}).");
        }
        catch (Exception ex)
        {
            if (generation != _connectGeneration) return;
            AppLog.Error("Camera connection failed unexpectedly.", ex);
            ConnectionState = ConnectionState.Error;
            LastError = "Connection failed: " + AppLog.Redactor.Redact(ex.Message);
        }
    }

    private async Task StartStreamAsync()
    {
        if (_settings is null || _isShuttingDown) return;
        if (!_streamPlayer.IsAvailable)
        {
            LastError = _streamPlayer.InitializationError ?? "The video engine is not available.";
            return;
        }

        string uri;
        try
        {
            uri = RtspUriBuilder.Build(_settings, SelectedProfile);
        }
        catch (ArgumentException ex)
        {
            LastError = ex.Message;
            return;
        }

        StreamState = StreamState.Opening;
        IsVideoVisible = true; // the VideoView must be visible to provide its native surface
        try
        {
            await _streamPlayer.PlayAsync(uri, IsMuted, _lifetimeCts.Token);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            AppLog.Error("Starting the stream failed.", ex);
            StreamState = StreamState.Error;
            IsVideoVisible = false;
            LastError = "The live stream could not be started: " + AppLog.Redactor.Redact(ex.Message);
        }
    }

    private async Task StopStreamAsync()
    {
        try
        {
            await _streamPlayer.StopAsync();
        }
        catch (Exception ex)
        {
            AppLog.Warn("Stopping the stream failed.", ex);
        }
        StreamState = StreamState.Stopped;
        IsVideoVisible = false;
    }

    private async Task DisconnectAllAsync()
    {
        Interlocked.Increment(ref _connectGeneration);
        await StopStreamAsync();
        await _cameraControl.DisconnectAsync();
        ConnectionState = ConnectionState.Disconnected;
        if (_settings is not null) DeviceDetails = _settings.Host;
        LastError = null;
    }

    private void OnStreamStateChanged(object? sender, StreamStateChangedEventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_isShuttingDown) return;
            switch (e.State)
            {
                case StreamState.Playing:
                    StreamState = StreamState.Playing;
                    IsVideoVisible = true;
                    break;
                case StreamState.Opening:
                    if (StreamState != StreamState.Playing) StreamState = StreamState.Opening;
                    break;
                case StreamState.Error:
                    StreamState = StreamState.Error;
                    IsVideoVisible = false;
                    LastError = e.ErrorMessage;
                    break;
                case StreamState.Stopped:
                    // Explicit stops are handled by StopStreamAsync.
                    break;
            }
        });
    }

    private void OnWorkerStopped(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_isShuttingDown) return;
            ConnectionState = ConnectionState.Error;
            LastError = "The camera worker process stopped unexpectedly. Press Reconnect to restart it.";
        });
    }

    private async void ShowInfo(string message)
    {
        _infoCts?.Cancel();
        var cts = _infoCts = new CancellationTokenSource();
        InfoMessage = message;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(3.5), cts.Token);
            InfoMessage = null;
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Stops playback, releases LibVLC and terminates the worker.</summary>
    public async Task ShutdownAsync()
    {
        if (_isShuttingDown) return;
        _isShuttingDown = true;
        AppLog.Info("Shutting down.");
        _lifetimeCts.Cancel();
        _infoCts?.Cancel();
        _cameraControl.WorkerStopped -= OnWorkerStopped;
        _streamPlayer.StateChanged -= OnStreamStateChanged;

        var stopped = false;
        try
        {
            await _streamPlayer.StopAsync().WaitAsync(TimeSpan.FromSeconds(4));
            stopped = true;
        }
        catch (TimeoutException)
        {
            AppLog.Warn("Stopping the stream timed out during shutdown.");
        }
        catch (Exception ex)
        {
            AppLog.Warn("Stopping the stream failed during shutdown.", ex);
        }

        // Detach the player from the VideoView before disposing it.
        IsVideoVisible = false;
        MediaPlayer = null;
        if (stopped) _streamPlayer.Dispose();

        try
        {
            await _cameraControl.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(8));
        }
        catch (Exception ex)
        {
            AppLog.Warn("Worker shutdown did not complete cleanly.", ex);
        }

        _infoCts?.Dispose();
        _lifetimeCts.Dispose();
    }
}
