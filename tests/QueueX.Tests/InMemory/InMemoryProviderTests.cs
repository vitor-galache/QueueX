using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using QueueX.Builder;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.Diagnostics;
using QueueX.Extensions;
using QueueX.InMemory;

namespace QueueX.Tests.InMemory;

public sealed record Job(int Id);

/// <summary>Shared state between a test and its consumer.</summary>
public sealed class JobLog
{
    private int _current;
    private int _max;

    public ConcurrentQueue<(Job Job, MessageContext Context)> Handled { get; } = new();

    /// <summary>Runs inside the handler; throw to fail the attempt.</summary>
    public Func<Job, MessageContext, CancellationToken, Task> Behaviour { get; set; } = (_, _, _) => Task.CompletedTask;

    public int MaxConcurrent => Volatile.Read(ref _max);

    public async Task RunAsync(Job job, MessageContext context, CancellationToken ct)
    {
        var current = Interlocked.Increment(ref _current);
        int max;
        while ((max = Volatile.Read(ref _max)) < current && Interlocked.CompareExchange(ref _max, current, max) != max)
        {
        }

        try
        {
            await Behaviour(job, context, ct);
            Handled.Enqueue((job, context));
        }
        finally
        {
            Interlocked.Decrement(ref _current);
        }
    }
}

public sealed class JobConsumer(JobLog log, MessageContext context) : IMessageConsumer<Job>
{
    public async ValueTask HandleAsync(Job message, CancellationToken cancellationToken) =>
        await log.RunAsync(message, context, cancellationToken);
}

