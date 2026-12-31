using System.Text.Json;
using System.Threading.Channels;
using OtpBridge.Core;
using OtpBridge.Ingress;

namespace OtpBridge.Tests;

public class RelayIngressTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 31, 3, 0, 5, TimeSpan.Zero);

    [Fact]
    public void ProcessSseData_JsonPayload_ProducesRelayEnvelopeAndUpdatesSince()
    {
        var channel = Channel.CreateUnbounded<InboundEnvelope>();
        var relay = CreateRelay(channel, out var httpClient);
        using var http = httpClient;

        var sentAt = new DateTimeOffset(2026, 12, 31, 3, 0, 0, TimeSpan.Zero);
        var payload = new SmsPayload
        {
            Text = "【支付宝】验证码 482913，5分钟内有效",
            Sender = "10086",
            Timestamp = sentAt,
            Id = "shortcut-1"
        };
        var ntfyEvent = CreateNtfyEvent("ntfy-123", "message", JsonSerializer.Serialize(payload), Now.ToUnixTimeSeconds() - 2);

        Assert.True(relay.ProcessSseData(ntfyEvent));
        Assert.True(channel.Reader.TryRead(out var envelope));
        Assert.Equal(IngressSource.Relay, envelope!.Source);
        Assert.Equal(InboundKind.Sms, envelope.Kind);
        Assert.Equal("【支付宝】验证码 482913，5分钟内有效", envelope.Text);
        Assert.Equal("10086", envelope.Sender);
        Assert.Equal(sentAt, envelope.SentAt);
        Assert.Equal("shortcut-1", envelope.SourceMessageId);
        Assert.Equal("ntfy-123", relay.LastMessageId);
        Assert.Equal("https://ntfy.example.com/otp-test/sse?since=ntfy-123", relay.BuildSubscribeUri().ToString());
    }

    [Fact]
    public void ProcessSseData_ClipboardPayload_ProducesClipboardEnvelope()
    {
        var channel = Channel.CreateUnbounded<InboundEnvelope>();
        var relay = CreateRelay(channel, out var httpClient);
        using var http = httpClient;

        var sentAt = new DateTimeOffset(2026, 12, 31, 3, 0, 0, TimeSpan.Zero);
        var payload = new SmsPayload
        {
            Type = "clipboard",
            Text = "482913",
            Sender = "ignored",
            Timestamp = sentAt
        };
        var ntfyEvent = CreateNtfyEvent("ntfy-clip", "message", JsonSerializer.Serialize(payload), Now.ToUnixTimeSeconds() - 1);

        Assert.True(relay.ProcessSseData(ntfyEvent));
        Assert.True(channel.Reader.TryRead(out var envelope));
        Assert.Equal(InboundKind.Clipboard, envelope!.Kind);
        Assert.Equal(IngressSource.Relay, envelope.Source);
        Assert.Equal("482913", envelope.Text);
        Assert.Null(envelope.Sender);
        Assert.Equal(sentAt, envelope.SentAt);
        Assert.Equal("ntfy-clip", envelope.SourceMessageId);
    }

    [Fact]
    public void ProcessSseData_UnsupportedType_IsIgnored()
    {
        var channel = Channel.CreateUnbounded<InboundEnvelope>();
        var relay = CreateRelay(channel, out var httpClient);
        using var http = httpClient;

        var payload = new SmsPayload { Type = "email", Text = "482913" };
        var ntfyEvent = CreateNtfyEvent("ntfy-bad", "message", JsonSerializer.Serialize(payload), Now.ToUnixTimeSeconds());

        Assert.False(relay.ProcessSseData(ntfyEvent));
        Assert.False(channel.Reader.TryRead(out _));
    }

    [Fact]
    public void ProcessSseData_PlainTextMessage_IsAcceptedAsFallback()
    {
        var channel = Channel.CreateUnbounded<InboundEnvelope>();
        var relay = CreateRelay(channel, out var httpClient);
        using var http = httpClient;

        var ntfyEvent = CreateNtfyEvent("ntfy-plain", "message", "验证码 482913", Now.ToUnixTimeSeconds() - 1);

        Assert.True(relay.ProcessSseData(ntfyEvent));
        Assert.True(channel.Reader.TryRead(out var envelope));
        Assert.Equal(InboundKind.Sms, envelope!.Kind);
        Assert.Equal("验证码 482913", envelope.Text);
        Assert.Null(envelope.Sender);
        Assert.Equal("ntfy-plain", envelope.SourceMessageId);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(Now.ToUnixTimeSeconds() - 1), envelope.SentAt);
    }

    [Fact]
    public void ProcessSseData_IgnoresKeepaliveAndMalformedEvents()
    {
        var channel = Channel.CreateUnbounded<InboundEnvelope>();
        var relay = CreateRelay(channel, out var httpClient);
        using var http = httpClient;

        var keepalive = CreateNtfyEvent("ntfy-keepalive", "keepalive", string.Empty, Now.ToUnixTimeSeconds());

        Assert.False(relay.ProcessSseData(keepalive));
        Assert.False(relay.ProcessSseData("{not-json"));
        Assert.False(channel.Reader.TryRead(out _));
        Assert.Null(relay.LastMessageId);
    }

    [Fact]
    public void BuildSubscribeUri_UsesInitialSinceBeforeAnyMessage()
    {
        var channel = Channel.CreateUnbounded<InboundEnvelope>();
        var relay = CreateRelay(channel, out var httpClient);
        using var http = httpClient;

        Assert.Equal("https://ntfy.example.com/otp-test/sse?since=12h", relay.BuildSubscribeUri().ToString());
    }

    private static RelayIngress CreateRelay(Channel<InboundEnvelope> channel, out HttpClient httpClient)
    {
        httpClient = new HttpClient();
        var options = new RelayIngressOptions
        {
            BaseUri = new Uri("https://ntfy.example.com"),
            Topic = "otp-test",
            Token = "tk_test",
            InitialSince = "12h"
        };
        return new RelayIngress(options, channel.Writer, new FixedTimeProvider(Now), httpClient: httpClient);
    }

    private static string CreateNtfyEvent(string id, string eventName, string message, long time) =>
        JsonSerializer.Serialize(new
        {
            id,
            time,
            @event = eventName,
            topic = "otp-test",
            message
        });

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
