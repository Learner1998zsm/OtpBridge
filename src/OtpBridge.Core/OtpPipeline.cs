namespace OtpBridge.Core;

/// <summary>
/// 单消费者处理管线：去重 -> 过期判断 -> 解析验证码 -> 生成处理结果。
/// </summary>
public sealed class OtpPipeline
{
    private static readonly TimeSpan DefaultMaxCodeAge = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan FutureClockTolerance = TimeSpan.FromMinutes(5);

    private readonly MessageDeduplicator _deduplicator;
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _maxCodeAge;

    public OtpPipeline(
        TimeProvider? timeProvider = null,
        TimeSpan? maxCodeAge = null,
        TimeSpan? dedupeWindow = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _maxCodeAge = maxCodeAge ?? DefaultMaxCodeAge;
        if (_maxCodeAge <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(maxCodeAge), "验证码有效期必须大于 0。");
        }

        _deduplicator = new MessageDeduplicator(dedupeWindow);
    }

    public ProcessedSms Process(InboundEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        var now = _timeProvider.GetUtcNow();

        if (_deduplicator.IsDuplicate(envelope, now))
        {
            return new ProcessedSms(ProcessedKind.Duplicate, envelope, OtpParseResult.None(), now);
        }

        var parse = envelope.Kind == InboundKind.Clipboard
            ? OtpParser.ParseClipboard(envelope.Text)
            : OtpParser.Parse(envelope.Text);
        var referenceTime = envelope.SentAt;

        // 发件手机时钟明显快于本机时，改用接收时间，避免“未来短信”永不过期。
        if (referenceTime == default || referenceTime > now + FutureClockTolerance)
        {
            referenceTime = envelope.ReceivedAt;
        }

        if (referenceTime != default && now - referenceTime > _maxCodeAge)
        {
            return new ProcessedSms(ProcessedKind.Expired, envelope, parse, now);
        }

        // 剪贴板复制的是刚刚已经通知过的短信验证码时，不再重复弹窗；反向不处理，保持短信现有行为。
        if (envelope.Kind == InboundKind.Clipboard &&
            parse.Kind == OtpParseKind.HighConfidence &&
            parse.PrimaryCode is { } clipboardCode &&
            _deduplicator.IsRecentCodeDuplicate(clipboardCode, now))
        {
            return new ProcessedSms(ProcessedKind.Duplicate, envelope, parse, now);
        }

        if (envelope.Kind == InboundKind.Sms &&
            parse.Kind == OtpParseKind.HighConfidence &&
            parse.PrimaryCode is { } smsCode)
        {
            _deduplicator.RememberRecentCode(smsCode, now);
        }

        var kind = parse.Kind switch
        {
            OtpParseKind.HighConfidence => ProcessedKind.HighConfidence,
            OtpParseKind.Ambiguous => ProcessedKind.Ambiguous,
            _ => ProcessedKind.NoCode
        };

        return new ProcessedSms(kind, envelope, parse, now);
    }
}
