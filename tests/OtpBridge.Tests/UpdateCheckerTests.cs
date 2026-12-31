using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using OtpBridge.Updates;

namespace OtpBridge.Tests;

public sealed class UpdateCheckerTests
{
    private static readonly Uri LatestUri = new("https://api.github.com/repos/Learner1998zsm/OtpBridge/releases/latest");

    [Theory]
    [InlineData("0.1.1", 0, 1, 1, null)]
    [InlineData("v0.1.2", 0, 1, 2, null)]
    [InlineData("V1.2.3-beta.1", 1, 2, 3, "beta.1")]
    [InlineData("0.2", 0, 2, 0, null)]
    [InlineData("1.2.3+build.5", 1, 2, 3, null)]
    [InlineData("  v2.0.0-rc.1+sha.abc  ", 2, 0, 0, "rc.1")]
    public void SemanticVersion_TryParse_Valid(string text, int major, int minor, int patch, string? prerelease)
    {
        Assert.True(SemanticVersion.TryParse(text, out var version));
        Assert.Equal(major, version.Major);
        Assert.Equal(minor, version.Minor);
        Assert.Equal(patch, version.Patch);
        Assert.Equal(prerelease, version.Prerelease);
    }

    [Theory]
    [InlineData("")]
    [InlineData("v")]
    [InlineData("1")]
    [InlineData("1.2.3.4")]
    [InlineData("1.x.3")]
    [InlineData("1.2.3-")]
    [InlineData("abc")]
    [InlineData(null)]
    public void SemanticVersion_TryParse_Invalid(string? text)
    {
        Assert.False(SemanticVersion.TryParse(text, out _));
    }

    [Fact]
    public void SemanticVersion_ComparesNumerically()
    {
        Assert.True(SemanticVersion.Parse("0.1.10") > SemanticVersion.Parse("0.1.2"));
        Assert.True(SemanticVersion.Parse("v0.1.2") > SemanticVersion.Parse("0.1.1"));
        Assert.True(SemanticVersion.Parse("1.0.0") > SemanticVersion.Parse("0.9.9"));
        Assert.Equal(SemanticVersion.Parse("0.1.1"), SemanticVersion.Parse("v0.1.1"));
    }

    [Fact]
    public void SemanticVersion_PrereleaseIsLowerThanRelease()
    {
        Assert.True(SemanticVersion.Parse("0.1.2-beta.1") < SemanticVersion.Parse("0.1.2"));
        Assert.True(SemanticVersion.Parse("0.1.2-alpha") < SemanticVersion.Parse("0.1.2-beta"));
        Assert.True(SemanticVersion.Parse("0.1.2-beta.2") < SemanticVersion.Parse("0.1.2-beta.10"));
        Assert.Equal("1.2.3-beta.1", SemanticVersion.Parse("v1.2.3-beta.1").ToString());
    }

    [Fact]
    public void ParseLatestRelease_ReturnsUpdateAvailable_WithReleaseDetails()
    {
        var json = BuildReleaseJson("v0.1.2", new string('a', 64));

        var result = UpdateChecker.ParseLatestRelease(json, SemanticVersion.Parse("0.1.1"));

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.True(result.IsUpdateAvailable);
        Assert.Equal(SemanticVersion.Parse("0.1.2"), result.LatestVersion);
        Assert.NotNull(result.Release);
        Assert.Equal("v0.1.2", result.Release!.TagName);
        Assert.Equal("v0.1.2 — 测试版本", result.Release.Name);
        Assert.Contains("修复问题", result.Release.Body);
        Assert.Equal(new Uri("https://github.com/Learner1998zsm/OtpBridge/releases/tag/v0.1.2"), result.Release.HtmlUrl);
        Assert.Equal(new DateTimeOffset(2026, 12, 31, 6, 0, 0, TimeSpan.Zero), result.Release.PublishedAt);
        Assert.False(result.Release.IsPrerelease);
        Assert.Equal(2, result.Release.Assets.Count);

        var installer = result.Release.FindInstallerAsset();
        Assert.NotNull(installer);
        Assert.Equal("OtpBridge-Setup-0.1.2-win-x64.exe", installer!.Name);
        Assert.Equal(12345, installer.SizeBytes);
        Assert.Equal(new string('a', 64), installer.Sha256);

        var portable = result.Release.FindPortableAsset();
        Assert.NotNull(portable);
        Assert.Equal("OtpBridge-v0.1.2-win-x64.zip", portable!.Name);
        Assert.Null(portable.Sha256);
    }

