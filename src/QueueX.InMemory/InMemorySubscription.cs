using System.Globalization;
using Microsoft.Extensions.Logging;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.Providers;
using QueueX.Serialization;

namespace QueueX.InMemory;

/// <summary>
/// Consumes one in-memory queue with <see cref="ConsumerOptions.Concurrency"/> workers. Retries and the
/// ack/requeue/reject decision come from the shared <see cref="MessageDispatcher{TMessage}"/>.
/// </summary>
internal sealed partial class InMemorySubscription<TMessage> : IConsumerSubscription
{
    private static readonly TimeSpan CancelledHandlerGracePeriod = TimeSpan.FromSeconds(2);

    private readonly InMemoryBroker _broker;
    private readonly InMemoryBroker.Queue _queue;
    private readonly string _name;
    private readonly string _deadLetterQueue;
    private readonly ConsumerOptions _options;
    private readonly MessageDispatcher<TMessage> _dispatcher;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _reading = new();
    private readonly CancellationTokenSource _stopping = new();
    private Task _workers = Task.CompletedTask;
    private int _stopped;

    public InMemorySubscription(
        InMemoryBroker broker,
        string queue,
        MessageHandler<TMessage> handler,
        ConsumerOptions options,
        IMessageSerializer serializer,
        ILogger logger)
    {
        _broker = broker;
        _queue = broker.GetQueue(queue);
        _name = queue;
        _deadLetterQueue = queue + options.DeadLetterQueueSuffix;
        _options = options;
        _dispatcher = new MessageDispatcher<TMessage>("inmemory", queue, handler, options, serializer, logger);
        _logger = logger;
    }

    public void Start()
    {
        Interlocked.Increment(ref _queue.Consumers);
        _workers = Task.WhenAll(Enumerable.Range(0, _options.Concurrency).Select(_ => Task.Run(WorkAsync)));
        LogConsumerStarted(_logger, _name, _options.Concurrency);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 1)
        {
            return;
        }

        // 1. Stop taking messages (a cancelled read never removes one), 2. let in-flight ones finish,
        // 3. if the host's shutdown timeout fires, cancel the handlers: their messages are requeued.
        await _reading.CancelAsync().ConfigureAwait(false);
        try
        {
            await _workers.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await _stopping.CancelAsync().ConfigureAwait(false);
            try
            {
                await _workers.WaitAsync(CancelledHandlerGracePeriod, CancellationToken.None).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                LogShutdownTimedOut(_logger, _name);
            }
        }
        finally
        {
            Interlocked.Decrement(ref _queue.Consumers);
        }

        LogConsumerStopped(_logger, _name);
    }

    public async ValueTask DisposeAsync()
    {
        using (var timeout = new CancellationTokenSource(CancelledHandlerGracePeriod))
        {
            await StopAsync(timeout.Token).ConfigureAwait(false);
        }

        _reading.Dispose();
        _stopping.Dispose();
    }

    private async Task WorkAsync()
    {
        var reader = _queue.Channel.Reader;
        while (true)
        {
            InMemoryMessage message;
            try
            {
                message = await reader.ReadAsync(_reading.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            _broker.BeginDelivery();
            try
            {
                await ProcessAsync(message).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // A worker must survive anything; the message is requeued.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogProcessingError(_logger, ex, _name);
                _broker.Enqueue(_name, message with { Redelivered = true });
            }
            finally
            {
                _broker.EndDelivery();
            }
        }
    }

    private async Task ProcessAsync(InMemoryMessage message)
    {
        var context = new MessageContext
        {
            Destination = _name,
            MessageId = message.MessageId,
            CorrelationId = message.CorrelationId,
            SentAt = message.SentAt,
            Redelivered = message.Redelivered,
            Headers = message.Headers,
        };

        var result = await _dispatcher.DispatchAsync(message.Body, context, _stopping.Token).ConfigureAwait(false);
        switch (result.Outcome)
        {
            case DeliveryOutcome.Acknowledge:
                break;
            case DeliveryOutcome.Requeue:
                _broker.Enqueue(_name, message with { Redelivered = true });
                break;
            default:
                Reject(message, result.Error);
                break;
        }
    }

    private void Reject(InMemoryMessage message, Exception? error)
    {
        if (!_options.DeadLetterEnabled)
        {
            _dispatcher.ReportRejected(deadLettered: false, error);
            return;
        }

        var info = _dispatcher.DescribeRejection(error);
        var headers = new Dictionary<string, string>(message.Headers, StringComparer.Ordinal)
        {
            [DeadLetterHeaders.OriginalQueue] = info.OriginalDestination,
            [DeadLetterHeaders.ExceptionType] = info.ExceptionType,
            [DeadLetterHeaders.ExceptionMessage] = info.ExceptionMessage,
            [DeadLetterHeaders.FailedAt] = info.FailedAt.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture),
        };

        _broker.Enqueue(_deadLetterQueue, message with { Headers = headers, Redelivered = false });
        _dispatcher.ReportRejected(deadLettered: true, error);
        LogDeadLettered(_logger, _deadLetterQueue);
    }

    [LoggerMessage(10, LogLevel.Information, "Consuming in-memory queue {Queue} (concurrency {Concurrency})")]
    private static partial void LogConsumerStarted(ILogger logger, string queue, int concurrency);

    [LoggerMessage(11, LogLevel.Information, "Stopped consuming in-memory queue {Queue}")]
    private static partial void LogConsumerStopped(ILogger logger, string queue);

    [LoggerMessage(12, LogLevel.Warning, "Shutdown timed out with messages still in flight on in-memory queue {Queue}; they will be requeued when their handlers return")]
    private static partial void LogShutdownTimedOut(ILogger logger, string queue);

    [LoggerMessage(23, LogLevel.Warning, "Message moved to dead-letter queue {DeadLetterQueue}")]
    private static partial void LogDeadLettered(ILogger logger, string deadLetterQueue);

    [LoggerMessage(25, LogLevel.Error, "Unexpected error while processing a message from in-memory queue {Queue}; it was requeued")]
    private static partial void LogProcessingError(ILogger logger, Exception exception, string queue);
}
