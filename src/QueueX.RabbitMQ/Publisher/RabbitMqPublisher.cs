using System.Collections.Concurrent;
using System.Text.Json;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.RabbitMQ.Connection;
using QueueX.RabbitMQ.Topology;
using RabbitMQ.Client;

namespace QueueX.RabbitMQ.Publisher;

internal sealed class RabbitMqPublisher : IMessagePublisher
{
    private static readonly CreateChannelOptions ChannelOptions = new(
        publisherConfirmationsEnabled: true,
        publisherConfirmationTrackingEnabled: true);

    private readonly RabbitMqConnectionProvider _connections;
    private readonly JsonSerializerOptions _serializerOptions;
    private readonly ConcurrentDictionary<string, bool> _declaredQueues = new(StringComparer.Ordinal);

    public RabbitMqPublisher(RabbitMqConnectionProvider connections, QueueOptions options)
    {
        _connections = connections;
        _serializerOptions = options.JsonSerializerOptions;
    }

    public async ValueTask PublishAsync<TMessage>(TMessage message, string destination, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);

        var body = JsonSerializer.SerializeToUtf8Bytes(message, _serializerOptions);
        var connection = await _connections.GetConnectionAsync(cancellationToken).ConfigureAwait(false);

        var channel = await connection.CreateChannelAsync(ChannelOptions, cancellationToken).ConfigureAwait(false);
        await using (channel.ConfigureAwait(false))
        {
            // Declaring on first use means messages published before any consumer starts are not dropped.
            if (!_declaredQueues.ContainsKey(destination))
            {
                await RabbitMqTopology.DeclareQueueAsync(channel, destination, cancellationToken).ConfigureAwait(false);
                _declaredQueues.TryAdd(destination, true);
            }

            var properties = new BasicProperties
            {
                Persistent = true,
                ContentType = "application/json",
            };

            // mandatory + confirmations: an unroutable message throws instead of being silently dropped.
            await channel
                .BasicPublishAsync(string.Empty, destination, mandatory: true, properties, body, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
