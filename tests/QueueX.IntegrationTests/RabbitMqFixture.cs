using QueueX.Configuration;
using QueueX.IntegrationTests;
using RabbitMQ.Client;
using Testcontainers.RabbitMq;

[assembly: AssemblyFixture(typeof(RabbitMqFixture))]

namespace QueueX.IntegrationTests;

/// <summary>One RabbitMQ container shared by every test in the assembly. Tests isolate themselves with unique queue names.</summary>
public sealed class RabbitMqFixture : IAsyncLifetime
{
    private readonly RabbitMqContainer _container = new RabbitMqBuilder("rabbitmq:4-alpine").Build();
    private IConnection? _connection;

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        _connection = await new ConnectionFactory { Uri = new Uri(_container.GetConnectionString()) }.CreateConnectionAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        await _container.DisposeAsync();
    }

    public void Configure(QueueOptions options)
    {
        var uri = new Uri(_container.GetConnectionString());
        var credentials = Uri.UnescapeDataString(uri.UserInfo).Split(':', 2);
        options.Host = uri.Host;
        options.Port = uri.Port;
        options.User = credentials[0];
        options.Password = credentials[1];
        options.ConnectionRetryCount = 0;
    }

    /// <summary>Ready (not unacknowledged) message count, or -1 if the queue does not exist.</summary>
    public async Task<uint> MessageCountAsync(string queue)
    {
        await using var channel = await _connection!.CreateChannelAsync();
        var ok = await channel.QueueDeclarePassiveAsync(queue);
        return ok.MessageCount;
    }

    public async Task<BasicGetResult?> GetAsync(string queue)
    {
        await using var channel = await _connection!.CreateChannelAsync();
        return await channel.BasicGetAsync(queue, autoAck: true);
    }

    public async Task PublishRawAsync(string queue, byte[] body)
    {
        await using var channel = await _connection!.CreateChannelAsync();
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false);
        await channel.BasicPublishAsync(string.Empty, queue, body);
    }
}
