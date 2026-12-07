using System.Buffers;
using System.Text;
using System.Text.Json;
using BenchmarkDotNet.Attributes;

namespace QueueX.Benchmarks;

/// <summary>Serialization cost per message, isolated from the network.</summary>
[MemoryDiagnoser]
public class SerializationBenchmarks
{
    private static readonly JsonSerializerOptions Options = new();
    private readonly ArrayBufferWriter<byte> _buffer = new(1024);
    private readonly Utf8JsonWriter _writer = new(Stream.Null);
    private byte[] _payload = [];

    [GlobalSetup]
    public void Setup() => _payload = JsonSerializer.SerializeToUtf8Bytes(Payloads.Order, Options);

    [Benchmark(Baseline = true, Description = "v3: Serialize(string) + UTF8.GetBytes")]
    public byte[] Serialize_V3() => Encoding.UTF8.GetBytes(JsonSerializer.Serialize(Payloads.Order, Options));

    [Benchmark(Description = "SerializeToUtf8Bytes")]
    public byte[] Serialize_Utf8Bytes() => JsonSerializer.SerializeToUtf8Bytes(Payloads.Order, Options);

    [Benchmark(Description = "Reused Utf8JsonWriter + buffer")]
    public int Serialize_ReusedWriter()
    {
        _buffer.ResetWrittenCount();
        _writer.Reset(_buffer);
        JsonSerializer.Serialize(_writer, Payloads.Order, Options);
        _writer.Flush();
        return _buffer.WrittenCount;
    }

    [Benchmark(Description = "v3: ToArray + GetString + Deserialize(string)")]
    public OrderPlaced? Deserialize_V3() =>
        JsonSerializer.Deserialize<OrderPlaced>(Encoding.UTF8.GetString(_payload.AsMemory().ToArray()), Options);

    [Benchmark(Description = "Deserialize(ReadOnlySpan<byte>)")]
    public OrderPlaced? Deserialize_Span() => JsonSerializer.Deserialize<OrderPlaced>(_payload.AsSpan(), Options);
}
