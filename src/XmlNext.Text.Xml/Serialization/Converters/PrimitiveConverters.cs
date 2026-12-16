using System.Globalization;

namespace XmlNext.Text.Xml.Serialization.Converters;

/// <summary>Base class for converters of simple values with an allocation-free UTF-8 parse/format path.</summary>
internal abstract class XmlPrimitiveConverter<T> : XmlConverter<T>
{
    public sealed override bool SupportsSimpleContent => true;

    protected abstract bool TryParse(ReadOnlySpan<byte> utf8, out T value);

    protected abstract int Format(T value, Span<byte> destination);

    private T Parse(ReadOnlySpan<byte> utf8)
    {
        if (!TryParse(utf8, out T value))
        {
            throw new XmlException($"The XML value '{Truncate(Utf8Util.GetString(utf8))}' could not be converted to {typeof(T).FullName}.");
        }

        return value;
    }

    private static string Truncate(string s) => s.Length <= 64 ? s : s.Substring(0, 64) + "...";

    public override T Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        Parse(reader.ReadContentAsUtf8());

    public override void Write(Utf8XmlWriter writer, T value, XmlSerializerOptions options)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = Format(value, buffer);
        writer.WriteFormattedValue(buffer.Slice(0, written));
    }

    public override T ReadFromString(string text, XmlSerializerOptions options) => Parse(Utf8Util.GetBytes(text));

    public override string WriteToString(T value, XmlSerializerOptions options)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = Format(value, buffer);
        return Utf8Util.GetString(buffer.Slice(0, written));
    }

    public override T ReadAsAttribute(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        Parse(reader.GetUnescapedValue());

    public override void WriteAsAttribute(Utf8XmlWriter writer, XmlEncodedName name, T value, XmlSerializerOptions options)
    {
        Span<byte> buffer = stackalloc byte[XmlValueConverter.MaxFormattedLength];
        int written = Format(value, buffer);
        writer.WriteAttributeFormatted(name, buffer.Slice(0, written));
    }
}

internal sealed class BooleanConverter : XmlPrimitiveConverter<bool>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out bool value) => XmlValueConverter.TryParse(utf8, out value);
    protected override int Format(bool value, Span<byte> destination) => XmlValueConverter.Format(value, destination);
}

internal sealed class ByteConverter : XmlPrimitiveConverter<byte>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out byte value) => XmlValueConverter.TryParse(utf8, out value);
    protected override int Format(byte value, Span<byte> destination) => XmlValueConverter.Format((uint)value, destination);
}

internal sealed class SByteConverter : XmlPrimitiveConverter<sbyte>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out sbyte value) => XmlValueConverter.TryParse(utf8, out value);
    protected override int Format(sbyte value, Span<byte> destination) => XmlValueConverter.Format((int)value, destination);
}

internal sealed class Int16Converter : XmlPrimitiveConverter<short>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out short value) => XmlValueConverter.TryParse(utf8, out value);
    protected override int Format(short value, Span<byte> destination) => XmlValueConverter.Format((int)value, destination);
}

internal sealed class UInt16Converter : XmlPrimitiveConverter<ushort>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out ushort value) => XmlValueConverter.TryParse(utf8, out value);
    protected override int Format(ushort value, Span<byte> destination) => XmlValueConverter.Format((uint)value, destination);
}

internal sealed class Int32Converter : XmlPrimitiveConverter<int>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out int value) => XmlValueConverter.TryParse(utf8, out value);
    protected override int Format(int value, Span<byte> destination) => XmlValueConverter.Format(value, destination);
}

internal sealed class UInt32Converter : XmlPrimitiveConverter<uint>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out uint value) => XmlValueConverter.TryParse(utf8, out value);
    protected override int Format(uint value, Span<byte> destination) => XmlValueConverter.Format(value, destination);
}

internal sealed class Int64Converter : XmlPrimitiveConverter<long>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out long value) => XmlValueConverter.TryParse(utf8, out value);
    protected override int Format(long value, Span<byte> destination) => XmlValueConverter.Format(value, destination);
}

internal sealed class UInt64Converter : XmlPrimitiveConverter<ulong>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out ulong value) => XmlValueConverter.TryParse(utf8, out value);
    protected override int Format(ulong value, Span<byte> destination) => XmlValueConverter.Format(value, destination);
}

