namespace QueueX.Contracts;

/// <summary>
/// Optional metadata attached to a published message.
/// </summary>
public sealed class PublishProperties
{
    /// <summary>Unique message id. Generated (a version 7 GUID) when not set.</summary>
    public string? MessageId { get; set; }

    /// <summary>Identifier shared by related messages, such as all messages caused by one request.</summary>
    public string? CorrelationId { get; set; }

    /// <summary>Custom headers. Names starting with <c>x-queuex-</c> are reserved.</summary>
    public IDictionary<string, string>? Headers { get; set; }
}