public class InMemoryProviderTests
{
    private static IHost Build(JobLog log, Action<ConsumerOptions>? options = null, Action<IQueueXBuilder>? more = null, TimeSpan? shutdownTimeout = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddSingleton(log);
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = shutdownTimeout ?? TimeSpan.FromSeconds(30));
        builder.Services.AddQueueX(queuex =>
        {
            queuex.UseInMemory().AddConsumer<JobConsumer, Job>("jobs", o =>
            {
                o.RetryDelay = TimeSpan.FromMilliseconds(1);
                options?.Invoke(o);
            });
            more?.Invoke(queuex);
        });
        return builder.Build();
    }

    [Fact(Timeout = 30_000)]
    public async Task Delivers_messages_with_their_metadata()
    {
        var log = new JobLog();
        using var host = Build(log);
        await host.StartAsync(TestContext.Current.CancellationToken);
        var publisher = host.Services.GetRequiredService<IMessagePublisher>();

        await publisher.PublishAsync(new Job(1), "jobs", new PublishProperties
        {
            MessageId = "m-1",
            CorrelationId = "c-1",
            Headers = new Dictionary<string, string> { ["tenant"] = "acme" },
        }, TestContext.Current.CancellationToken);
        await host.Services.GetRequiredService<InMemoryBroker>().WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        var (job, context) = Assert.Single(log.Handled);
        Assert.Equal(new Job(1), job);
        Assert.Equal("jobs", context.Destination);
        Assert.Equal("m-1", context.MessageId);
        Assert.Equal("c-1", context.CorrelationId);
        Assert.Equal("acme", context.Headers["tenant"]);
        Assert.Equal(1, context.Attempt);
        Assert.NotNull(context.SentAt);
    }

    [Fact(Timeout = 30_000)]
    public async Task Batches_are_delivered_in_order_with_one_consumer()
    {
        var log = new JobLog();
        using var host = Build(log);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await host.Services.GetRequiredService<IMessagePublisher>().PublishBatchAsync(Enumerable.Range(0, 100).Select(i => new Job(i)), "jobs", TestContext.Current.CancellationToken);
        await host.Services.GetRequiredService<InMemoryBroker>().WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(Enumerable.Range(0, 100), log.Handled.Select(h => h.Job.Id));
        Assert.Equal(100, log.Handled.Select(h => h.Context.MessageId).Distinct().Count());
    }

    [Fact(Timeout = 30_000)]
    public async Task Messages_published_before_start_are_not_lost()
    {
        var log = new JobLog();
        using var host = Build(log);
        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Job(7), "jobs", TestContext.Current.CancellationToken);

        await host.StartAsync(TestContext.Current.CancellationToken);
        await host.Services.GetRequiredService<InMemoryBroker>().WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(7, Assert.Single(log.Handled).Job.Id);
    }

    [Fact(Timeout = 30_000)]
    public async Task Failures_are_retried_with_incrementing_attempts()
    {
        var log = new JobLog { Behaviour = (_, c, _) => c.Attempt < 3 ? throw new InvalidOperationException("boom") : Task.CompletedTask };
        using var host = Build(log);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Job(1), "jobs", TestContext.Current.CancellationToken);
        var broker = host.Services.GetRequiredService<InMemoryBroker>();
        await broker.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, Assert.Single(log.Handled).Context.Attempt);
        Assert.Equal(0, broker.GetMessageCount("jobs.dlq"));
    }

    [Fact(Timeout = 30_000)]
    public async Task Exhausted_retries_move_the_message_to_the_dead_letter_queue()
    {
        var attempts = 0;
        var log = new JobLog { Behaviour = (_, _, _) => { Interlocked.Increment(ref attempts); throw new InvalidOperationException("always"); } };
        using var host = Build(log, o => o.MaxRetryAttempts = 2);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Job(1), "jobs", new PublishProperties { MessageId = "m-dead" }, TestContext.Current.CancellationToken);
        var broker = host.Services.GetRequiredService<InMemoryBroker>();
        await broker.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(3, attempts);
        var dead = Assert.Single(broker.Drain("jobs.dlq"));
        Assert.Equal("m-dead", dead.MessageId);
        Assert.Equal("jobs", dead.Headers[DeadLetterHeaders.OriginalQueue]);
        Assert.Equal(typeof(InvalidOperationException).FullName, dead.Headers[DeadLetterHeaders.ExceptionType]);
        Assert.Equal("always", dead.Headers[DeadLetterHeaders.ExceptionMessage]);
        Assert.True(long.TryParse(dead.Headers[DeadLetterHeaders.FailedAt], out _));
    }

    [Fact(Timeout = 30_000)]
    public async Task Undeserializable_payloads_are_dead_lettered_without_retries()
    {
        var log = new JobLog();
        using var host = Build(log);
        await host.StartAsync(TestContext.Current.CancellationToken);

        // A JSON string cannot be read as a Job.
        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync("not a job", "jobs", TestContext.Current.CancellationToken);
        var broker = host.Services.GetRequiredService<InMemoryBroker>();
        await broker.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Empty(log.Handled);
        Assert.Equal(1, broker.GetMessageCount("jobs.dlq"));
    }

    [Fact(Timeout = 30_000)]
    public async Task Failures_are_dropped_when_dead_lettering_is_disabled()
    {
        var log = new JobLog { Behaviour = (_, _, _) => throw new InvalidOperationException() };
        using var host = Build(log, o => { o.MaxRetryAttempts = 0; o.DeadLetterEnabled = false; });
        await host.StartAsync(TestContext.Current.CancellationToken);

        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Job(1), "jobs", TestContext.Current.CancellationToken);
        var broker = host.Services.GetRequiredService<InMemoryBroker>();
        await broker.WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.DoesNotContain("jobs.dlq", broker.Queues);
        Assert.Equal(0, broker.GetMessageCount("jobs"));
    }

    [Fact(Timeout = 30_000)]
    public async Task Concurrency_is_honoured()
    {
        var log = new JobLog { Behaviour = (_, _, ct) => Task.Delay(50, ct) };
        using var host = Build(log, o => o.Concurrency = 4);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await host.Services.GetRequiredService<IMessagePublisher>().PublishBatchAsync(Enumerable.Range(0, 12).Select(i => new Job(i)), "jobs", TestContext.Current.CancellationToken);
        await host.Services.GetRequiredService<InMemoryBroker>().WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Equal(12, log.Handled.Count);
        Assert.Equal(4, log.MaxConcurrent);
    }

    [Fact(Timeout = 30_000)]
    public async Task Shutdown_waits_for_in_flight_messages()
    {
        var started = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var log = new JobLog { Behaviour = (_, _, _) => { started.TrySetResult(); return release.Task; } };
        using var host = Build(log);
        await host.StartAsync(TestContext.Current.CancellationToken);
        var broker = host.Services.GetRequiredService<InMemoryBroker>();

        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Job(1), "jobs", TestContext.Current.CancellationToken);
        await started.Task.WaitAsync(TestContext.Current.CancellationToken);
        var stopping = host.StopAsync(TestContext.Current.CancellationToken);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.False(stopping.IsCompleted);

        release.SetResult();
        await stopping;
        Assert.Single(log.Handled);
        Assert.Equal(0, broker.GetMessageCount("jobs"));
    }

    [Fact(Timeout = 30_000)]
    public async Task Handlers_cancelled_by_the_shutdown_timeout_are_requeued()
    {
        var started = new TaskCompletionSource();
        var log = new JobLog { Behaviour = async (_, _, ct) => { started.TrySetResult(); await Task.Delay(Timeout.Infinite, ct); } };
        using var host = Build(log, shutdownTimeout: TimeSpan.FromMilliseconds(200));
        await host.StartAsync(TestContext.Current.CancellationToken);

        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Job(1), "jobs", TestContext.Current.CancellationToken);
        await started.Task.WaitAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        var requeued = Assert.Single(host.Services.GetRequiredService<InMemoryBroker>().Drain("jobs"));
        Assert.True(requeued.Redelivered);
    }

    [Fact(Timeout = 30_000)]
    public async Task Shutdown_completes_even_if_a_handler_ignores_cancellation()
    {
        var started = new TaskCompletionSource();
        var never = new TaskCompletionSource();
        var log = new JobLog { Behaviour = (_, _, _) => { started.TrySetResult(); return never.Task; } };
        using var host = Build(log, shutdownTimeout: TimeSpan.FromMilliseconds(200));
        await host.StartAsync(TestContext.Current.CancellationToken);

        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Job(1), "jobs", TestContext.Current.CancellationToken);
        await started.Task.WaitAsync(TestContext.Current.CancellationToken);
        var watch = Stopwatch.StartNew();
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(10));
        never.SetResult();
    }

    [Fact(Timeout = 30_000)]
    public async Task Competing_consumers_share_a_queue()
    {
        var log = new JobLog();
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddSingleton(log);
        builder.Services.AddQueueX(q => q.UseInMemory()
            .AddConsumer<JobConsumer, Job>("jobs")
            .AddConsumer<JobConsumer, Job>("jobs"));
        using var host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);

        await host.Services.GetRequiredService<IMessagePublisher>().PublishBatchAsync(Enumerable.Range(0, 50).Select(i => new Job(i)), "jobs", TestContext.Current.CancellationToken);
        await host.Services.GetRequiredService<InMemoryBroker>().WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        // Each message is handled exactly once, not once per consumer.
        Assert.Equal(Enumerable.Range(0, 50), log.Handled.Select(h => h.Job.Id).Order());
    }

    [Fact(Timeout = 30_000)]
    public async Task Trace_continues_from_publisher_to_consumer()
    {
        var spans = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == QueueXDiagnostics.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);

        var queue = $"traced-{Guid.NewGuid():N}";
        var log = new JobLog();
        var builder = Host.CreateApplicationBuilder();
        builder.Services.AddSingleton(log);
        builder.Services.AddQueueX(q => q.UseInMemory().AddConsumer<JobConsumer, Job>(queue));
        using var host = builder.Build();
        await host.StartAsync(TestContext.Current.CancellationToken);

        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Job(1), queue, TestContext.Current.CancellationToken);
        await host.Services.GetRequiredService<InMemoryBroker>().WaitUntilIdleAsync(TestContext.Current.CancellationToken);
        await host.StopAsync(TestContext.Current.CancellationToken);

        var send = Assert.Single(spans, s => s.DisplayName == $"send {queue}");
        var process = Assert.Single(spans, s => s.DisplayName == $"process {queue}");
        Assert.Equal(send.TraceId, process.TraceId);
        Assert.Equal("inmemory", process.GetTagItem("messaging.system"));
    }
}
