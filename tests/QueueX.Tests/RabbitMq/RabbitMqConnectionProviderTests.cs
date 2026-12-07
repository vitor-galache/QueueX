using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using QueueX.RabbitMQ.Configuration;
using QueueX.RabbitMQ.Connection;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace QueueX.Tests.RabbitMq;

public class RabbitMqConnectionProviderTests
{
    private static RabbitMqConnectionProvider CreateProvider(Mock<IConnectionFactory> factory, int retries = 3) =>
        new(new RabbitMqOptions { ConnectionRetryCount = retries }, NullLogger<RabbitMqConnectionProvider>.Instance, factory.Object)
        {
            RetryBaseDelay = TimeSpan.Zero,
        };

    private static Mock<IConnection> OpenConnection()
    {
        var connection = new Mock<IConnection>();
        connection.SetupGet(c => c.Endpoint).Returns(new AmqpTcpEndpoint("localhost"));
        return connection;
    }

    [Fact]
    public async Task Retries_until_the_broker_is_reachable()
    {
        var connection = OpenConnection();
        var factory = new Mock<IConnectionFactory>();
        factory.SetupSequence(f => f.CreateConnectionAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new BrokerUnreachableException(new IOException("down")))
            .ThrowsAsync(new BrokerUnreachableException(new IOException("down")))
            .ReturnsAsync(connection.Object);

        await using var provider = CreateProvider(factory);

        var result = await provider.GetConnectionAsync(TestContext.Current.CancellationToken);

        Assert.Same(connection.Object, result);
        factory.Verify(f => f.CreateConnectionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    [Fact]
    public async Task Gives_up_after_the_configured_retries()
    {
        var factory = new Mock<IConnectionFactory>();
        factory.Setup(f => f.CreateConnectionAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new BrokerUnreachableException(new IOException("down")));

        await using var provider = CreateProvider(factory, retries: 2);

        await Assert.ThrowsAsync<BrokerUnreachableException>(() =>
            provider.GetConnectionAsync(TestContext.Current.CancellationToken).AsTask());
        factory.Verify(f => f.CreateConnectionAsync(It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    [Fact]
    public async Task Concurrent_callers_share_a_single_connection()
    {
        var connection = OpenConnection();
        var factory = new Mock<IConnectionFactory>();
        factory.Setup(f => f.CreateConnectionAsync(It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                await Task.Delay(50);
                return connection.Object;
            });

        await using var provider = CreateProvider(factory);

        var results = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(_ => provider.GetConnectionAsync(TestContext.Current.CancellationToken).AsTask()));

        Assert.All(results, r => Assert.Same(connection.Object, r));
        factory.Verify(f => f.CreateConnectionAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Dispose_closes_the_connection_and_blocks_further_use()
    {
        var connection = OpenConnection();
        var factory = new Mock<IConnectionFactory>();
        factory.Setup(f => f.CreateConnectionAsync(It.IsAny<CancellationToken>())).ReturnsAsync(connection.Object);
        var provider = CreateProvider(factory);
        await provider.GetConnectionAsync(TestContext.Current.CancellationToken);

        await provider.DisposeAsync();
        await provider.DisposeAsync(); // idempotent

        connection.Verify(c => c.DisposeAsync(), Times.Once);
        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            CreateProviderDisposedCall(factory));
    }

    private static async Task CreateProviderDisposedCall(Mock<IConnectionFactory> factory)
    {
        var provider = CreateProvider(factory);
        await provider.DisposeAsync();
        await provider.GetConnectionAsync(CancellationToken.None);
    }

    [Fact]
    public void Factory_maps_options_and_enables_recovery()
    {
        var factory = RabbitMqConnectionProvider.CreateFactory(new RabbitMqOptions
        {
            Host = "broker",
            Port = 5673,
            User = "app",
            Password = "secret",
            VirtualHost = "orders",
            ClientName = "billing",
        });

        Assert.Equal("broker", factory.HostName);
        Assert.Equal(5673, factory.Port);
        Assert.Equal("app", factory.UserName);
        Assert.Equal("orders", factory.VirtualHost);
        Assert.Equal("billing", factory.ClientProvidedName);
        Assert.True(factory.AutomaticRecoveryEnabled);
        Assert.True(factory.TopologyRecoveryEnabled);
    }

    [Fact]
    public void Connection_string_overrides_individual_settings()
    {
        var factory = RabbitMqConnectionProvider.CreateFactory(new RabbitMqOptions
        {
            ConnectionString = "amqp://app:secret@broker.internal:5673/orders",
            Host = "ignored",
        });

        Assert.Equal("broker.internal", factory.HostName);
        Assert.Equal(5673, factory.Port);
        Assert.Equal("app", factory.UserName);
        Assert.Equal("secret", factory.Password);
        Assert.Equal("orders", factory.VirtualHost);
    }
}
