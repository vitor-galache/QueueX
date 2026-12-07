using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace QueueX.Serialization;

/// <summary>
/// Default serializer: System.Text.Json over UTF-8 bytes, with no intermediate strings or arrays.
/// Resolves metadata through <see cref="JsonSerializerOptions.GetTypeInfo(Type)"/>, so it is
/// trimming/Native AOT safe when the options carry a source-generated <c>TypeInfoResolver</c>.
/// </summary>
public sealed class SystemTextJsonMessageSerializer : IMessageSerializer
{
    [ThreadStatic]
    private static Utf8JsonWriter? t_writer;

    [ThreadStatic]
    private static SystemTextJsonMessageSerializer? t_writerOwner;

    private readonly JsonSerializerOptions _options;
    private readonly JsonWriterOptions _writerOptions;

    /// <summary>Creates a serializer with default <see cref="JsonSerializerOptions"/>.</summary>
    public SystemTextJsonMessageSerializer()
        : this(new JsonSerializerOptions())
    {
    }

    /// <summary>Creates a serializer. <paramref name="options"/> is copied, not modified.</summary>
    /// <param name="options">Serializer options.</param>
    public SystemTextJsonMessageSerializer(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Without a resolver, fall back to reflection unless the app disabled it (Native AOT does by
        // default), in which case a source-generated resolver must be supplied.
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

    /// <inheritdoc />
    public string ContentType => "application/json";

    /// <inheritdoc />
    public void Serialize<TMessage>(TMessage message, IBufferWriter<byte> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);

        var writer = RentWriter(destination);
        JsonSerializer.Serialize(writer, message, GetTypeInfo<TMessage>());
        writer.Flush();
    }

    /// <inheritdoc />
    public TMessage? Deserialize<TMessage>(ReadOnlySpan<byte> data) =>
        JsonSerializer.Deserialize(data, GetTypeInfo<TMessage>());

    private JsonTypeInfo<TMessage> GetTypeInfo<TMessage>() => (JsonTypeInfo<TMessage>)_options.GetTypeInfo(typeof(TMessage));

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Only reached when JsonSerializer.IsReflectionEnabledByDefault is true.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Only reached when JsonSerializer.IsReflectionEnabledByDefault is true.")]
    private static DefaultJsonTypeInfoResolver CreateReflectionResolver() => new();

    // One writer per thread (per serializer instance), reset onto each destination: no writer allocation per message.
    private Utf8JsonWriter RentWriter(IBufferWriter<byte> destination)
    {
        if (t_writer is null || !ReferenceEquals(t_writerOwner, this))
        {
            t_writer = new Utf8JsonWriter(destination, _writerOptions);
            t_writerOwner = this;
        }
        else
        {
            t_writer.Reset(destination);
        }

        return t_writer;
    }
}
