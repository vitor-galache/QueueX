using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.RabbitMQ.Connection;
using QueueX.RabbitMQ.Diagnostics;
using QueueX.Serialization;
using QueueX.RabbitMQ.Topology;
using RabbitMQ.Client;

namespace QueueX.RabbitMQ.Consumer;

/// <summary>
/// Consumes one queue with manual acknowledgements, in-process retries, dead-lettering and graceful shutdown.
/// Concurrency is achieved with one channel (and one consumer) per unit of concurrency, each processing
/// its deliveries sequentially, so a channel is never used from two threads at once.
/// </summary>
internal sealed class RabbitMqSubscription<TMessage> : IConsumerSubscription
{
    private const int MaxHeaderMessageLength = 1024;
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan CancelledHandlerGracePeriod = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan ChannelCloseTimeout = TimeSpan.FromSeconds(2);

    private readonly RabbitMqConnectionProvider _connections;
    private readonly string _queue;
    private readonly string _deadLetterQueue;
    private readonly MessageHandler<TMessage> _handler;
    private readonly ConsumerOptions _options;
    private readonly IMessageSerializer _serializer;
    private readonly ILogger _logger;

    private readonly List<(IChannel Channel, string ConsumerTag)> _consumers = [];
    private readonly CancellationTokenSource _stopping = new();
    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _inFlight;
    private volatile bool _stopRequested;
    private int _stopped;

    public RabbitMqSubscription(
        RabbitMqConnectionProvider connections,
        string queue,
        MessageHandler<TMessage> handler,
        ConsumerOptions options,
        IMessageSerializer serializer,
        ILogger logger)
    {
        _connections = connections;
        _queue = queue;
        _deadLetterQueue = queue + options.DeadLetterQueueSuffix;
        _handler = handler;
        _options = options;
        _serializer = serializer;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var connection = await _connections.GetConnectionAsync(cancellationToken).ConfigureAwait(false);

        // Publisher confirmations are only needed to dead-letter safely (confirm before ack).
        var channelOptions = new CreateChannelOptions(
            publisherConfirmationsEnabled: _options.DeadLetterEnabled,
            publisherConfirmationTrackingEnabled: _options.DeadLetterEnabled,
            consumerDispatchConcurrency: 1);

        try
        {
            for (var i = 0; i < _options.Concurrency; i++)
            {
                var channel = await connection.CreateChannelAsync(channelOptions, cancellationToken).ConfigureAwait(false);
                _consumers.Add((channel, string.Empty));

                if (i == 0)
                {
                    await RabbitMqTopology.DeclareQueueAsync(channel, _queue, cancellationToken).ConfigureAwait(false);
                    if (_options.DeadLetterEnabled)
                    {
                        await RabbitMqTopology.DeclareQueueAsync(channel, _deadLetterQueue, cancellationToken).ConfigureAwait(false);
                    }
                }

                await channel.BasicQosAsync(0, _options.PrefetchCount, global: false, cancellationToken).ConfigureAwait(false);

                var tag = await channel
                    .BasicConsumeAsync(_queue, autoAck: false, new Consumer(this, channel), cancellationToken)
                    .ConfigureAwait(false);
                _consumers[^1] = (channel, tag);
            }
        }
        catch
        {
            await CloseChannelsAsync().ConfigureAwait(false);
            throw;
        }

        Log.ConsumerStarted(_logger, _queue, _options.Concurrency, _options.PrefetchCount);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 1)
        {
            return;
        }

