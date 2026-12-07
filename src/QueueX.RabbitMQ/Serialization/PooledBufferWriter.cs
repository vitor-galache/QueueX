using System.Buffers;

namespace QueueX.RabbitMQ.Serialization;

/// <summary>
/// <see cref="IBufferWriter{T}"/> backed by <see cref="ArrayPool{T}.Shared"/>. Disposing returns the array.
/// Handed to RabbitMQ.Client as the publish body owner so the payload is never copied.
/// </summary>
internal sealed class PooledBufferWriter : IBufferWriter<byte>, IDisposable
{
    private const int MinimumSize = 256;
    private byte[]? _buffer;
    private int _written;

    public PooledBufferWriter(int initialSize = MinimumSize) =>
        _buffer = ArrayPool<byte>.Shared.Rent(Math.Max(initialSize, MinimumSize));

    public ReadOnlyMemory<byte> WrittenMemory => Buffer.AsMemory(0, _written);

    public int WrittenCount => _written;

    private byte[] Buffer => _buffer ?? throw new ObjectDisposedException(nameof(PooledBufferWriter));

    public void Advance(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (_written + count > Buffer.Length)
        {
            throw new InvalidOperationException("Cannot advance past the end of the buffer.");
        }

        _written += count;
    }

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        EnsureCapacity(sizeHint);
        return Buffer.AsMemory(_written);
    }

    public Span<byte> GetSpan(int sizeHint = 0)
    {
        EnsureCapacity(sizeHint);
        return Buffer.AsSpan(_written);
    }

    private void EnsureCapacity(int sizeHint)
    {
        var current = Buffer;
        sizeHint = Math.Max(sizeHint, 1);
        if (current.Length - _written >= sizeHint)
        {
            return;
        }

        var newSize = Math.Max(current.Length * 2, _written + sizeHint);
        var grown = ArrayPool<byte>.Shared.Rent(newSize);
        current.AsSpan(0, _written).CopyTo(grown);
        ArrayPool<byte>.Shared.Return(current);
        _buffer = grown;
    }

    public void Dispose()
    {
        var buffer = Interlocked.Exchange(ref _buffer, null);
        if (buffer is not null)
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
