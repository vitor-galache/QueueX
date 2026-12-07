using QueueX.Configuration;

namespace QueueX.Contracts;

/// <summary>
/// Transport implementation used by QueueX (RabbitMQ, Kafka, in-memory, ...).
/// Providers are registered as singletons and own their broker connections.
/// </summary>
public interface IQueueProvider : IAsyncDisposable
{
    /// <summary>
    /// Messaging system name, used in telemetry (<c>messaging.system</c>), e.g. <c>rabbitmq</c>.
    /// </summary>
    string Name { get; }

    /// <summary>The provider's thread-safe publisher.</summary>
    IMessagePublisher Publisher { get; }

    /// <summary>
    /// Starts consuming <paramref name="queueOrTopic"/>, invoking <paramref name="handler"/> for every message.
    /// </summary>
    /// <typeparam name="TMessage">Message type.</typeparam>
    /// <param name="queueOrTopic">Queue or topic name.</param>
    /// <param name="handler">Callback invoked for every message.</param>
    /// <param name="options">Consumer options.</param>
    /// <param name="cancellationToken">Cancels the subscription start-up.</param>
    Task<IConsumerSubscription> SubscribeAsync<TMessage>(
        string queueOrTopic,
        MessageHandler<TMessage> handler,
        ConsumerOptions options,
        CancellationToken cancellationToken = default);
}
