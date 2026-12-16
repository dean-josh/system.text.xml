using XmlNext.Text.Xml.Serialization.Metadata;

namespace XmlNext.Text.Xml.Serialization.Converters;

/// <summary>
/// Converters for members of data contracts (see <see cref="XmlSerializerOptions.DataContractRules"/>), where
/// DataContractSerializer writes a value differently from XmlNext.Text.Xml's defaults.
/// </summary>
internal static class DataContractConverters
{
    private static readonly DataContractDateTimeOffsetConverter s_dateTimeOffset = new();
    private static readonly NullableConverter<DateTimeOffset> s_nullableDateTimeOffset = new(s_dateTimeOffset);

    /// <summary>The converter DataContractSerializer's rules give a value of <paramref name="type"/>, or null for the usual one.</summary>
    public static XmlConverter? For(Type type)
    {
        if (type == typeof(char))
        {
            return SystemXmlRuleConverters.Char;
        }

        if (type == typeof(char?))
        {
            return SystemXmlRuleConverters.NullableChar;
        }

        if (type == typeof(DateTimeOffset))
        {
            return s_dateTimeOffset;
        }

        if (type == typeof(DateTimeOffset?))
        {
            return s_nullableDateTimeOffset;
        }

        return null;
    }
}

/// <summary>
/// <see cref="DateTimeOffset"/> as DataContractSerializer writes it: a data contract of namespace
/// <c>http://schemas.datacontract.org/2004/07/System</c> with the UTC <c>DateTime</c> and the <c>OffsetMinutes</c>.
/// </summary>
internal sealed class DataContractDateTimeOffsetConverter : XmlConverter<DateTimeOffset>
{
    private static readonly XmlEncodedName s_dateTime = XmlEncodedName.Create("DateTime");
    private static readonly XmlEncodedName s_offsetMinutes = XmlEncodedName.Create("OffsetMinutes");

    public override DateTimeOffset Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        var dateTimeConverter = (XmlConverter<DateTime>)options.GetConverterInternal(typeof(DateTime));
        var intConverter = (XmlConverter<int>)options.GetConverterInternal(typeof(int));
        DateTime utc = default;
        int offsetMinutes = 0;
        bool hasDateTime = false;
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case XmlTokenType.StartElement:
                    if (reader.LocalNameEquals(s_dateTime.EncodedUtf8Bytes))
                    {
                        utc = dateTimeConverter.ReadCore(ref reader, typeof(DateTime), options);
                        hasDateTime = true;
                    }
                    else if (reader.LocalNameEquals(s_offsetMinutes.EncodedUtf8Bytes))
                    {
                        offsetMinutes = intConverter.ReadCore(ref reader, typeof(int), options);
                    }
                    else
                    {
                        reader.Skip();
                    }

                    break;
                case XmlTokenType.EndElement:
                    if (!hasDateTime)
                    {
                        throw new XmlException("A DateTimeOffset is missing its 'DateTime' element.");
                    }

                    TimeSpan offset = TimeSpan.FromMinutes(offsetMinutes);
                    // The DateTime is UTC ("Z"); a value without an offset is taken as UTC too.
                    DateTime universal = utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime() : DateTime.SpecifyKind(utc, DateTimeKind.Utc);
                    DateTime local = DateTime.SpecifyKind(universal + offset, DateTimeKind.Unspecified);
                    return new DateTimeOffset(local, offset);
            }
        }

        throw new XmlException("Unexpected end of data while reading a DateTimeOffset.");
    }

    public override void Write(Utf8XmlWriter writer, DateTimeOffset value, XmlSerializerOptions options)
    {
        var dateTimeConverter = (XmlConverter<DateTime>)options.GetConverterInternal(typeof(DateTime));
        var intConverter = (XmlConverter<int>)options.GetConverterInternal(typeof(int));
        writer.WriteStartElement(s_dateTime, DataContractAttributes.SystemNamespace);
        dateTimeConverter.WriteCore(writer, value.UtcDateTime, options);
        writer.WriteEndElement();
        writer.WriteStartElement(s_offsetMinutes, DataContractAttributes.SystemNamespace);
        intConverter.WriteCore(writer, (int)value.Offset.TotalMinutes, options);
        writer.WriteEndElement();
    }
}
