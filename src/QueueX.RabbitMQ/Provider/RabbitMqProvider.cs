using System.Text;
using System.Text.Json;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.RabbitMQ.Publisher;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace QueueX.RabbitMQ.Provider;

internal sealed class RabbitMqProvider : IQueueProvider
{
    private readonly IConnection _connection;
    private readonly QueueOptions _options;

    public RabbitMqProvider(QueueOptions options,IConnection? connection = null)
    {
        _options = options;
        _connection = connection ?? new ConnectionFactory
        {
            HostName = options.Host,
            Port = options.Port,
            UserName = options.User,
            Password = options.Password,
        }.CreateConnectionAsync().GetAwaiter().GetResult();
    }

    public QueueProvider Provider => QueueProvider.RabbitMq;

    public IMessagePublisher CreatePublisher() => new RabbitMqPublisher(_connection);

    public Task RegisterConsumer<T>(string queueOrTopic, IMessageConsumer<T> consumer)
    {
        return RegisterConsumerInternal(queueOrTopic, consumer);
    }

    private async Task RegisterConsumerInternal<T>(string queueOrTopic, IMessageConsumer<T> consumer)
    {
        var channel = await _connection.CreateChannelAsync().ConfigureAwait(false);
        await channel.QueueDeclareAsync(
            queue: queueOrTopic,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: null).ConfigureAwait(false);

        var asyncConsumer = new AsyncEventingBasicConsumer(channel);
        asyncConsumer.ReceivedAsync += async (sender, ea) =>
        {
            try
            {
                var json = Encoding.UTF8.GetString(ea.Body.ToArray());
                var message = JsonSerializer.Deserialize<T>(json);
                if (message is not null)
                {
                    await consumer.HandleAsync(message).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error while processing message: {ex}");
            }
        };
        
        await channel.BasicConsumeAsync(
            queue: queueOrTopic,
            autoAck: true,
            consumer: asyncConsumer).ConfigureAwait(false);
    }
}