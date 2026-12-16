using System.Buffers;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml;

/// <summary>An <see cref="IBufferWriter{T}"/> backed by <see cref="ArrayPool{T}"/> arrays.</summary>
internal sealed class PooledByteBufferWriter : IBufferWriter<byte>, IDisposable
{
    private const int MinimumBufferSize = 256;
    private byte[] _buffer;
    private int _index;

    public PooledByteBufferWriter(int initialCapacity = MinimumBufferSize)
    {
        _buffer = ArrayPool<byte>.Shared.Rent(Math.Max(initialCapacity, MinimumBufferSize));
        _index = 0;
    }

    public ReadOnlySpan<byte> WrittenSpan => new ReadOnlySpan<byte>(_buffer, 0, _index);
    public ReadOnlyMemory<byte> WrittenMemory => new ReadOnlyMemory<byte>(_buffer, 0, _index);
    public int WrittenCount => _index;
    public int Capacity => _buffer.Length;

    public void Clear() => _index = 0;

    /// <summary>Drops the first <paramref name="count"/> written bytes, moving the rest to the start.</summary>
    public void DiscardStart(int count)
    {
        if (count <= 0)
        {
            return;
        }

        Buffer.BlockCopy(_buffer, count, _buffer, 0, _index - count);
        _index -= count;
    }

    public void Advance(int count)
    {
        if (count < 0 || _index + count > _buffer.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(count));
        }

        _index += count;
    }

    public Memory<byte> GetMemory(int sizeHint = 0)
    {
        EnsureCapacity(sizeHint);
        return _buffer.AsMemory(_index);
    }

    public Span<byte> GetSpan(int sizeHint = 0)
    {
        EnsureCapacity(sizeHint);
        return _buffer.AsSpan(_index);
    }

    private void EnsureCapacity(int sizeHint)
    {
        if (sizeHint <= 0)
        {
            sizeHint = 1;
        }

        if (_buffer.Length - _index >= sizeHint)
        {
            return;
        }

        int newSize = Math.Max(_buffer.Length * 2, _index + sizeHint);
        byte[] newBuffer = ArrayPool<byte>.Shared.Rent(newSize);
        Buffer.BlockCopy(_buffer, 0, newBuffer, 0, _index);
        ArrayPool<byte>.Shared.Return(_buffer);
        _buffer = newBuffer;
    }

    public void WriteToStream(Stream destination) => destination.Write(_buffer, 0, _index);

    public Task WriteToStreamAsync(Stream destination, CancellationToken cancellationToken) =>
        destination.WriteAsync(_buffer, 0, _index, cancellationToken);

    public byte[] ToArray() => WrittenSpan.ToArray();

    public void Dispose()
    {
        byte[] buffer = _buffer;
        if (buffer.Length > 0)
        {
            _buffer = [];
            _index = 0;
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
