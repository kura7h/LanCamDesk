using LanCamDesk.Desktop.Services;

namespace LanCamDesk.Desktop.Tests;

public class LogRedactorTests
{
    [Fact]
    public void RedactsRtspUserInfo()
    {
        var redactor = new LogRedactor();
        var text = redactor.Redact("Opening rtsp://cam%40user:p%40ss@192.0.2.10:554/stream1 now");
        Assert.Equal("Opening rtsp://***@192.0.2.10:554/stream1 now", text);
    }

    [Fact]
    public void RedactsPasswordFieldsInJsonAndKeyValueText()
    {
        var redactor = new LogRedactor();
        var json = redactor.Redact("{\"host\":\"192.0.2.10\",\"cloudPassword\":\"hunter2\\\"x\",\"controlPort\":443}");
        Assert.DoesNotContain("hunter2", json);
        Assert.Contains("\"cloudPassword\":\"***\"", json);
        Assert.Contains("\"controlPort\":443", json);

        Assert.Equal("password=*** user=bob", redactor.Redact("password=topsecret user=bob"));
    }

    [Fact]
    public void RedactsRegisteredSecretsRawAndEncoded()
    {
        var redactor = new LogRedactor();
        redactor.RegisterSecret("p@ss word");
        var text = redactor.Redact("error for p@ss word and p%40ss%20word");
        Assert.Equal("error for *** and ***", text);
    }

    [Fact]
    public void IgnoresTooShortSecretsAndLeavesNormalTextAlone()
    {
        var redactor = new LogRedactor();
        redactor.RegisterSecret("ab");
        Assert.Equal("about the camera", redactor.Redact("about the camera"));
        Assert.Equal(string.Empty, redactor.Redact(null));
    }

    [Fact]
    public void AppLogRedactsBeforeWriting()
    {
        AppLog.Redactor.RegisterSecret("UniqueSecretValue123");
        AppLog.Info("test line UniqueSecretValue123 rtsp://u:p@192.0.2.1:554/stream1");
        var content = File.ReadAllText(AppLog.LogFilePath);
        Assert.DoesNotContain("UniqueSecretValue123", content);
        Assert.DoesNotContain("u:p@", content);
    }
}
