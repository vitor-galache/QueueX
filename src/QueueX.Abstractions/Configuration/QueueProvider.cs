namespace QueueX.Configuration;

/// <summary>
/// Messaging providers known to QueueX.
/// </summary>
public enum QueueProvider
{
    /// <summary>RabbitMQ (AMQP 0-9-1).</summary>
    RabbitMq,

    /// <summary>Apache Kafka.</summary>
    Kafka,
}
