using Microsoft.Extensions.Logging;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.RabbitMQ.Connection;
using QueueX.RabbitMQ.Consumer;
using QueueX.RabbitMQ.Publisher;
using QueueX.RabbitMQ.Serialization;

namespace QueueX.RabbitMQ.Provider;

internal sealed class RabbitMqProvider : IQueueProvider
{
    private readonly RabbitMqConnectionProvider _connections;
    private readonly RabbitMqPublisher _publisher;
    private readonly JsonMessageSerializer _serializer;
    private readonly ILoggerFactory _loggerFactory;

    public RabbitMqProvider(
        RabbitMqConnectionProvider connections,
        RabbitMqPublisher publisher,
        JsonMessageSerializer serializer,
        ILoggerFactory loggerFactory)
    {
        _connections = connections;
        _publisher = publisher;
        _serializer = serializer;
        _loggerFactory = loggerFactory;
    }

    public QueueProvider Provider => QueueProvider.RabbitMq;

    public IMessagePublisher Publisher => _publisher;

    public async Task<IConsumerSubscription> SubscribeAsync<TMessage>(
        string queueOrTopic,
        MessageHandler<TMessage> handler,
        ConsumerOptions options,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueOrTopic);
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        var subscription = new RabbitMqSubscription<TMessage>(
            _connections,
            queueOrTopic,
            handler,
            options,
            _serializer,
            _loggerFactory.CreateLogger("QueueX.RabbitMQ.Consumer"));

        await subscription.StartAsync(cancellationToken).ConfigureAwait(false);
        return subscription;
    }

    public async ValueTask DisposeAsync()
    {
        await _publisher.DisposeAsync().ConfigureAwait(false);
        await _connections.DisposeAsync().ConfigureAwait(false);
    }
}