internal sealed class SingleConverter : XmlPrimitiveConverter<float>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out float value) => XmlValueConverter.TryParse(utf8, out value);
    protected override int Format(float value, Span<byte> destination) => XmlValueConverter.Format(value, destination);
}

internal sealed class DoubleConverter : XmlPrimitiveConverter<double>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out double value) => XmlValueConverter.TryParse(utf8, out value);
    protected override int Format(double value, Span<byte> destination) => XmlValueConverter.Format(value, destination);
}

internal sealed class DecimalConverter : XmlPrimitiveConverter<decimal>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out decimal value) => XmlValueConverter.TryParse(utf8, out value);
    protected override int Format(decimal value, Span<byte> destination) => XmlValueConverter.Format(value, destination);
}

internal sealed class GuidConverter : XmlPrimitiveConverter<Guid>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out Guid value) => XmlValueConverter.TryParse(utf8, out value);
    protected override int Format(Guid value, Span<byte> destination) => XmlValueConverter.Format(value, destination);
}

internal sealed class DateTimeConverter : XmlPrimitiveConverter<DateTime>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out DateTime value) => XmlValueConverter.TryParse(utf8, out value);
    protected override int Format(DateTime value, Span<byte> destination) => XmlValueConverter.Format(value, destination);
}

internal sealed class DateTimeOffsetConverter : XmlPrimitiveConverter<DateTimeOffset>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out DateTimeOffset value) => XmlValueConverter.TryParse(utf8, out value);
    protected override int Format(DateTimeOffset value, Span<byte> destination) => XmlValueConverter.Format(value, destination);
}

internal sealed class TimeSpanConverter : XmlPrimitiveConverter<TimeSpan>
{
    protected override bool TryParse(ReadOnlySpan<byte> utf8, out TimeSpan value) => XmlValueConverter.TryParse(utf8, out value);
    protected override int Format(TimeSpan value, Span<byte> destination) => XmlValueConverter.Format(value, destination);
}

// ---------------------------------------------------------------------- string-based simple converters

/// <summary>Base class for simple values converted through strings.</summary>
internal abstract class XmlStringBasedConverter<T> : XmlConverter<T>
{
    public sealed override bool SupportsSimpleContent => true;

    protected abstract T Parse(string text);

    protected abstract string Format(T value);

    public override T? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) => ReadFromString(reader.ReadContentAsString(), options);

    public override void Write(Utf8XmlWriter writer, T value, XmlSerializerOptions options) => writer.WriteStringValue(Format(value));

    public override T? ReadFromString(string text, XmlSerializerOptions options)
    {
        try
        {
            return Parse(text);
        }
        catch (Exception ex) when (ex is FormatException || ex is OverflowException || ex is ArgumentException)
        {
            throw new XmlException($"The XML value '{text}' could not be converted to {typeof(T).FullName}.", ex);
        }
    }

    public override string WriteToString(T value, XmlSerializerOptions options) => Format(value);
}

internal sealed class StringConverter : XmlConverter<string>
{
    public override bool SupportsSimpleContent => true;

    public override string? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) => reader.ReadContentAsString();

    public override void Write(Utf8XmlWriter writer, string value, XmlSerializerOptions options) => writer.WriteStringValue(value.AsSpan());

    public override string? ReadFromString(string text, XmlSerializerOptions options) => text;

    public override string WriteToString(string value, XmlSerializerOptions options) => value;

    public override string? ReadAsAttribute(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) => reader.GetString();

    public override void WriteAsAttribute(Utf8XmlWriter writer, XmlEncodedName name, string value, XmlSerializerOptions options) => writer.WriteAttributeString(name, value.AsSpan());
}

internal sealed class CharConverter : XmlStringBasedConverter<char>
{
    protected override char Parse(string text)
    {
        if (text.Length != 1)
        {
            throw new FormatException("A char value must be exactly one character long.");
        }

        return text[0];
    }

    protected override string Format(char value) => value.ToString();
}

internal sealed class ByteArrayConverter : XmlConverter<byte[]>
{
    public override bool SupportsSimpleContent => true;

