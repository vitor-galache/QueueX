using Microsoft.Extensions.DependencyInjection;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.Extensions;
using QueueX.RabbitMQ.Provider;

namespace QueueX.RabbitMQ.Extensions;

public static class RabbitMqServiceCollectionExtensions
{
    /// <summary>
    /// Adiciona e configura o QueueX com o provedor RabbitMQ.
    /// </summary>
    /// <param name="services">A coleção de serviços.</param>
    /// <param name="configure">Ação para configurar as opções da fila.</param>
    /// <returns>A coleção de serviços modificada.</returns>
    public static IServiceCollection AddQueueX(this IServiceCollection services, Action<QueueOptions> configure)
    {
        services.AddQueueXOptionsInternal(configure);
        services.UseRabbitMq();
        return services;
    }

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