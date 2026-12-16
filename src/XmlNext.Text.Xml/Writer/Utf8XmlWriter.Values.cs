namespace XmlNext.Text.Xml;

public sealed partial class Utf8XmlWriter
{
    /// <summary>Writes a <see cref="long"/> as text content using its XML Schema lexical form.</summary>
    public void WriteNumberValue(long value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteFormattedValue(buffer.Slice(0, written));
    }

    /// <summary>Writes a <see cref="ulong"/> as text content using its XML Schema lexical form.</summary>
    public void WriteNumberValue(ulong value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteFormattedValue(buffer.Slice(0, written));
    }

    /// <summary>Writes a <see cref="int"/> as text content using its XML Schema lexical form.</summary>
    public void WriteNumberValue(int value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteFormattedValue(buffer.Slice(0, written));
    }

    /// <summary>Writes a <see cref="uint"/> as text content using its XML Schema lexical form.</summary>
    public void WriteNumberValue(uint value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteFormattedValue(buffer.Slice(0, written));
    }

    /// <summary>Writes a <see cref="double"/> as text content using its XML Schema lexical form.</summary>
    public void WriteNumberValue(double value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteFormattedValue(buffer.Slice(0, written));
    }

    /// <summary>Writes a <see cref="float"/> as text content using its XML Schema lexical form.</summary>
    public void WriteNumberValue(float value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteFormattedValue(buffer.Slice(0, written));
    }

    /// <summary>Writes a <see cref="decimal"/> as text content using its XML Schema lexical form.</summary>
    public void WriteNumberValue(decimal value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteFormattedValue(buffer.Slice(0, written));
    }

    /// <summary>Writes a <see cref="bool"/> as text content using its XML Schema lexical form.</summary>
    public void WriteBooleanValue(bool value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteFormattedValue(buffer.Slice(0, written));
    }

    /// <summary>Writes a <see cref="Guid"/> as text content using its XML Schema lexical form.</summary>
    public void WriteStringValue(Guid value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteFormattedValue(buffer.Slice(0, written));
    }

    /// <summary>Writes a <see cref="DateTime"/> as text content using its XML Schema lexical form.</summary>
    public void WriteStringValue(DateTime value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteFormattedValue(buffer.Slice(0, written));
    }

    /// <summary>Writes a <see cref="DateTimeOffset"/> as text content using its XML Schema lexical form.</summary>
    public void WriteStringValue(DateTimeOffset value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteFormattedValue(buffer.Slice(0, written));
    }

    /// <summary>Writes a <see cref="TimeSpan"/> as text content using its XML Schema lexical form.</summary>
    public void WriteStringValue(TimeSpan value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteFormattedValue(buffer.Slice(0, written));
    }

    /// <summary>Writes an attribute whose value is a <see cref="long"/>.</summary>
    public void WriteAttribute(string name, long value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeUnescaped(name, buffer.Slice(0, written));
    }

