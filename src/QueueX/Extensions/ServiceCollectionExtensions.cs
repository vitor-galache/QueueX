using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using QueueX.Builder;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.Publishing;
using QueueX.Serialization;
using QueueX.Services;

namespace QueueX.Extensions;

/// <summary>
/// Dependency-injection registration for QueueX.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds QueueX. Choose a provider and register consumers in <paramref name="configure"/>:
    /// <code>
    /// services.AddQueueX(queuex => queuex
    ///     .UseRabbitMq(rabbit => rabbit.ConnectionString = "amqp://localhost")
    ///     .AddConsumer&lt;OrderPlacedConsumer, OrderPlaced&gt;("orders"));
    /// </code>
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Configures QueueX.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddQueueX(this IServiceCollection services, Action<IQueueXBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configure);

        var builder = new QueueXBuilder(services);
        configure(builder);

        if (!services.Any(d => d.ServiceType == typeof(IQueueProvider)))
        {
            throw new InvalidOperationException(
                "No QueueX provider was configured. Call a provider method such as UseRabbitMq() inside AddQueueX().");
        }

        AddCoreServices(services);
        return services;
    }

    /// <summary>
    /// Registers <typeparamref name="TConsumer"/> to consume <typeparamref name="TMessage"/> from <paramref name="queueOrTopic"/>.
    /// Equivalent to <see cref="IQueueXBuilder.AddConsumer{TConsumer, TMessage}"/>; useful for registering consumers
    /// from separate modules. The same consumer may be registered for several queues, and several consumers may
    /// handle the same message type.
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

        AddCoreServices(services);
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

    private static void AddCoreServices(IServiceCollection services)
    {
        services.TryAddSingleton<IMessageSerializer>(_ => new SystemTextJsonMessageSerializer());
        services.TryAddSingleton<IMessagePublisher>(sp => new InstrumentedMessagePublisher(sp.GetRequiredService<IQueueProvider>()));
        services.TryAddScoped<MessageContextAccessor>();
        services.TryAddScoped(sp => sp.GetRequiredService<MessageContextAccessor>().Context
            ?? throw new InvalidOperationException("MessageContext is only available while a QueueX consumer is handling a message."));
    }
}
