using Microsoft.Extensions.Logging;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.Serialization;

namespace QueueX.InMemory;

internal sealed class InMemoryProvider(InMemoryBroker broker, IMessageSerializer serializer, ILoggerFactory loggerFactory) : IQueueProvider
{
    private readonly InMemoryPublisher _publisher = new(broker, serializer);

    public string Name => "inmemory";

    public IMessagePublisher Publisher => _publisher;

    public Task<IConsumerSubscription> SubscribeAsync<TMessage>(
        string queueOrTopic,
        MessageHandler<TMessage> handler,
        ConsumerOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueOrTopic);
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        cancellationToken.ThrowIfCancellationRequested();

        var subscription = new InMemorySubscription<TMessage>(
            broker, queueOrTopic, handler, options, serializer, loggerFactory.CreateLogger("QueueX.InMemory.Consumer"));
        subscription.Start();
        return Task.FromResult<IConsumerSubscription>(subscription);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
