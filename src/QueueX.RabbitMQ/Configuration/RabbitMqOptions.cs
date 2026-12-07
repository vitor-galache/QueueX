namespace QueueX.RabbitMQ.Configuration;

/// <summary>
/// RabbitMQ connection and publisher settings. Bindable from configuration (default section <c>QueueX:RabbitMQ</c>).
/// </summary>
public sealed class RabbitMqOptions
{
    /// <summary>Default configuration section.</summary>
    public const string DefaultSectionName = "QueueX:RabbitMQ";

    /// <summary>
    /// AMQP URI, e.g. <c>amqp://user:pass@host:5672/vhost</c> (use <c>amqps://</c> for TLS).
    /// When set, it overrides <see cref="Host"/>, <see cref="Port"/>, <see cref="User"/>, <see cref="Password"/> and <see cref="VirtualHost"/>.
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>Broker host name. Defaults to <c>localhost</c>.</summary>
    public string Host { get; set; } = "localhost";

    /// <summary>Broker port. Defaults to 5672.</summary>
    public int Port { get; set; } = 5672;

    /// <summary>User name. Defaults to <c>guest</c>.</summary>
    public string User { get; set; } = "guest";

    /// <summary>Password. Defaults to <c>guest</c>.</summary>
    public string Password { get; set; } = "guest";

    /// <summary>Virtual host. Defaults to <c>/</c>.</summary>
    public string VirtualHost { get; set; } = "/";

    /// <summary>Connection name shown in the management UI. Defaults to the entry assembly name.</summary>
    public string? ClientName { get; set; }

    /// <summary>
    /// How many times the initial connection is retried (exponential backoff) before giving up. Defaults to 5.
    /// Once connected, the client's automatic recovery takes over.
    /// </summary>
    public int ConnectionRetryCount { get; set; } = 5;

    /// <summary>Maximum number of channels kept open for publishing. Defaults to the processor count (minimum 4).</summary>
    public int PublisherChannelPoolSize { get; set; } = Math.Max(Environment.ProcessorCount, 4);

    /// <summary>
    /// When <see langword="true"/> (the default), publishing completes only after the broker confirms the
    /// message, and unroutable messages throw. Disable for maximum throughput when occasional loss is acceptable.
    /// </summary>
    public bool PublisherConfirms { get; set; } = true;

    internal IEnumerable<string> Validate()
    {
        if (!string.IsNullOrWhiteSpace(ConnectionString))
        {
            if (!Uri.TryCreate(ConnectionString, UriKind.Absolute, out var uri) || (uri.Scheme != "amqp" && uri.Scheme != "amqps"))
            {
                yield return "ConnectionString must be an absolute amqp:// or amqps:// URI.";
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(Host))
            {
                yield return "Host is required when ConnectionString is not set.";
            }

            if (Port is < 1 or > 65535)
            {
                yield return "Port must be between 1 and 65535.";
            }
        }

        if (ConnectionRetryCount < 0)
        {
            yield return "ConnectionRetryCount cannot be negative.";
        }

        if (PublisherChannelPoolSize < 1)
        {
            yield return "PublisherChannelPoolSize must be at least 1.";
        }
    }
}
