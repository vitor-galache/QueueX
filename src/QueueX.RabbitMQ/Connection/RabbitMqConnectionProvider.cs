using System.Reflection;
using Microsoft.Extensions.Logging;
using QueueX.Configuration;
using QueueX.RabbitMQ.Diagnostics;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace QueueX.RabbitMQ.Connection;

/// <summary>
/// Owns the single, lazily-created, auto-recovering broker connection shared by publishers and consumers.
/// </summary>
internal sealed class RabbitMqConnectionProvider : IAsyncDisposable
{
    private static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(30);

    private readonly IConnectionFactory _factory;
    private readonly QueueOptions _options;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;
    private bool _disposed;

    public RabbitMqConnectionProvider(QueueOptions options, ILogger<RabbitMqConnectionProvider> logger, IConnectionFactory? factory = null)
    {
        _options = options;
        _logger = logger;
        _factory = factory ?? CreateFactory(options);
    }

    /// <summary>Delay before the first reconnection attempt; doubles on every attempt. Overridable for tests.</summary>
    internal TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromSeconds(1);

    internal static ConnectionFactory CreateFactory(QueueOptions options) => new()
    {
        HostName = options.Host,
        Port = options.Port > 0 ? options.Port : AmqpTcpEndpoint.UseDefaultPort,
        UserName = string.IsNullOrEmpty(options.User) ? ConnectionFactory.DefaultUser : options.User,
        Password = string.IsNullOrEmpty(options.Password) ? ConnectionFactory.DefaultPass : options.Password,
        VirtualHost = options.VirtualHost,
        ClientProvidedName = options.ClientName ?? Assembly.GetEntryAssembly()?.GetName().Name ?? "QueueX",
        AutomaticRecoveryEnabled = true,
        TopologyRecoveryEnabled = true,
    };

    public async ValueTask<IConnection> GetConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = Volatile.Read(ref _connection);
        if (connection is not null)
        {
            return connection;
        }

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_connection is null)
            {
                var created = await ConnectWithRetryAsync(cancellationToken).ConfigureAwait(false);
                Volatile.Write(ref _connection, created);
                Log.Connected(_logger, created.Endpoint.HostName, created.Endpoint.Port);
            }

            return _connection!;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async Task<IConnection> ConnectWithRetryAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await _factory.CreateConnectionAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (BrokerUnreachableException ex) when (attempt < _options.ConnectionRetryCount)
            {
                var delay = Backoff.Exponential(RetryBaseDelay, attempt, MaxRetryDelay);
                Log.ConnectionAttemptFailed(_logger, ex, attempt + 1, _options.ConnectionRetryCount + 1, delay);
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _lock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            if (_connection is not null)
            {
                await _connection.DisposeAsync().ConfigureAwait(false);
                _connection = null;
            }
        }
        finally
        {
            _lock.Release();
        }
    }
}
