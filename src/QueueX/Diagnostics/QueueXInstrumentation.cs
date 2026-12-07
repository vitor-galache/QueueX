using System.Diagnostics;
using System.Diagnostics.Metrics;
using QueueX.Contracts;

namespace QueueX.Diagnostics;

/// <summary>
/// Spans and metrics following the OpenTelemetry messaging semantic conventions.
/// Costs almost nothing when no listener is attached.
/// </summary>
internal static class QueueXInstrumentation
{
    private static readonly string Version = typeof(QueueXInstrumentation).Assembly.GetName().Version?.ToString() ?? "0.0.0";

    public static readonly ActivitySource Source = new(QueueXDiagnostics.ActivitySourceName, Version);
    private static readonly Meter Meter = new(QueueXDiagnostics.MeterName, Version);

    private static readonly Counter<long> SentMessages = Meter.CreateCounter<long>(
        "messaging.client.sent.messages", "{message}", "Messages a producer attempted to send.");

    private static readonly Histogram<double> OperationDuration = Meter.CreateHistogram(
        "messaging.client.operation.duration", "s", "Duration of publish operations.",
        advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.0005, 0.001, 0.0025, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5] });

    private static readonly Counter<long> ConsumedMessages = Meter.CreateCounter<long>(
        "messaging.client.consumed.messages", "{message}", "Messages delivered to consumers (first attempt only).");

    private static readonly Histogram<double> ProcessDuration = Meter.CreateHistogram(
        "messaging.process.duration", "s", "Duration of consumer handler executions, per attempt.",
        advice: new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.001, 0.005, 0.01, 0.025, 0.05, 0.1, 0.25, 0.5, 1, 2.5, 5, 10, 30] });

    private static readonly Counter<long> Retries = Meter.CreateCounter<long>(
        "queuex.consumer.retries", "{attempt}", "Handler executions that were retries of a failed attempt.");

    public static Activity? StartPublish(string system, string destination, int batchSize)
    {
        var activity = Source.StartActivity($"send {destination}", ActivityKind.Producer);
        if (activity is { IsAllDataRequested: true })
        {
            activity.SetTag("messaging.system", system);
            activity.SetTag("messaging.operation.type", "send");
            activity.SetTag("messaging.operation.name", "send");
            activity.SetTag("messaging.destination.name", destination);
            if (batchSize != 1)
            {
                activity.SetTag("messaging.batch.message_count", batchSize);
            }
        }

        return activity;
    }

    public static void RecordPublish(string system, string destination, int count, long startTimestamp, Exception? error, Activity? activity)
    {
        var tags = new TagList
        {
            { "messaging.system", system },
            { "messaging.operation.name", "send" },
            { "messaging.destination.name", destination },
        };
        if (error is not null)
        {
            tags.Add("error.type", error.GetType().FullName);
            SetError(activity, error);
        }

        if (count > 0)
        {
            SentMessages.Add(count, tags);
        }

        OperationDuration.Record(Stopwatch.GetElapsedTime(startTimestamp).TotalSeconds, tags);
    }

    public static Activity? StartProcess(string system, MessageContext context)
    {
        if (!Source.HasListeners())
        {
            return null;
        }

        var parent = Activity.Current?.Context ?? ExtractParent(context.Headers);
        var activity = Source.StartActivity($"process {context.Destination}", ActivityKind.Consumer, parent);
        if (activity is { IsAllDataRequested: true })
        {
            activity.SetTag("messaging.system", system);
            activity.SetTag("messaging.operation.type", "process");
            activity.SetTag("messaging.operation.name", "process");
            activity.SetTag("messaging.destination.name", context.Destination);
            activity.SetTag("messaging.message.id", context.MessageId);
            activity.SetTag("messaging.message.conversation_id", context.CorrelationId);
            activity.SetTag("queuex.attempt", context.Attempt);
        }

        return activity;
    }

    public static void RecordProcess(string system, MessageContext context, long startTimestamp, Exception? error, Activity? activity)
    {
        var tags = new TagList
        {
            { "messaging.system", system },
            { "messaging.operation.name", "process" },
            { "messaging.destination.name", context.Destination },
        };
        if (error is not null)
        {
            tags.Add("error.type", error.GetType().FullName);
            SetError(activity, error);
        }

        if (context.Attempt == 1)
        {
            ConsumedMessages.Add(1, tags);
        }
        else
        {
            Retries.Add(1, tags);
        }

        ProcessDuration.Record(Stopwatch.GetElapsedTime(startTimestamp).TotalSeconds, tags);
    }

    private static void SetError(Activity? activity, Exception error)
    {
        if (activity is null)
        {
            return;
        }

        activity.SetStatus(ActivityStatusCode.Error, error.Message);
        activity.SetTag("error.type", error.GetType().FullName);
        activity.AddException(error);
    }

    // Used when the transport did not already put a span in scope (e.g. its own tracing is disabled).
    private static ActivityContext ExtractParent(IReadOnlyDictionary<string, string> headers)
    {
        if (headers.Count == 0)
        {
            return default;
        }

        DistributedContextPropagator.Current.ExtractTraceIdAndState(
            headers,
            static (carrier, name, out value, out values) =>
            {
                values = null;
                value = carrier is IReadOnlyDictionary<string, string> h && h.TryGetValue(name, out var v) ? v : null;
            },
            out var traceParent,
            out var traceState);

        return ActivityContext.TryParse(traceParent, traceState, out var context) ? context : default;
    }
}
