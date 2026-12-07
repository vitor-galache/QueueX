# Changelog

## 4.0.0 (unreleased)

A reliability and performance release. It contains breaking changes; see [Migrating from 3.x](#migrating-from-3x).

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
- `ConsumerOptions` (concurrency, prefetch, retries, dead-lettering) on `AddQueueConsumer`.
- `QueueOptions`: `VirtualHost`, `ClientName`, `ConnectionRetryCount`, `PublisherChannelPoolSize`, `PublisherConfirms`, `JsonSerializerOptions`.
- Native AOT and trimming compatibility (with a source-generated `JsonSerializerContext`).
- Structured logging via `ILogger`.
- Source Link and symbol packages.

### Tooling
- Repository reorganized into `src/`, `tests/`, `samples/`, `benchmarks/`, with `QueueX.slnx`.
- Central package management, shared build props, analyzers with warnings as errors.
- RabbitMQ.Client 7.3, Microsoft.Extensions 10, xUnit v3 on Microsoft Testing Platform.
- Integration tests against a real RabbitMQ via Testcontainers.
- CI on every push and pull request.

## Migrating from 3.x

1. **Consumers** receive a `CancellationToken`:
   ```diff
   - public async ValueTask HandleAsync(MyMessage message)
   + public async ValueTask HandleAsync(MyMessage message, CancellationToken cancellationToken)
   ```
   Consumers are now **scoped** (one instance per message). Move state that must outlive a message into a singleton service.

2. **Publishing** returns `ValueTask` and accepts a `CancellationToken`. `IMessagePublisher` gained `PublishBatchAsync`, so custom implementations must add it.

3. **`QueueOptions.Instance`** was removed. Use `VirtualHost`.

4. **`IQueueProvider`** (only relevant if you implemented a provider): `CreatePublisher()` → `Publisher`, `RegisterConsumer` → `SubscribeAsync(queue, handler, options, ct)` returning an `IConsumerSubscription`.

5. **Behaviour changes to be aware of:**
   - A failing message is retried 3 times and then moved to `{queue}.dlq` (it used to be dropped). Set `DeadLetterEnabled = false` to reject without requeue instead.
   - `PublishAsync` now waits for the broker's confirmation. Set `PublisherConfirms = false` to keep fire-and-forget behaviour.
   - Messages are published with `content-type: application/json`. The JSON format is unchanged, so 3.x and 4.x services interoperate.