        // 1. Stop new deliveries.
        _stopRequested = true;
        foreach (var (channel, tag) in _consumers)
        {
            try
            {
                if (tag.Length > 0 && channel.IsOpen)
                {
                    await channel.BasicCancelAsync(tag, noWait: false, cancellationToken).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.ChannelCloseError(_logger, ex, _queue);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        // 2. Wait for in-flight messages; if the host's shutdown timeout fires, cancel the handlers.
        if (Volatile.Read(ref _inFlight) == 0)
        {
            _drained.TrySetResult();
        }

        try
        {
            await _drained.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await _stopping.CancelAsync().ConfigureAwait(false);
            try
            {
                await _drained.Task.WaitAsync(CancelledHandlerGracePeriod, CancellationToken.None).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                Log.ShutdownTimedOut(_logger, _queue, Volatile.Read(ref _inFlight));
            }
        }

        // 3. Close channels; anything still unacknowledged is returned to the queue by the broker.
        await CloseChannelsAsync().ConfigureAwait(false);
        Log.ConsumerStopped(_logger, _queue);
    }

    public async ValueTask DisposeAsync()
    {
        using (var timeout = new CancellationTokenSource(CancelledHandlerGracePeriod))
        {
            await StopAsync(timeout.Token).ConfigureAwait(false);
        }

        _stopping.Dispose();
    }

    private async Task ProcessAsync(IChannel channel, ulong deliveryTag, bool redelivered, IReadOnlyBasicProperties properties, ReadOnlyMemory<byte> body)
    {
        Interlocked.Increment(ref _inFlight);
        try
        {
            if (_stopRequested)
            {
                await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: true).ConfigureAwait(false);
                return;
            }

            await ProcessCoreAsync(channel, deliveryTag, redelivered, properties, body).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            // Typically an ack/nack on a channel that closed: the broker redelivers the message.
            Log.ProcessingError(_logger, ex, _queue);
        }
        finally
        {
            if (Interlocked.Decrement(ref _inFlight) == 0 && _stopRequested)
            {
                _drained.TrySetResult();
            }
        }
    }

    private async Task ProcessCoreAsync(IChannel channel, ulong deliveryTag, bool redelivered, IReadOnlyBasicProperties properties, ReadOnlyMemory<byte> body)
    {
        TMessage? message;
        try
        {
            message = _serializer.Deserialize<TMessage>(body.Span);
        }
        catch (Exception ex)
        {
            Log.DeserializationFailed(_logger, ex, _queue, typeof(TMessage).Name);
            await RejectAsync(channel, deliveryTag, properties, body, ex).ConfigureAwait(false);
            return;
        }

        if (message is null)
        {
            Log.DeserializationFailed(_logger, null, _queue, typeof(TMessage).Name);
            await RejectAsync(channel, deliveryTag, properties, body, null).ConfigureAwait(false);
            return;
        }

        var context = CreateContext(properties, redelivered);
        for (var attempt = 0; ; attempt++)
        {
            Exception? failure = null;
            try
            {
                var attemptContext = attempt == 0 ? context : context with { Attempt = attempt + 1 };
                await _handler(message, attemptContext, _stopping.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
            {
                await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: true).ConfigureAwait(false);
                return;
            }
            catch (Exception ex)
            {
                failure = ex;
            }

            if (failure is null)
            {
                await channel.BasicAckAsync(deliveryTag, multiple: false).ConfigureAwait(false);
                return;
            }

            if (attempt >= _options.MaxRetryAttempts)
            {
                Log.HandlerFailed(_logger, failure, _queue, attempt + 1);
                await RejectAsync(channel, deliveryTag, properties, body, failure).ConfigureAwait(false);
                return;
            }

            var delay = Backoff.Exponential(_options.RetryDelay, attempt, MaxRetryDelay);
            Log.HandlerFailedRetrying(_logger, failure, _queue, attempt + 1, _options.MaxRetryAttempts + 1, delay);
            try
            {
                await Task.Delay(delay, _stopping.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: true).ConfigureAwait(false);
                return;
            }
        }
    }

    private async Task RejectAsync(IChannel channel, ulong deliveryTag, IReadOnlyBasicProperties properties, ReadOnlyMemory<byte> body, Exception? exception)
    {
        if (!_options.DeadLetterEnabled)
        {
            await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: false).ConfigureAwait(false);
            RabbitMqMetrics.RecordRejected(_queue, "dropped", exception);
            return;
        }

        try
        {
            var deadLetterProperties = new BasicProperties(properties)
            {
                Persistent = true,
                Headers = properties.Headers is null
                    ? new Dictionary<string, object?>()
                    : new Dictionary<string, object?>(properties.Headers),
            };
            deadLetterProperties.Headers[DeadLetterHeaders.OriginalQueue] = _queue;
            deadLetterProperties.Headers[DeadLetterHeaders.ExceptionType] = exception?.GetType().FullName ?? "QueueX.NullMessage";
            deadLetterProperties.Headers[DeadLetterHeaders.ExceptionMessage] = Truncate(exception?.Message ?? "Message body deserialized to null.");
            deadLetterProperties.Headers[DeadLetterHeaders.FailedAt] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            // Confirmations are enabled on this channel, so this completes once the broker has the message.
            await channel.BasicPublishAsync(string.Empty, _deadLetterQueue, mandatory: true, deadLetterProperties, body).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.DeadLetterFailed(_logger, ex, _queue);
            await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: true).ConfigureAwait(false);
            return;
        }

        await channel.BasicAckAsync(deliveryTag, multiple: false).ConfigureAwait(false);
        RabbitMqMetrics.RecordRejected(_queue, "dead_lettered", exception);
        Log.DeadLettered(_logger, _deadLetterQueue);
    }

