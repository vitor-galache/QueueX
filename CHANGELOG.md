# Changelog

## 4.0.0 (2026-12-06)

A major release covering reliability, performance, a new builder API, OpenTelemetry and an in-memory provider. It contains breaking changes; see [Migrating from 3.x](#migrating-from-3x).

### Fixed
- **Messages are no longer lost when a consumer fails.** Consumption used `autoAck: true`, so a message was gone as soon as it was delivered. Messages are now acknowledged only after the handler succeeds.
- Failed messages are retried in-process with exponential backoff, then moved to a dead-letter queue (`{queue}.dlq`) with diagnostic headers. Malformed payloads go straight to the DLQ.
- The connection is opened asynchronously, with retries and automatic recovery. Previously it blocked a thread (`.GetAwaiter().GetResult()`) inside a DI factory and crashed if the broker was down.
- Graceful shutdown: deliveries stop, in-flight messages finish, and handlers are cancelled when the host shutdown timeout expires. Their messages are requeued. Channels and the connection are now disposed.
- Messages published before a consumer existed were silently dropped. The publisher now declares the queue on first use and publishes with `mandatory` + confirms.
- Consumers are resolved from a new DI scope per message. Scoped dependencies such as `DbContext` now work.
- Registering the same consumer or message type for two queues silently registered only one.

### Performance
- Publisher keeps a pool of channels instead of opening and closing one per message.
- Zero-copy publish: payloads are serialized into pooled buffers and handed to RabbitMQ.Client as the body owner.
- New `PublishBatchAsync` pipelines publishes and waits for confirmations in blocks (~22× faster than sequential confirmed publishes).
- Consumers deserialize directly from the delivery buffer (no `ToArray` or `string` round-trip).
- Prefetch (`BasicQos`) and configurable consumer concurrency.
- BenchmarkDotNet suite in `benchmarks/`.

### Added
- Builder API: `services.AddQueueX(queuex => queuex.UseRabbitMq(...).AddConsumer<TConsumer, TMessage>("queue"))`.
- `RabbitMqOptions`, with an AMQP `ConnectionString`, binding from `IConfiguration` (source-generated, AOT-safe) and validation at start-up.
- `ConsumerOptions` (concurrency, prefetch, retries, dead-lettering).
- Message metadata. Publish with `PublishProperties` (`MessageId`, `CorrelationId`, `Headers`); consumers inject `MessageContext` (`MessageId`, `CorrelationId`, `Headers`, `SentAt`, `Redelivered`, `Attempt`). Every message gets a version 7 GUID id by default.
- Pluggable `IMessageSerializer`, with System.Text.Json (`UseSystemTextJson`) as the default.
- OpenTelemetry: `send` and `process` spans with W3C trace context propagated through message headers, plus metrics following the messaging semantic conventions (`QueueXDiagnostics.ActivitySourceName` / `MeterName`).
- `RabbitMqHealthCheck`.
- `QueueX.InMemory`: an in-process provider built on System.Threading.Channels, with the same retry, dead-letter and shutdown semantics, plus `InMemoryBroker` helpers for tests (`WaitUntilIdleAsync`, `GetMessageCount`, `Drain`).
- `MessageDispatcher<TMessage>` in `QueueX.Providers`: the shared delivery engine (deserialization, retries, ack/requeue/reject decision) that every provider uses, so new transports behave identically.
- Native AOT and trimming compatibility (with a source-generated `JsonSerializerContext`).
- Structured logging via `ILogger`.
- Source Link and symbol packages.

### Removed
- `QueueOptions` (replaced by `RabbitMqOptions`) and the `QueueProvider` enum.
- The `AddQueueX(Action<QueueOptions>)` overload in `QueueX.RabbitMQ`.
- `QueueX` core no longer exposes internals to `QueueX.RabbitMQ`: providers use only the public builder API, so third-party providers can be written.
- `QueueX.Abstractions` no longer depends on any package.

### Tooling
- Repository reorganized into `src/`, `tests/`, `samples/`, `benchmarks/`, with `QueueX.slnx`.
- Central package management, shared build props, analyzers with warnings as errors.
- RabbitMQ.Client 7.3, Microsoft.Extensions 10, xUnit v3 on Microsoft Testing Platform.
- Integration tests against a real RabbitMQ via Testcontainers.
- CI on every push and pull request.

## Migrating from 3.x

1. **Registration** moves to the builder:
   ```diff
   - builder.Services.AddQueueX(options =>
   - {
   -     options.Host = "localhost";
   -     options.User = "guest";
   -     options.Password = "guest";
   -     options.Port = 5672;
   - });
   - builder.Services.AddQueueConsumer<MyConsumer, MyMessage>("queue-test");
   + builder.Services.AddQueueX(queuex => queuex
   +     .UseRabbitMq(rabbit =>
   +     {
   +         rabbit.Host = "localhost";
   +         rabbit.User = "guest";
   +         rabbit.Password = "guest";
   +     })
   +     .AddConsumer<MyConsumer, MyMessage>("queue-test"));
   ```
   Namespaces: `QueueX.Extensions` (`AddQueueX`), `QueueX.Builder`, `QueueX.RabbitMQ.Extensions` (`UseRabbitMq`). `services.AddQueueConsumer<,>` still exists for registering consumers outside `AddQueueX`.

2. **Consumers** receive a `CancellationToken`:
   ```diff
   - public async ValueTask HandleAsync(MyMessage message)
   + public async ValueTask HandleAsync(MyMessage message, CancellationToken cancellationToken)
   ```
   Consumers are now **scoped** (one instance per attempt). Move state that must outlive a message into a singleton service.

3. **Publishing** returns `ValueTask` and accepts a `CancellationToken`. `IMessagePublisher` gained a `PublishAsync` overload with `PublishProperties` and `PublishBatchAsync`, so custom implementations must implement them.

4. **`IQueueProvider`** (only relevant if you implemented a provider): `Provider` → `Name`, `CreatePublisher()` → `Publisher`, `RegisterConsumer` → `SubscribeAsync(queue, handler, options, ct)` returning an `IConsumerSubscription`. Register it with `IQueueXBuilder.UseProvider`.

5. **Behaviour changes to be aware of:**
   - A failing message is retried 3 times and then moved to `{queue}.dlq` (it used to be dropped). Set `DeadLetterEnabled = false` to reject without requeue instead.
   - `PublishAsync` now waits for the broker's confirmation. Set `PublisherConfirms = false` to keep fire-and-forget behaviour.
   - Messages carry `content-type: application/json`, a `message-id` and a timestamp. The JSON body is unchanged, so 3.x and 4.x services interoperate.
