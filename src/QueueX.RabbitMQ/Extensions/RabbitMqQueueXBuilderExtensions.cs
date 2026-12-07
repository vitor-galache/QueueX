using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using QueueX.Builder;
using QueueX.RabbitMQ.Configuration;
using QueueX.RabbitMQ.Connection;
using QueueX.RabbitMQ.Health;
using QueueX.RabbitMQ.Provider;
using QueueX.RabbitMQ.Publisher;
using QueueX.Serialization;

namespace QueueX.RabbitMQ.Extensions;

/// <summary>
/// Registers RabbitMQ as the QueueX provider.
/// </summary>
public static class RabbitMqQueueXBuilderExtensions
{
    /// <summary>Uses RabbitMQ, configured in code.</summary>
    /// <param name="builder">The QueueX builder.</param>
    /// <param name="configure">Configures the connection; defaults to <c>guest@localhost:5672</c>.</param>
    /// <returns>The same builder.</returns>
    public static IQueueXBuilder UseRabbitMq(this IQueueXBuilder builder, Action<RabbitMqOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        var options = AddRabbitMq(builder);
        if (configure is not null)
        {
            options.Configure(configure);
        }

        return builder;
    }

    /// <summary>Uses RabbitMQ with an AMQP URI such as <c>amqp://user:pass@host:5672/vhost</c>.</summary>
    /// <param name="builder">The QueueX builder.</param>
    /// <param name="connectionString">The AMQP URI.</param>
    /// <returns>The same builder.</returns>
    public static IQueueXBuilder UseRabbitMq(this IQueueXBuilder builder, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return builder.UseRabbitMq(o => o.ConnectionString = connectionString);
    }

    /// <summary>
    /// Uses RabbitMQ, binding <see cref="RabbitMqOptions"/> from a configuration section
    /// (for example <c>builder.Configuration.GetSection("QueueX:RabbitMQ")</c>).
    /// </summary>
    /// <param name="builder">The QueueX builder.</param>
    /// <param name="configuration">The configuration section.</param>
    /// <returns>The same builder.</returns>
    public static IQueueXBuilder UseRabbitMq(this IQueueXBuilder builder, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);

        AddRabbitMq(builder).Bind(configuration);
        return builder;
    }

    private static OptionsBuilder<RabbitMqOptions> AddRabbitMq(IQueueXBuilder builder)
    {
        var services = builder.Services;

        var options = services.AddOptions<RabbitMqOptions>().ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<RabbitMqOptions>, RabbitMqOptionsValidator>());

        services.TryAddSingleton(sp => new RabbitMqConnectionProvider(
            sp.GetRequiredService<IOptions<RabbitMqOptions>>().Value,
            LoggerFactory(sp).CreateLogger<RabbitMqConnectionProvider>()));

        services.TryAddSingleton(sp => new RabbitMqPublisher(
            sp.GetRequiredService<RabbitMqConnectionProvider>(),
            sp.GetRequiredService<IOptions<RabbitMqOptions>>().Value,
            sp.GetRequiredService<IMessageSerializer>()));

        services.TryAddSingleton(sp => new RabbitMqHealthCheck(sp.GetRequiredService<RabbitMqConnectionProvider>()));

        builder.UseProvider(sp => new RabbitMqProvider(
            sp.GetRequiredService<RabbitMqConnectionProvider>(),
            sp.GetRequiredService<RabbitMqPublisher>(),
            sp.GetRequiredService<IMessageSerializer>(),
            LoggerFactory(sp)));

        return options;
    }

    private static ILoggerFactory LoggerFactory(IServiceProvider sp) =>
        sp.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance;

    /// <summary>Reports every problem with a readable message instead of a generic failure.</summary>
    private sealed class RabbitMqOptionsValidator : IValidateOptions<RabbitMqOptions>
    {
        public ValidateOptionsResult Validate(string? name, RabbitMqOptions options)
        {
            var failures = options.Validate().ToList();
            return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
        }
    }
}
