using System.Text;
using System.Text.Json;
using BenchmarkDotNet.Attributes;
using Microsoft.Extensions.Logging.Abstractions;
using QueueX.Contracts;
using QueueX.RabbitMQ.Configuration;
using QueueX.RabbitMQ.Connection;
using QueueX.RabbitMQ.Publisher;
using QueueX.Serialization;
using RabbitMQ.Client;

namespace QueueX.Benchmarks;

/// <summary>
/// End-to-end publish throughput against a real broker. Each invocation publishes <see cref="Messages"/>
/// messages using <see cref="Parallelism"/> concurrent callers.
/// </summary>
[MemoryDiagnoser]
[WarmupCount(2)]
[IterationCount(8)]
public class PublishBenchmarks
{
    private const int Messages = 2_000;
    private const string Queue = "queuex-bench";

    private IConnection _rawConnection = null!;
    private IChannel _admin = null!;
    private RabbitMqConnectionProvider _connections = null!;
    private RabbitMqPublisher _publisher = null!;
    private RabbitMqPublisher _unconfirmedPublisher = null!;
    private IMessagePublisher _v3Publisher = null!;

    [Params(1, 16)]
    public int Parallelism { get; set; }

    [GlobalSetup]
    public async Task Setup()
    {
        var options = new RabbitMqOptions
        {
            Host = Environment.GetEnvironmentVariable("QUEUEX_BENCH_HOST") ?? "localhost",
            Port = int.TryParse(Environment.GetEnvironmentVariable("QUEUEX_BENCH_PORT"), out var port) ? port : 5672,
            ConnectionRetryCount = 0,
        };

        _connections = new RabbitMqConnectionProvider(options, NullLogger<RabbitMqConnectionProvider>.Instance);
        var serializer = new SystemTextJsonMessageSerializer();
        _publisher = new RabbitMqPublisher(_connections, options, serializer);
        _unconfirmedPublisher = new RabbitMqPublisher(_connections, new RabbitMqOptions { PublisherConfirms = false }, serializer);

        _rawConnection = await RabbitMqConnectionProvider.CreateFactory(options).CreateConnectionAsync();
        _admin = await _rawConnection.CreateChannelAsync();
        await _admin.QueueDeclareAsync(Queue, durable: true, exclusive: false, autoDelete: false);
        _v3Publisher = new V3Publisher(_rawConnection);
    }

    [IterationCleanup]
    public void Purge() => _admin.QueuePurgeAsync(Queue).GetAwaiter().GetResult();

    [GlobalCleanup]
    public async Task Cleanup()
    {
        await _admin.QueueDeleteAsync(Queue);
        await _admin.DisposeAsync();
        await _rawConnection.DisposeAsync();
        await _publisher.DisposeAsync();
        await _unconfirmedPublisher.DisposeAsync();
        await _connections.DisposeAsync();
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = Messages, Description = "v3 publisher (channel per message, no confirms)")]
    public Task V3() => PublishAllAsync(_v3Publisher);

    [Benchmark(OperationsPerInvoke = Messages, Description = "v4 pooled, confirmed (default)")]
    public Task V4_Confirmed() => PublishAllAsync(_publisher);

    [Benchmark(OperationsPerInvoke = Messages, Description = "v4 pooled, confirms off")]
    public Task V4_Unconfirmed() => PublishAllAsync(_unconfirmedPublisher);

    [Benchmark(OperationsPerInvoke = Messages, Description = "v4 PublishBatchAsync, confirmed")]
    public Task V4_Batch() =>
        Parallel.ForAsync(0, Parallelism, async (_, ct) =>
            await _publisher.PublishBatchAsync(Enumerable.Repeat(Payloads.Order, Messages / Parallelism), Queue, ct));

    private Task PublishAllAsync(IMessagePublisher publisher) =>
        Parallel.ForAsync(0, Messages, new ParallelOptions { MaxDegreeOfParallelism = Parallelism },
            async (_, ct) => await publisher.PublishAsync(Payloads.Order, Queue, ct));

    /// <summary>The QueueX 3.x publisher, reproduced verbatim for comparison.</summary>
    private sealed class V3Publisher(IConnection connection) : IMessagePublisher
    {
        public async ValueTask PublishAsync<T>(T message, string destination, PublishProperties? properties, CancellationToken cancellationToken = default)
        {
            await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);
            var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message));
            var props = new BasicProperties { DeliveryMode = DeliveryModes.Persistent };
            await channel.BasicPublishAsync(string.Empty, destination, mandatory: false, props, body, cancellationToken);
        }

        public async ValueTask PublishBatchAsync<T>(IEnumerable<T> messages, string destination, CancellationToken cancellationToken = default)
        {
            foreach (var message in messages)
            {
                await PublishAsync(message, destination, null, cancellationToken);
            }
        }
    }
}
