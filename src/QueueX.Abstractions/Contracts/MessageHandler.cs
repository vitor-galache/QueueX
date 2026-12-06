namespace QueueX.Contracts;

/// <summary>
/// Callback a provider invokes for every received message.
/// </summary>
/// <typeparam name="TMessage">Message type.</typeparam>
/// <param name="message">The deserialized message.</param>
/// <param name="cancellationToken">Signalled when the subscription is stopping.</param>
public delegate ValueTask MessageHandler<in TMessage>(TMessage message, CancellationToken cancellationToken);
