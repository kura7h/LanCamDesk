using LanCamDesk.Desktop.Models;
using LanCamDesk.Desktop.Services;

namespace LanCamDesk.Desktop.Tests;

public class RtspUriBuilderTests
{
    [Fact]
    public void BuildsStream1And2Uris()
    {
        Assert.Equal("rtsp://user:pass@192.0.2.10:554/stream1",
            RtspUriBuilder.Build("192.0.2.10", 554, "user", "pass", StreamProfile.High));
        Assert.Equal("rtsp://user:pass@192.0.2.10:8554/stream2",
            RtspUriBuilder.Build("192.0.2.10", 8554, "user", "pass", StreamProfile.Standard));
    }

    [Fact]
    public void EncodesSpecialCharactersInCredentials()
    {
        var uri = RtspUriBuilder.Build("192.0.2.10", 554, "cam user@home", "p@ss:w/rd#?%&+ é", StreamProfile.High);

        Assert.Equal("rtsp://cam%20user%40home:p%40ss%3Aw%2Frd%23%3F%25%26%2B%20%C3%A9@192.0.2.10:554/stream1", uri);
        // Exactly one '@' separates userinfo from host, and the host/port/path survive parsing.
        Assert.Single(uri, c => c == '@');
        var parsed = new Uri(uri);
        Assert.Equal("192.0.2.10", parsed.Host);
        Assert.Equal(554, parsed.Port);
        Assert.Equal("/stream1", parsed.AbsolutePath);
        var userInfo = parsed.UserInfo.Split(':', 2);
        Assert.Equal("cam user@home", Uri.UnescapeDataString(userInfo[0]));
        Assert.Equal("p@ss:w/rd#?%&+ é", Uri.UnescapeDataString(userInfo[1]));
    }

    [Fact]
    public void TrimsHostAndBracketsIpv6()
    {
        Assert.Equal("rtsp://u:p@cam.tailnet.ts.net:554/stream1",
            RtspUriBuilder.Build("  cam.tailnet.ts.net ", 554, "u", "p", StreamProfile.High));
        Assert.Equal("rtsp://u:p@[fd7a:115c:a1e0::1]:554/stream2",
            RtspUriBuilder.Build("fd7a:115c:a1e0::1", 554, "u", "p", StreamProfile.Standard));
    }

    [Fact]
    public void OmitsUserInfoWhenNoUsername()
    {
        Assert.Equal("rtsp://192.0.2.10:554/stream1", RtspUriBuilder.Build("192.0.2.10", 554, "", "x", StreamProfile.High));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("rtsp://192.0.2.10")]
    [InlineData("192.0.2.10/stream1")]
    [InlineData("user@192.0.2.10")]
    [InlineData("bad host")]
    public void RejectsInvalidHosts(string host)
    {
        Assert.False(RtspUriBuilder.IsValidHost(host));
        Assert.Throws<ArgumentException>(() => RtspUriBuilder.Build(host, 554, "u", "p", StreamProfile.High));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(65536)]
    public void RejectsInvalidPorts(int port)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => RtspUriBuilder.Build("192.0.2.10", port, "u", "p", StreamProfile.High));
    }

    [Fact]
    public void RedactedUriContainsNoCredentials()
    {
        var redacted = RtspUriBuilder.BuildRedacted("192.0.2.10", 554, "admin2", "S3cret!", StreamProfile.High);
        Assert.Equal("rtsp://***:***@192.0.2.10:554/stream1", redacted);
        Assert.DoesNotContain("S3cret", redacted);
        Assert.DoesNotContain("admin2", redacted);
    }
}
