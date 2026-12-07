using System.Buffers;

namespace QueueX.Serialization;

/// <summary>
/// Converts messages to and from bytes. The default is System.Text.Json; replace it with
/// <c>UseSerializer</c> on the QueueX builder. Implementations must be thread-safe.
/// </summary>
public interface IMessageSerializer
{
    /// <summary>MIME type written to outgoing messages, e.g. <c>application/json</c>.</summary>
    string ContentType { get; }

    /// <summary>Writes <paramref name="message"/> to <paramref name="destination"/>.</summary>
    /// <typeparam name="TMessage">Message type.</typeparam>
    /// <param name="message">The message.</param>
    /// <param name="destination">Buffer that receives the serialized bytes.</param>
    void Serialize<TMessage>(TMessage message, IBufferWriter<byte> destination);

    /// <summary>Reads a message. Throwing marks the message as poison (it is dead-lettered without retries).</summary>
    /// <typeparam name="TMessage">Message type.</typeparam>
    /// <param name="data">Serialized bytes.</param>
    TMessage? Deserialize<TMessage>(ReadOnlySpan<byte> data);
}
