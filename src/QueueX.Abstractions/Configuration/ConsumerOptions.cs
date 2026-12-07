namespace QueueX.Configuration;

/// <summary>
/// Per-consumer behaviour: flow control, concurrency, retries and dead-lettering.
/// </summary>
public sealed class ConsumerOptions
{
    /// <summary>
    /// Maximum number of unacknowledged messages the broker delivers to each consumer instance.
    /// Defaults to 16.
    /// </summary>
    public ushort PrefetchCount { get; set; } = 16;

    /// <summary>
    /// Number of messages processed in parallel. Each unit of concurrency is an independent
    /// consumer on the same queue, so message ordering is only guaranteed when this is 1 (the default).
    /// </summary>
    public int Concurrency { get; set; } = 1;

    /// <summary>
    /// How many times a failing message is retried in-process before it is dead-lettered. Defaults to 3.
    /// </summary>
    public int MaxRetryAttempts { get; set; } = 3;

    /// <summary>
    /// Delay before the first retry; doubles on every subsequent attempt. Defaults to 200 ms.
    /// </summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>
    /// When <see langword="true"/> (the default), messages that exhaust their retries, or cannot be
    /// deserialized, are moved to a dead-letter queue named <c>{queue}{DeadLetterQueueSuffix}</c>.
    /// When <see langword="false"/>, they are rejected without requeue, so any dead-letter exchange
    /// configured on the broker applies.
    /// </summary>
    public bool DeadLetterEnabled { get; set; } = true;

    /// <summary>Suffix appended to the queue name to build the dead-letter queue name. Defaults to <c>.dlq</c>.</summary>
    public string DeadLetterQueueSuffix { get; set; } = ".dlq";

    /// <summary>Validates the options, throwing when a value is out of range.</summary>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(Concurrency, 1, nameof(Concurrency));
        ArgumentOutOfRangeException.ThrowIfNegative(MaxRetryAttempts, nameof(MaxRetryAttempts));
        ArgumentOutOfRangeException.ThrowIfLessThan(RetryDelay, TimeSpan.Zero, nameof(RetryDelay));
        if (DeadLetterEnabled)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(DeadLetterQueueSuffix, nameof(DeadLetterQueueSuffix));
        }
    }
}
