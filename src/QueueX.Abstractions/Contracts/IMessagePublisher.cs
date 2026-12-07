namespace QueueX.Contracts;

/// <summary>
/// Publishes typed messages to a queue or topic.
/// </summary>
public interface IMessagePublisher
{
    /// <summary>
    /// Publishes a typed message to a queue or topic.
    /// </summary>
    /// <typeparam name="T">Message type.</typeparam>
    /// <param name="message">Message payload.</param>
    /// <param name="destination">Queue or topic name.</param>
    Task PublishAsync<T>(T message, string destination);
}
