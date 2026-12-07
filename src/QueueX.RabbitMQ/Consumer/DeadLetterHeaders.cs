namespace QueueX.RabbitMQ.Consumer;

/// <summary>Headers added to messages moved to a dead-letter queue.</summary>
public static class DeadLetterHeaders
{
    /// <summary>Queue the message was originally consumed from.</summary>
    public const string OriginalQueue = "x-queuex-original-queue";

    /// <summary>Full type name of the exception that caused the rejection.</summary>
    public const string ExceptionType = "x-queuex-exception-type";

    /// <summary>Exception message (truncated).</summary>
    public const string ExceptionMessage = "x-queuex-exception-message";

    /// <summary>Unix time in milliseconds at which the message was dead-lettered.</summary>
    public const string FailedAt = "x-queuex-failed-at";
}
