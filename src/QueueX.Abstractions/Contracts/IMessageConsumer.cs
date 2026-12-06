namespace QueueX.Contracts;

/// <summary>
/// Handles messages of a given type.
/// </summary>
/// <typeparam name="T">Message type handled by this consumer.</typeparam>
public interface IMessageConsumer<T>
{
    /// <summary>
    /// Handles a message received from a queue or topic.
    /// </summary>
    /// <param name="message">The received message.</param>
    ValueTask HandleAsync(T message);
}
