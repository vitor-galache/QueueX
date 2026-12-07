using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.Diagnostics;
using QueueX.Publishing;
using QueueX.Services;

namespace QueueX.Tests.Diagnostics;

// Listeners are process-wide; keep these tests from running in parallel with each other.
[Collection(nameof(InstrumentationTests))]
public sealed class InstrumentationTests : IDisposable
{
    private readonly ConcurrentQueue<Activity> _activities = new();
    private readonly ConcurrentQueue<(string Name, double Value, Dictionary<string, object?> Tags)> _measurements = new();
    private readonly ActivityListener _activityListener;
    private readonly MeterListener _meterListener = new();

    public InstrumentationTests()
    {
        _activityListener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == QueueXDiagnostics.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = _activities.Enqueue,
        };
        ActivitySource.AddActivityListener(_activityListener);

        _meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == QueueXDiagnostics.MeterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _meterListener.SetMeasurementEventCallback<long>((i, v, tags, _) => Record(i, v, tags));
        _meterListener.SetMeasurementEventCallback<double>((i, v, tags, _) => Record(i, v, tags));
        _meterListener.Start();
    }

    private void Record(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var dict = new Dictionary<string, object?>();
        foreach (var tag in tags)
        {
            dict[tag.Key] = tag.Value;
        }

        _measurements.Enqueue((instrument.Name, value, dict));
    }

    public void Dispose()
    {
        _activityListener.Dispose();
        _meterListener.Dispose();
    }

    private static IQueueProvider Provider(IMessagePublisher inner)
    {
        var provider = new Mock<IQueueProvider>();
        provider.SetupGet(p => p.Name).Returns("fake");
        provider.SetupGet(p => p.Publisher).Returns(inner);
        return provider.Object;
    }

    [Fact]
    public async Task Publish_emits_a_producer_span_and_metrics()
    {
        var destination = $"q-{Guid.NewGuid():N}";
        var publisher = new InstrumentedMessagePublisher(Provider(Mock.Of<IMessagePublisher>()));

        await publisher.PublishAsync(new TestMessage("x"), destination, TestContext.Current.CancellationToken);

        var span = Assert.Single(_activities, a => a.DisplayName == $"send {destination}");
        Assert.Equal(ActivityKind.Producer, span.Kind);
        Assert.Equal("fake", span.GetTagItem("messaging.system"));
        Assert.Contains(_measurements, m => m.Name == "messaging.client.sent.messages" && Equals(m.Tags["messaging.destination.name"], destination));
        Assert.Contains(_measurements, m => m.Name == "messaging.client.operation.duration" && Equals(m.Tags["messaging.destination.name"], destination));
    }

    [Fact]
    public async Task Failed_publish_marks_the_span_and_metric_as_errors()
    {
        var destination = $"q-{Guid.NewGuid():N}";
        var inner = new Mock<IMessagePublisher>();
        inner.Setup(p => p.PublishAsync(It.IsAny<TestMessage>(), destination, It.IsAny<PublishProperties?>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("broker slow"));
        var publisher = new InstrumentedMessagePublisher(Provider(inner.Object));

        await Assert.ThrowsAsync<TimeoutException>(() =>
            publisher.PublishAsync(new TestMessage("x"), destination, TestContext.Current.CancellationToken).AsTask());

        var span = Assert.Single(_activities, a => a.DisplayName == $"send {destination}");
        Assert.Equal(ActivityStatusCode.Error, span.Status);
        Assert.Contains(_measurements, m => m.Name == "messaging.client.sent.messages"
            && Equals(m.Tags["messaging.destination.name"], destination)
            && Equals(m.Tags["error.type"], typeof(TimeoutException).FullName));
    }

    [Fact]
    public async Task Process_span_continues_the_trace_from_message_headers()
    {
        var destination = $"q-{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddScoped<MessageContextAccessor>();
        services.AddScoped<TestConsumer>();
        await using var provider = services.BuildServiceProvider();
        var hosted = new QueueConsumerHostedService<TestConsumer, TestMessage>(
            Provider(Mock.Of<IMessagePublisher>()), provider.GetRequiredService<IServiceScopeFactory>(), destination, new ConsumerOptions());

        var traceId = ActivityTraceId.CreateRandom();
        var parentSpan = ActivitySpanId.CreateRandom();
        var context = new MessageContext
        {
            Destination = destination,
            MessageId = "m-1",
            Headers = new Dictionary<string, string> { ["traceparent"] = $"00-{traceId}-{parentSpan}-01" },
        };

        await hosted.HandleAsync(new TestMessage("x"), context, TestContext.Current.CancellationToken);

        var span = Assert.Single(_activities, a => a.DisplayName == $"process {destination}");
        Assert.Equal(ActivityKind.Consumer, span.Kind);
        Assert.Equal(traceId, span.TraceId);
        Assert.Equal(parentSpan, span.ParentSpanId);
        Assert.Equal("m-1", span.GetTagItem("messaging.message.id"));
        Assert.Contains(_measurements, m => m.Name == "messaging.process.duration" && Equals(m.Tags["messaging.destination.name"], destination));
        Assert.Contains(_measurements, m => m.Name == "messaging.client.consumed.messages" && Equals(m.Tags["messaging.destination.name"], destination));
    }

    [Fact]
    public async Task Retries_are_counted_separately_from_consumed_messages()
    {
        var destination = $"q-{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddScoped<MessageContextAccessor>();
        services.AddScoped<TestConsumer>();
        await using var provider = services.BuildServiceProvider();
        var hosted = new QueueConsumerHostedService<TestConsumer, TestMessage>(
            Provider(Mock.Of<IMessagePublisher>()), provider.GetRequiredService<IServiceScopeFactory>(), destination, new ConsumerOptions());

        await hosted.HandleAsync(new TestMessage("x"), new MessageContext { Destination = destination, Attempt = 2 }, TestContext.Current.CancellationToken);

        Assert.Contains(_measurements, m => m.Name == "queuex.consumer.retries" && Equals(m.Tags["messaging.destination.name"], destination));
        Assert.DoesNotContain(_measurements, m => m.Name == "messaging.client.consumed.messages" && Equals(m.Tags["messaging.destination.name"], destination));
    }
}
