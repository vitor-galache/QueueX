using Microsoft.Extensions.Logging;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.RabbitMQ.Connection;
using QueueX.RabbitMQ.Consumer;
using QueueX.RabbitMQ.Publisher;

namespace QueueX.RabbitMQ.Provider;

internal sealed class RabbitMqProvider : IQueueProvider
{
    private readonly RabbitMqConnectionProvider _connections;
    private readonly QueueOptions _options;
    private readonly ILoggerFactory _loggerFactory;

    public RabbitMqProvider(RabbitMqConnectionProvider connections, RabbitMqPublisher publisher, QueueOptions options, ILoggerFactory loggerFactory)
    {
        _connections = connections;
        Publisher = publisher;
        _options = options;
        _loggerFactory = loggerFactory;
    }

    public QueueProvider Provider => QueueProvider.RabbitMq;

    public IMessagePublisher Publisher { get; }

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
            _options.JsonSerializerOptions,
            _loggerFactory.CreateLogger("QueueX.RabbitMQ.Consumer"));

        await subscription.StartAsync(cancellationToken).ConfigureAwait(false);
        return subscription;
    }

    public ValueTask DisposeAsync() => _connections.DisposeAsync();
}
