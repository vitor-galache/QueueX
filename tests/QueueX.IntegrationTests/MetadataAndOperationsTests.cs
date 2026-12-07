using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using QueueX.Contracts;
using QueueX.Diagnostics;
using QueueX.RabbitMQ.Health;

namespace QueueX.IntegrationTests;

public sealed class ContextRecorder
{
    public ConcurrentQueue<MessageContext> Contexts { get; } = new();
    public Func<MessageContext, Task> Behaviour { get; set; } = _ => Task.CompletedTask;
}

public sealed class ContextConsumer(MessageContext context, ContextRecorder recorder) : IMessageConsumer<Ping>
{
    public async ValueTask HandleAsync(Ping message, CancellationToken cancellationToken)
    {
        recorder.Contexts.Enqueue(context);
        await recorder.Behaviour(context);
    }
}

public class MetadataAndOperationsTests(RabbitMqFixture rabbit)
{
    private IHost BuildHost(string queue, ContextRecorder recorder) =>
        TestHost.Build(rabbit, queuex =>
        {
            queuex.Services.AddSingleton(recorder);
            queuex.AddConsumer<ContextConsumer, Ping>(queue, o => o.RetryDelay = TimeSpan.FromMilliseconds(10));
        });

    [Fact(Timeout = 60_000)]
    public async Task Message_id_correlation_id_and_headers_reach_the_consumer()
    {
        var queue = TestHost.UniqueQueue();
        var recorder = new ContextRecorder();
        using var host = BuildHost(queue, recorder);
        await host.StartAsync(TestContext.Current.CancellationToken);
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);

        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Ping(1), queue, new PublishProperties
        {
            MessageId = "msg-123",
            CorrelationId = "order-42",
            Headers = new Dictionary<string, string> { ["tenant"] = "acme" },
        }, TestContext.Current.CancellationToken);

        await TestHost.EventuallyAsync(() => Task.FromResult(!recorder.Contexts.IsEmpty));
        await host.StopAsync(TestContext.Current.CancellationToken);

        var context = Assert.Single(recorder.Contexts);
        Assert.Equal(queue, context.Destination);
        Assert.Equal("msg-123", context.MessageId);
        Assert.Equal("order-42", context.CorrelationId);
        Assert.Equal("acme", context.Headers["tenant"]);
        Assert.Equal(1, context.Attempt);
        Assert.False(context.Redelivered);
        Assert.NotNull(context.SentAt);
        Assert.InRange(context.SentAt.Value, before, DateTimeOffset.UtcNow.AddSeconds(1));
    }

    [Fact(Timeout = 60_000)]
    public async Task A_message_id_is_generated_when_none_is_given()
    {
        var queue = TestHost.UniqueQueue();
        var recorder = new ContextRecorder();
        using var host = BuildHost(queue, recorder);
        await host.StartAsync(TestContext.Current.CancellationToken);

        var publisher = host.Services.GetRequiredService<IMessagePublisher>();
        await publisher.PublishAsync(new Ping(1), queue, TestContext.Current.CancellationToken);
        await publisher.PublishAsync(new Ping(2), queue, TestContext.Current.CancellationToken);

        await TestHost.EventuallyAsync(() => Task.FromResult(recorder.Contexts.Count == 2));
        await host.StopAsync(TestContext.Current.CancellationToken);

        var ids = recorder.Contexts.Select(c => c.MessageId).ToList();
        Assert.All(ids, id => Assert.True(Guid.TryParse(id, out var guid) && guid.Version == 7));
        Assert.Equal(2, ids.Distinct().Count());
    }

    [Fact(Timeout = 60_000)]
    public async Task Each_retry_sees_an_incremented_attempt_in_a_fresh_scope()
    {
        var queue = TestHost.UniqueQueue();
        var recorder = new ContextRecorder
        {
            Behaviour = c => c.Attempt < 3 ? throw new InvalidOperationException("retry me") : Task.CompletedTask,
        };
        using var host = BuildHost(queue, recorder);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Ping(1), queue, TestContext.Current.CancellationToken);

        await TestHost.EventuallyAsync(() => Task.FromResult(recorder.Contexts.Count == 3));
        await host.StopAsync(TestContext.Current.CancellationToken);
        Assert.Equal([1, 2, 3], recorder.Contexts.Select(c => c.Attempt));
        Assert.Single(recorder.Contexts.Select(c => c.MessageId).Distinct());
    }

    [Fact(Timeout = 60_000)]
    public async Task Publish_and_process_spans_share_one_trace_across_the_broker()
    {
        var queue = TestHost.UniqueQueue();
        var spans = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == QueueXDiagnostics.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = spans.Enqueue,
        };
        ActivitySource.AddActivityListener(listener);

        var recorder = new ContextRecorder();
        using var host = BuildHost(queue, recorder);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await host.Services.GetRequiredService<IMessagePublisher>().PublishAsync(new Ping(1), queue, TestContext.Current.CancellationToken);

        await TestHost.EventuallyAsync(() => Task.FromResult(spans.Any(s => s.DisplayName == $"process {queue}")));
        await host.StopAsync(TestContext.Current.CancellationToken);

        var send = Assert.Single(spans, s => s.DisplayName == $"send {queue}");
        var process = Assert.Single(spans, s => s.DisplayName == $"process {queue}");
        Assert.Equal(send.TraceId, process.TraceId);
    }

    [Fact(Timeout = 60_000)]
    public async Task Health_check_reports_a_healthy_connection()
    {
        using var host = TestHost.Build(rabbit, _ => { });
        await host.StartAsync(TestContext.Current.CancellationToken);
        var check = host.Services.GetRequiredService<RabbitMqHealthCheck>();

        var result = await check.CheckHealthAsync(
            new HealthCheckContext { Registration = new HealthCheckRegistration("rabbitmq", check, HealthStatus.Unhealthy, null) },
            TestContext.Current.CancellationToken);

        await host.StopAsync(TestContext.Current.CancellationToken);
        Assert.Equal(HealthStatus.Healthy, result.Status);
    }

    [Fact(Timeout = 60_000)]
    public async Task Health_check_reports_an_unreachable_broker()
    {
        using var host = TestHost.Build(rabbit, _ => { });
        var options = host.Services.GetRequiredService<IOptions<QueueX.RabbitMQ.Configuration.RabbitMqOptions>>().Value;
        options.ConnectionString = "amqp://guest:guest@127.0.0.1:1/"; // nothing listens on port 1
        var check = host.Services.GetRequiredService<RabbitMqHealthCheck>();

        var result = await check.CheckHealthAsync(
            new HealthCheckContext { Registration = new HealthCheckRegistration("rabbitmq", check, HealthStatus.Degraded, null) },
            TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Degraded, result.Status);
    }

    [Fact(Timeout = 60_000)]
    public async Task Invalid_options_stop_the_host_at_start_up()
    {
        using var host = TestHost.Build(rabbit, queuex => queuex.Services.Configure<QueueX.RabbitMQ.Configuration.RabbitMqOptions>(o => o.ConnectionString = "http://wrong"));

        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync(TestContext.Current.CancellationToken));
        Assert.Contains(error.Failures, f => f.Contains("amqp://", StringComparison.Ordinal));
    }
}
