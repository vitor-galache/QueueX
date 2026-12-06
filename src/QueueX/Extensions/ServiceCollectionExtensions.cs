using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.Services;

namespace QueueX.Extensions;

/// <summary>
/// Dependency-injection registration for QueueX.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the shared <see cref="QueueOptions"/>. Called by provider packages.
    /// </summary>
    internal static IServiceCollection AddQueueXOptionsInternal(this IServiceCollection services, Action<QueueOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new QueueOptions();
        configure(options);
        services.TryAddSingleton(options);

        return services;
    }

    /// <summary>
    /// Registers <typeparamref name="TConsumer"/> to consume <typeparamref name="TMessage"/> from <paramref name="queueOrTopic"/>.
    /// The same consumer type may be registered for several queues, and several consumers may handle the same message type.
    /// </summary>
    /// <typeparam name="TConsumer">Consumer type. Resolved from a new DI scope for every message.</typeparam>
    /// <typeparam name="TMessage">Message type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="queueOrTopic">Queue or topic name.</param>
    /// <param name="configure">Optional consumer options (prefetch, concurrency, retries, dead-lettering).</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddQueueConsumer<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TConsumer, TMessage>(
        this IServiceCollection services,
        string queueOrTopic,
        Action<ConsumerOptions>? configure = null)
        where TConsumer : class, IMessageConsumer<TMessage>
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(queueOrTopic);

        var options = new ConsumerOptions();
        configure?.Invoke(options);
        options.Validate();

        services.TryAddScoped<TConsumer>();

        // Registered directly (not via AddHostedService) so that registering the same consumer
        // for two queues yields two hosted services instead of being de-duplicated.
        services.AddSingleton<IHostedService>(sp =>
            new QueueConsumerHostedService<TConsumer, TMessage>(
                sp.GetRequiredService<IQueueProvider>(),
                sp.GetRequiredService<IServiceScopeFactory>(),
                queueOrTopic,
                options));

        return services;
    }
}
