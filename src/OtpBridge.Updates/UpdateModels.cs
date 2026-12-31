namespace OtpBridge.Updates;

public sealed record ReleaseAsset(string Name, Uri DownloadUri, long SizeBytes, string? Sha256);

public sealed record ReleaseInfo(
    string TagName,
    string Name,
    string Body,
    Uri HtmlUrl,
    DateTimeOffset? PublishedAt,
    IReadOnlyList<ReleaseAsset> Assets,
    bool IsPrerelease)
{
    public ReleaseAsset? FindInstallerAsset() => Assets.FirstOrDefault(asset =>
        asset.Name.StartsWith("OtpBridge-Setup-", StringComparison.OrdinalIgnoreCase) &&
        asset.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

    public ReleaseAsset? FindPortableAsset() => Assets.FirstOrDefault(asset =>
        asset.Name.StartsWith("OtpBridge-v", StringComparison.OrdinalIgnoreCase) &&
        asset.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
}

public enum UpdateCheckStatus
{
    UpToDate,
    UpdateAvailable,
    Failed
}

public sealed class UpdateCheckResult
{
    private UpdateCheckResult(
        UpdateCheckStatus status,
        SemanticVersion currentVersion,
        SemanticVersion? latestVersion,
        ReleaseInfo? release,
        string? errorMessage)
    {
        Status = status;
        CurrentVersion = currentVersion;
        LatestVersion = latestVersion;
        Release = release;
        ErrorMessage = errorMessage;
    }

    public UpdateCheckStatus Status { get; }

    public SemanticVersion CurrentVersion { get; }

    public SemanticVersion? LatestVersion { get; }

    public ReleaseInfo? Release { get; }

    public string? ErrorMessage { get; }

    public bool IsUpdateAvailable => Status == UpdateCheckStatus.UpdateAvailable;

    public bool IsUpToDate => Status == UpdateCheckStatus.UpToDate;

    public bool IsFailed => Status == UpdateCheckStatus.Failed;

    public static UpdateCheckResult Available(
        SemanticVersion currentVersion,
        ReleaseInfo release,
        SemanticVersion latestVersion) =>
        new(UpdateCheckStatus.UpdateAvailable, currentVersion, latestVersion, release, null);

    public static UpdateCheckResult UpToDate(
        SemanticVersion currentVersion,
        ReleaseInfo release,
        SemanticVersion latestVersion) =>
        new(UpdateCheckStatus.UpToDate, currentVersion, latestVersion, release, null);

    public static UpdateCheckResult Failed(SemanticVersion currentVersion, string errorMessage) =>
        new(UpdateCheckStatus.Failed, currentVersion, null, null, errorMessage);
}

public sealed record UpdateDownloadProgress(long BytesReceived, long TotalBytes);