    public override byte[]? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        ReadOnlySpan<byte> content = reader.ReadContentAsUtf8();
        if (!Utf8XmlReader.TryDecodeBase64(content, out byte[]? value))
        {
            throw new XmlException("The XML value is not in a valid base64 format.");
        }

        return value;
    }

    public override void Write(Utf8XmlWriter writer, byte[] value, XmlSerializerOptions options) => writer.WriteBase64StringValue(value);

    public override byte[]? ReadFromString(string text, XmlSerializerOptions options)
    {
        try
        {
            return Convert.FromBase64String(text.Trim());
        }
        catch (FormatException ex)
        {
            throw new XmlException("The XML value is not in a valid base64 format.", ex);
        }
    }

    public override string WriteToString(byte[] value, XmlSerializerOptions options) => Convert.ToBase64String(value);
}

/// <summary><c>Memory&lt;byte&gt;</c> as base64, like <c>byte[]</c> (as System.Text.Json does).</summary>
internal sealed class ByteMemoryConverter : XmlConverter<Memory<byte>>
{
    private static readonly ByteArrayConverter s_array = new();

    public override bool SupportsSimpleContent => true;

    public override Memory<byte> Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        s_array.Read(ref reader, typeof(byte[]), options);

    public override void Write(Utf8XmlWriter writer, Memory<byte> value, XmlSerializerOptions options) => writer.WriteBase64StringValue(value.Span);

    public override Memory<byte> ReadFromString(string text, XmlSerializerOptions options) => s_array.ReadFromString(text, options);

    public override string WriteToString(Memory<byte> value, XmlSerializerOptions options) => s_array.WriteToString(value.ToArray(), options);
}

/// <summary><c>ReadOnlyMemory&lt;byte&gt;</c> as base64, like <c>byte[]</c> (as System.Text.Json does).</summary>
internal sealed class ByteReadOnlyMemoryConverter : XmlConverter<ReadOnlyMemory<byte>>
{
    private static readonly ByteArrayConverter s_array = new();

    public override bool SupportsSimpleContent => true;

    public override ReadOnlyMemory<byte> Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        s_array.Read(ref reader, typeof(byte[]), options);

    public override void Write(Utf8XmlWriter writer, ReadOnlyMemory<byte> value, XmlSerializerOptions options) => writer.WriteBase64StringValue(value.Span);

    public override ReadOnlyMemory<byte> ReadFromString(string text, XmlSerializerOptions options) => s_array.ReadFromString(text, options);

    public override string WriteToString(ReadOnlyMemory<byte> value, XmlSerializerOptions options) => s_array.WriteToString(value.ToArray(), options);
}

internal sealed class UriConverter : XmlStringBasedConverter<Uri>
{
    protected override Uri Parse(string text) => new Uri(text, UriKind.RelativeOrAbsolute);
    protected override string Format(Uri value) => value.OriginalString;
}

internal sealed class VersionConverter : XmlStringBasedConverter<Version>
{
    protected override Version Parse(string text) => Version.Parse(text.Trim());
    protected override string Format(Version value) => value.ToString();
}

#if NET
internal sealed class DateOnlyConverter : XmlStringBasedConverter<DateOnly>
{
    protected override DateOnly Parse(string text) => DateOnly.ParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
    protected override string Format(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

internal sealed class TimeOnlyConverter : XmlStringBasedConverter<TimeOnly>
{
    protected override TimeOnly Parse(string text) => TimeOnly.Parse(text.Trim(), CultureInfo.InvariantCulture);
    protected override string Format(TimeOnly value) => value.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);
}

internal sealed class HalfConverter : XmlStringBasedConverter<Half>
{
    protected override Half Parse(string text) => Half.Parse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture);
    protected override string Format(Half value) => value.ToString("R", CultureInfo.InvariantCulture);
}

internal sealed class Int128Converter : XmlStringBasedConverter<Int128>
{
    protected override Int128 Parse(string text) => Int128.Parse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture);
    protected override string Format(Int128 value) => value.ToString(CultureInfo.InvariantCulture);
}

internal sealed class UInt128Converter : XmlStringBasedConverter<UInt128>
{
    protected override UInt128 Parse(string text) => UInt128.Parse(text, NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture); // unsigned: no sign, as the other unsigned types
    protected override string Format(UInt128 value) => value.ToString(CultureInfo.InvariantCulture);
}
#endif
