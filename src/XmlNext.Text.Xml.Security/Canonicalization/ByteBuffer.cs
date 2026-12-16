namespace XmlNext.Text.Xml.Security;

/// <summary>A growable UTF-8 output buffer.</summary>
internal sealed class ByteBuffer
{
    private byte[] _bytes = new byte[1024];

    public int Length { get; private set; }

    public byte[] ToArray()
    {
        var result = new byte[Length];
        Buffer.BlockCopy(_bytes, 0, result, 0, Length);
        return result;
    }

    public ArraySegment<byte> Written => new(_bytes, 0, Length);

    public void Clear() => Length = 0;

    public void Write(byte value)
    {
        Ensure(1);
        _bytes[Length++] = value;
    }

    /// <summary>Writes ASCII text (markup).</summary>
    public void WriteAscii(string text)
    {
        Ensure(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            _bytes[Length++] = (byte)text[i];
        }
    }

    /// <summary>Writes part of a string as UTF-8.</summary>
    public void WriteUtf8(string text, int start, int count)
    {
        if (count == 0)
        {
            return;
        }

        Ensure(Encoding.UTF8.GetMaxByteCount(count));
        Length += Encoding.UTF8.GetBytes(text, start, count, _bytes, Length);
    }

    public void WriteUtf8(string text) => WriteUtf8(text, 0, text.Length);

    private void Ensure(int count)
    {
        if (Length + count > _bytes.Length)
        {
            Array.Resize(ref _bytes, Math.Max(_bytes.Length * 2, Length + count));
        }
    }
}
