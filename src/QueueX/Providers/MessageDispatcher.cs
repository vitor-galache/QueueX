using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.Diagnostics;
using QueueX.Serialization;

namespace QueueX.Providers;

/// <summary>What a provider must do with a delivery once <see cref="MessageDispatcher{TMessage}"/> is done with it.</summary>
public enum DeliveryOutcome
{
    /// <summary>Handled successfully: acknowledge / commit it.</summary>
    Acknowledge,

    /// <summary>Not handled because the consumer is stopping: return it to the queue for redelivery.</summary>
    Requeue,

    /// <summary>
    /// Failed permanently (poison payload or retries exhausted): move it to the dead-letter destination when
    /// <see cref="ConsumerOptions.DeadLetterEnabled"/> is set, otherwise discard it.
    /// </summary>
    Reject,
}

/// <summary>Result of dispatching one delivery.</summary>
/// <param name="Outcome">What the provider must do with the delivery.</param>
/// <param name="Error">The failure behind a <see cref="DeliveryOutcome.Reject"/>, if any.</param>
public readonly record struct DeliveryResult(DeliveryOutcome Outcome, Exception? Error = null);

/// <summary>Why a message was dead-lettered.</summary>
/// <param name="OriginalDestination">Queue or topic the message came from.</param>
/// <param name="ExceptionType">Full name of the exception type.</param>
/// <param name="ExceptionMessage">Exception message, truncated to 1 KB.</param>
/// <param name="FailedAt">When the message was rejected.</param>
public readonly record struct DeadLetterInfo(string OriginalDestination, string ExceptionType, string ExceptionMessage, DateTimeOffset FailedAt);

/// <summary>
/// Shared delivery semantics for providers: deserialization, in-process retries with exponential backoff,
/// cancellation on shutdown and the decision to acknowledge, requeue or reject. Providers only translate the
/// <see cref="DeliveryOutcome"/> into transport operations, so every transport behaves the same way.
/// </summary>
/// <typeparam name="TMessage">Message type.</typeparam>
public sealed partial class MessageDispatcher<TMessage>
{
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(1);
    private static readonly Meter Meter = new(QueueXDiagnostics.MeterName, typeof(MessageDispatcher<>).Assembly.GetName().Version?.ToString());
    private static readonly Counter<long> Rejected = Meter.CreateCounter<long>(
        "queuex.consumer.rejected_messages", "{message}", "Messages that failed permanently (dead-lettered or dropped).");

    private readonly string _system;
    private readonly string _destination;
    private readonly MessageHandler<TMessage> _handler;
    private readonly ConsumerOptions _options;
    private readonly IMessageSerializer _serializer;
    private readonly ILogger _logger;

    /// <summary>Creates a dispatcher for one subscription.</summary>
    /// <param name="system">Messaging system name for telemetry, e.g. <c>rabbitmq</c>.</param>
    /// <param name="destination">Queue or topic being consumed.</param>
    /// <param name="handler">The QueueX handler.</param>
    /// <param name="options">Consumer options.</param>
    /// <param name="serializer">Message serializer.</param>
    /// <param name="logger">Logger.</param>
    public MessageDispatcher(string system, string destination, MessageHandler<TMessage> handler, ConsumerOptions options, IMessageSerializer serializer, ILogger logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(system);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(serializer);
        ArgumentNullException.ThrowIfNull(logger);

        _system = system;
        _destination = destination;
        _handler = handler;
        _options = options;
        _serializer = serializer;
        _logger = logger;
    }

