using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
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
    /// Registers QueueX options.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Configures the options.</param>
    internal static IServiceCollection AddQueueXOptionsInternal(this IServiceCollection services, Action<QueueOptions> configure)
    {
        var options = new QueueOptions();
        configure(options);
        services.AddSingleton(options);

        return services;
    }
    
    /// <summary>
    /// Registers a typed consumer for a queue or topic.
    /// </summary>
    /// <typeparam name="TConsumer">Consumer type.</typeparam>
    /// <typeparam name="TMessage">Message type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <param name="queueOrTopic">Queue or topic name.</param>
    public static IServiceCollection AddQueueConsumer<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TConsumer, TMessage>(
        this IServiceCollection services,
        string queueOrTopic)
        where TConsumer : class, IMessageConsumer<TMessage>
    {
        services.AddTransient<IMessageConsumer<TMessage>, TConsumer>();

        services.AddHostedService(sp =>
            new QueueConsumerHostedService<TMessage>(
                sp.GetRequiredService<IQueueProvider>(),
                sp.GetRequiredService<IMessageConsumer<TMessage>>(),
                queueOrTopic));

        return services;
    }
}