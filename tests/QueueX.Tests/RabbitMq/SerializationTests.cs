using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using QueueX.RabbitMQ.Serialization;

namespace QueueX.Tests.RabbitMq;

public class SerializationTests
{
    [Fact]
    public void Buffer_grows_beyond_its_initial_size_and_keeps_content()
    {
        using var buffer = new PooledBufferWriter(initialSize: 16);
        var data = Enumerable.Range(0, 10_000).Select(i => (byte)i).ToArray();

        foreach (var chunk in data.Chunk(100))
        {
            chunk.CopyTo(buffer.GetSpan(chunk.Length));
            buffer.Advance(chunk.Length);
        }

        Assert.Equal(data, buffer.WrittenMemory.ToArray());
    }

    [Fact]
    public void Buffer_dispose_is_idempotent_and_blocks_further_use()
    {
        var buffer = new PooledBufferWriter();
        buffer.Dispose();
        buffer.Dispose();

        Assert.Throws<ObjectDisposedException>(() => buffer.GetSpan());
    }

    [Fact]
    public void Round_trips_a_message()
    {
        var serializer = new JsonMessageSerializer(new JsonSerializerOptions());
        var message = new TestMessage("héllo ✓");

        using var body = serializer.Serialize(message);

        Assert.Equal(JsonSerializer.Serialize(message), Encoding.UTF8.GetString(body.WrittenMemory.Span));
        Assert.Equal(message, serializer.Deserialize<TestMessage>(body.WrittenMemory.Span));
    }

    [Fact]
    public void Honours_serializer_options_without_mutating_them()
    {
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        var serializer = new JsonMessageSerializer(options);

        using var body = serializer.Serialize(new TestMessage("x"));

        Assert.Equal("""{"content":"x"}""", Encoding.UTF8.GetString(body.WrittenMemory.Span));
        Assert.Null(options.TypeInfoResolver);
        Assert.False(options.IsReadOnly);
    }

    [Fact]
    public void Uses_a_source_generated_resolver_when_provided()
    {
        var serializer = new JsonMessageSerializer(new JsonSerializerOptions { TypeInfoResolver = TestJsonContext.Default });

        using var body = serializer.Serialize(new TestMessage("aot"));

        Assert.Equal(new TestMessage("aot"), serializer.Deserialize<TestMessage>(body.WrittenMemory.Span));
    }

    [Fact]
    public void Separate_serializers_on_the_same_thread_keep_their_own_options()
    {
        var camel = new JsonMessageSerializer(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var indented = new JsonMessageSerializer(new JsonSerializerOptions { WriteIndented = true });

        using var a = camel.Serialize(new TestMessage("x"));
        using var b = indented.Serialize(new TestMessage("x"));
        using var c = camel.Serialize(new TestMessage("x"));

        Assert.Equal("""{"content":"x"}""", Encoding.UTF8.GetString(c.WrittenMemory.Span));
        Assert.Contains('\n', Encoding.UTF8.GetString(b.WrittenMemory.Span));
    }

    [Fact]
    public void Large_payloads_are_serialized_completely()
    {
        var serializer = new JsonMessageSerializer(new JsonSerializerOptions());
        var message = new TestMessage(new string('a', 100_000));

        using var body = serializer.Serialize(message);

        Assert.Equal(message, serializer.Deserialize<TestMessage>(body.WrittenMemory.Span));
    }
}

[JsonSerializable(typeof(TestMessage))]
internal sealed partial class TestJsonContext : JsonSerializerContext;
