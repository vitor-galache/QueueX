using System.Collections.Concurrent;
using QueueX.Contracts;

namespace QueueX.IntegrationTests;

public sealed record Ping(int Id);

/// <summary>Shared state that test consumers report into (consumers themselves are scoped).</summary>
public sealed class Probe
{
    private int _concurrent;
    private int _maxConcurrent;

    public ConcurrentQueue<Ping> Handled { get; } = new();
    public ConcurrentDictionary<int, int> Attempts { get; } = new();
    public int MaxConcurrent => Volatile.Read(ref _maxConcurrent);
    public Func<Ping, int, CancellationToken, Task> Behaviour { get; set; } = (_, _, _) => Task.CompletedTask;

    public async ValueTask RunAsync(Ping message, CancellationToken cancellationToken)
    {
        var attempt = Attempts.AddOrUpdate(message.Id, 1, (_, n) => n + 1);
        var now = Interlocked.Increment(ref _concurrent);
        InterlockedMax(ref _maxConcurrent, now);
        try
        {
            await Behaviour(message, attempt, cancellationToken);
            Handled.Enqueue(message);
        }
        finally
        {
            Interlocked.Decrement(ref _concurrent);
        }
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while ((current = Volatile.Read(ref target)) < value &&
               Interlocked.CompareExchange(ref target, value, current) != current)
        {
        }
    }
}

public sealed class PingConsumer(Probe probe) : IMessageConsumer<Ping>
{
    public ValueTask HandleAsync(Ping message, CancellationToken cancellationToken) => probe.RunAsync(message, cancellationToken);
}
