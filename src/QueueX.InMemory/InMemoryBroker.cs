using System.Collections.Concurrent;
using System.Threading.Channels;

namespace QueueX.InMemory;

/// <summary>
/// The in-process "broker": a set of named FIFO queues shared by every publisher and consumer in the
/// service provider. Consumers of the same queue compete for messages. Nothing is persisted: messages
/// live as long as the service provider.
/// </summary>
/// <remarks>Resolve it from DI in tests to inspect queues or wait for processing to finish.</remarks>
public sealed class InMemoryBroker
{
    private readonly ConcurrentDictionary<string, Queue> _queues = new(StringComparer.Ordinal);
    private int _inFlight;

    /// <summary>Names of the queues created so far (by publishing or subscribing).</summary>
    public IReadOnlyCollection<string> Queues => [.. _queues.Keys];

    /// <summary>Number of messages waiting in a queue (not counting messages being handled).</summary>
    /// <param name="queue">Queue name, for example <c>orders</c> or <c>orders.dlq</c>.</param>
    /// <returns>The number of messages, or 0 for an unknown queue.</returns>
    public int GetMessageCount(string queue) =>
        _queues.TryGetValue(queue, out var q) ? q.Channel.Reader.Count : 0;

    /// <summary>Removes and returns every message waiting in a queue, typically a dead-letter queue.</summary>
    /// <param name="queue">Queue name.</param>
    /// <returns>The messages, oldest first.</returns>
    public IReadOnlyList<InMemoryMessage> Drain(string queue)
    {
        var messages = new List<InMemoryMessage>();
        if (_queues.TryGetValue(queue, out var q))
        {
            while (q.Channel.Reader.TryRead(out var message))
            {
                messages.Add(message);
            }
        }

        return messages;
    }

    /// <summary>
    /// Completes when no message is being handled and every queue that has a consumer is empty,
    /// including messages waiting for a retry. Useful in tests after publishing.
    /// </summary>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>A task that completes when the broker is idle.</returns>
    public async Task WaitUntilIdleAsync(CancellationToken cancellationToken = default)
    {
        // The broker has no single "changed" signal that covers every queue, so poll briefly.
        // Two consecutive idle observations guard against a message moving between queues.
        var idleObservations = 0;
        while (idleObservations < 2)
        {
            idleObservations = IsIdle() ? idleObservations + 1 : 0;
            await Task.Delay(TimeSpan.FromMilliseconds(5), cancellationToken).ConfigureAwait(false);
        }
    }

    internal bool IsIdle()
    {
        if (Volatile.Read(ref _inFlight) != 0)
        {
            return false;
        }

        foreach (var queue in _queues.Values)
        {
            if (Volatile.Read(ref queue.Consumers) > 0 && queue.Channel.Reader.Count > 0)
            {
                return false;
            }
        }

        return true;
    }

    internal Queue GetQueue(string name) => _queues.GetOrAdd(name, static _ => new Queue());

    internal void Enqueue(string queue, InMemoryMessage message)
    {
        // Unbounded channels always accept writes until completed, and these never are.
        GetQueue(queue).Channel.Writer.TryWrite(message);
    }

    internal void BeginDelivery() => Interlocked.Increment(ref _inFlight);

    internal void EndDelivery() => Interlocked.Decrement(ref _inFlight);

    internal sealed class Queue
    {
        public readonly Channel<InMemoryMessage> Channel = System.Threading.Channels.Channel.CreateUnbounded<InMemoryMessage>(
            new UnboundedChannelOptions { SingleReader = false, SingleWriter = false });

        public int Consumers;
    }
}
