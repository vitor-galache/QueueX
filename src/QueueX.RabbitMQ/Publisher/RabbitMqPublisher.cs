using System.Collections.Concurrent;
using System.Diagnostics;
using QueueX.Contracts;
using QueueX.RabbitMQ.Configuration;
using QueueX.RabbitMQ.Connection;
using QueueX.RabbitMQ.Serialization;
using QueueX.RabbitMQ.Topology;
using QueueX.Serialization;
using RabbitMQ.Client;

namespace QueueX.RabbitMQ.Publisher;

/// <summary>
/// Thread-safe publisher backed by a bounded pool of channels. Each publish leases a channel exclusively,
/// so channels are never shared between concurrent callers, and channels are reused instead of being
/// opened and closed per message.
/// </summary>
internal sealed class RabbitMqPublisher : IMessagePublisher, IAsyncDisposable
{
    /// <summary>Upper bound of unconfirmed messages per batch chunk.</summary>
    internal const int BatchWindow = 256;

    private readonly RabbitMqConnectionProvider _connections;
    private readonly IMessageSerializer _serializer;
    private readonly CreateChannelOptions _channelOptions;
    private readonly bool _mandatory;
    private readonly SemaphoreSlim _slots;
    private readonly ConcurrentQueue<IChannel> _idle = new();
    private readonly ConcurrentDictionary<string, bool> _declaredQueues = new(StringComparer.Ordinal);
    private int _disposed;

    public RabbitMqPublisher(RabbitMqConnectionProvider connections, RabbitMqOptions options, IMessageSerializer serializer)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(options.PublisherChannelPoolSize, 1, nameof(options.PublisherChannelPoolSize));

        _connections = connections;
        _serializer = serializer;
        _channelOptions = new CreateChannelOptions(
            publisherConfirmationsEnabled: options.PublisherConfirms,
            publisherConfirmationTrackingEnabled: options.PublisherConfirms);

