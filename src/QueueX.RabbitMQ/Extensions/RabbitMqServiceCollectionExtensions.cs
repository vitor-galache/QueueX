using Microsoft.Extensions.DependencyInjection;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.Extensions;
using QueueX.RabbitMQ.Provider;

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
    /// Registers RabbitMQ as the QueueX provider.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The same service collection.</returns>
    public static IServiceCollection UseRabbitMq(this IServiceCollection services)
    {
        services.AddSingleton<IQueueProvider>(sp =>
        {
            var options = sp.GetRequiredService<QueueOptions>();
            return new RabbitMqProvider(options);
        });
        
        services.AddTransient<IMessagePublisher>(sp =>
        {
            var provider = sp.GetRequiredService<IQueueProvider>();
            return provider.CreatePublisher();
        });
        
        return services;
    }
}