    private async Task CloseChannelsAsync()
    {
        // Closing a channel waits for its consumer dispatcher; a handler that ignores cancellation
        // would block shutdown for the client's continuation timeout (20 s). Bound it: the close
        // frame has already been sent, so the broker requeues unacknowledged messages regardless.
        var closing = Task.WhenAll(_consumers.Select(c => DisposeChannelAsync(c.Channel)));
        _consumers.Clear();
        try
        {
            await closing.WaitAsync(ChannelCloseTimeout).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            Log.ChannelCloseTimedOut(_logger, _queue);
        }
    }

    private async Task DisposeChannelAsync(IChannel channel)
    {
        try
        {
            await channel.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Log.ChannelCloseError(_logger, ex, _queue);
        }
    }

    private MessageContext CreateContext(IReadOnlyBasicProperties properties, bool redelivered) => new()
    {
        Destination = _queue,
        MessageId = properties.MessageId,
        CorrelationId = properties.CorrelationId,
        SentAt = properties.IsTimestampPresent() ? DateTimeOffset.FromUnixTimeSeconds(properties.Timestamp.UnixTime) : null,
        Redelivered = redelivered,
        Headers = properties.Headers is { Count: > 0 } headers ? ConvertHeaders(headers) : new Dictionary<string, string>(0),
    };

    // AMQP header values arrive as byte[] (strings), numbers, timestamps or nested tables; expose the scalar ones as strings.
    private static Dictionary<string, string> ConvertHeaders(IDictionary<string, object?> headers)
    {
        var result = new Dictionary<string, string>(headers.Count, StringComparer.Ordinal);
        foreach (var (name, value) in headers)
        {
            var text = value switch
            {
                byte[] bytes => Encoding.UTF8.GetString(bytes),
                string s => s,
                AmqpTimestamp ts => ts.UnixTime.ToString(CultureInfo.InvariantCulture),
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                bool b => b ? "true" : "false",
                _ => null,
            };

            if (text is not null)
            {
                result[name] = text;
            }
        }

        return result;
    }

    private static string Truncate(string value) =>
        value.Length <= MaxHeaderMessageLength ? value : value[..MaxHeaderMessageLength];

    private sealed class Consumer(RabbitMqSubscription<TMessage> owner, IChannel channel) : AsyncDefaultBasicConsumer(channel)
    {
        public override Task HandleBasicDeliverAsync(
            string consumerTag,
            ulong deliveryTag,
            bool redelivered,
            string exchange,
            string routingKey,
            IReadOnlyBasicProperties properties,
            ReadOnlyMemory<byte> body,
            CancellationToken cancellationToken = default) =>
            // The body is owned by the client and only valid until this task completes;
            // everything (including dead-lettering) happens before then.
            owner.ProcessAsync(Channel, deliveryTag, redelivered, properties, body);
    }
}