    [Fact]
    public void ParseLatestRelease_ReturnsUpToDate_WhenCurrentIsSameOrNewer()
    {
        var same = UpdateChecker.ParseLatestRelease(BuildReleaseJson("v0.1.1"), SemanticVersion.Parse("0.1.1"));
        Assert.Equal(UpdateCheckStatus.UpToDate, same.Status);
        Assert.True(same.IsUpToDate);

        var newer = UpdateChecker.ParseLatestRelease(BuildReleaseJson("v0.1.2"), SemanticVersion.Parse("0.2.0"));
        Assert.Equal(UpdateCheckStatus.UpToDate, newer.Status);
    }

    [Fact]
    public void ParseLatestRelease_InvalidHtmlUrl_FallsBackToReleasesPage()
    {
        var json = BuildReleaseJson("v0.1.2").Replace(
            "https://github.com/Learner1998zsm/OtpBridge/releases/tag/v0.1.2",
            "javascript:alert(1)");

        var result = UpdateChecker.ParseLatestRelease(json, SemanticVersion.Parse("0.1.1"));

        Assert.Equal(UpdateChecker.DefaultReleasesPageUri, result.Release!.HtmlUrl);
    }

    [Fact]
    public void ParseLatestRelease_InvalidDigest_IsIgnored()
    {
        var json = BuildReleaseJson("v0.1.2", "not-a-sha");

        var result = UpdateChecker.ParseLatestRelease(json, SemanticVersion.Parse("0.1.1"));

        Assert.Null(result.Release!.FindInstallerAsset()!.Sha256);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"tag_name\":\"\"}")]
    [InlineData("{\"tag_name\":\"nightly\"}")]
    [InlineData("{\"tag_name\":\"v0.1.2\",\"draft\":true}")]
    public void ParseLatestRelease_MalformedRelease_ThrowsFormatException(string json)
    {
        Assert.Throws<FormatException>(() =>
            UpdateChecker.ParseLatestRelease(json, SemanticVersion.Parse("0.1.1")));
    }

    [Fact]
    public void FindInstallerAsset_ReturnsNull_WhenOnlyPortableAssetExists()
    {
        var release = new ReleaseInfo(
            "v0.1.2",
            "v0.1.2",
            string.Empty,
            UpdateChecker.DefaultReleasesPageUri,
            null,
            [new ReleaseAsset("OtpBridge-v0.1.2-win-x64.zip", new Uri("https://example.test/a.zip"), 10, null)],
            false);

        Assert.Null(release.FindInstallerAsset());
        Assert.NotNull(release.FindPortableAsset());
    }

    [Fact]
    public async Task CheckAsync_ReturnsUpdateAvailable_AndSendsGitHubHeaders()
    {
        using var handler = StubHttpMessageHandler.Json(BuildReleaseJson("v0.1.2"));
        using var client = new HttpClient(handler);
        var checker = new UpdateChecker(client, LatestUri);

        var result = await checker.CheckAsync(SemanticVersion.Parse("0.1.1"));

        Assert.True(result.IsUpdateAvailable);
        Assert.NotNull(handler.LastRequest);
        Assert.Equal(LatestUri, handler.LastRequest!.RequestUri);
        Assert.Contains("OtpBridge", handler.LastRequest.Headers.UserAgent.ToString());
        Assert.Contains("application/vnd.github+json", handler.LastRequest.Headers.Accept.ToString());
        Assert.True(handler.LastRequest.Headers.TryGetValues("X-GitHub-Api-Version", out var apiVersions));
        Assert.Contains("2022-11-28", apiVersions);
    }

    [Fact]
    public async Task CheckAsync_ReturnsUpToDate()
    {
        using var handler = StubHttpMessageHandler.Json(BuildReleaseJson("v0.1.1"));
        using var client = new HttpClient(handler);
        var checker = new UpdateChecker(client, LatestUri);

        var result = await checker.CheckAsync(SemanticVersion.Parse("0.1.1"));

        Assert.True(result.IsUpToDate);
    }

    [Fact]
    public async Task CheckAsync_NotFound_ReturnsFailedMessage()
    {
        using var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)));
        using var client = new HttpClient(handler);
        var checker = new UpdateChecker(client, LatestUri);

        var result = await checker.CheckAsync(SemanticVersion.Parse("0.1.1"));

        Assert.True(result.IsFailed);
        Assert.Contains("暂未找到", result.ErrorMessage);
    }

    [Fact]
    public async Task CheckAsync_Forbidden_ReturnsRateLimitMessage()
    {
        using var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)));
        using var client = new HttpClient(handler);
        var checker = new UpdateChecker(client, LatestUri);

        var result = await checker.CheckAsync(SemanticVersion.Parse("0.1.1"));

        Assert.True(result.IsFailed);
        Assert.Contains("频率受限", result.ErrorMessage);
    }

    [Fact]
    public async Task CheckAsync_InvalidJson_ReturnsFailedMessage()
    {
        using var handler = StubHttpMessageHandler.Json("<html>not json</html>");
        using var client = new HttpClient(handler);
        var checker = new UpdateChecker(client, LatestUri);

        var result = await checker.CheckAsync(SemanticVersion.Parse("0.1.1"));

        Assert.True(result.IsFailed);
        Assert.Contains("解析更新信息失败", result.ErrorMessage);
    }

    [Fact]
    public async Task CheckAsync_NetworkError_ReturnsFailedMessage()
    {
        using var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("connection refused")));
        using var client = new HttpClient(handler);
        var checker = new UpdateChecker(client, LatestUri);

        var result = await checker.CheckAsync(SemanticVersion.Parse("0.1.1"));

        Assert.True(result.IsFailed);
        Assert.Contains("网络请求失败", result.ErrorMessage);
        Assert.Contains("connection refused", result.ErrorMessage);
    }

    [Fact]
    public async Task CheckAsync_Timeout_ReturnsFailedMessage()
    {
        using var handler = new StubHttpMessageHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var client = new HttpClient(handler);
        var checker = new UpdateChecker(client, LatestUri) { RequestTimeout = TimeSpan.FromMilliseconds(50) };

        var result = await checker.CheckAsync(SemanticVersion.Parse("0.1.1"));

        Assert.True(result.IsFailed);
        Assert.Contains("超时", result.ErrorMessage);
    }

    [Fact]
    public async Task CheckAsync_CallerCancellation_Throws()
    {
        using var handler = new StubHttpMessageHandler(async (_, cancellationToken) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var client = new HttpClient(handler);
        var checker = new UpdateChecker(client, LatestUri);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            checker.CheckAsync(SemanticVersion.Parse("0.1.1"), cts.Token));
    }

    [Fact]
    public async Task DownloadAssetAsync_WritesFileReportsProgressAndVerifiesSha256()
    {
        var payload = Encoding.UTF8.GetBytes("fake-installer-binary-content-1234567890");
        var sha256 = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        var asset = new ReleaseAsset(
            "OtpBridge-Setup-0.1.2-win-x64.exe",
            new Uri("https://github.com/Learner1998zsm/OtpBridge/releases/download/v0.1.2/OtpBridge-Setup-0.1.2-win-x64.exe"),
            payload.Length,
            sha256);

        using var handler = new StubHttpMessageHandler((_, _) =>
        {
            var content = new ByteArrayContent(payload);
            content.Headers.ContentLength = payload.Length;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        });
        using var client = new HttpClient(handler);
        var checker = new UpdateChecker(client, LatestUri);
        var directory = CreateTempDirectory();
        var destination = Path.Combine(directory, "setup.exe");
        var progress = new RecordingProgress();

        try
        {
            var resultPath = await checker.DownloadAssetAsync(asset, destination, progress);

            Assert.Equal(destination, resultPath);
            Assert.True(File.Exists(destination));
            Assert.False(File.Exists(destination + ".part"));
            Assert.Equal(payload, await File.ReadAllBytesAsync(destination));
            Assert.NotEmpty(progress.Reports);
            Assert.Equal(payload.Length, progress.Reports[^1].BytesReceived);
            Assert.Equal(payload.Length, progress.Reports[^1].TotalBytes);
            Assert.NotNull(handler.LastRequest);
            Assert.Contains("OtpBridge", handler.LastRequest!.Headers.UserAgent.ToString());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadAssetAsync_HashMismatch_DeletesFileAndThrows()
    {
        var payload = Encoding.UTF8.GetBytes("corrupted-download");
        var asset = new ReleaseAsset(
            "OtpBridge-Setup-0.1.2-win-x64.exe",
            new Uri("https://github.com/Learner1998zsm/OtpBridge/releases/download/v0.1.2/OtpBridge-Setup-0.1.2-win-x64.exe"),
            payload.Length,
            new string('0', 64));

        using var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) }));
        using var client = new HttpClient(handler);
        var checker = new UpdateChecker(client, LatestUri);
        var directory = CreateTempDirectory();
        var destination = Path.Combine(directory, "setup.exe");

        try
        {
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                checker.DownloadAssetAsync(asset, destination));

            Assert.False(File.Exists(destination));
            Assert.False(File.Exists(destination + ".part"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadAssetAsync_WithoutDigest_SkipsVerification()
    {
        var payload = Encoding.UTF8.GetBytes("portable-zip");
        var asset = new ReleaseAsset(
            "OtpBridge-v0.1.2-win-x64.zip",
            new Uri("https://github.com/Learner1998zsm/OtpBridge/releases/download/v0.1.2/OtpBridge-v0.1.2-win-x64.zip"),
            payload.Length,
            null);

        using var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) }));
        using var client = new HttpClient(handler);
        var checker = new UpdateChecker(client, LatestUri);
        var directory = CreateTempDirectory();
        var destination = Path.Combine(directory, "portable.zip");

        try
        {
            await checker.DownloadAssetAsync(asset, destination);
            Assert.Equal(payload, await File.ReadAllBytesAsync(destination));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task DownloadAssetAsync_HttpError_ThrowsAndLeavesNoFile()
    {
        var asset = new ReleaseAsset(
            "OtpBridge-Setup-0.1.2-win-x64.exe",
            new Uri("https://github.com/Learner1998zsm/OtpBridge/releases/download/v0.1.2/OtpBridge-Setup-0.1.2-win-x64.exe"),
            100,
            null);

        using var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway)));
        using var client = new HttpClient(handler);
        var checker = new UpdateChecker(client, LatestUri);
        var directory = CreateTempDirectory();
        var destination = Path.Combine(directory, "setup.exe");

        try
        {
            var exception = await Assert.ThrowsAsync<HttpRequestException>(() =>
                checker.DownloadAssetAsync(asset, destination));
            Assert.Contains("502", exception.Message);
            Assert.False(File.Exists(destination));
            Assert.False(File.Exists(destination + ".part"));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string BuildReleaseJson(string tag, string? installerDigest = null)
    {
        var digest = installerDigest ?? new string('a', 64);
        return $$"""
        {
          "tag_name": "{{tag}}",
          "name": "v0.1.2 — 测试版本",
          "body": "## 更新内容\n- 修复问题",
          "html_url": "https://github.com/Learner1998zsm/OtpBridge/releases/tag/{{tag}}",
          "published_at": "2026-12-31T06:00:00Z",
          "draft": false,
          "prerelease": false,
          "assets": [
            {
              "name": "OtpBridge-Setup-0.1.2-win-x64.exe",
              "browser_download_url": "https://github.com/Learner1998zsm/OtpBridge/releases/download/{{tag}}/OtpBridge-Setup-0.1.2-win-x64.exe",
              "size": 12345,
              "digest": "sha256:{{digest}}"
            },
            {
              "name": "OtpBridge-v0.1.2-win-x64.zip",
              "browser_download_url": "https://github.com/Learner1998zsm/OtpBridge/releases/download/{{tag}}/OtpBridge-v0.1.2-win-x64.zip",
              "size": 23456
            }
          ]
        }
        """;
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "OtpBridge.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed class RecordingProgress : IProgress<UpdateDownloadProgress>
    {
        public List<UpdateDownloadProgress> Reports { get; } = [];

        public void Report(UpdateDownloadProgress value) => Reports.Add(value);
    }

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        public HttpRequestMessage? LastRequest { get; private set; }

        public static StubHttpMessageHandler Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
            new((_, _) => Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            }));

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequest = request;
            return _handler(request, cancellationToken);
        }
    }
}
