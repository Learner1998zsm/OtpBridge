using System.Threading.Channels;

namespace OtpBridge.Core;

/// <summary>
/// 从统一 Channel 顺序读取短信并交给 <see cref="OtpPipeline"/>；重复消息不会回调。
/// </summary>
public sealed class OtpPipelineRunner
{
    private readonly OtpPipeline _pipeline;

    public OtpPipelineRunner(OtpPipeline pipeline)
    {
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
    }

    public async Task RunAsync(
        ChannelReader<InboundEnvelope> reader,
        Func<ProcessedSms, CancellationToken, ValueTask> onProcessed,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(onProcessed);

        await foreach (var envelope in reader.ReadAllAsync(cancellationToken))
        {
            var processed = _pipeline.Process(envelope);
            if (processed.Kind == ProcessedKind.Duplicate)
            {
                continue;
            }

            await onProcessed(processed, cancellationToken);
        }
    }
}
