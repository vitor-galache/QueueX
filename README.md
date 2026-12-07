# QueueX

<img src="assets/icon.png" alt="QueueX" width="140" align="right" />

**Lightweight, high-performance messaging for .NET.** Publish and consume typed messages with a minimal API and production-safe defaults: manual acknowledgements, retries, dead-lettering, graceful shutdown, publisher confirms and OpenTelemetry.

[![CI](https://github.com/vitor-galache/QueueX/actions/workflows/ci.yml/badge.svg)](https://github.com/vitor-galache/QueueX/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/QueueX.RabbitMQ.svg)](https://www.nuget.org/packages/QueueX.RabbitMQ)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

🇧🇷 [Leia em português](README.pt-BR.md)

| Package | Description |
|---|---|
| `QueueX.RabbitMQ` | RabbitMQ provider: install this one |
| `QueueX.InMemory` | In-process provider, with no broker: for tests, local development and single-process apps |
| `QueueX` | Hosting and dependency-injection integration (installed automatically) |
| `QueueX.Abstractions` | Interfaces only, with no dependencies, for libraries that just publish or consume |

Requires **.NET 10**.

## Quick start

```bash
dotnet add package QueueX.RabbitMQ
docker compose up -d   # local RabbitMQ, management UI on http://localhost:15672
```

```csharp
var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddQueueX(queuex => queuex
    .UseRabbitMq(builder.Configuration.GetSection("QueueX:RabbitMQ"))
    .AddConsumer<OrderPlacedConsumer, OrderPlaced>("orders"));

await builder.Build().RunAsync();
```

```json
// appsettings.json
{
  "QueueX": {
    "RabbitMQ": { "ConnectionString": "amqp://guest:guest@localhost:5672/" }
  }
}
```

You can also configure the connection in code with `UseRabbitMq(o => o.Host = "...")`, or pass an AMQP URI with `UseRabbitMq("amqp://...")`. Options are validated at start-up, so a bad setting fails fast with a readable message.

### Messages

Any type `System.Text.Json` can serialize:

```csharp
public sealed record OrderPlaced(Guid OrderId, string Customer, decimal Total);
```

### Consumers

```csharp
public sealed class OrderPlacedConsumer(AppDbContext db, MessageContext context) : IMessageConsumer<OrderPlaced>
{
    public async ValueTask HandleAsync(OrderPlaced message, CancellationToken cancellationToken)
    {
        if (await db.ProcessedMessages.AnyAsync(m => m.Id == context.MessageId, cancellationToken))
        {
            return; // already handled: at-least-once delivery means duplicates are possible
        }

        db.Orders.Add(new Order(message.OrderId, message.Total));
        db.ProcessedMessages.Add(new ProcessedMessage(context.MessageId!));
        await db.SaveChangesAsync(cancellationToken);
    }
}
```

- A consumer is resolved from a **new DI scope for every attempt**, so scoped services such as a `DbContext` work and start clean on each retry.
- Returning normally **acknowledges** the message. Throwing triggers the retry policy (see below).
- The `CancellationToken` is signalled when the application shuts down. Pass it on.
- Inject `MessageContext` for `MessageId`, `CorrelationId`, `Headers`, `SentAt`, `Redelivered` and the current `Attempt`.
- Register consumers in `AddQueueX`, or from other modules with `services.AddQueueConsumer<TConsumer, TMessage>("queue")`. The same consumer can serve several queues, and several consumers can handle the same message type.

### Publishing

Inject `IMessagePublisher` (a thread-safe singleton):

```csharp
public sealed class Checkout(IMessagePublisher publisher)
{
    public ValueTask PlaceAsync(OrderPlaced order, CancellationToken ct) =>
        publisher.PublishAsync(order, "orders", ct);
}
```

When `PublishAsync` completes, the broker has confirmed it stored the message. The destination queue is declared on first use, so a message published before any consumer starts is not lost. Every message gets a `MessageId` (a version 7 GUID) unless you set one.

Attach metadata with `PublishProperties`:

```csharp
await publisher.PublishAsync(order, "orders", new PublishProperties
{
    MessageId = $"order-{order.OrderId}",          // stable id: lets consumers de-duplicate
    CorrelationId = httpContext.TraceIdentifier,
    Headers = new Dictionary<string, string> { ["tenant"] = "acme" },
}, ct);
```

To send many messages, use `PublishBatchAsync`. It pipelines publishes and waits for confirmations in blocks, which is roughly 20× faster than awaiting `PublishAsync` in a loop:

```csharp
await publisher.PublishBatchAsync(orders, "orders", ct);
```

## Reliability

QueueX delivers **at least once**. Make handlers idempotent.

| Situation | What happens |
|---|---|
| Handler succeeds | Message is acknowledged |
| Handler throws | Retried in-process with exponential backoff (`RetryDelay`, ×2 per attempt) up to `MaxRetryAttempts` |
| Retries exhausted | Moved to `{queue}.dlq` with diagnostic headers, then acknowledged |
| Payload cannot be deserialized | Moved to the DLQ immediately, without retries |
| App shutting down | Deliveries stop and in-flight messages finish. If the host shutdown timeout expires, handlers are cancelled and their messages are requeued |
| Process crash or connection loss | Unacknowledged messages are redelivered by the broker |

Dead-lettered messages keep their original body and properties, plus these headers:

| Header | Content |
|---|---|
| `x-queuex-original-queue` | Queue the message came from |
| `x-queuex-exception-type` | Exception type name |
| `x-queuex-exception-message` | Exception message (truncated to 1 KB) |
| `x-queuex-failed-at` | Unix time in milliseconds |

### Consumer options

```csharp
queuex.AddConsumer<OrderPlacedConsumer, OrderPlaced>("orders", consumer =>
{
    consumer.Concurrency = 8;        // messages processed in parallel
    consumer.PrefetchCount = 32;     // unacked messages buffered per worker
    consumer.MaxRetryAttempts = 5;
    consumer.RetryDelay = TimeSpan.FromSeconds(1);
});
```

| Option | Default | Description |
|---|---|---|
| `Concurrency` | `1` | Parallel workers (one channel each). Ordering is only guaranteed with `1` |
| `PrefetchCount` | `16` | Broker-side buffer per worker |
| `MaxRetryAttempts` | `3` | In-process retries before dead-lettering |
| `RetryDelay` | `200 ms` | First retry delay; doubles each attempt (capped at 1 min) |
| `DeadLetterEnabled` | `true` | When `false`, failed messages are rejected without requeue, so a broker-side dead-letter exchange applies |
| `DeadLetterQueueSuffix` | `.dlq` | Dead-letter queue name suffix |

### Connection options

`RabbitMqOptions`, bindable from the `QueueX:RabbitMQ` configuration section:

| Option | Default | Description |
|---|---|---|
| `ConnectionString` | — | AMQP URI (`amqp://user:pass@host:5672/vhost`, `amqps://` for TLS). Overrides the five settings below |
| `Host` / `Port` | `localhost` / `5672` | Broker address |
| `User` / `Password` | `guest` / `guest` | Credentials |
| `VirtualHost` | `/` | Virtual host |
| `ClientName` | entry assembly name | Connection name shown in the management UI |
| `ConnectionRetryCount` | `5` | Start-up connection retries (exponential backoff). After that, automatic recovery takes over |
| `PublisherChannelPoolSize` | CPU count (min 4) | Channels kept open for publishing |
| `PublisherConfirms` | `true` | Wait for broker confirmation. Disable for maximum throughput when occasional loss is acceptable |

## Serialization

System.Text.Json is the default. To customize it:

```csharp
builder.Services.AddQueueX(queuex => queuex
    .UseRabbitMq(...)
    .UseSystemTextJson(json => json.PropertyNamingPolicy = JsonNamingPolicy.CamelCase));
```

Or plug in any format (MessagePack, Protobuf, ...) by implementing `IMessageSerializer` and calling `UseSerializer(...)`. A payload the serializer cannot read is moved to the dead-letter queue without retries.

### Native AOT and trimming

The libraries are annotated as AOT-compatible, including configuration binding. In an AOT app, supply a source-generated context:

```csharp
[JsonSerializable(typeof(OrderPlaced))]
internal partial class AppJsonContext : JsonSerializerContext;

queuex.UseSystemTextJson(json => json.TypeInfoResolver = AppJsonContext.Default);
```

## Observability

QueueX emits OpenTelemetry traces and metrics following the messaging semantic conventions:

```csharp
builder.Services.AddOpenTelemetry()
    .WithTracing(t => t.AddSource(QueueXDiagnostics.ActivitySourceName))
    .WithMetrics(m => m.AddMeter(QueueXDiagnostics.MeterName));
```

- **Traces:** a `send {queue}` span per publish and a `process {queue}` span per handler attempt. The trace context travels in the message headers, so a request, the messages it publishes and their processing all appear in one trace. Add `RabbitMQ.Client.*` sources for transport-level spans.
- **Metrics:**
  - `messaging.client.sent.messages`
  - `messaging.client.operation.duration`
  - `messaging.client.consumed.messages`
  - `messaging.process.duration`
  - `queuex.consumer.retries`
  - `queuex.consumer.rejected_messages` (dead-lettered or dropped)

  Each one is tagged with the destination and, on failure, `error.type`.
- **Logs:** structured, through `ILogger`.
- **Health check:**
  ```csharp
  builder.Services.AddHealthChecks().AddCheck<RabbitMqHealthCheck>("rabbitmq");
  ```

## In-memory provider

`QueueX.InMemory` runs the same pipeline without a broker. Retries, dead-lettering, concurrency, graceful shutdown, `MessageContext` and tracing behave exactly as they do with RabbitMQ, because every provider shares one delivery engine. Messages are still serialized, so serialization bugs show up.

```csharp
builder.Services.AddQueueX(queuex => queuex
    .UseInMemory()
    .AddConsumer<OrderPlacedConsumer, OrderPlaced>("orders"));
```

It suits integration tests:

```csharp
await publisher.PublishAsync(new OrderPlaced(id, "Ada", 42m), "orders");

var broker = host.Services.GetRequiredService<InMemoryBroker>();
await broker.WaitUntilIdleAsync();                    // every message handled (including retries)

Assert.Equal(0, broker.GetMessageCount("orders.dlq"));
var failed = broker.Drain("orders.dlq");              // inspect dead-lettered messages and their headers
```

Messages live in process memory: they are not persisted and are not shared between processes. Use a broker provider in production unless losing in-flight messages on restart is acceptable.

## Performance

Publish cost per message against a local RabbitMQ 4.2 broker (Apple M4, .NET 10, ~300-byte payload, durable queue, persistent messages, message id and timestamp on every message). Run `benchmarks/QueueX.Benchmarks` on your own hardware: absolute numbers vary a lot.

| Scenario | QueueX 3.x | QueueX 4 | |
|---|---|---|---|
| 1 caller, broker-confirmed | 310 µs (unconfirmed) | **272 µs** | safer, 12% faster, −85% allocations |
| 16 concurrent callers, confirmed | 153 µs (unconfirmed) | **68 µs** | 2.2× |
| `PublishBatchAsync`, confirmed | — | **14.5 µs** | ~69k msg/s |
| Confirms disabled | — | **5.0 µs** | ~200k msg/s |

Where it comes from:
- Channels are pooled instead of opened and closed per message.
- Payloads are serialized straight into pooled buffers that are handed to the client without copying.
- Batches are pipelined.
- Consumers deserialize directly from the delivery buffer.

## Development

```bash
docker compose up -d                                   # broker for the sample and benchmarks
dotnet test --solution QueueX.slnx                     # unit + integration tests (integration uses Testcontainers, needs Docker)
dotnet run --project samples/QueueX.Examples
dotnet run -c Release --project benchmarks/QueueX.Benchmarks -- --filter '*'
```

Layout: `src/` (packages), `tests/` (unit and integration), `samples/`, `benchmarks/`.

Upgrading from 3.x? See the [changelog](CHANGELOG.md#migrating-from-3x).

## License

[MIT](LICENSE)
