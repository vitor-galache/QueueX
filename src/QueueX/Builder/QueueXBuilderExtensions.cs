using System.Text.Json;
using QueueX.Serialization;

namespace QueueX.Builder;

/// <summary>Convenience methods for <see cref="IQueueXBuilder"/>.</summary>
public static class QueueXBuilderExtensions
{
    /// <summary>Uses System.Text.Json with custom options (naming policy, converters, source-generated resolver, ...).</summary>
    /// <param name="builder">The builder.</param>
    /// <param name="configure">Configures the serializer options.</param>
    /// <returns>The same builder.</returns>
    public static IQueueXBuilder UseSystemTextJson(this IQueueXBuilder builder, Action<JsonSerializerOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        var options = new JsonSerializerOptions();
        configure(options);
        return builder.UseSerializer(new SystemTextJsonMessageSerializer(options));
    }
}
