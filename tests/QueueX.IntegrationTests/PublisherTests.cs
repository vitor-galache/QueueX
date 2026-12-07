using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using QueueX.Contracts;
using QueueX.Extensions;
using QueueX.RabbitMQ.Configuration;
using QueueX.RabbitMQ.Extensions;

namespace QueueX.IntegrationTests;

public class PublisherTests(RabbitMqFixture rabbit)
{
    private (ServiceProvider Services, IMessagePublisher Publisher) Create(Action<RabbitMqOptions>? configure = null)
    {
        var services = new ServiceCollection().AddQueueX(queuex => queuex.UseRabbitMq(o =>
        {
            rabbit.Configure(o);
            configure?.Invoke(o);
        })).BuildServiceProvider();
        return (services, services.GetRequiredService<IMessagePublisher>());
    }

    [Fact(Timeout = 60_000)]
    public async Task Concurrent_publishes_beyond_the_pool_size_all_arrive()
    {
        var queue = TestHost.UniqueQueue();
        var (services, publisher) = Create(o => o.PublisherChannelPoolSize = 2);
        await using var _ = services;

        await Parallel.ForAsync(0, 500, new ParallelOptions { MaxDegreeOfParallelism = 32, CancellationToken = TestContext.Current.CancellationToken },
            async (i, ct) => await publisher.PublishAsync(new Ping(i), queue, ct));

        Assert.Equal(500u, await rabbit.MessageCountAsync(queue));
    }

    [Fact(Timeout = 60_000)]
    public async Task Batch_larger_than_the_confirmation_window_arrives_in_order()
    {
        var queue = TestHost.UniqueQueue();
        var (services, publisher) = Create();
        await using var _ = services;
        const int count = 600; // > RabbitMqPublisher.BatchWindow

        await publisher.PublishBatchAsync(Enumerable.Range(0, count).Select(i => new Ping(i)), queue, TestContext.Current.CancellationToken);

        Assert.Equal((uint)count, await rabbit.MessageCountAsync(queue));
        for (var i = 0; i < count; i++)
        {
            var message = await rabbit.GetAsync(queue);
            Assert.Equal(i, JsonSerializer.Deserialize<Ping>(message!.Body.Span)!.Id);
        }
    }

    [Fact(Timeout = 60_000)]
    public async Task Publishing_without_confirms_still_delivers()
    {
        var queue = TestHost.UniqueQueue();
        var (services, publisher) = Create(o => o.PublisherConfirms = false);
        await using var _ = services;

        await publisher.PublishBatchAsync(Enumerable.Range(0, 50).Select(i => new Ping(i)), queue, TestContext.Current.CancellationToken);
        await publisher.PublishAsync(new Ping(50), queue, TestContext.Current.CancellationToken);

        await TestHost.EventuallyAsync(async () => await rabbit.MessageCountAsync(queue) == 51);
    }

    [Fact(Timeout = 60_000)]
    public async Task Messages_carry_json_content_type_and_are_persistent()
    {
        var queue = TestHost.UniqueQueue();
        var (services, publisher) = Create();
        await using var _ = services;

        await publisher.PublishAsync(new Ping(1), queue, TestContext.Current.CancellationToken);

        var message = await rabbit.GetAsync(queue);
        Assert.Equal("application/json", message!.BasicProperties.ContentType);
        Assert.True(message.BasicProperties.Persistent);
    }

    [Fact(Timeout = 60_000)]
    public async Task Publishing_after_dispose_throws()
    {
        var (services, publisher) = Create();
        await publisher.PublishAsync(new Ping(1), TestHost.UniqueQueue(), TestContext.Current.CancellationToken);

        await services.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() =>
            publisher.PublishAsync(new Ping(2), TestHost.UniqueQueue(), TestContext.Current.CancellationToken).AsTask());
    }
}
