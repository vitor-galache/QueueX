namespace QueueX.Configuration;

/// <summary>
/// Connection options shared by QueueX providers.
/// </summary>
public class QueueOptions
{
    /// <summary>Broker host name.</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>Broker port.</summary>
    public int Port { get; set; }

    /// <summary>User name used to authenticate against the broker.</summary>
    public string User { get; set; } = string.Empty;

    /// <summary>Password used to authenticate against the broker.</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>Optional instance identifier.</summary>
    public string? Instance { get; set; }
}
