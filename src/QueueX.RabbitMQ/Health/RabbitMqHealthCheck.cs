using Microsoft.Extensions.Diagnostics.HealthChecks;
using QueueX.RabbitMQ.Connection;

namespace QueueX.RabbitMQ.Health;

/// <summary>
/// Reports whether the QueueX RabbitMQ connection is open. Register it with
/// <c>services.AddHealthChecks().AddCheck&lt;RabbitMqHealthCheck&gt;("rabbitmq")</c>.
/// </summary>
public sealed class RabbitMqHealthCheck : IHealthCheck
{
    private readonly RabbitMqConnectionProvider _connections;

    internal RabbitMqHealthCheck(RabbitMqConnectionProvider connections) => _connections = connections;

    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var connection = await _connections.GetConnectionAsync(cancellationToken).ConfigureAwait(false);
            return connection.IsOpen
                ? HealthCheckResult.Healthy($"Connected to {connection.Endpoint.HostName}:{connection.Endpoint.Port}.")
                : new HealthCheckResult(context.Registration.FailureStatus, "The RabbitMQ connection is closed (recovering).");
        }
#pragma warning disable CA1031 // A health check reports failures instead of throwing.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "Cannot connect to RabbitMQ.", ex);
        }
    }
}
