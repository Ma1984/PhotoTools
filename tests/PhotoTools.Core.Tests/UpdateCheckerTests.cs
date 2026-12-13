using System.Net;
using PhotoTools.Core.Updates;

namespace PhotoTools.Core.Tests;

/// <summary>Update check against GitHub's latest release (with a fake HTTP handler).</summary>
public sealed class UpdateCheckerTests
{
    private const string Release = """
        {"tag_name":"v0.3.0","html_url":"https://github.com/Ma1984/phototools/releases/tag/v0.3.0","draft":false,"prerelease":false,
         "assets":[{"name":"PhotoTools-0.3.0-linux-x64.tar.gz","browser_download_url":"https://example.test/linux.tar.gz"},
                   {"name":"PhotoTools-0.3.0-win-x64.zip","browser_download_url":"https://example.test/win.zip"}]}
        """;

    [Theory]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.2.3", "1.2.3")]
    [InlineData("V0.3", "0.3.0")]
    [InlineData("release-1", null)]
    [InlineData("1", null)]
    [InlineData("", null)]
    public void Tags_are_parsed(string tag, string? expected)
    {
        Assert.Equal(expected, UpdateChecker.ParseTag(tag)?.ToString(3));
    }

    [Fact]
    public void The_platform_package_is_picked_and_drafts_are_ignored()
    {
        var info = UpdateChecker.Parse(Release, "win-x64")!;
        Assert.Equal(new Version(0, 3, 0), info.Version);
        Assert.Equal("https://example.test/win.zip", info.DownloadUrl);
        Assert.Equal("https://github.com/Ma1984/phototools/releases/tag/v0.3.0", info.PageUrl);
        Assert.Equal("https://example.test/linux.tar.gz", UpdateChecker.Parse(Release, "linux-x64")!.DownloadUrl);
        Assert.Null(UpdateChecker.Parse(Release, "osx")!.DownloadUrl);
        Assert.Null(UpdateChecker.Parse(Release.Replace("\"draft\":false", "\"draft\":true", StringComparison.Ordinal), "win-x64"));
        Assert.Null(UpdateChecker.Parse(Release.Replace("\"prerelease\":false", "\"prerelease\":true", StringComparison.Ordinal), "win-x64"));
    }

    [Fact]
    public async Task Only_a_newer_release_is_offered()
    {
        var ct = TestContext.Current.CancellationToken;
        using var handler = new FakeHandler(HttpStatusCode.OK, Release);
        using var client = UpdateChecker.CreateClient(handler);
        var checker = new UpdateChecker(client, "https://api.example.test/latest");

        Assert.Equal("0.3.0", (await checker.CheckAsync(new Version(0, 2, 0), "win-x64", ct))!.Tag.TrimStart('v'));
        Assert.Null(await checker.CheckAsync(new Version(0, 3, 0), "win-x64", ct));
        Assert.Null(await checker.CheckAsync(new Version(1, 0), "win-x64", ct));
        Assert.Equal("https://api.example.test/latest", handler.LastUri?.ToString());
        Assert.StartsWith("PhotoTools/", handler.LastUserAgent, StringComparison.Ordinal);
    }

    [Fact]
    public async Task No_release_yet_is_not_an_error_but_a_server_error_is()
    {
        var ct = TestContext.Current.CancellationToken;
        using var notFound = new FakeHandler(HttpStatusCode.NotFound, "{}");
        using var client = UpdateChecker.CreateClient(notFound);
        Assert.Null(await new UpdateChecker(client, "https://api.example.test/latest").CheckAsync(new Version(0, 1, 0), cancellationToken: ct));

        using var broken = new FakeHandler(HttpStatusCode.InternalServerError, "oops");
        using var client2 = UpdateChecker.CreateClient(broken);
        await Assert.ThrowsAsync<HttpRequestException>(() => new UpdateChecker(client2, "https://api.example.test/latest").CheckAsync(new Version(0, 1, 0), cancellationToken: ct));
    }

    [Fact]
    public void A_check_is_due_once_a_day()
    {
        var now = new DateTime(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(UpdateChecker.IsDue(null, now));
        Assert.False(UpdateChecker.IsDue(now.AddHours(-23), now));
        Assert.True(UpdateChecker.IsDue(now.AddHours(-24), now));
        Assert.True(UpdateChecker.IsDue(now.AddDays(3), now));
    }

    private sealed class FakeHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public Uri? LastUri { get; private set; }

        public string LastUserAgent { get; private set; } = string.Empty;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            LastUserAgent = request.Headers.UserAgent.ToString();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
