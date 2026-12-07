using System.Text;
using System.Text.Json;
using QueueX.Contracts;
using RabbitMQ.Client;

namespace QueueX.RabbitMQ.Publisher;

internal sealed class RabbitMqPublisher : IMessagePublisher
{
    private readonly IConnection _connection;
    public RabbitMqPublisher(IConnection connection)
    {
        _connection = connection;
    }

    public async Task PublishAsync<T>(T message, string destination)
    {
        var channel = await _connection.CreateChannelAsync().ConfigureAwait(false);
        await using var _ = channel.ConfigureAwait(false);

        var json = JsonSerializer.Serialize(message);
        var body = Encoding.UTF8.GetBytes(json);
        
        var props = new BasicProperties
        {
            DeliveryMode = DeliveryModes.Persistent
        };

        await channel.BasicPublishAsync(
            exchange: "",
            routingKey: destination, 
            mandatory: false,
            basicProperties: props, 
            body: body).ConfigureAwait(false);
    }
}