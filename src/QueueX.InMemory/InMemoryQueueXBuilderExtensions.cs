using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using QueueX.Builder;
using QueueX.Serialization;

namespace QueueX.InMemory;

/// <summary>Registers the in-process provider.</summary>
public static class InMemoryQueueXBuilderExtensions
{
    /// <summary>
    /// Uses an in-process broker: no external dependencies, same retry/dead-letter/shutdown semantics as the
    /// broker providers. Messages are not persisted and are only visible inside this service provider.
    /// Resolve <see cref="InMemoryBroker"/> to inspect queues in tests.
    /// </summary>
    /// <param name="builder">The QueueX builder.</param>
    /// <returns>The same builder.</returns>
    public static IQueueXBuilder UseInMemory(this IQueueXBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.TryAddSingleton<InMemoryBroker>();
        return builder.UseProvider(sp => new InMemoryProvider(
            sp.GetRequiredService<InMemoryBroker>(),
            sp.GetRequiredService<IMessageSerializer>(),
            sp.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance));
    }
}
