using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace OtpBridge.Updates;

/// <summary>
/// 通过 GitHub Releases API 检查新版本，并支持下载资产（可选 SHA-256 校验）。
/// </summary>
public sealed class UpdateChecker
{
    public static readonly Uri DefaultLatestReleaseUri =
        new("https://api.github.com/repos/Learner1998zsm/OtpBridge/releases/latest");

    public static readonly Uri DefaultReleasesPageUri =
        new("https://github.com/Learner1998zsm/OtpBridge/releases");

    private const int BufferSize = 81920;

    private readonly HttpClient _httpClient;
    private readonly Uri _latestReleaseUri;

    public UpdateChecker(HttpClient httpClient, Uri? latestReleaseUri = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _latestReleaseUri = latestReleaseUri ?? DefaultLatestReleaseUri;
    }

    public TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(15);

    public async Task<UpdateCheckResult> CheckAsync(
        SemanticVersion currentVersion,
        CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(RequestTimeout);

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, _latestReleaseUri);
            ApplyApiHeaders(request);

            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return UpdateCheckResult.Failed(currentVersion, DescribeHttpFailure(response.StatusCode));
            }

            var json = await response.Content.ReadAsStringAsync(timeoutCts.Token).ConfigureAwait(false);
            return ParseLatestRelease(json, currentVersion);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return UpdateCheckResult.Failed(currentVersion, "检查更新超时，请稍后重试。");
        }
        catch (HttpRequestException exception)
        {
            return UpdateCheckResult.Failed(currentVersion, $"网络请求失败：{exception.Message}");
        }
        catch (Exception exception) when (exception is JsonException or FormatException)
        {
            return UpdateCheckResult.Failed(currentVersion, $"解析更新信息失败：{exception.Message}");
        }
    }

    public static UpdateCheckResult ParseLatestRelease(string json, SemanticVersion currentVersion)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new FormatException("发布信息格式不正确。");
        }

        if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True)
        {
            throw new FormatException("最新发布仍是草稿。");
        }

        var tagName = GetString(root, "tag_name");
        if (string.IsNullOrWhiteSpace(tagName))
        {
            throw new FormatException("发布信息缺少版本号。");
        }

        if (!SemanticVersion.TryParse(tagName, out var latestVersion))
        {
            throw new FormatException($"无法识别的版本号：{tagName}");
        }

        var releaseUri = TryGetHttpUri(GetString(root, "html_url")) ?? DefaultReleasesPageUri;
        var name = GetString(root, "name") ?? tagName.Trim();
        var body = GetString(root, "body") ?? string.Empty;

        DateTimeOffset? publishedAt = null;
        var publishedText = GetString(root, "published_at");
        if (DateTimeOffset.TryParse(
                publishedText,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var published))
        {
            publishedAt = published;
        }

        var isPrerelease = root.TryGetProperty("prerelease", out var prerelease) &&
                           prerelease.ValueKind == JsonValueKind.True;

        var assets = new List<ReleaseAsset>();
        if (root.TryGetProperty("assets", out var assetsElement) && assetsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var assetElement in assetsElement.EnumerateArray())
            {
                if (assetElement.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var assetName = GetString(assetElement, "name");
                var downloadUri = TryGetHttpUri(GetString(assetElement, "browser_download_url"));
                if (string.IsNullOrWhiteSpace(assetName) || downloadUri is null)
                {
                    continue;
                }

                long sizeBytes = 0;
                if (assetElement.TryGetProperty("size", out var sizeElement) &&
                    sizeElement.TryGetInt64(out var parsedSize) &&
                    parsedSize > 0)
                {
                    sizeBytes = parsedSize;
                }

                assets.Add(new ReleaseAsset(
                    assetName,
                    downloadUri,
                    sizeBytes,
                    ParseDigest(GetString(assetElement, "digest"))));
            }
        }

        var release = new ReleaseInfo(
            tagName.Trim(),
            name,
            body,
            releaseUri,
            publishedAt,
            assets,
            isPrerelease);

        return latestVersion > currentVersion
            ? UpdateCheckResult.Available(currentVersion, release, latestVersion)
            : UpdateCheckResult.UpToDate(currentVersion, release, latestVersion);
    }

    public async Task<string> DownloadAssetAsync(
        ReleaseAsset asset,
        string destinationPath,
        IProgress<UpdateDownloadProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(asset);
        if (string.IsNullOrWhiteSpace(destinationPath))
        {
            throw new ArgumentException("下载路径不能为空。", nameof(destinationPath));
        }

        var fullPath = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var partPath = fullPath + ".part";
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, asset.DownloadUri);
            request.Headers.UserAgent.ParseAdd("OtpBridge");

            using var response = await _httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException(
                    $"下载失败（HTTP {(int)response.StatusCode}）。",
                    null,
                    response.StatusCode);
            }

            var totalBytes = response.Content.Headers.ContentLength ?? asset.SizeBytes;
            if (totalBytes <= 0)
            {
                totalBytes = asset.SizeBytes;
            }

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long received = 0;
            var lastReportedAt = DateTimeOffset.UtcNow;

            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
            await using (var destination = new FileStream(
                             partPath,
                             FileMode.Create,
                             FileAccess.Write,
                             FileShare.None,
                             BufferSize,
                             useAsync: true))
            {
                var buffer = new byte[BufferSize];
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    hash.AppendData(buffer, 0, read);
                    received += read;

                    var now = DateTimeOffset.UtcNow;
                    if (now - lastReportedAt >= TimeSpan.FromMilliseconds(100))
                    {
                        lastReportedAt = now;
                        progress?.Report(new UpdateDownloadProgress(received, totalBytes));
                    }
                }

                await destination.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            progress?.Report(new UpdateDownloadProgress(received, totalBytes));

            if (!string.IsNullOrEmpty(asset.Sha256))
            {
                var actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
                if (!string.Equals(actual, asset.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("安装包 SHA-256 校验失败，文件可能已损坏，请重试。");
                }
            }

            File.Move(partPath, fullPath, overwrite: true);
            return fullPath;
        }
        catch
        {
            TryDelete(partPath);
            throw;
        }
    }

    private static void ApplyApiHeaders(HttpRequestMessage request)
    {
        request.Headers.UserAgent.ParseAdd("OtpBridge");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
    }

    private static string DescribeHttpFailure(HttpStatusCode statusCode) => statusCode switch
    {
        HttpStatusCode.NotFound => "暂未找到已发布的版本。",
        HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests =>
            "GitHub API 访问频率受限，请稍后重试，或直接打开发布页面查看。",
        _ => $"检查更新失败（HTTP {(int)statusCode}）。"
    };

    private static string? GetString(JsonElement element, string propertyName) =>
        element.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static Uri? TryGetHttpUri(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) ||
            !Uri.TryCreate(text, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return null;
        }

        return uri;
    }

    private static string? ParseDigest(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest))
        {
            return null;
        }

        var value = digest.Trim();
        const string prefix = "sha256:";
        if (!value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var hex = value[prefix.Length..].Trim().ToLowerInvariant();
        if (hex.Length != 64 || !hex.All(Uri.IsHexDigit))
        {
            return null;
        }

        return hex;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
        }
    }
}
