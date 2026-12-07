using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.Diagnostics;

namespace QueueX.Services;

/// <summary>
/// Hosts one subscription: starts it with the application and drains it on shutdown.
/// Every handler execution gets its own DI scope, <see cref="MessageContext"/> and telemetry span.
/// </summary>
internal sealed class QueueConsumerHostedService<TConsumer, TMessage> : IHostedService, IAsyncDisposable
    where TConsumer : class, IMessageConsumer<TMessage>
{
    private readonly IQueueProvider _provider;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly string _queueOrTopic;
    private readonly ConsumerOptions _options;
    private IConsumerSubscription? _subscription;

    public QueueConsumerHostedService(
        IQueueProvider provider,
        IServiceScopeFactory scopeFactory,
        string queueOrTopic,
        ConsumerOptions options)
    {
        _provider = provider;
        _scopeFactory = scopeFactory;
        _queueOrTopic = queueOrTopic;
        _options = options;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _subscription = await _provider
            .SubscribeAsync<TMessage>(_queueOrTopic, HandleAsync, _options, cancellationToken)
            .ConfigureAwait(false);
    }

    public Task StopAsync(CancellationToken cancellationToken) =>
        _subscription?.StopAsync(cancellationToken) ?? Task.CompletedTask;

    public ValueTask DisposeAsync() => _subscription?.DisposeAsync() ?? ValueTask.CompletedTask;

    internal async ValueTask HandleAsync(TMessage message, MessageContext context, CancellationToken cancellationToken)
    {
        using var activity = QueueXInstrumentation.StartProcess(_provider.Name, context);
        var start = Stopwatch.GetTimestamp();
        try
        {
            var scope = _scopeFactory.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
            {
                scope.ServiceProvider.GetRequiredService<MessageContextAccessor>().Context = context;
                var consumer = scope.ServiceProvider.GetRequiredService<TConsumer>();
                await consumer.HandleAsync(message, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            QueueXInstrumentation.RecordProcess(_provider.Name, context, start, ex, activity);
            throw;
        }

        QueueXInstrumentation.RecordProcess(_provider.Name, context, start, null, activity);
    }
}
