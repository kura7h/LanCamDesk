using LanCamDesk.Desktop.Models;
using LanCamDesk.Desktop.Services;
using LanCamDesk.Desktop.Services.Worker;
using LanCamDesk.Desktop.ViewModels;
using LibVLCSharp.Shared;

namespace LanCamDesk.Desktop.Tests;

public class MainWindowViewModelTests
{
    private static CameraSettings SampleSettings() => new()
    {
        DisplayName = "Garden Cam",
        Host = "192.0.2.25",
        RtspPort = 554,
        CloudPassword = "CloudPassword123",
        RtspUsername = "camuser",
        RtspPassword = "RtspPassword456",
        DefaultStream = StreamProfile.High,
        PtzStep = 15,
    };

    [Fact]
    public void StartsDisconnectedWhenNoSettingsSaved()
    {
        var vm = new MainWindowViewModel(new FakeSettingsStore(null), new FakeCameraControl(), new FakeStreamPlayer());

        Assert.False(vm.HasSettings);
        Assert.Equal(ConnectionState.Disconnected, vm.ConnectionState);
        Assert.Equal(StreamState.Stopped, vm.StreamState);
        Assert.False(vm.CanUsePtz);
        Assert.False(vm.MoveCommand.CanExecute("Up"));
        Assert.False(vm.PlayCommand.CanExecute(null));
    }

    [Fact]
    public async Task PlayConnectsControlAndStartsEncodedRtspStream()
    {
        var settings = SampleSettings() with { RtspPassword = "p@ss:word/1" };
        var control = new FakeCameraControl();
        var player = new FakeStreamPlayer();
        var vm = new MainWindowViewModel(new FakeSettingsStore(settings), control, player);

        await vm.PlayCommand.ExecuteAsync(null);

        Assert.Equal(ConnectionState.Connected, vm.ConnectionState);
        Assert.True(vm.CanUsePtz);
        Assert.Equal("C520WS · HW 2.0 · FW 1.3.2", vm.DeviceDetails);
        Assert.Equal("rtsp://camuser:p%40ss%3Aword%2F1@192.0.2.25:554/stream1", player.LastUri);
        Assert.True(vm.IsVideoVisible);
    }

    [Fact]
    public async Task PtzPreventsOverlappingMovesAndRespectsSettings()
    {
        var settings = SampleSettings();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var control = new FakeCameraControl { MoveGate = gate.Task };
        var vm = new MainWindowViewModel(new FakeSettingsStore(settings), control, new FakeStreamPlayer());
        await vm.PlayCommand.ExecuteAsync(null);

        var firstMove = vm.MoveCommand.ExecuteAsync("Right");
        Assert.True(vm.IsPtzBusy);
        Assert.False(vm.CanUsePtz);
        Assert.False(vm.MoveCommand.CanExecute("Left"));

        gate.SetResult();
        await firstMove;

        Assert.False(vm.IsPtzBusy);
        Assert.True(vm.CanUsePtz);
        var move = Assert.Single(control.Moves);
        Assert.Equal((PtzDirection.Right, 15), move);
    }

    [Fact]
    public async Task PrivacyModeErrorShowsFriendlyMessageAndKeepsSessionConnected()
    {
        var control = new FakeCameraControl
        {
            MoveError = new WorkerException(WorkerErrorCodes.PrivacyMode, "Privacy Mode is ON, so the camera cannot move.", -64302),
        };
        var vm = new MainWindowViewModel(new FakeSettingsStore(SampleSettings()), control, new FakeStreamPlayer());
        await vm.PlayCommand.ExecuteAsync(null);

        await vm.MoveCommand.ExecuteAsync("Up");

        Assert.Equal(ConnectionState.Connected, vm.ConnectionState);
        Assert.Contains("Privacy Mode", vm.LastError);

        // Once Privacy Mode is turned off, a successful move clears the Privacy Mode banner.
        control.MoveError = null;
        await vm.MoveCommand.ExecuteAsync("Up");
        Assert.Null(vm.LastError);
    }

