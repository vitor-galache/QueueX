using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.Extensions;
using QueueX.Serialization;

namespace QueueX.Builder;

internal sealed class QueueXBuilder(IServiceCollection services) : IQueueXBuilder
{
    public IServiceCollection Services { get; } = services;

    public IQueueXBuilder UseProvider<TProvider>(Func<IServiceProvider, TProvider> factory)
        where TProvider : class, IQueueProvider
    {
        ArgumentNullException.ThrowIfNull(factory);

        var existing = Services.FirstOrDefault(d => d.ServiceType == typeof(IQueueProvider));
        if (existing is not null)
        {
            throw new InvalidOperationException(
                $"A QueueX provider is already registered ({existing.ImplementationType?.Name ?? "factory"}). Only one provider can be used per application.");
        }

        Services.AddSingleton<IQueueProvider, TProvider>(factory);
        return this;
    }

    public IQueueXBuilder UseSerializer(IMessageSerializer serializer)
    {
        ArgumentNullException.ThrowIfNull(serializer);
        Services.Replace(ServiceDescriptor.Singleton(serializer));
        return this;
    }

    public IQueueXBuilder AddConsumer<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TConsumer, TMessage>(
        string queueOrTopic,
        Action<ConsumerOptions>? configure = null)
        where TConsumer : class, IMessageConsumer<TMessage>
    {
        Services.AddQueueConsumer<TConsumer, TMessage>(queueOrTopic, configure);
        return this;
    }
}
