using System.Text.Json;

namespace QueueX.Configuration;

/// <summary>
/// Connection and serialization options shared by QueueX providers.
/// </summary>
public class QueueOptions
{
    /// <summary>Broker host name. Defaults to <c>localhost</c>.</summary>
    public string Host { get; set; } = "localhost";

    /// <summary>Broker port. <c>0</c> uses the provider default (5672 for RabbitMQ).</summary>
    public int Port { get; set; }

    /// <summary>User name used to authenticate against the broker.</summary>
    public string User { get; set; } = string.Empty;

    /// <summary>Password used to authenticate against the broker.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Virtual host (RabbitMQ). Defaults to <c>/</c>.</summary>
    public string VirtualHost { get; set; } = "/";

    /// <summary>
    /// Name reported to the broker for this client connection (shown in the management UI).
    /// Defaults to the entry assembly name.
    /// </summary>
    public string? ClientName { get; set; }

    /// <summary>
    /// How many times the initial connection is retried (with exponential backoff) before giving up.
    /// Defaults to 5. Once connected, the provider's automatic recovery takes over.
    /// </summary>
    public int ConnectionRetryCount { get; set; } = 5;

    /// <summary>
    /// Maximum number of channels the publisher keeps open, which bounds concurrent publishes.
    /// Defaults to the processor count (minimum 4).
    /// </summary>
    public int PublisherChannelPoolSize { get; set; } = Math.Max(Environment.ProcessorCount, 4);

    /// <summary>
    /// When <see langword="true"/> (the default), <c>PublishAsync</c> completes only after the broker
    /// confirms it has the message, and unroutable messages throw. Disable for maximum throughput
    /// when occasional loss is acceptable.
    /// </summary>
    public bool PublisherConfirms { get; set; } = true;

    /// <summary>
    /// Serializer options used for message payloads. For trimming/Native AOT, set a
    /// <see cref="JsonSerializerOptions.TypeInfoResolver"/> (for example a source-generated <c>JsonSerializerContext</c>).
    /// </summary>
    public JsonSerializerOptions JsonSerializerOptions { get; set; } = new();
}
