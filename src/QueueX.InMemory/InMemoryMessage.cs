namespace QueueX.InMemory;

/// <summary>A message stored by the <see cref="InMemoryBroker"/>: the serialized body plus its metadata.</summary>
public sealed record InMemoryMessage
{
    /// <summary>Serialized body.</summary>
    public required ReadOnlyMemory<byte> Body { get; init; }

    /// <summary>Message identifier.</summary>
    public required string MessageId { get; init; }

    /// <summary>Correlation identifier, if any.</summary>
    public string? CorrelationId { get; init; }

    /// <summary>When the message was published.</summary>
    public required DateTimeOffset SentAt { get; init; }

    /// <summary>Application headers, including trace context and dead-letter details.</summary>
    public required IReadOnlyDictionary<string, string> Headers { get; init; }

    /// <summary>Whether the message was returned to the queue after a previous delivery.</summary>
    public bool Redelivered { get; init; }
}
