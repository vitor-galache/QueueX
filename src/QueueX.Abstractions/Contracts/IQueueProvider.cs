using QueueX.Configuration;

namespace QueueX.Contracts;

/// <summary>
/// Transport-specific implementation used by QueueX (RabbitMQ, Kafka, ...).
/// </summary>
public interface IQueueProvider
{
    /// <summary>
    /// The provider kind.
    /// </summary>
    QueueProvider Provider { get; }

    /// <summary>
    /// Creates a message publisher.
    /// </summary>
    IMessagePublisher CreatePublisher();

    /// <summary>
    /// Registers a typed consumer for a queue or topic.
    /// </summary>
    /// <typeparam name="T">Message type.</typeparam>
    /// <param name="queueOrTopic">Queue or topic name.</param>
    /// <param name="consumer">Consumer instance.</param>
    Task RegisterConsumer<T>(string queueOrTopic, IMessageConsumer<T> consumer);
}
