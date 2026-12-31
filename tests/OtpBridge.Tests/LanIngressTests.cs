using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Threading.Channels;
using OtpBridge.Core;
using OtpBridge.Ingress;

namespace OtpBridge.Tests;

public class LanIngressTests
{
    private const string Token = "lan-test-token";

    [Fact]
    public async Task StartAsync_AcceptsAuthorizedSmsAndWritesEnvelope()
    {
        var channel = Channel.CreateUnbounded<InboundEnvelope>();
        await using var ingress = new LanIngress(CreateOptions(), channel.Writer);
        await ingress.StartAsync();

        Assert.NotNull(ingress.BaseAddress);
        Assert.True(ingress.IsRunning);

        using var client = new HttpClient { BaseAddress = ingress.BaseAddress };
        using var healthResponse = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, healthResponse.StatusCode);

        var sentAt = new DateTimeOffset(2026, 12, 31, 3, 0, 0, TimeSpan.Zero);
        using var request = CreateAuthorizedRequest(new SmsPayload
        {
            Text = "【支付宝】验证码 482913，5分钟内有效",
            Sender = "10086",
            Timestamp = sentAt,
            Id = "shortcut-1"
        });
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var envelope = await channel.Reader.ReadAsync();
        Assert.Equal(IngressSource.Lan, envelope.Source);
        Assert.Equal("【支付宝】验证码 482913，5分钟内有效", envelope.Text);
        Assert.Equal("10086", envelope.Sender);
        Assert.Equal(sentAt, envelope.SentAt);
        Assert.Equal("shortcut-1", envelope.SourceMessageId);
    }

    [Fact]
    public async Task StartAsync_RejectsMissingTokenAndInvalidJson()
    {
        var channel = Channel.CreateUnbounded<InboundEnvelope>();
        await using var ingress = new LanIngress(CreateOptions(), channel.Writer);
        await ingress.StartAsync();

        using var client = new HttpClient { BaseAddress = ingress.BaseAddress };

        using var unauthorized = await client.PostAsync(
            "/api/sms",
            JsonContent.Create(new SmsPayload { Text = "验证码 482913" }));
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);

        using var invalidRequest = CreateAuthorizedRequest(new StringContent("{not-json", Encoding.UTF8, "application/json"));
        using var invalid = await client.SendAsync(invalidRequest);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        Assert.False(channel.Reader.TryRead(out _));
    }

    [Fact]
    public async Task StartAsync_RateLimitsRepeatedRequests()
    {
        var channel = Channel.CreateUnbounded<InboundEnvelope>();
        await using var ingress = new LanIngress(CreateOptions(rateLimitPerMinute: 1), channel.Writer);
        await ingress.StartAsync();

        using var client = new HttpClient { BaseAddress = ingress.BaseAddress };

        using var first = await client.SendAsync(CreateAuthorizedRequest(new SmsPayload { Text = "验证码 482913" }));
        using var second = await client.SendAsync(CreateAuthorizedRequest(new SmsPayload { Text = "验证码 654321" }));

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
    }

    [Fact]
    public async Task StartAsync_AcceptsClipboardEndpointAndDefaultsKind()
    {
        var channel = Channel.CreateUnbounded<InboundEnvelope>();
        await using var ingress = new LanIngress(CreateOptions(), channel.Writer);
        await ingress.StartAsync();

        using var client = new HttpClient { BaseAddress = ingress.BaseAddress };
        using var response = await client.SendAsync(
            CreateAuthorizedRequest(new SmsPayload { Text = "482913" }, "/api/clipboard"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.True(channel.Reader.TryRead(out var envelope));
        Assert.Equal(InboundKind.Clipboard, envelope!.Kind);
        Assert.Equal(IngressSource.Lan, envelope.Source);
        Assert.Equal("482913", envelope.Text);
        Assert.Null(envelope.Sender);
    }

    [Fact]
    public async Task StartAsync_SmsEndpointWithClipboardType_MapsClipboardKind()
    {
        var channel = Channel.CreateUnbounded<InboundEnvelope>();
        await using var ingress = new LanIngress(CreateOptions(), channel.Writer);
        await ingress.StartAsync();

        using var client = new HttpClient { BaseAddress = ingress.BaseAddress };
        using var response = await client.SendAsync(CreateAuthorizedRequest(new SmsPayload
        {
            Type = "clipboard",
            Text = "482913",
            Sender = "10086"
        }));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.True(channel.Reader.TryRead(out var envelope));
        Assert.Equal(InboundKind.Clipboard, envelope!.Kind);
        Assert.Equal("482913", envelope.Text);
        Assert.Null(envelope.Sender);
    }

    [Fact]
    public async Task StartAsync_RejectsUnsupportedType()
    {
        var channel = Channel.CreateUnbounded<InboundEnvelope>();
        await using var ingress = new LanIngress(CreateOptions(), channel.Writer);
        await ingress.StartAsync();

        using var client = new HttpClient { BaseAddress = ingress.BaseAddress };
        using var response = await client.SendAsync(CreateAuthorizedRequest(new SmsPayload
        {
            Type = "email",
            Text = "482913"
        }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(channel.Reader.TryRead(out _));
    }

    private static LanIngressOptions CreateOptions(int rateLimitPerMinute = 30) => new()
    {
        BindAddress = "127.0.0.1",
        Port = 0,
        Token = Token,
        RateLimitPerMinute = rateLimitPerMinute
    };

    private static HttpRequestMessage CreateAuthorizedRequest(SmsPayload payload, string path = "/api/sms") =>
        CreateAuthorizedRequest(JsonContent.Create(payload), path);

    private static HttpRequestMessage CreateAuthorizedRequest(HttpContent content, string path = "/api/sms")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = content
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        return request;
    }
}
