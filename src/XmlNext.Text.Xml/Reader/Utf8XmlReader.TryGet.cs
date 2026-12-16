using System.Buffers;
using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;

namespace XmlNext.Text.Xml;

public ref partial struct Utf8XmlReader
{

    /// <summary>Parses the current token's (unescaped) value as a <see cref="short"/>.</summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value.</exception>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public readonly short GetInt16()
    {
        if (!TryGetInt16(out short value))
        {
            throw new FormatException($"The XML value could not be converted to {typeof(short).FullName}.");
        }

        return value;
    }

    /// <summary>Attempts to parse the current token's (unescaped) value as a <see cref="short"/>.</summary>
    public readonly bool TryGetInt16(out short value) => XmlValueConverter.TryParse(GetUnescapedValue(), out value);

    /// <summary>Parses the current token's (unescaped) value as a <see cref="int"/>.</summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value.</exception>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public readonly int GetInt32()
    {
        if (!TryGetInt32(out int value))
        {
            throw new FormatException($"The XML value could not be converted to {typeof(int).FullName}.");
        }

        return value;
    }

    /// <summary>Attempts to parse the current token's (unescaped) value as a <see cref="int"/>.</summary>
    public readonly bool TryGetInt32(out int value) => XmlValueConverter.TryParse(GetUnescapedValue(), out value);

    /// <summary>Parses the current token's (unescaped) value as a <see cref="long"/>.</summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value.</exception>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public readonly long GetInt64()
    {
        if (!TryGetInt64(out long value))
        {
            throw new FormatException($"The XML value could not be converted to {typeof(long).FullName}.");
        }

        return value;
    }

    /// <summary>Attempts to parse the current token's (unescaped) value as a <see cref="long"/>.</summary>
    public readonly bool TryGetInt64(out long value) => XmlValueConverter.TryParse(GetUnescapedValue(), out value);

    /// <summary>Parses the current token's (unescaped) value as a <see cref="ushort"/>.</summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value.</exception>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public readonly ushort GetUInt16()
    {
        if (!TryGetUInt16(out ushort value))
        {
            throw new FormatException($"The XML value could not be converted to {typeof(ushort).FullName}.");
        }

        return value;
    }

    /// <summary>Attempts to parse the current token's (unescaped) value as a <see cref="ushort"/>.</summary>
    public readonly bool TryGetUInt16(out ushort value) => XmlValueConverter.TryParse(GetUnescapedValue(), out value);

    /// <summary>Parses the current token's (unescaped) value as a <see cref="uint"/>.</summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value.</exception>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public readonly uint GetUInt32()
    {
        if (!TryGetUInt32(out uint value))
        {
            throw new FormatException($"The XML value could not be converted to {typeof(uint).FullName}.");
        }

        return value;
    }

    /// <summary>Attempts to parse the current token's (unescaped) value as a <see cref="uint"/>.</summary>
    public readonly bool TryGetUInt32(out uint value) => XmlValueConverter.TryParse(GetUnescapedValue(), out value);

    /// <summary>Parses the current token's (unescaped) value as a <see cref="ulong"/>.</summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value.</exception>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public readonly ulong GetUInt64()
    {
        if (!TryGetUInt64(out ulong value))
        {
            throw new FormatException($"The XML value could not be converted to {typeof(ulong).FullName}.");
        }

        return value;
    }

    /// <summary>Attempts to parse the current token's (unescaped) value as a <see cref="ulong"/>.</summary>
    public readonly bool TryGetUInt64(out ulong value) => XmlValueConverter.TryParse(GetUnescapedValue(), out value);

    /// <summary>Parses the current token's (unescaped) value as a <see cref="byte"/>.</summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value.</exception>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public readonly byte GetByte()
    {
        if (!TryGetByte(out byte value))
        {
            throw new FormatException($"The XML value could not be converted to {typeof(byte).FullName}.");
        }

        return value;
    }

    /// <summary>Attempts to parse the current token's (unescaped) value as a <see cref="byte"/>.</summary>
    public readonly bool TryGetByte(out byte value) => XmlValueConverter.TryParse(GetUnescapedValue(), out value);

    /// <summary>Parses the current token's (unescaped) value as a <see cref="sbyte"/>.</summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value.</exception>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public readonly sbyte GetSByte()
    {
        if (!TryGetSByte(out sbyte value))
        {
            throw new FormatException($"The XML value could not be converted to {typeof(sbyte).FullName}.");
        }

        return value;
    }

    /// <summary>Attempts to parse the current token's (unescaped) value as a <see cref="sbyte"/>.</summary>
    public readonly bool TryGetSByte(out sbyte value) => XmlValueConverter.TryParse(GetUnescapedValue(), out value);

    /// <summary>Parses the current token's (unescaped) value as a <see cref="float"/>.</summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value.</exception>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public readonly float GetSingle()
    {
        if (!TryGetSingle(out float value))
        {
            throw new FormatException($"The XML value could not be converted to {typeof(float).FullName}.");
        }

        return value;
    }

    /// <summary>Attempts to parse the current token's (unescaped) value as a <see cref="float"/>.</summary>
    public readonly bool TryGetSingle(out float value) => XmlValueConverter.TryParse(GetUnescapedValue(), out value);

    /// <summary>Parses the current token's (unescaped) value as a <see cref="double"/>.</summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value.</exception>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public readonly double GetDouble()
    {
        if (!TryGetDouble(out double value))
        {
            throw new FormatException($"The XML value could not be converted to {typeof(double).FullName}.");
        }

        return value;
    }

    /// <summary>Attempts to parse the current token's (unescaped) value as a <see cref="double"/>.</summary>
    public readonly bool TryGetDouble(out double value) => XmlValueConverter.TryParse(GetUnescapedValue(), out value);

    /// <summary>Parses the current token's (unescaped) value as a <see cref="decimal"/>.</summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value.</exception>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public readonly decimal GetDecimal()
    {
        if (!TryGetDecimal(out decimal value))
        {
            throw new FormatException($"The XML value could not be converted to {typeof(decimal).FullName}.");
        }

        return value;
    }

    /// <summary>Attempts to parse the current token's (unescaped) value as a <see cref="decimal"/>.</summary>
    public readonly bool TryGetDecimal(out decimal value) => XmlValueConverter.TryParse(GetUnescapedValue(), out value);

    /// <summary>Parses the current token's (unescaped) value as a <see cref="bool"/>.</summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value.</exception>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public readonly bool GetBoolean()
    {
        if (!TryGetBoolean(out bool value))
        {
            throw new FormatException($"The XML value could not be converted to {typeof(bool).FullName}.");
        }

        return value;
    }

    /// <summary>Attempts to parse the current token's (unescaped) value as a <see cref="bool"/>.</summary>
    public readonly bool TryGetBoolean(out bool value) => XmlValueConverter.TryParse(GetUnescapedValue(), out value);

    /// <summary>Parses the current token's (unescaped) value as a <see cref="Guid"/>.</summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value.</exception>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public readonly Guid GetGuid()
    {
        if (!TryGetGuid(out Guid value))
        {
            throw new FormatException($"The XML value could not be converted to {typeof(Guid).FullName}.");
        }

        return value;
    }

    /// <summary>Attempts to parse the current token's (unescaped) value as a <see cref="Guid"/>.</summary>
    public readonly bool TryGetGuid(out Guid value) => XmlValueConverter.TryParse(GetUnescapedValue(), out value);

    /// <summary>Parses the current token's (unescaped) value as a <see cref="DateTime"/>.</summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value.</exception>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public readonly DateTime GetDateTime()
    {
        if (!TryGetDateTime(out DateTime value))
        {
            throw new FormatException($"The XML value could not be converted to {typeof(DateTime).FullName}.");
        }

        return value;
    }

    /// <summary>Attempts to parse the current token's (unescaped) value as a <see cref="DateTime"/>.</summary>
    public readonly bool TryGetDateTime(out DateTime value) => XmlValueConverter.TryParse(GetUnescapedValue(), out value);

    /// <summary>Parses the current token's (unescaped) value as a <see cref="DateTimeOffset"/>.</summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value.</exception>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public readonly DateTimeOffset GetDateTimeOffset()
    {
        if (!TryGetDateTimeOffset(out DateTimeOffset value))
        {
            throw new FormatException($"The XML value could not be converted to {typeof(DateTimeOffset).FullName}.");
        }

        return value;
    }

    /// <summary>Attempts to parse the current token's (unescaped) value as a <see cref="DateTimeOffset"/>.</summary>
    public readonly bool TryGetDateTimeOffset(out DateTimeOffset value) => XmlValueConverter.TryParse(GetUnescapedValue(), out value);

    /// <summary>Parses the current token's (unescaped) value as a <see cref="TimeSpan"/>.</summary>
    /// <exception cref="InvalidOperationException">The current token does not carry a value.</exception>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public readonly TimeSpan GetTimeSpan()
    {
        if (!TryGetTimeSpan(out TimeSpan value))
        {
            throw new FormatException($"The XML value could not be converted to {typeof(TimeSpan).FullName}.");
        }

        return value;
    }

    /// <summary>Attempts to parse the current token's (unescaped) value as a <see cref="TimeSpan"/>.</summary>
    public readonly bool TryGetTimeSpan(out TimeSpan value) => XmlValueConverter.TryParse(GetUnescapedValue(), out value);
}
