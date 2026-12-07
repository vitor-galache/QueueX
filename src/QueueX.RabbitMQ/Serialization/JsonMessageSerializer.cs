using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace QueueX.RabbitMQ.Serialization;

/// <summary>
/// System.Text.Json serializer working directly on UTF-8 bytes. Resolves metadata through
/// <see cref="JsonSerializerOptions.GetTypeInfo(Type)"/>, so it is trimming/AOT-safe when the
/// options carry a source-generated <c>TypeInfoResolver</c>.
/// </summary>
internal sealed class JsonMessageSerializer
{
    [ThreadStatic]
    private static Utf8JsonWriter? t_writer;

    [ThreadStatic]
    private static JsonMessageSerializer? t_writerOwner;

    private readonly JsonSerializerOptions _options;
    private readonly JsonWriterOptions _writerOptions;

    public JsonMessageSerializer(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Without a resolver, fall back to reflection unless the app disabled it (Native AOT does by default),
        // in which case the user must supply a source-generated resolver. The caller's instance is not mutated.
        _options = options.TypeInfoResolver is null && JsonSerializer.IsReflectionEnabledByDefault
            ? new JsonSerializerOptions(options) { TypeInfoResolver = CreateReflectionResolver() }
            : options;
        _writerOptions = new JsonWriterOptions
        {
            Encoder = options.Encoder,
            Indented = options.WriteIndented,
            MaxDepth = options.MaxDepth,
            SkipValidation = true,
        };
    }

    public const string ContentType = "application/json";

    /// <summary>Serializes into a pooled buffer. The caller owns (and must dispose) the result.</summary>
    public PooledBufferWriter Serialize<TMessage>(TMessage message)
    {
        var buffer = new PooledBufferWriter();
        try
        {
            var writer = RentWriter(buffer);
            JsonSerializer.Serialize(writer, message, GetTypeInfo<TMessage>());
            writer.Flush();
            return buffer;
        }
        catch
        {
            buffer.Dispose();
            throw;
        }
    }

    public TMessage? Deserialize<TMessage>(ReadOnlySpan<byte> utf8Json) =>
        JsonSerializer.Deserialize(utf8Json, GetTypeInfo<TMessage>());

    private JsonTypeInfo<TMessage> GetTypeInfo<TMessage>() => (JsonTypeInfo<TMessage>)_options.GetTypeInfo(typeof(TMessage));

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Only reached when JsonSerializer.IsReflectionEnabledByDefault is true.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Only reached when JsonSerializer.IsReflectionEnabledByDefault is true.")]
    private static DefaultJsonTypeInfoResolver CreateReflectionResolver() => new();

    // One writer per thread (per serializer), reset onto each new buffer: avoids allocating a writer per message.
    private Utf8JsonWriter RentWriter(PooledBufferWriter buffer)
    {
        if (t_writer is null || !ReferenceEquals(t_writerOwner, this))
        {
            t_writer = new Utf8JsonWriter(buffer, _writerOptions);
            t_writerOwner = this;
        }
        else
        {
            t_writer.Reset(buffer);
        }

        return t_writer;
    }
}
