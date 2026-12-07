namespace QueueX.Diagnostics;

/// <summary>
/// Names to subscribe to with OpenTelemetry:
/// <c>.AddSource(QueueXDiagnostics.ActivitySourceName)</c> and <c>.AddMeter(QueueXDiagnostics.MeterName)</c>.
/// </summary>
public static class QueueXDiagnostics
{
    /// <summary>Name of the <see cref="System.Diagnostics.ActivitySource"/> emitting publish and process spans.</summary>
    public const string ActivitySourceName = "QueueX";

    /// <summary>Name of the <see cref="System.Diagnostics.Metrics.Meter"/> emitting messaging metrics.</summary>
    public const string MeterName = "QueueX";
}
