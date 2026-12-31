namespace OtpBridge.Core;

public enum OtpParseKind
{
    None,
    Ambiguous,
    HighConfidence
}

public sealed record OtpCandidate(string Code, int Score);

public sealed record OtpParseResult(
    OtpParseKind Kind,
    string? PrimaryCode,
    IReadOnlyList<OtpCandidate> Candidates,
    string? ServiceName)
{
    public static OtpParseResult None(string? serviceName = null) =>
        new(OtpParseKind.None, null, Array.Empty<OtpCandidate>(), serviceName);
}