    /// <summary>
    /// Deserializes and handles a delivery, retrying failures in-process.
    /// </summary>
    /// <param name="body">Serialized message. Must stay valid until the returned task completes.</param>
    /// <param name="context">Metadata for the first attempt; <see cref="MessageContext.Attempt"/> is incremented on retries.</param>
    /// <param name="stoppingToken">Signalled when the subscription stops; in-flight work is requeued.</param>
    /// <returns>What to do with the delivery.</returns>
    public async ValueTask<DeliveryResult> DispatchAsync(ReadOnlyMemory<byte> body, MessageContext context, CancellationToken stoppingToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        TMessage? message;
        try
        {
            message = _serializer.Deserialize<TMessage>(body.Span);
        }
#pragma warning disable CA1031 // Any serializer failure makes the payload poison.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            LogDeserializationFailed(_logger, ex, _destination, typeof(TMessage).Name);
            return new DeliveryResult(DeliveryOutcome.Reject, ex);
        }

        if (message is null)
        {
            LogDeserializationFailed(_logger, null, _destination, typeof(TMessage).Name);
            return new DeliveryResult(DeliveryOutcome.Reject);
        }

        for (var attempt = 0; ; attempt++)
        {
            Exception failure;
            try
            {
                var attemptContext = attempt == 0 ? context : context with { Attempt = context.Attempt + attempt };
                await _handler(message, attemptContext, stoppingToken).ConfigureAwait(false);
                return new DeliveryResult(DeliveryOutcome.Acknowledge);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return new DeliveryResult(DeliveryOutcome.Requeue);
            }
#pragma warning disable CA1031 // Handler failures are retried or rejected, never propagated to the transport.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failure = ex;
            }

            if (attempt >= _options.MaxRetryAttempts)
            {
                LogHandlerFailed(_logger, failure, _destination, attempt + 1);
                return new DeliveryResult(DeliveryOutcome.Reject, failure);
            }

            var delay = Backoff.Exponential(_options.RetryDelay, attempt, MaxRetryDelay);
            LogHandlerFailedRetrying(_logger, failure, _destination, attempt + 1, _options.MaxRetryAttempts + 1, delay);
            try
            {
                await Task.Delay(delay, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return new DeliveryResult(DeliveryOutcome.Requeue);
            }
        }
    }

    /// <summary>Records a rejected message once the provider has dead-lettered or dropped it.</summary>
    /// <param name="deadLettered"><see langword="true"/> if moved to a dead-letter destination, <see langword="false"/> if discarded.</param>
    /// <param name="error">The failure behind the rejection.</param>
    public void ReportRejected(bool deadLettered, Exception? error) =>
        Rejected.Add(1, new TagList
        {
            { "messaging.system", _system },
            { "messaging.destination.name", _destination },
            { "queuex.disposition", deadLettered ? "dead_lettered" : "dropped" },
            { "error.type", error?.GetType().FullName ?? "QueueX.NullMessage" },
        });

    /// <summary>Describes a rejection, for the headers of a dead-lettered message (see <see cref="DeadLetterHeaders"/>).</summary>
    /// <param name="error">The failure behind the rejection.</param>
    /// <returns>The dead-letter details.</returns>
    public DeadLetterInfo DescribeRejection(Exception? error) => new(
        _destination,
        error?.GetType().FullName ?? "QueueX.NullMessage",
        Truncate(error?.Message ?? "Message body deserialized to null."),
        DateTimeOffset.UtcNow);

    private static string Truncate(string value) => value.Length <= 1024 ? value : value[..1024];

    [LoggerMessage(20, LogLevel.Warning, "Handler for {Destination} failed (attempt {Attempt}/{MaxAttempts}); retrying in {Delay}")]
    private static partial void LogHandlerFailedRetrying(ILogger logger, Exception exception, string destination, int attempt, int maxAttempts, TimeSpan delay);

    [LoggerMessage(21, LogLevel.Error, "Handler for {Destination} failed after {Attempts} attempt(s); rejecting message")]
    private static partial void LogHandlerFailed(ILogger logger, Exception exception, string destination, int attempts);

    [LoggerMessage(22, LogLevel.Error, "Message on {Destination} could not be deserialized as {MessageType}; rejecting message")]
    private static partial void LogDeserializationFailed(ILogger logger, Exception? exception, string destination, string messageType);
}
