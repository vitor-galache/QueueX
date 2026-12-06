namespace QueueX.RabbitMQ.Diagnostics;

internal static class Backoff
{
    /// <summary><paramref name="baseDelay"/> * 2^<paramref name="attempt"/>, capped at <paramref name="max"/>.</summary>
    public static TimeSpan Exponential(TimeSpan baseDelay, int attempt, TimeSpan max)
    {
        if (baseDelay <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        var shift = Math.Min(attempt, 30);
        var ticks = baseDelay.Ticks;
        return ticks > max.Ticks >> shift ? max : TimeSpan.FromTicks(ticks << shift);
    }
}
