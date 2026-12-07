using System.Diagnostics;
using System.Diagnostics.Metrics;
using QueueX.Diagnostics;

namespace QueueX.RabbitMQ.Diagnostics;

/// <summary>Provider-level metrics, published under the shared QueueX meter name.</summary>
internal static class RabbitMqMetrics
{
    private static readonly Meter Meter = new(
        QueueXDiagnostics.MeterName,
        typeof(RabbitMqMetrics).Assembly.GetName().Version?.ToString());

    private static readonly Counter<long> Rejected = Meter.CreateCounter<long>(
        "queuex.consumer.rejected_messages", "{message}", "Messages that failed permanently (dead-lettered or dropped).");

    public static void RecordRejected(string queue, string disposition, Exception? error) =>
        Rejected.Add(1, new TagList
        {
            { "messaging.system", "rabbitmq" },
            { "messaging.destination.name", queue },
            { "queuex.disposition", disposition },
            { "error.type", error?.GetType().FullName ?? "QueueX.NullMessage" },
        });
}
