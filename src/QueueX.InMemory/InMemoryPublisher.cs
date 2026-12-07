using System.Buffers;
using System.Diagnostics;
using QueueX.Contracts;
using QueueX.Serialization;

namespace QueueX.InMemory;

internal sealed class InMemoryPublisher(InMemoryBroker broker, IMessageSerializer serializer) : IMessagePublisher
{
    public ValueTask PublishAsync<TMessage>(TMessage message, string destination, CancellationToken cancellationToken = default) =>
        PublishAsync(message, destination, properties: null, cancellationToken);

    public ValueTask PublishAsync<TMessage>(TMessage message, string destination, PublishProperties? properties, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        cancellationToken.ThrowIfCancellationRequested();

        broker.Enqueue(destination, Create(message, properties));
        return ValueTask.CompletedTask;
    }

    public ValueTask PublishBatchAsync<TMessage>(IEnumerable<TMessage> messages, string destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);

        // Serialize everything first so a failure publishes nothing.
        var created = messages.Select(m => Create(m, null)).ToList();
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var message in created)
        {
            broker.Enqueue(destination, message);
        }

        return ValueTask.CompletedTask;
    }

    private InMemoryMessage Create<TMessage>(TMessage message, PublishProperties? properties)
    {
        // Serializing (rather than passing the object) keeps the semantics of a real transport:
        // consumers get their own copy, and serialization problems show up in tests.
        var buffer = new ArrayBufferWriter<byte>();
        serializer.Serialize(message, buffer);

        var headers = properties?.Headers is { Count: > 0 } source
            ? new Dictionary<string, string>(source, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);

        if (Activity.Current is { } activity)
        {
            DistributedContextPropagator.Current.Inject(activity, headers, static (carrier, name, value) =>
            {
                if (value is not null)
                {
                    ((Dictionary<string, string>)carrier!)[name] = value;
                }
            });
        }

        return new InMemoryMessage
        {
            Body = buffer.WrittenMemory,
            MessageId = properties?.MessageId ?? Guid.CreateVersion7().ToString(),
            CorrelationId = properties?.CorrelationId,
            SentAt = DateTimeOffset.UtcNow,
            Headers = headers,
        };
    }
}
