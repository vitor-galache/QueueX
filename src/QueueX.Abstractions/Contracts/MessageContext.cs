namespace QueueX.Contracts;

/// <summary>
/// Metadata about the message being handled. Inject it into a consumer (it is a scoped service)
/// to read message ids, correlation ids or headers.
/// </summary>
public sealed record MessageContext
{
    private static readonly IReadOnlyDictionary<string, string> NoHeaders = new Dictionary<string, string>();

    /// <summary>Queue or topic the message was received from.</summary>
    public required string Destination { get; init; }

    /// <summary>Message id assigned by the publisher, if any.</summary>
    public string? MessageId { get; init; }

    /// <summary>Correlation id assigned by the publisher, if any.</summary>
    public string? CorrelationId { get; init; }

    /// <summary>When the message was published, if known (second precision on RabbitMQ).</summary>
    public DateTimeOffset? SentAt { get; init; }

    /// <summary><see langword="true"/> when the broker delivered this message before (for example, after a crash).</summary>
    public bool Redelivered { get; init; }

    /// <summary>1 for the first attempt, incremented on every in-process retry.</summary>
    public int Attempt { get; init; } = 1;

    /// <summary>Message headers, as strings.</summary>
    public IReadOnlyDictionary<string, string> Headers { get; init; } = NoHeaders;
}
