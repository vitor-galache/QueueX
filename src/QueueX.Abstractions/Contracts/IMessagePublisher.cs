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
    ValueTask PublishAsync<TMessage>(TMessage message, string destination, CancellationToken cancellationToken = default);
}
