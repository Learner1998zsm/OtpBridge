using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OtpBridge.Core;

namespace OtpBridge.Ingress;

/// <summary>
/// 局域网入口：内嵌 Kestrel，仅接受带 Bearer Token 的 POST /api/sms 与 POST /api/clipboard。
/// </summary>
public sealed class LanIngress : IAsyncDisposable
{
    private readonly LanIngressOptions _options;
    private readonly ChannelWriter<InboundEnvelope> _writer;
    private readonly TimeProvider _timeProvider;
    private readonly FixedWindowRateLimiter _rateLimiter;
    private readonly byte[] _expectedTokenBytes;
    private WebApplication? _app;

    public LanIngress(
        LanIngressOptions options,
        ChannelWriter<InboundEnvelope> writer,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(writer);

        if (string.IsNullOrWhiteSpace(options.Token))
        {
            throw new ArgumentException("LAN Token 不能为空。", nameof(options));
        }

        if (options.Port is < 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "端口必须在 0-65535 之间。");
        }

        if (options.MaxBodyBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "MaxBodyBytes 必须大于 0。");
        }

        _options = options;
        _writer = writer;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _expectedTokenBytes = Encoding.UTF8.GetBytes(options.Token);
        _rateLimiter = new FixedWindowRateLimiter(options.RateLimitPerMinute, TimeSpan.FromMinutes(1), _timeProvider);
    }

    public Uri? BaseAddress { get; private set; }

    public bool IsRunning => _app is not null;

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_app is not null)
        {
            return;
        }

        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            ApplicationName = "OtpBridge.Ingress",
            Args = []
        });
        builder.Logging.ClearProviders();

        var bindAddress = IPAddress.Parse(_options.BindAddress);
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Limits.MaxRequestBodySize = _options.MaxBodyBytes;
            kestrel.Listen(bindAddress, _options.Port);
        });

        var app = builder.Build();
        app.MapGet("/api/health", () => Results.Json(new { ok = true, name = "OtpBridge" }));
        app.MapPost("/api/sms", context => HandleInboundAsync(context, InboundKind.Sms));
        app.MapPost("/api/clipboard", context => HandleInboundAsync(context, InboundKind.Clipboard));

        try
        {
            await app.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        _app = app;
        BaseAddress = ResolveBaseAddress(app, bindAddress);
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        var app = _app;
        if (app is null)
        {
            return;
        }

        _app = null;
        try
        {
            await app.StopAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await app.DisposeAsync().ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
    }

    private async Task HandleInboundAsync(HttpContext context, InboundKind defaultKind)
    {
        if (!IsAuthorized(context.Request))
        {
            await WriteJsonAsync(context, StatusCodes.Status401Unauthorized, new { ok = false, error = "unauthorized" }).ConfigureAwait(false);
            return;
        }

        var remoteIp = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (!_rateLimiter.TryAcquire(remoteIp))
        {
            await WriteJsonAsync(context, StatusCodes.Status429TooManyRequests, new { ok = false, error = "rate limit exceeded" }).ConfigureAwait(false);
            return;
        }

        if (context.Request.ContentLength is > 0 && context.Request.ContentLength > _options.MaxBodyBytes)
        {
            await WriteJsonAsync(context, StatusCodes.Status413PayloadTooLarge, new { ok = false, error = "payload too large" }).ConfigureAwait(false);
            return;
        }

        SmsPayload? payload;
        try
        {
            payload = await JsonSerializer.DeserializeAsync<SmsPayload>(
                context.Request.Body,
                IngressJson.Options,
                context.RequestAborted).ConfigureAwait(false);
        }
        catch (JsonException)
        {
            await WriteJsonAsync(context, StatusCodes.Status400BadRequest, new { ok = false, error = "invalid json" }).ConfigureAwait(false);
            return;
        }

        InboundEnvelope? envelope = null;
        string? error = null;
        if (payload is null ||
            !payload.TryToEnvelope(IngressSource.Lan, _timeProvider.GetUtcNow(), out envelope, out error, defaultKind) ||
            envelope is null)
        {
            await WriteJsonAsync(context, StatusCodes.Status400BadRequest, new { ok = false, error = error ?? "invalid payload" }).ConfigureAwait(false);
            return;
        }

        if (!_writer.TryWrite(envelope))
        {
            await WriteJsonAsync(context, StatusCodes.Status503ServiceUnavailable, new { ok = false, error = "pipeline unavailable" }).ConfigureAwait(false);
            return;
        }

        await WriteJsonAsync(
            context,
            StatusCodes.Status202Accepted,
            new { ok = true, id = envelope.SourceMessageId }).ConfigureAwait(false);
    }

    private static async Task WriteJsonAsync(HttpContext context, int statusCode, object payload)
    {
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        await JsonSerializer.SerializeAsync(
            context.Response.Body,
            payload,
            IngressJson.Options,
            context.RequestAborted).ConfigureAwait(false);
    }

    private bool IsAuthorized(HttpRequest request)
    {
        if (!request.Headers.TryGetValue("Authorization", out var values))
        {
            return false;
        }

        var header = values.ToString();
        const string prefix = "Bearer ";
        if (!header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var provided = Encoding.UTF8.GetBytes(header[prefix.Length..].Trim());
        return provided.Length == _expectedTokenBytes.Length &&
               CryptographicOperations.FixedTimeEquals(provided, _expectedTokenBytes);
    }

    private Uri ResolveBaseAddress(WebApplication app, IPAddress bindAddress)
    {
        var addresses = app.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()?.Addresses;
        var address = addresses?.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(address))
        {
            return new Uri(address);
        }

        var host = bindAddress.Equals(IPAddress.Any) || bindAddress.Equals(IPAddress.IPv6Any)
            ? "127.0.0.1"
            : bindAddress.ToString();
        return new Uri($"http://{host}:{_options.Port}");
    }
}
