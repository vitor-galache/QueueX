namespace QueueX.Providers;

/// <summary>Exponential backoff helper for provider implementations.</summary>
public static class Backoff
{
    /// <summary><paramref name="baseDelay"/> × 2^<paramref name="attempt"/>, capped at <paramref name="max"/>.</summary>
    /// <param name="baseDelay">Delay for attempt 0.</param>
    /// <param name="attempt">Zero-based attempt number.</param>
    /// <param name="max">Upper bound.</param>
    /// <returns>The delay to wait.</returns>
    public static TimeSpan Exponential(TimeSpan baseDelay, int attempt, TimeSpan max)
    {
        if (baseDelay <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        var shift = Math.Clamp(attempt, 0, 30);
        var ticks = baseDelay.Ticks;
        return ticks > max.Ticks >> shift ? max : TimeSpan.FromTicks(ticks << shift);
    }
}
