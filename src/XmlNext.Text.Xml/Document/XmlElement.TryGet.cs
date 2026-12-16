namespace XmlNext.Text.Xml;

public readonly partial struct XmlElement
{
    /// <summary>Parses the text content as a <see cref="short"/>.</summary>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public short GetInt16() => TryGetInt16(out short value) ? value : throw new FormatException($"The XML value could not be converted to {typeof(short).FullName}.");

    /// <summary>Attempts to parse the text content as a <see cref="short"/>.</summary>
    public bool TryGetInt16(out short value) => XmlValueConverter.TryParse(GetTextUtf8(), out value);

    /// <summary>Parses the text content as a <see cref="int"/>.</summary>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public int GetInt32() => TryGetInt32(out int value) ? value : throw new FormatException($"The XML value could not be converted to {typeof(int).FullName}.");

    /// <summary>Attempts to parse the text content as a <see cref="int"/>.</summary>
    public bool TryGetInt32(out int value) => XmlValueConverter.TryParse(GetTextUtf8(), out value);

    /// <summary>Parses the text content as a <see cref="long"/>.</summary>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public long GetInt64() => TryGetInt64(out long value) ? value : throw new FormatException($"The XML value could not be converted to {typeof(long).FullName}.");

    /// <summary>Attempts to parse the text content as a <see cref="long"/>.</summary>
    public bool TryGetInt64(out long value) => XmlValueConverter.TryParse(GetTextUtf8(), out value);

    /// <summary>Parses the text content as a <see cref="ushort"/>.</summary>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public ushort GetUInt16() => TryGetUInt16(out ushort value) ? value : throw new FormatException($"The XML value could not be converted to {typeof(ushort).FullName}.");

    /// <summary>Attempts to parse the text content as a <see cref="ushort"/>.</summary>
    public bool TryGetUInt16(out ushort value) => XmlValueConverter.TryParse(GetTextUtf8(), out value);

    /// <summary>Parses the text content as a <see cref="uint"/>.</summary>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public uint GetUInt32() => TryGetUInt32(out uint value) ? value : throw new FormatException($"The XML value could not be converted to {typeof(uint).FullName}.");

    /// <summary>Attempts to parse the text content as a <see cref="uint"/>.</summary>
    public bool TryGetUInt32(out uint value) => XmlValueConverter.TryParse(GetTextUtf8(), out value);

    /// <summary>Parses the text content as a <see cref="ulong"/>.</summary>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public ulong GetUInt64() => TryGetUInt64(out ulong value) ? value : throw new FormatException($"The XML value could not be converted to {typeof(ulong).FullName}.");

    /// <summary>Attempts to parse the text content as a <see cref="ulong"/>.</summary>
    public bool TryGetUInt64(out ulong value) => XmlValueConverter.TryParse(GetTextUtf8(), out value);

    /// <summary>Parses the text content as a <see cref="byte"/>.</summary>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public byte GetByte() => TryGetByte(out byte value) ? value : throw new FormatException($"The XML value could not be converted to {typeof(byte).FullName}.");

    /// <summary>Attempts to parse the text content as a <see cref="byte"/>.</summary>
    public bool TryGetByte(out byte value) => XmlValueConverter.TryParse(GetTextUtf8(), out value);

    /// <summary>Parses the text content as a <see cref="sbyte"/>.</summary>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public sbyte GetSByte() => TryGetSByte(out sbyte value) ? value : throw new FormatException($"The XML value could not be converted to {typeof(sbyte).FullName}.");

    /// <summary>Attempts to parse the text content as a <see cref="sbyte"/>.</summary>
    public bool TryGetSByte(out sbyte value) => XmlValueConverter.TryParse(GetTextUtf8(), out value);

    /// <summary>Parses the text content as a <see cref="float"/>.</summary>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public float GetSingle() => TryGetSingle(out float value) ? value : throw new FormatException($"The XML value could not be converted to {typeof(float).FullName}.");

    /// <summary>Attempts to parse the text content as a <see cref="float"/>.</summary>
    public bool TryGetSingle(out float value) => XmlValueConverter.TryParse(GetTextUtf8(), out value);

    /// <summary>Parses the text content as a <see cref="double"/>.</summary>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public double GetDouble() => TryGetDouble(out double value) ? value : throw new FormatException($"The XML value could not be converted to {typeof(double).FullName}.");

    /// <summary>Attempts to parse the text content as a <see cref="double"/>.</summary>
    public bool TryGetDouble(out double value) => XmlValueConverter.TryParse(GetTextUtf8(), out value);

    /// <summary>Parses the text content as a <see cref="decimal"/>.</summary>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public decimal GetDecimal() => TryGetDecimal(out decimal value) ? value : throw new FormatException($"The XML value could not be converted to {typeof(decimal).FullName}.");

    /// <summary>Attempts to parse the text content as a <see cref="decimal"/>.</summary>
    public bool TryGetDecimal(out decimal value) => XmlValueConverter.TryParse(GetTextUtf8(), out value);

    /// <summary>Parses the text content as a <see cref="bool"/>.</summary>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public bool GetBoolean() => TryGetBoolean(out bool value) ? value : throw new FormatException($"The XML value could not be converted to {typeof(bool).FullName}.");

    /// <summary>Attempts to parse the text content as a <see cref="bool"/>.</summary>
    public bool TryGetBoolean(out bool value) => XmlValueConverter.TryParse(GetTextUtf8(), out value);

    /// <summary>Parses the text content as a <see cref="Guid"/>.</summary>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public Guid GetGuid() => TryGetGuid(out Guid value) ? value : throw new FormatException($"The XML value could not be converted to {typeof(Guid).FullName}.");

    /// <summary>Attempts to parse the text content as a <see cref="Guid"/>.</summary>
    public bool TryGetGuid(out Guid value) => XmlValueConverter.TryParse(GetTextUtf8(), out value);

    /// <summary>Parses the text content as a <see cref="DateTime"/>.</summary>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public DateTime GetDateTime() => TryGetDateTime(out DateTime value) ? value : throw new FormatException($"The XML value could not be converted to {typeof(DateTime).FullName}.");

    /// <summary>Attempts to parse the text content as a <see cref="DateTime"/>.</summary>
    public bool TryGetDateTime(out DateTime value) => XmlValueConverter.TryParse(GetTextUtf8(), out value);

    /// <summary>Parses the text content as a <see cref="DateTimeOffset"/>.</summary>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public DateTimeOffset GetDateTimeOffset() => TryGetDateTimeOffset(out DateTimeOffset value) ? value : throw new FormatException($"The XML value could not be converted to {typeof(DateTimeOffset).FullName}.");

    /// <summary>Attempts to parse the text content as a <see cref="DateTimeOffset"/>.</summary>
    public bool TryGetDateTimeOffset(out DateTimeOffset value) => XmlValueConverter.TryParse(GetTextUtf8(), out value);

    /// <summary>Parses the text content as a <see cref="TimeSpan"/>.</summary>
    /// <exception cref="FormatException">The value is not in a valid format.</exception>
    public TimeSpan GetTimeSpan() => TryGetTimeSpan(out TimeSpan value) ? value : throw new FormatException($"The XML value could not be converted to {typeof(TimeSpan).FullName}.");

    /// <summary>Attempts to parse the text content as a <see cref="TimeSpan"/>.</summary>
    public bool TryGetTimeSpan(out TimeSpan value) => XmlValueConverter.TryParse(GetTextUtf8(), out value);
}
