using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using QueueX.Contracts;
using QueueX.Extensions;
using QueueX.RabbitMQ.Consumer;

namespace QueueX.IntegrationTests;

public class ConsumerReliabilityTests(RabbitMqFixture rabbit)
{
    private IHost BuildHost(string queue, Probe probe, Action<QueueX.Configuration.ConsumerOptions>? configure = null, TimeSpan? shutdownTimeout = null) =>
        TestHost.Build(rabbit, services =>
        {
            services.AddSingleton(probe);
            services.AddQueueConsumer<PingConsumer, Ping>(queue, o =>
            {
                o.RetryDelay = TimeSpan.FromMilliseconds(10);
                configure?.Invoke(o);
            });
        }, shutdownTimeout);

    [Fact(Timeout = 60_000)]
    public async Task Published_message_is_consumed_and_acknowledged()
    {
        var queue = TestHost.UniqueQueue();
        var probe = new Probe();
        using var host = BuildHost(queue, probe);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Ping(1), queue, TestContext.Current.CancellationToken);

        await TestHost.EventuallyAsync(() => Task.FromResult(probe.Handled.Count == 1));
        await host.StopAsync(TestContext.Current.CancellationToken);
        Assert.Equal(1, probe.Handled.Single().Id);
        Assert.Equal(0u, await rabbit.MessageCountAsync(queue));
    }

    [Fact(Timeout = 60_000)]
    public async Task Message_published_before_any_consumer_exists_is_not_lost()
    {
        var queue = TestHost.UniqueQueue();
        using (var publisherOnly = TestHost.Build(rabbit, _ => { }))
        {
            await publisherOnly.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Ping(7), queue, TestContext.Current.CancellationToken);
        }

        Assert.Equal(1u, await rabbit.MessageCountAsync(queue));

        var probe = new Probe();
        using var host = BuildHost(queue, probe);
        await host.StartAsync(TestContext.Current.CancellationToken);
        await TestHost.EventuallyAsync(() => Task.FromResult(probe.Handled.Count == 1));
        await host.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact(Timeout = 60_000)]
    public async Task Transient_failure_is_retried_and_then_succeeds()
    {
        var queue = TestHost.UniqueQueue();
        var probe = new Probe
        {
            Behaviour = (_, attempt, _) => attempt < 3 ? throw new InvalidOperationException("transient") : Task.CompletedTask,
        };
        using var host = BuildHost(queue, probe, o => o.MaxRetryAttempts = 3);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Ping(1), queue, TestContext.Current.CancellationToken);

        await TestHost.EventuallyAsync(() => Task.FromResult(probe.Handled.Count == 1));
        await host.StopAsync(TestContext.Current.CancellationToken);
        Assert.Equal(3, probe.Attempts[1]);
        Assert.Equal(0u, await rabbit.MessageCountAsync(queue + ".dlq"));
    }

    [Fact(Timeout = 60_000)]
    public async Task Persistent_failure_is_dead_lettered_with_diagnostic_headers()
    {
        var queue = TestHost.UniqueQueue();
        var probe = new Probe { Behaviour = (_, _, _) => throw new InvalidOperationException("boom") };
        using var host = BuildHost(queue, probe, o => o.MaxRetryAttempts = 2);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Ping(42), queue, TestContext.Current.CancellationToken);

        await TestHost.EventuallyAsync(async () => await rabbit.MessageCountAsync(queue + ".dlq") == 1);
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, probe.Attempts[42]);
        Assert.Equal(0u, await rabbit.MessageCountAsync(queue));

        var dead = await rabbit.GetAsync(queue + ".dlq");
        Assert.NotNull(dead);
        Assert.Contains("42", Encoding.UTF8.GetString(dead.Body.Span), StringComparison.Ordinal);
        var headers = dead.BasicProperties.Headers!;
        Assert.Equal(queue, Encoding.UTF8.GetString((byte[])headers[DeadLetterHeaders.OriginalQueue]!));
        Assert.Equal(typeof(InvalidOperationException).FullName, Encoding.UTF8.GetString((byte[])headers[DeadLetterHeaders.ExceptionType]!));
        Assert.Equal("boom", Encoding.UTF8.GetString((byte[])headers[DeadLetterHeaders.ExceptionMessage]!));
    }

    [Fact(Timeout = 60_000)]
    public async Task Malformed_payload_is_dead_lettered_without_invoking_the_consumer()
    {
        var queue = TestHost.UniqueQueue();
        var probe = new Probe();
        using var host = BuildHost(queue, probe);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await rabbit.PublishRawAsync(queue, "not json"u8.ToArray());

        await TestHost.EventuallyAsync(async () => await rabbit.MessageCountAsync(queue + ".dlq") == 1);
        await host.StopAsync(TestContext.Current.CancellationToken);
        Assert.Empty(probe.Attempts);
    }

    [Fact(Timeout = 60_000)]
    public async Task Without_dead_lettering_a_failed_message_is_rejected_and_dropped()
    {
        var queue = TestHost.UniqueQueue();
        var probe = new Probe { Behaviour = (_, _, _) => throw new InvalidOperationException("boom") };
        using var host = BuildHost(queue, probe, o =>
        {
            o.MaxRetryAttempts = 0;
            o.DeadLetterEnabled = false;
        });
        await host.StartAsync(TestContext.Current.CancellationToken);

        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Ping(1), queue, TestContext.Current.CancellationToken);

        await TestHost.EventuallyAsync(() => Task.FromResult(probe.Attempts.ContainsKey(1)));
        await host.StopAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0u, await rabbit.MessageCountAsync(queue));
        await Assert.ThrowsAnyAsync<Exception>(() => rabbit.MessageCountAsync(queue + ".dlq"));
    }

    [Fact(Timeout = 60_000)]
    public async Task Shutdown_waits_for_in_flight_messages_to_complete()
    {
        var queue = TestHost.UniqueQueue();
        var started = new TaskCompletionSource();
        var probe = new Probe
        {
            Behaviour = async (_, _, _) =>
            {
                started.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(1), CancellationToken.None);
            },
        };
        using var host = BuildHost(queue, probe);
        await host.StartAsync(TestContext.Current.CancellationToken);
        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Ping(1), queue, TestContext.Current.CancellationToken);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Single(probe.Handled);
        Assert.Equal(0u, await rabbit.MessageCountAsync(queue));
    }

    [Fact(Timeout = 60_000)]
    public async Task Shutdown_timeout_cancels_the_handler_and_requeues_the_message()
    {
        var queue = TestHost.UniqueQueue();
        var started = new TaskCompletionSource();
        var probe = new Probe
        {
            Behaviour = async (_, _, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(Timeout.Infinite, ct);
            },
        };
        using var host = BuildHost(queue, probe, shutdownTimeout: TimeSpan.FromMilliseconds(300));
        await host.StartAsync(TestContext.Current.CancellationToken);
        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Ping(1), queue, TestContext.Current.CancellationToken);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Empty(probe.Handled);
        await TestHost.EventuallyAsync(async () => await rabbit.MessageCountAsync(queue) == 1);
    }

    [Fact(Timeout = 60_000)]
    public async Task Shutdown_completes_even_if_a_handler_ignores_cancellation()
    {
        var queue = TestHost.UniqueQueue();
        var started = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var probe = new Probe
        {
            Behaviour = async (_, _, _) =>
            {
                started.TrySetResult();
                await release.Task; // ignores the cancellation token
            },
        };
        using var host = BuildHost(queue, probe, shutdownTimeout: TimeSpan.FromMilliseconds(300));
        await host.StartAsync(TestContext.Current.CancellationToken);
        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Ping(1), queue, TestContext.Current.CancellationToken);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        await host.StopAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        release.TrySetResult();

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(10), $"Shutdown took {stopwatch.Elapsed}.");
        await TestHost.EventuallyAsync(async () => await rabbit.MessageCountAsync(queue) == 1);
    }

    [Fact(Timeout = 60_000)]
    public async Task Concurrency_processes_messages_in_parallel()
    {
        var queue = TestHost.UniqueQueue();
        var probe = new Probe { Behaviour = (_, _, ct) => Task.Delay(300, ct) };
        using var host = BuildHost(queue, probe, o => o.Concurrency = 4);
        await host.StartAsync(TestContext.Current.CancellationToken);
        var publisher = host.Services.GetRequiredService<IMessagePublisher>();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => publisher.PublishAsync(new Ping(i), queue, TestContext.Current.CancellationToken).AsTask()));

        await TestHost.EventuallyAsync(() => Task.FromResult(probe.Handled.Count == 8));
        await host.StopAsync(TestContext.Current.CancellationToken);
        Assert.True(probe.MaxConcurrent > 1, $"Expected parallel processing, max concurrency observed was {probe.MaxConcurrent}.");
        Assert.True(probe.MaxConcurrent <= 4);
    }
}
