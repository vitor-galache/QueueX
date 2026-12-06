namespace QueueX.Contracts;

/// <summary>
/// An active subscription to a queue or topic.
/// </summary>
public interface IConsumerSubscription : IAsyncDisposable
{
    /// <summary>
    /// Stops receiving new messages and waits for in-flight messages to finish.
    /// If <paramref name="cancellationToken"/> fires first, in-flight handlers are cancelled and
    /// their messages are returned to the queue.
    /// </summary>
    /// <param name="cancellationToken">Bounds how long to wait for in-flight messages.</param>
    Task StopAsync(CancellationToken cancellationToken);
}