    /// <summary>Writes an attribute whose value is a <see cref="long"/>.</summary>
    public void WriteAttribute(XmlEncodedName name, long value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(name.EncodedUtf8Bytes, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="long"/>.</summary>
    public void WriteAttribute(ReadOnlySpan<byte> utf8Name, long value)
    {
        ValidateAttributeName(utf8Name);
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(utf8Name, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="ulong"/>.</summary>
    public void WriteAttribute(string name, ulong value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeUnescaped(name, buffer.Slice(0, written));
    }

    /// <summary>Writes an attribute whose value is a <see cref="ulong"/>.</summary>
    public void WriteAttribute(XmlEncodedName name, ulong value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(name.EncodedUtf8Bytes, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="ulong"/>.</summary>
    public void WriteAttribute(ReadOnlySpan<byte> utf8Name, ulong value)
    {
        ValidateAttributeName(utf8Name);
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(utf8Name, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="double"/>.</summary>
    public void WriteAttribute(string name, double value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeUnescaped(name, buffer.Slice(0, written));
    }

    /// <summary>Writes an attribute whose value is a <see cref="double"/>.</summary>
    public void WriteAttribute(XmlEncodedName name, double value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(name.EncodedUtf8Bytes, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="double"/>.</summary>
    public void WriteAttribute(ReadOnlySpan<byte> utf8Name, double value)
    {
        ValidateAttributeName(utf8Name);
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(utf8Name, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="float"/>.</summary>
    public void WriteAttribute(string name, float value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeUnescaped(name, buffer.Slice(0, written));
    }

    /// <summary>Writes an attribute whose value is a <see cref="float"/>.</summary>
    public void WriteAttribute(XmlEncodedName name, float value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(name.EncodedUtf8Bytes, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="float"/>.</summary>
    public void WriteAttribute(ReadOnlySpan<byte> utf8Name, float value)
    {
        ValidateAttributeName(utf8Name);
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(utf8Name, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="decimal"/>.</summary>
    public void WriteAttribute(string name, decimal value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeUnescaped(name, buffer.Slice(0, written));
    }

    /// <summary>Writes an attribute whose value is a <see cref="decimal"/>.</summary>
    public void WriteAttribute(XmlEncodedName name, decimal value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(name.EncodedUtf8Bytes, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="decimal"/>.</summary>
    public void WriteAttribute(ReadOnlySpan<byte> utf8Name, decimal value)
    {
        ValidateAttributeName(utf8Name);
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(utf8Name, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="bool"/>.</summary>
    public void WriteAttribute(string name, bool value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeUnescaped(name, buffer.Slice(0, written));
    }

    /// <summary>Writes an attribute whose value is a <see cref="bool"/>.</summary>
    public void WriteAttribute(XmlEncodedName name, bool value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(name.EncodedUtf8Bytes, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="bool"/>.</summary>
    public void WriteAttribute(ReadOnlySpan<byte> utf8Name, bool value)
    {
        ValidateAttributeName(utf8Name);
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(utf8Name, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="Guid"/>.</summary>
    public void WriteAttribute(string name, Guid value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeUnescaped(name, buffer.Slice(0, written));
    }

    /// <summary>Writes an attribute whose value is a <see cref="Guid"/>.</summary>
    public void WriteAttribute(XmlEncodedName name, Guid value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(name.EncodedUtf8Bytes, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="Guid"/>.</summary>
    public void WriteAttribute(ReadOnlySpan<byte> utf8Name, Guid value)
    {
        ValidateAttributeName(utf8Name);
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(utf8Name, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="DateTime"/>.</summary>
    public void WriteAttribute(string name, DateTime value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeUnescaped(name, buffer.Slice(0, written));
    }

    /// <summary>Writes an attribute whose value is a <see cref="DateTime"/>.</summary>
    public void WriteAttribute(XmlEncodedName name, DateTime value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(name.EncodedUtf8Bytes, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="DateTime"/>.</summary>
    public void WriteAttribute(ReadOnlySpan<byte> utf8Name, DateTime value)
    {
        ValidateAttributeName(utf8Name);
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(utf8Name, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="DateTimeOffset"/>.</summary>
    public void WriteAttribute(string name, DateTimeOffset value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeUnescaped(name, buffer.Slice(0, written));
    }

    /// <summary>Writes an attribute whose value is a <see cref="DateTimeOffset"/>.</summary>
    public void WriteAttribute(XmlEncodedName name, DateTimeOffset value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(name.EncodedUtf8Bytes, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="DateTimeOffset"/>.</summary>
    public void WriteAttribute(ReadOnlySpan<byte> utf8Name, DateTimeOffset value)
    {
        ValidateAttributeName(utf8Name);
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(utf8Name, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="TimeSpan"/>.</summary>
    public void WriteAttribute(string name, TimeSpan value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeUnescaped(name, buffer.Slice(0, written));
    }

    /// <summary>Writes an attribute whose value is a <see cref="TimeSpan"/>.</summary>
    public void WriteAttribute(XmlEncodedName name, TimeSpan value)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(name.EncodedUtf8Bytes, buffer.Slice(0, written), escape: false);
    }

    /// <summary>Writes an attribute whose value is a <see cref="TimeSpan"/>.</summary>
    public void WriteAttribute(ReadOnlySpan<byte> utf8Name, TimeSpan value)
    {
        ValidateAttributeName(utf8Name);
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = XmlValueConverter.Format(value, buffer);
        WriteAttributeCore(utf8Name, buffer.Slice(0, written), escape: false);
    }
}
