namespace QueueX.Contracts;

/// <summary>
/// Publishes typed messages to a queue or topic. Implementations are thread-safe and registered as singletons.
/// </summary>
public interface IMessagePublisher
{
    /// <summary>
    /// Publishes a message. When the returned task completes, the broker has accepted the message
    /// (if the provider supports publisher confirmations and they are enabled).
    /// </summary>
    /// <typeparam name="TMessage">Message type.</typeparam>
    /// <param name="message">Message payload.</param>
    /// <param name="destination">Queue or topic name.</param>
    /// <param name="cancellationToken">Cancels the publish.</param>
    ValueTask PublishAsync<TMessage>(TMessage message, string destination, CancellationToken cancellationToken = default) =>
        PublishAsync(message, destination, properties: null, cancellationToken);

    /// <summary>
    /// Publishes a message with metadata (message id, correlation id, headers).
    /// </summary>
    /// <typeparam name="TMessage">Message type.</typeparam>
    /// <param name="message">Message payload.</param>
    /// <param name="destination">Queue or topic name.</param>
    /// <param name="properties">Message metadata; <see langword="null"/> uses defaults.</param>
    /// <param name="cancellationToken">Cancels the publish.</param>
    ValueTask PublishAsync<TMessage>(TMessage message, string destination, PublishProperties? properties, CancellationToken cancellationToken = default);

    /// <summary>
    /// Publishes several messages to the same destination, pipelining them instead of waiting for each
    /// confirmation in turn. Much faster than calling <c>PublishAsync</c> in a loop.
    /// </summary>
    /// <typeparam name="TMessage">Message type.</typeparam>
    /// <param name="messages">Messages to publish, in order.</param>
    /// <param name="destination">Queue or topic name.</param>
    /// <param name="cancellationToken">Cancels the publish.</param>
    ValueTask PublishBatchAsync<TMessage>(IEnumerable<TMessage> messages, string destination, CancellationToken cancellationToken = default);
}
