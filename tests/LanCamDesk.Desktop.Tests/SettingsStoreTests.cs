using LanCamDesk.Desktop.Models;
using LanCamDesk.Desktop.Services;

namespace LanCamDesk.Desktop.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "LanCamDeskTests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void DpapiRoundTrip()
    {
        const string secret = "Cl0ud-P@ss: é✓";
        var blob = SecretProtector.Protect(secret);
        Assert.NotNull(blob);
        Assert.DoesNotContain(secret, blob);
        Assert.True(SecretProtector.TryUnprotect(blob, out var back));
        Assert.Equal(secret, back);
    }

    [Fact]
    public void DpapiRejectsTamperedBlob()
    {
        var bytes = Convert.FromBase64String(SecretProtector.Protect("abc")!);
        bytes[^1] ^= 0xFF;
        Assert.False(SecretProtector.TryUnprotect(Convert.ToBase64String(bytes), out _));
        Assert.False(SecretProtector.TryUnprotect("not base64!!", out _));
        Assert.True(SecretProtector.TryUnprotect(null, out var empty));
        Assert.Equal(string.Empty, empty);
        Assert.Null(SecretProtector.Protect(""));
    }

    [Fact]
    public void SaveAndLoadRoundTripWithoutPlaintextPasswords()
    {
        var path = Path.Combine(_dir, "settings.json");
        var store = new SettingsStore(path);
        var settings = new CameraSettings
        {
            DisplayName = "Test Cam",
            Host = "192.0.2.50",
            RtspPort = 8554,
            CloudPassword = "CloudSecret#1",
            RtspUsername = "camuser",
            RtspPassword = "RtspSecret#2",
            DefaultStream = StreamProfile.Standard,
            PtzStep = 25,
        };

        store.Save(settings);

        var raw = File.ReadAllText(path);
        Assert.DoesNotContain("CloudSecret#1", raw);
        Assert.DoesNotContain("RtspSecret#2", raw);
        Assert.Contains("cloudPasswordProtected", raw);
        Assert.DoesNotContain("invertX", raw);
        Assert.DoesNotContain("invertY", raw);

        var loaded = store.Load();
        Assert.Null(loaded.Warning);
        Assert.Equal(settings, loaded.Settings);
    }

    [Fact]
    public void LegacySettingsJsonWithInvertFieldsLoadsCleanly()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{"version":1,"camera":{"displayName":"C520WS","host":"192.0.2.10","rtspPort":554,"ptzStep":15,"invertX":true,"invertY":true}}""");

        var loaded = new SettingsStore(path).Load();
        Assert.Null(loaded.Warning);
        Assert.NotNull(loaded.Settings);
        Assert.Equal("192.0.2.10", loaded.Settings!.Host);
        Assert.Equal(15, loaded.Settings.PtzStep);
    }

    [Fact]
    public void MissingFileMeansNotConfigured()
    {
        var result = new SettingsStore(Path.Combine(_dir, "none.json")).Load();
        Assert.Null(result.Settings);
        Assert.Null(result.Warning);
    }

    [Fact]
    public void CorruptFileProducesWarning()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{ not json");
        var result = new SettingsStore(path).Load();
        Assert.Null(result.Settings);
        Assert.NotNull(result.Warning);
    }

    [Fact]
    public void UndecryptablePasswordsProduceWarning()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, """{"version":1,"camera":{"host":"192.0.2.1","cloudPasswordProtected":"AAAA","rtspUsername":"u"}}""");
        var result = new SettingsStore(path).Load();
        Assert.NotNull(result.Settings);
        Assert.Equal(string.Empty, result.Settings!.CloudPassword);
        Assert.NotNull(result.Warning);
    }

    [Fact]
    public void DefaultPathIsInUserProfileNotRepository()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        Assert.StartsWith(appData, SettingsStore.DefaultPath, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(Path.Combine("LanCamDesk", "settings.json"), SettingsStore.DefaultPath);
    }

    [Fact]
    public void ToStringNeverContainsSecrets()
    {
        var s = new CameraSettings { Host = "192.0.2.1", CloudPassword = "AAA-secret", RtspPassword = "BBB-secret" };
        Assert.DoesNotContain("secret", s.ToString());
    }
}
