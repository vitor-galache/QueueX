using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.Extensions;
using QueueX.RabbitMQ.Connection;
using QueueX.RabbitMQ.Provider;
using QueueX.RabbitMQ.Publisher;
using QueueX.RabbitMQ.Serialization;

namespace QueueX.RabbitMQ.Extensions;

/// <summary>
/// Dependency-injection registration for the RabbitMQ provider.
/// </summary>
public static class RabbitMqServiceCollectionExtensions
{
    /// <summary>
    /// Adds QueueX using the RabbitMQ provider.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Configures the connection options.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection AddQueueX(this IServiceCollection services, Action<QueueOptions> configure)
    {
        services.AddQueueXOptionsInternal(configure);
        services.UseRabbitMq();
        return services;
    }

    /// <summary>
    /// Registers RabbitMQ as the QueueX provider. Requires <see cref="QueueOptions"/> to be registered.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection UseRabbitMq(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton(sp => new RabbitMqConnectionProvider(
            sp.GetRequiredService<QueueOptions>(),
            LoggerFactory(sp).CreateLogger<RabbitMqConnectionProvider>()));

        services.TryAddSingleton(sp => new JsonMessageSerializer(
            sp.GetRequiredService<QueueOptions>().JsonSerializerOptions));

        services.TryAddSingleton(sp => new RabbitMqPublisher(
            sp.GetRequiredService<RabbitMqConnectionProvider>(),
            sp.GetRequiredService<QueueOptions>(),
            sp.GetRequiredService<JsonMessageSerializer>()));

        services.TryAddSingleton<IQueueProvider>(sp => new RabbitMqProvider(
            sp.GetRequiredService<RabbitMqConnectionProvider>(),
            sp.GetRequiredService<RabbitMqPublisher>(),
            sp.GetRequiredService<JsonMessageSerializer>(),
            LoggerFactory(sp)));

        services.TryAddSingleton<IMessagePublisher>(sp => sp.GetRequiredService<RabbitMqPublisher>());

        return services;
    }

    private static ILoggerFactory LoggerFactory(IServiceProvider sp) =>
        sp.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance;
}
