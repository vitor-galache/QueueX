using System.Diagnostics;
using QueueX.Contracts;
using QueueX.Diagnostics;

namespace QueueX.Publishing;

/// <summary>Wraps the provider's publisher with tracing and metrics.</summary>
internal sealed class InstrumentedMessagePublisher(IQueueProvider provider) : IMessagePublisher
{
    private readonly IMessagePublisher _inner = provider.Publisher;
    private readonly string _system = provider.Name;

    public ValueTask PublishAsync<TMessage>(TMessage message, string destination, CancellationToken cancellationToken = default) =>
        PublishAsync(message, destination, properties: null, cancellationToken);

    public async ValueTask PublishAsync<TMessage>(TMessage message, string destination, PublishProperties? properties, CancellationToken cancellationToken = default)
    {
        using var activity = QueueXInstrumentation.StartPublish(_system, destination, batchSize: 1);
        var start = Stopwatch.GetTimestamp();
        try
        {
            await _inner.PublishAsync(message, destination, properties, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            QueueXInstrumentation.RecordPublish(_system, destination, 1, start, ex, activity);
            throw;
        }

        QueueXInstrumentation.RecordPublish(_system, destination, 1, start, null, activity);
    }

    public async ValueTask PublishBatchAsync<TMessage>(IEnumerable<TMessage> messages, string destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);

        // Materialize once so the count is known and the sequence is not enumerated twice.
        var batch = messages as IReadOnlyCollection<TMessage> ?? messages.ToList();
        using var activity = QueueXInstrumentation.StartPublish(_system, destination, batch.Count);
        var start = Stopwatch.GetTimestamp();
        try
        {
            await _inner.PublishBatchAsync(batch, destination, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            QueueXInstrumentation.RecordPublish(_system, destination, batch.Count, start, ex, activity);
            throw;
        }

        QueueXInstrumentation.RecordPublish(_system, destination, batch.Count, start, null, activity);
    }
}
