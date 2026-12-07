using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using QueueX.Configuration;
using QueueX.Contracts;
using QueueX.Serialization;

namespace QueueX.Builder;

/// <summary>
/// Configures QueueX inside <c>services.AddQueueX(...)</c>: pick a provider, register consumers, choose a serializer.
/// </summary>
public interface IQueueXBuilder
{
    /// <summary>The service collection being configured.</summary>
    IServiceCollection Services { get; }

    /// <summary>
    /// Registers the transport. Called by provider packages (for example <c>UseRabbitMq</c>); only one provider is allowed.
    /// </summary>
    /// <typeparam name="TProvider">Provider type.</typeparam>
    /// <param name="factory">Creates the provider.</param>
    /// <returns>The same builder.</returns>
    IQueueXBuilder UseProvider<TProvider>(Func<IServiceProvider, TProvider> factory)
        where TProvider : class, IQueueProvider;

    /// <summary>Replaces the default System.Text.Json serializer.</summary>
    /// <param name="serializer">The serializer to use for every message.</param>
    /// <returns>The same builder.</returns>
    IQueueXBuilder UseSerializer(IMessageSerializer serializer);

    /// <summary>
    /// Registers <typeparamref name="TConsumer"/> to consume <typeparamref name="TMessage"/> from <paramref name="queueOrTopic"/>.
    /// </summary>
    /// <typeparam name="TConsumer">Consumer type, resolved from a new DI scope for every message.</typeparam>
    /// <typeparam name="TMessage">Message type.</typeparam>
    /// <param name="queueOrTopic">Queue or topic name.</param>
    /// <param name="configure">Optional consumer options.</param>
    /// <returns>The same builder.</returns>
    IQueueXBuilder AddConsumer<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TConsumer, TMessage>(
        string queueOrTopic,
        Action<ConsumerOptions>? configure = null)
        where TConsumer : class, IMessageConsumer<TMessage>;
}
