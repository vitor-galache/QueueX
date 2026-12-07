namespace QueueX.Contracts;

/// <summary>
/// Handles messages of a given type. A new instance is resolved from a fresh
/// dependency-injection scope for every message, so scoped services (such as a <c>DbContext</c>) can be injected.
/// </summary>
/// <typeparam name="TMessage">Message type handled by this consumer.</typeparam>
public interface IMessageConsumer<in TMessage>
{
    /// <summary>
    /// Handles a message. Returning successfully acknowledges it; throwing triggers the retry and
    /// dead-letter policy configured in <see cref="Configuration.ConsumerOptions"/>.
    /// </summary>
    /// <param name="message">The received message.</param>
    /// <param name="cancellationToken">Signalled when the application is shutting down.</param>
    ValueTask HandleAsync(TMessage message, CancellationToken cancellationToken);
}
