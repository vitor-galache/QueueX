using Microsoft.Extensions.Logging;

namespace QueueX.RabbitMQ.Diagnostics;

internal static partial class Log
{
    [LoggerMessage(1, LogLevel.Information, "Connected to RabbitMQ at {Host}:{Port}")]
    public static partial void Connected(ILogger logger, string host, int port);

    [LoggerMessage(2, LogLevel.Warning, "Connection attempt {Attempt}/{MaxAttempts} to RabbitMQ failed; retrying in {Delay}")]
    public static partial void ConnectionAttemptFailed(ILogger logger, Exception exception, int attempt, int maxAttempts, TimeSpan delay);

    [LoggerMessage(10, LogLevel.Information, "Consuming queue {Queue} (concurrency {Concurrency}, prefetch {Prefetch})")]
    public static partial void ConsumerStarted(ILogger logger, string queue, int concurrency, ushort prefetch);

    [LoggerMessage(11, LogLevel.Information, "Stopped consuming queue {Queue}")]
    public static partial void ConsumerStopped(ILogger logger, string queue);

    [LoggerMessage(12, LogLevel.Warning, "Shutdown timed out with {InFlight} message(s) still in flight on queue {Queue}; they will be redelivered")]
    public static partial void ShutdownTimedOut(ILogger logger, string queue, int inFlight);

    [LoggerMessage(20, LogLevel.Warning, "Handler for queue {Queue} failed (attempt {Attempt}/{MaxAttempts}); retrying in {Delay}")]
    public static partial void HandlerFailedRetrying(ILogger logger, Exception exception, string queue, int attempt, int maxAttempts, TimeSpan delay);

    [LoggerMessage(21, LogLevel.Error, "Handler for queue {Queue} failed after {Attempts} attempt(s); rejecting message")]
    public static partial void HandlerFailed(ILogger logger, Exception exception, string queue, int attempts);

    [LoggerMessage(22, LogLevel.Error, "Message on queue {Queue} could not be deserialized as {MessageType}; rejecting message")]
    public static partial void DeserializationFailed(ILogger logger, Exception? exception, string queue, string messageType);

    [LoggerMessage(23, LogLevel.Warning, "Message moved to dead-letter queue {DeadLetterQueue}")]
    public static partial void DeadLettered(ILogger logger, string deadLetterQueue);

    [LoggerMessage(24, LogLevel.Error, "Could not dead-letter message from queue {Queue}; it will be requeued")]
    public static partial void DeadLetterFailed(ILogger logger, Exception exception, string queue);

    [LoggerMessage(25, LogLevel.Error, "Unexpected error while processing a message from queue {Queue}")]
    public static partial void ProcessingError(ILogger logger, Exception exception, string queue);

    [LoggerMessage(13, LogLevel.Warning, "Channels for queue {Queue} did not close in time (a handler may be ignoring cancellation); continuing shutdown")]
    public static partial void ChannelCloseTimedOut(ILogger logger, string queue);

    [LoggerMessage(26, LogLevel.Debug, "Error while closing a channel for queue {Queue}")]
    public static partial void ChannelCloseError(ILogger logger, Exception exception, string queue);
}