    [Fact]
    public async Task SaveAndConnectPersistsSettingsAndConnects()
    {
        var store = new FakeSettingsStore(null);
        var control = new FakeCameraControl();
        var player = new FakeStreamPlayer();
        var vm = new MainWindowViewModel(store, control, player)
        {
            ShowSettingsDialog = dialogVm =>
            {
                dialogVm.DisplayName = "Patio";
                dialogVm.Host = "192.0.2.99";
                dialogVm.CloudPassword = "cloud-secret";
                dialogVm.RtspUsername = "cam";
                dialogVm.RtspPassword = "rtsp-secret";
                dialogVm.DefaultStreamIndex = 1; // SD
                dialogVm.SaveAndConnectCommand.Execute(null);
                return Task.FromResult<SettingsDialogResult?>(SettingsDialogResult.SaveAndConnect);
            },
        };

        await vm.OpenSettingsCommand.ExecuteAsync(null);

        Assert.NotNull(store.Saved);
        Assert.Equal("Patio", store.Saved!.DisplayName);
        Assert.Equal(StreamProfile.Standard, store.Saved.DefaultStream);
        Assert.Equal(ConnectionState.Connected, vm.ConnectionState);
        Assert.Equal("rtsp://cam:rtsp-secret@192.0.2.99:554/stream2", player.LastUri);
    }

    [Fact]
    public async Task ShutdownStopsPlayerAndDisposesResources()
    {
        var control = new FakeCameraControl();
        var player = new FakeStreamPlayer();
        var vm = new MainWindowViewModel(new FakeSettingsStore(SampleSettings()), control, player);

        await vm.ShutdownAsync();

        Assert.True(player.Stopped);
        Assert.True(player.Disposed);
        Assert.True(control.Disposed);
    }

    private sealed class FakeSettingsStore(CameraSettings? initial) : ISettingsStore
    {
        public CameraSettings? Saved { get; private set; }
        public SettingsLoadResult Load() => new(initial);
        public void Save(CameraSettings settings) => Saved = settings;
    }

    private sealed class FakeCameraControl : ICameraControl
    {
        public event EventHandler? WorkerStopped { add { } remove { } }
        public Task? MoveGate { get; set; }
        public WorkerException? MoveError { get; set; }
        public List<(PtzDirection Dir, int Step)> Moves { get; } = [];
        public bool Disposed { get; private set; }

        public Task<DeviceInfo> ConnectAsync(CameraSettings settings, CancellationToken cancellationToken = default) =>
            Task.FromResult(new DeviceInfo("C520WS", settings.DisplayName, "1.3.2", "2.0", "SMART.IPCAMERA"));

        public Task<DeviceInfo> TestConnectionAsync(CameraSettings settings, CancellationToken cancellationToken = default) =>
            ConnectAsync(settings, cancellationToken);

        public async Task MoveAsync(PtzDirection direction, int step, CancellationToken cancellationToken = default)
        {
            if (MoveGate is not null) await MoveGate;
            if (MoveError is not null) throw MoveError;
            Moves.Add((direction, step));
        }

        public Task DisconnectAsync() => Task.CompletedTask;

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeStreamPlayer : IStreamPlayer
    {
        public MediaPlayer? MediaPlayer => null;
        public bool IsAvailable => true;
        public string? InitializationError => null;
        public bool Mute { get; set; }
        public string? LastUri { get; private set; }
        public bool Stopped { get; private set; }
        public bool Disposed { get; private set; }

        public event EventHandler<StreamStateChangedEventArgs>? StateChanged { add { } remove { } }

        public Task PlayAsync(string rtspUri, bool mute, CancellationToken cancellationToken = default)
        {
            LastUri = rtspUri;
            Mute = mute;
            return Task.CompletedTask;
        }

        public Task StopAsync()
        {
            Stopped = true;
            return Task.CompletedTask;
        }

        public void Dispose() => Disposed = true;
    }
}
