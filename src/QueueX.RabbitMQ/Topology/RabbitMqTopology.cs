using RabbitMQ.Client;

namespace QueueX.RabbitMQ.Topology;

internal static class RabbitMqTopology
{
    /// <summary>
    /// Declares a durable classic queue. Publishers and consumers use the same arguments so
    /// either side can create it first.
    /// </summary>
    public static Task DeclareQueueAsync(IChannel channel, string queue, CancellationToken cancellationToken) =>
        channel.QueueDeclareAsync(
            queue: queue,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken);
}
