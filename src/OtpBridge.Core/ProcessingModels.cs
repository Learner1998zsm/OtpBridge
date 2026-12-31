namespace OtpBridge.Core;

public enum ProcessedKind
{
    Duplicate,
    Expired,
    NoCode,
    Ambiguous,
    HighConfidence
}

public sealed record ProcessedSms(
    ProcessedKind Kind,
    InboundEnvelope Envelope,
    OtpParseResult Parse,
    DateTimeOffset ProcessedAt);
