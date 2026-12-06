using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using QueueX.Contracts;
using QueueX.Extensions;

namespace QueueX.Tests.Core;

public class AddQueueConsumerTests
{
    [Fact]
    public async Task Same_consumer_registered_for_two_queues_creates_two_hosted_services()
    {
        var services = new ServiceCollection();
        services.AddSingleton(Mock.Of<IQueueProvider>());

        services.AddQueueConsumer<TestConsumer, TestMessage>("queue-a");
        services.AddQueueConsumer<TestConsumer, TestMessage>("queue-b");

        await using var provider = services.BuildServiceProvider();
        Assert.Equal(2, provider.GetServices<IHostedService>().Count());
    }

    [Fact]
    public void Consumer_is_registered_as_scoped()
    {
        var services = new ServiceCollection();

        services.AddQueueConsumer<TestConsumer, TestMessage>("queue");

        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(TestConsumer));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Blank_queue_name_is_rejected(string queue)
    {
        var services = new ServiceCollection();

        Assert.ThrowsAny<ArgumentException>(() => services.AddQueueConsumer<TestConsumer, TestMessage>(queue));
    }

    [Fact]
    public void Invalid_consumer_options_are_rejected_at_registration()
    {
        var services = new ServiceCollection();

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            services.AddQueueConsumer<TestConsumer, TestMessage>("queue", o => o.Concurrency = 0));
    }
}
