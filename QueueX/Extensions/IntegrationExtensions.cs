using Microsoft.Extensions.DependencyInjection;
using QueueX.RabbitMQ.Extensions;

namespace QueueX;

/// <summary>
/// Extensões para integração do QueueX com providers específicos (RabbitMQ ou Kafka).
/// </summary>
public static class IntegrationExtensions
{
    /// <summary>
    /// Extensões para integração do QueueX com providers específicos (RabbitMQ ou Kafka).
    /// </summary>
    public static IServiceCollection UseRabbitMq(this IServiceCollection services)
    {
        return RabbitMqServiceCollectionExtensions.UseRabbitMq(services);
    }

}