using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using QueueX.Contracts;
using QueueX.Extensions;
using QueueX.Serialization;

namespace QueueX.Tests.Core;

public class QueueXBuilderTests
{
    private static IQueueProvider FakeProvider()
    {
        var provider = new Mock<IQueueProvider>();
        provider.SetupGet(p => p.Name).Returns("fake");
        provider.SetupGet(p => p.Publisher).Returns(Mock.Of<IMessagePublisher>());
        return provider.Object;
    }

    [Fact]
    public void Requires_a_provider()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddQueueX(_ => { }));
        Assert.Contains("UseRabbitMq", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Rejects_a_second_provider()
    {
        var services = new ServiceCollection();

        Assert.Throws<InvalidOperationException>(() => services.AddQueueX(x => x
            .UseProvider(_ => FakeProvider())
            .UseProvider(_ => FakeProvider())));
    }

    [Fact]
    public async Task Registers_publisher_serializer_and_consumers()
    {
        var services = new ServiceCollection();
        services.AddQueueX(x => x
            .UseProvider(_ => FakeProvider())
            .AddConsumer<TestConsumer, TestMessage>("a")
            .AddConsumer<TestConsumer, TestMessage>("b"));

        await using var provider = services.BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<IMessagePublisher>());
        Assert.IsType<SystemTextJsonMessageSerializer>(provider.GetRequiredService<IMessageSerializer>());
        Assert.Equal(2, provider.GetServices<IHostedService>().Count());
    }

    [Fact]
    public async Task Custom_serializer_replaces_the_default()
    {
        var custom = Mock.Of<IMessageSerializer>();
        var services = new ServiceCollection();
        services.AddQueueX(x => x.UseProvider(_ => FakeProvider()).UseSerializer(custom));

        await using var provider = services.BuildServiceProvider();

        Assert.Same(custom, provider.GetRequiredService<IMessageSerializer>());
    }

    [Fact]
    public async Task Message_context_outside_a_handler_explains_itself()
    {
        var services = new ServiceCollection();
        services.AddQueueX(x => x.UseProvider(_ => FakeProvider()));
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        var error = Assert.Throws<InvalidOperationException>(() => scope.ServiceProvider.GetRequiredService<MessageContext>());
        Assert.Contains("only available while", error.Message, StringComparison.Ordinal);
    }
}
