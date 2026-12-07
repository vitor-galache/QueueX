using Microsoft.Extensions.DependencyInjection;
using Moq;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.Services;

namespace QueueX.Tests.Core;

public class QueueConsumerHostedServiceTests
{
    [Fact]
    public async Task Each_message_is_handled_in_its_own_scope()
    {
        var services = new ServiceCollection();
        services.AddScoped<MessageContextAccessor>();
        services.AddScoped<ScopedDependency>();
        services.AddScoped<RecordingConsumer>();
        services.AddSingleton(new List<RecordingConsumer>());
        await using var provider = services.BuildServiceProvider();

        var hostedService = new QueueConsumerHostedService<RecordingConsumer, TestMessage>(
            Mock.Of<IQueueProvider>(), provider.GetRequiredService<IServiceScopeFactory>(), "queue", new ConsumerOptions());

        await hostedService.HandleAsync(new TestMessage("1"), Context(), TestContext.Current.CancellationToken);
        await hostedService.HandleAsync(new TestMessage("2"), Context(), TestContext.Current.CancellationToken);

        var handled = provider.GetRequiredService<List<RecordingConsumer>>();
        Assert.Equal(2, handled.Count);
        Assert.NotSame(handled[0], handled[1]);
        Assert.NotSame(handled[0].Dependency, handled[1].Dependency);
        Assert.All(handled, c => Assert.True(c.Dependency.Disposed));
    }

    [Fact]
    public async Task Start_subscribes_and_stop_drains_the_subscription()
    {
        var subscription = new Mock<IConsumerSubscription>();
        var queueProvider = new Mock<IQueueProvider>();
        var options = new ConsumerOptions { Concurrency = 3 };
        queueProvider
            .Setup(p => p.SubscribeAsync("orders", It.IsAny<MessageHandler<TestMessage>>(), options, It.IsAny<CancellationToken>()))
            .ReturnsAsync(subscription.Object);

        var hostedService = new QueueConsumerHostedService<TestConsumer, TestMessage>(
            queueProvider.Object, Mock.Of<IServiceScopeFactory>(), "orders", options);

        await hostedService.StartAsync(TestContext.Current.CancellationToken);
        await hostedService.StopAsync(TestContext.Current.CancellationToken);

        queueProvider.VerifyAll();
        subscription.Verify(s => s.StopAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Stop_before_start_is_a_no_op()
    {
        var hostedService = new QueueConsumerHostedService<TestConsumer, TestMessage>(
            Mock.Of<IQueueProvider>(), Mock.Of<IServiceScopeFactory>(), "orders", new ConsumerOptions());

        await hostedService.StopAsync(TestContext.Current.CancellationToken);
        await hostedService.DisposeAsync();
    }

    [Fact]
    public async Task Message_context_is_injectable_into_the_consumer()
    {
        var services = new ServiceCollection();
        services.AddScoped<MessageContextAccessor>();
        services.AddScoped(sp => sp.GetRequiredService<MessageContextAccessor>().Context!);
        services.AddScoped<ContextCapturingConsumer>();
        services.AddSingleton(new List<MessageContext>());
        await using var provider = services.BuildServiceProvider();
        var hostedService = new QueueConsumerHostedService<ContextCapturingConsumer, TestMessage>(
            Mock.Of<IQueueProvider>(), provider.GetRequiredService<IServiceScopeFactory>(), "orders", new ConsumerOptions());
        var context = Context() with { MessageId = "m-1", CorrelationId = "c-1", Attempt = 2 };

        await hostedService.HandleAsync(new TestMessage("x"), context, TestContext.Current.CancellationToken);

        Assert.Same(context, Assert.Single(provider.GetRequiredService<List<MessageContext>>()));
    }

    private static MessageContext Context() => new() { Destination = "orders" };

    public sealed class ContextCapturingConsumer(MessageContext context, List<MessageContext> seen) : IMessageConsumer<TestMessage>
    {
        public ValueTask HandleAsync(TestMessage message, CancellationToken cancellationToken)
        {
            seen.Add(context);
            return ValueTask.CompletedTask;
        }
    }

    public sealed class ScopedDependency : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }

    public sealed class RecordingConsumer(ScopedDependency dependency, List<RecordingConsumer> handled) : IMessageConsumer<TestMessage>
    {
        public ScopedDependency Dependency { get; } = dependency;

        public ValueTask HandleAsync(TestMessage message, CancellationToken cancellationToken)
        {
            handled.Add(this);
            return ValueTask.CompletedTask;
        }
    }
}
