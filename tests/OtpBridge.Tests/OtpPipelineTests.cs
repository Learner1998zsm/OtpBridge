using System.Threading.Channels;
using OtpBridge.Core;

namespace OtpBridge.Tests;

public class OtpPipelineTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 3, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Process_HighConfidenceSms_ReturnsHighConfidence()
    {
        var pipeline = new OtpPipeline(new ManualTimeProvider(Now));
        var envelope = CreateEnvelope("【支付宝】验证码 482913，5分钟内有效", Now);

        var processed = pipeline.Process(envelope);

        Assert.Equal(ProcessedKind.HighConfidence, processed.Kind);
        Assert.Equal("482913", processed.Parse.PrimaryCode);
        Assert.Equal("支付宝", processed.Parse.ServiceName);
    }

    [Fact]
    public void Process_SameSmsFromLanAndRelay_SecondIsDuplicate()
    {
        var time = new ManualTimeProvider(Now);
        var pipeline = new OtpPipeline(time);
        var first = CreateEnvelope("【支付宝】验证码 482913，5分钟内有效", Now, IngressSource.Lan);
        var second = CreateEnvelope("【支付宝】验证码 482913，5分钟内有效", Now, IngressSource.Relay, receivedAt: Now.AddMilliseconds(800));

        Assert.Equal(ProcessedKind.HighConfidence, pipeline.Process(first).Kind);
        Assert.Equal(ProcessedKind.Duplicate, pipeline.Process(second).Kind);
    }

    [Fact]
    public void Process_DuplicateIgnoresWhitespaceAndSenderCase()
    {
        var pipeline = new OtpPipeline(new ManualTimeProvider(Now));
        var first = CreateEnvelope("验证码 482913，5分钟内有效", Now, sender: "Alipay");
        var second = CreateEnvelope("  验证码   482913，5分钟内有效  ", Now, sender: "alipay");

        Assert.Equal(ProcessedKind.HighConfidence, pipeline.Process(first).Kind);
        Assert.Equal(ProcessedKind.Duplicate, pipeline.Process(second).Kind);
    }

    [Fact]
    public void Process_DifferentSenderSameText_IsNotDuplicate()
    {
        var pipeline = new OtpPipeline(new ManualTimeProvider(Now));

        Assert.Equal(ProcessedKind.HighConfidence, pipeline.Process(CreateEnvelope("验证码 482913", Now, sender: "A")).Kind);
        Assert.Equal(ProcessedKind.HighConfidence, pipeline.Process(CreateEnvelope("验证码 482913", Now, sender: "B")).Kind);
    }

    [Fact]
    public void Process_AfterDedupeWindow_AllowsSameSmsAgain()
    {
        var time = new ManualTimeProvider(Now);
        var pipeline = new OtpPipeline(time, dedupeWindow: TimeSpan.FromMinutes(2));
        var text = "【支付宝】验证码 482913，5分钟内有效";

        Assert.Equal(ProcessedKind.HighConfidence, pipeline.Process(CreateEnvelope(text, Now)).Kind);
        time.Advance(TimeSpan.FromMinutes(2) + TimeSpan.FromSeconds(1));
        Assert.Equal(ProcessedKind.HighConfidence, pipeline.Process(CreateEnvelope(text, time.GetUtcNow())).Kind);
    }

    [Fact]
    public void Process_MessageOlderThanMaxAge_IsExpiredButStillParsed()
    {
        var pipeline = new OtpPipeline(new ManualTimeProvider(Now));
        var envelope = CreateEnvelope("【支付宝】验证码 482913，5分钟内有效", Now.AddMinutes(-11), receivedAt: Now);

        var processed = pipeline.Process(envelope);

        Assert.Equal(ProcessedKind.Expired, processed.Kind);
        Assert.Equal("482913", processed.Parse.PrimaryCode);
    }

    [Fact]
    public void Process_FuturePhoneClock_FallsBackToReceivedAt()
    {
        var pipeline = new OtpPipeline(new ManualTimeProvider(Now));
        var envelope = CreateEnvelope("【支付宝】验证码 482913，5分钟内有效", Now.AddMinutes(30), receivedAt: Now.AddMinutes(-1));

        var processed = pipeline.Process(envelope);

        Assert.Equal(ProcessedKind.HighConfidence, processed.Kind);
    }

    [Fact]
    public void Process_NoCodeSms_ReturnsNoCode()
    {
        var pipeline = new OtpPipeline(new ManualTimeProvider(Now));

        var processed = pipeline.Process(CreateEnvelope("订单 123456 已发货", Now));

        Assert.Equal(ProcessedKind.NoCode, processed.Kind);
        Assert.Null(processed.Parse.PrimaryCode);
    }

    [Fact]
    public void Process_AmbiguousSms_ReturnsAmbiguous()
    {
        var pipeline = new OtpPipeline(new ManualTimeProvider(Now));

        var processed = pipeline.Process(CreateEnvelope("验证码 123456，备用验证码 654321", Now));

        Assert.Equal(ProcessedKind.Ambiguous, processed.Kind);
        Assert.Equal(2, processed.Parse.Candidates.Count);
    }

    [Fact]
    public async Task Runner_SkipsDuplicatesAndForwardsDistinctMessages()
    {
        var channel = Channel.CreateUnbounded<InboundEnvelope>();
        var pipeline = new OtpPipeline(new ManualTimeProvider(Now));
        var runner = new OtpPipelineRunner(pipeline);
        var received = new List<ProcessedKind>();

        await channel.Writer.WriteAsync(CreateEnvelope("【支付宝】验证码 482913，5分钟内有效", Now));
        await channel.Writer.WriteAsync(CreateEnvelope("【支付宝】验证码 482913，5分钟内有效", Now, IngressSource.Relay));
        await channel.Writer.WriteAsync(CreateEnvelope("【银行】验证码 654321，请勿泄露", Now));
        channel.Writer.Complete();

        await runner.RunAsync(
            channel.Reader,
            (processed, _) =>
            {
                received.Add(processed.Kind);
                return ValueTask.CompletedTask;
            });

        Assert.Equal([ProcessedKind.HighConfidence, ProcessedKind.HighConfidence], received);
    }

    private static InboundEnvelope CreateEnvelope(
        string text,
        DateTimeOffset sentAt,
        IngressSource source = IngressSource.Lan,
        string? sender = "10086",
        DateTimeOffset? receivedAt = null) =>
        new()
        {
            Text = text,
            Sender = sender,
            SentAt = sentAt,
            ReceivedAt = receivedAt ?? sentAt,
            Source = source
        };

    private sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan delta) => _now += delta;
    }
}
