using System.Net.Http.Headers;
using System.Net.ServerSentEvents;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OtpBridge.Core;

namespace OtpBridge.Ingress;

/// <summary>
/// 中继入口：通过 ntfy 的 SSE 流订阅短信，断线后按最后一条消息 ID 补拉。
/// </summary>
public sealed class RelayIngress : IAsyncDisposable
{
    private readonly RelayIngressOptions _options;
    private readonly ChannelWriter<InboundEnvelope> _writer;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RelayIngress> _logger;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private volatile string? _lastMessageId;

    public RelayIngress(
        RelayIngressOptions options,
        ChannelWriter<InboundEnvelope> writer,
        TimeProvider? timeProvider = null,
        ILogger<RelayIngress>? logger = null,
        HttpClient? httpClient = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(writer);

        if (!options.BaseUri.IsAbsoluteUri ||
            (options.BaseUri.Scheme != Uri.UriSchemeHttp && options.BaseUri.Scheme != Uri.UriSchemeHttps))
        {
            throw new ArgumentException("中继 BaseUri 必须是 http/https 绝对地址。", nameof(options));
        }

        if (string.IsNullOrWhiteSpace(options.Topic))
        {
            throw new ArgumentException("中继主题不能为空。", nameof(options));
        }

        if (string.IsNullOrWhiteSpace(options.Token))
        {
            throw new ArgumentException("中继 Token 不能为空。", nameof(options));
        }

        if (options.ReconnectMinDelay <= TimeSpan.Zero ||
            options.ReconnectMaxDelay < options.ReconnectMinDelay)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "重连延迟配置无效。");
        }

        _options = options;
        _writer = writer;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<RelayIngress>.Instance;
        _ownsHttpClient = httpClient is null;
        _httpClient = httpClient ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    }

    public string? LastMessageId => _lastMessageId;

    public bool IsRunning => _loop is { IsCompleted: false };

    public void Start()
    {
        if (_loop is not null)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => RunAsync(_cts.Token));
    }

    public async Task StopAsync()
    {
        var cts = _cts;
        var loop = _loop;
        if (cts is null)
        {
            return;
        }

        _cts = null;
        _loop = null;
        cts.Cancel();

        try
        {
            if (loop is not null)
            {
                await loop.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            cts.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    internal Uri BuildSubscribeUri()
    {
        var baseUrl = _options.BaseUri.ToString().TrimEnd('/');
        var since = _lastMessageId ?? _options.InitialSince;
        var query = string.IsNullOrWhiteSpace(since)
            ? string.Empty
            : $"?since={Uri.EscapeDataString(since)}";
        return new Uri($"{baseUrl}/{Uri.EscapeDataString(_options.Topic)}/sse{query}");
    }

    /// <summary>
    /// 解析一条 ntfy SSE 事件并投递到统一 Channel。返回是否产生了一条入站短信。
    /// </summary>
    internal bool ProcessSseData(string data)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(data);
        }
        catch (JsonException)
        {
            _logger.LogDebug("忽略无法解析的 ntfy 事件");
            return false;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            if (root.TryGetProperty("event", out var eventProperty) &&
                eventProperty.ValueKind == JsonValueKind.String &&
                !string.Equals(eventProperty.GetString(), "message", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!root.TryGetProperty("message", out var messageProperty) ||
                messageProperty.ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var rawMessage = messageProperty.GetString();
            if (string.IsNullOrWhiteSpace(rawMessage))
            {
                return false;
            }

            var ntfyId = root.TryGetProperty("id", out var idProperty) && idProperty.ValueKind == JsonValueKind.String
                ? idProperty.GetString()
                : null;

            var receivedAt = _timeProvider.GetUtcNow();
            var sentAt = receivedAt;
            if (root.TryGetProperty("time", out var timeProperty) &&
                timeProperty.TryGetInt64(out var unixSeconds))
            {
                sentAt = DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
            }

            InboundEnvelope? envelope;
            SmsPayload? payload = null;
            try
            {
                payload = JsonSerializer.Deserialize<SmsPayload>(rawMessage, IngressJson.Options);
            }
            catch (JsonException)
            {
                // 兼容直接发送纯文本的旧快捷指令或手工测试。
            }

            if (payload is not null)
            {
                if (!payload.TryToEnvelope(IngressSource.Relay, receivedAt, out envelope, out _) ||
                    envelope is null)
                {
                    return false;
                }

                envelope = envelope with
                {
                    SentAt = payload.Timestamp is { } timestamp && timestamp != default ? timestamp : sentAt,
                    SourceMessageId = payload.Id ?? ntfyId
                };
            }
            else
            {
                if (rawMessage.Length > SmsPayload.MaxTextLength)
                {
                    return false;
                }

                envelope = new InboundEnvelope
                {
                    Text = rawMessage.Trim(),
                    SentAt = sentAt,
                    ReceivedAt = receivedAt,
                    Source = IngressSource.Relay,
                    SourceMessageId = ntfyId
                };
            }

            if (!string.IsNullOrWhiteSpace(ntfyId))
            {
                _lastMessageId = ntfyId;
            }

            return _writer.TryWrite(envelope);
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        var delay = _options.ReconnectMinDelay;

        while (!cancellationToken.IsCancellationRequested)
        {
            var receivedAny = false;
            try
            {
                receivedAny = await SubscribeAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "中继连接中断，将在 {Delay} 后重连", delay);
            }

            if (receivedAny)
            {
                delay = _options.ReconnectMinDelay;
            }

            try
            {
                await Task.Delay(delay, _timeProvider, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            delay = TimeSpan.FromMilliseconds(
                Math.Min(delay.TotalMilliseconds * 2, _options.ReconnectMaxDelay.TotalMilliseconds));
        }
    }

    private async Task<bool> SubscribeAsync(CancellationToken cancellationToken)
    {
        var uri = BuildSubscribeUri();
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.Token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using var response = await _httpClient
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);
        var parser = SseParser.Create(stream);

        var receivedAny = false;
        await foreach (var item in parser.EnumerateAsync(cancellationToken).ConfigureAwait(false))
        {
            if (item.EventType is not ("message" or ""))
            {
                continue;
            }

            if (ProcessSseData(item.Data))
            {
                receivedAny = true;
            }
        }

        return receivedAny;
    }
}
