using System.Diagnostics;
using System.Text.Json;
using LanCamDesk.Desktop.Models;
using LanCamDesk.Desktop.Services;
using LanCamDesk.Desktop.Services.Worker;
using LanCamDesk.Desktop.ViewModels;

namespace LanCamDesk.Desktop.Tests;

public class WorkerClientTests
{
    private static WorkerClient NewClient() => new(new WorkerLaunchInfo("python", Environment.CurrentDirectory));

    [Fact]
    public async Task ParsesSuccessAndErrorResponses()
    {
        await using var client = NewClient();
        // Exercise the line parser directly (no process required).
        client.HandleLine("""{"event":"ready","data":{"protocol":1,"pytapoVersion":"3.4.18"}}""");
        client.HandleLine("not json");
        client.HandleLine("""{"id":999,"ok":true,"result":{}}"""); // unknown id is ignored
    }

    [Fact]
    public void ParsesDeviceInfo()
    {
        using var doc = JsonDocument.Parse("""{"model":"C520WS","name":"Garden","firmware":"1.3.2","hardware":"2.0","deviceType":"SMART.IPCAMERA"}""");
        var info = CameraControlService.ParseDeviceInfo(doc.RootElement);
        Assert.Equal("C520WS", info.Model);
        Assert.Equal("C520WS · HW 2.0 · FW 1.3.2", info.Summary);
    }

    [Fact]
    public void RequiresReconnectClassification()
    {
        Assert.True(WorkerErrorCodes.RequiresReconnect(WorkerErrorCodes.WorkerExited));
        Assert.True(WorkerErrorCodes.RequiresReconnect(WorkerErrorCodes.Timeout));
        Assert.False(WorkerErrorCodes.RequiresReconnect(WorkerErrorCodes.PrivacyMode));
    }

    [Fact]
    public void LocatorFindsRepositoryWorker()
    {
        var launch = WorkerLocator.Resolve();
        Assert.True(WorkerLocator.IsWorkerDirectory(launch.WorkerDirectory));
    }

    /// <summary>
    /// Integration test against the real Python worker (no camera required).
    /// Verifies startup, RPC round-trip, error mapping and that no process is leaked.
    /// Skipped silently when Python is not available on this machine.
    /// </summary>
    [Fact]
    public async Task RealWorkerLifecycleLeavesNoProcess()
    {
        WorkerLaunchInfo launch;
        try { launch = WorkerLocator.Resolve(); }
        catch (WorkerException) { return; }

        var client = new WorkerClient(launch);
        int pid;
        try
        {
            await client.StartAsync(TimeSpan.FromSeconds(20));
        }
        catch (WorkerException ex) when (ex.Code == WorkerErrorCodes.PythonMissing)
        {
            await client.DisposeAsync();
            return;
        }

        pid = client.ProcessId!.Value;
        var pong = await client.InvokeAsync("ping", null, TimeSpan.FromSeconds(5));
        Assert.True(pong.GetProperty("pong").GetBoolean());

        var error = await Assert.ThrowsAsync<WorkerException>(() => client.InvokeAsync("move",
            new System.Text.Json.Nodes.JsonObject { ["direction"] = "up", ["step"] = 10 }, TimeSpan.FromSeconds(5)));
        Assert.Equal(WorkerErrorCodes.NotConnected, error.Code);

        var invalid = await Assert.ThrowsAsync<WorkerException>(() => client.InvokeAsync("connect",
            new System.Text.Json.Nodes.JsonObject { ["host"] = "", ["cloudPassword"] = "x" }, TimeSpan.FromSeconds(5)));
        Assert.Equal(WorkerErrorCodes.InvalidParams, invalid.Code);

        await client.DisposeAsync();
        Assert.False(client.IsRunning);
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(pid));
    }

    [Fact]
    public async Task CameraControlServiceDisposeStopsWorker()
    {
        WorkerLaunchInfo launch;
        try { launch = WorkerLocator.Resolve(); }
        catch (WorkerException) { return; }

        var service = new CameraControlService(() => launch);
        var settings = new CameraSettings { Host = "bad host", CloudPassword = "x" };
        try
        {
            await service.TestConnectionAsync(settings);
        }
        catch (WorkerException ex) when (ex.Code is WorkerErrorCodes.PythonMissing or WorkerErrorCodes.DependencyMissing)
        {
            await service.DisposeAsync();
            return;
        }
        catch (WorkerException ex)
        {
            Assert.Equal(WorkerErrorCodes.InvalidParams, ex.Code);
        }

        var pid = service.WorkerProcessId;
        Assert.NotNull(pid);
        await service.DisposeAsync();
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(pid!.Value));
    }
}

public class SettingsWindowViewModelTests
{
    [Fact]
    public void ValidatesRequiredFields()
    {
        var vm = new SettingsWindowViewModel(null, null, false);
        Assert.Equal("Enter the camera host or IP address.", vm.BuildSettings(true).Error);

        vm.Host = "rtsp://192.0.2.1";
        Assert.NotNull(vm.BuildSettings(true).Error);

        vm.Host = "192.0.2.1";
        Assert.Contains("Cloud password", vm.BuildSettings(true).Error);

        vm.CloudPassword = "pw";
        Assert.Null(vm.BuildSettings(false).Error); // test connection needs no RTSP account
        Assert.Contains("Camera Account username", vm.BuildSettings(true).Error);

        vm.RtspUsername = "user";
        vm.RtspPassword = "pass";
        vm.PtzStep = 500;
        Assert.Contains("PTZ step", vm.BuildSettings(true).Error);

        vm.PtzStep = 20;
        vm.DefaultStreamIndex = 1;
        var (settings, error) = vm.BuildSettings(true);
        Assert.Null(error);
        Assert.Equal(20, settings!.PtzStep);
        Assert.Equal(StreamProfile.Standard, settings.DefaultStream);
    }

    [Fact]
    public void SaveRaisesCloseWithResult()
    {
        var vm = new SettingsWindowViewModel(null, new CameraSettings
        {
            Host = "192.0.2.1", CloudPassword = "a", RtspUsername = "b", RtspPassword = "c",
        }, true);
        SettingsDialogResult? closed = null;
        vm.CloseRequested += (_, r) => closed = r;
        vm.SaveAndConnectCommand.Execute(null);
        Assert.Equal(SettingsDialogResult.SaveAndConnect, closed);
        Assert.Equal("192.0.2.1", vm.Result!.Host);
    }
}