        // Unroutable messages can only be reported back to the caller when confirmations are tracked.
        _mandatory = options.PublisherConfirms;
        _slots = new SemaphoreSlim(options.PublisherChannelPoolSize, options.PublisherChannelPoolSize);
    }

    public ValueTask PublishAsync<TMessage>(TMessage message, string destination, CancellationToken cancellationToken = default) =>
        PublishAsync(message, destination, properties: null, cancellationToken);

    public ValueTask PublishAsync<TMessage>(TMessage message, string destination, PublishProperties? properties, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);

        // Serialize before leasing a channel so the lease is held only for network I/O.
        var body = Serialize(message);
        var basicProperties = CreateProperties(properties);
        return WithChannelAsync(
            (channel, ct) => SendAsync(channel, destination, basicProperties, body, ct),
            destination,
            onNotSent: body.Dispose,
            cancellationToken);
    }

    public ValueTask PublishBatchAsync<TMessage>(IEnumerable<TMessage> messages, string destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);

        return WithChannelAsync(
            async (channel, ct) =>
            {
                // Pipeline up to BatchWindow publishes before awaiting their confirmations.
                var pending = new List<Task>(BatchWindow);
                try
                {
                    foreach (var message in messages)
                    {
                        pending.Add(SendAsync(channel, destination, CreateProperties(null), Serialize(message), ct).AsTask());
                        if (pending.Count == BatchWindow)
                        {
                            await Task.WhenAll(pending).ConfigureAwait(false);
                            pending.Clear();
                        }
                    }
                }
                catch
                {
                    // Observe whatever is still in flight before surfacing the original failure.
                    await Task.WhenAll(pending).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                    throw;
                }

                await Task.WhenAll(pending).ConfigureAwait(false);
            },
            destination,
            onNotSent: null,
            cancellationToken);
    }

    /// <remarks>Ownership of <paramref name="body"/> passes to the client, which returns it to the pool once written.</remarks>
    private ValueTask SendAsync(IChannel channel, string destination, BasicProperties properties, PooledBufferWriter body, CancellationToken cancellationToken) =>
        channel.BasicPublishAsync(string.Empty, destination, _mandatory, properties, body.WrittenMemory, body, cancellationToken);

    private PooledBufferWriter Serialize<TMessage>(TMessage message)
    {
        var body = new PooledBufferWriter();
        try
        {
            _serializer.Serialize(message, body);
            return body;
        }
        catch
        {
            body.Dispose();
            throw;
        }
    }

    private BasicProperties CreateProperties(PublishProperties? properties)
    {
        var basicProperties = new BasicProperties
        {
            Persistent = true,
            ContentType = _serializer.ContentType,
            MessageId = properties?.MessageId ?? Guid.CreateVersion7().ToString(),
            CorrelationId = properties?.CorrelationId,
            Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
        };

        Dictionary<string, object?>? amqpHeaders = null;
        if (properties?.Headers is { Count: > 0 } headers)
        {
            amqpHeaders = new Dictionary<string, object?>(headers.Count + 2, StringComparer.Ordinal);
            foreach (var (name, value) in headers)
            {
                amqpHeaders[name] = value;
            }
        }

        // Propagate the current trace (W3C traceparent/tracestate) so the consumer's span joins it,
        // whether or not RabbitMQ.Client's own tracing is enabled.
        if (Activity.Current is { } activity)
        {
            amqpHeaders ??= new Dictionary<string, object?>(2, StringComparer.Ordinal);
            DistributedContextPropagator.Current.Inject(activity, amqpHeaders, static (carrier, name, value) =>
                ((Dictionary<string, object?>)carrier!)[name] = value);
        }

        basicProperties.Headers = amqpHeaders;
        return basicProperties;
    }

    private async ValueTask WithChannelAsync(
        Func<IChannel, CancellationToken, ValueTask> send,
        string destination,
        Action? onNotSent,
        CancellationToken cancellationToken)
    {
        var sent = false;
        try
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
            await _slots.WaitAsync(cancellationToken).ConfigureAwait(false);
            IChannel? channel = null;
            try
            {
                channel = await RentAsync(cancellationToken).ConfigureAwait(false);
                await EnsureQueueAsync(channel, destination, cancellationToken).ConfigureAwait(false);
                sent = true;
                await send(channel, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                if (channel is not null)
                {
                    await ReturnAsync(channel).ConfigureAwait(false);
                }

                _slots.Release();
            }
        }
        finally
        {
            if (!sent)
            {
                onNotSent?.Invoke();
            }
        }
    }

    private async ValueTask<IChannel> RentAsync(CancellationToken cancellationToken)
    {
        while (_idle.TryDequeue(out var idle))
        {
            if (idle.IsOpen)
            {
                return idle;
            }

            await DisposeQuietlyAsync(idle).ConfigureAwait(false);
        }

        var connection = await _connections.GetConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await connection.CreateChannelAsync(_channelOptions, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask ReturnAsync(IChannel channel)
    {
        if (channel.IsOpen && Volatile.Read(ref _disposed) == 0)
        {
            _idle.Enqueue(channel);
        }
        else
        {
            await DisposeQuietlyAsync(channel).ConfigureAwait(false);
        }
    }

    // Declaring on first use means messages published before any consumer starts are not dropped.
    private async ValueTask EnsureQueueAsync(IChannel channel, string destination, CancellationToken cancellationToken)
    {
        if (_declaredQueues.ContainsKey(destination))
        {
            return;
        }

        await RabbitMqTopology.DeclareQueueAsync(channel, destination, cancellationToken).ConfigureAwait(false);
        _declaredQueues.TryAdd(destination, true);
    }

    private static async ValueTask DisposeQuietlyAsync(IChannel channel)
    {
        try
        {
            await channel.DisposeAsync().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A broken channel is being discarded; nothing useful to do with the error.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        while (_idle.TryDequeue(out var channel))
        {
            await DisposeQuietlyAsync(channel).ConfigureAwait(false);
        }
    }
}
