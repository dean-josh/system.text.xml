using System.Text;

namespace XmlNext.Text.Xml.Serialization.Converters;

/// <summary>
/// Converts a collection of simple values to and from a whitespace-separated list (xs:list), used for
/// <see cref="XmlAttributeAttribute"/> members of collection type, as <c>System.Xml.Serialization.XmlSerializer</c> does.
/// </summary>
internal sealed class ListAttributeConverter : XmlConverter<object>
{
    private static readonly char[] s_separators = { ' ', '\t', '\n', '\r' };
    private readonly IXmlCollectionConverter _collection;
    private readonly XmlConverter _item;

    public ListAttributeConverter(IXmlCollectionConverter collection, XmlConverter item)
    {
        _collection = collection;
        _item = item;
    }

    public override bool SupportsSimpleContent => true;

    public override object? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        ReadFromString(reader.ReadContentAsString(), options);

    public override void Write(Utf8XmlWriter writer, object value, XmlSerializerOptions options) =>
        writer.WriteStringValue(WriteToString(value, options));

    public override object? ReadFromString(string text, XmlSerializerOptions options)
    {
        object buffer = _collection.CreateBuffer();
        foreach (string token in text.Split(s_separators, StringSplitOptions.RemoveEmptyEntries))
        {
            _collection.AddItem(buffer, _item.ReadFromStringAsObject(token, options));
        }

        return _collection.CompleteBuffer(buffer);
    }

    public override string WriteToString(object value, XmlSerializerOptions options)
    {
        var sb = new StringBuilder();
        foreach (object? item in _collection.EnumerateItems(value))
        {
            if (item is null)
            {
                continue;
            }

            string text = _item.WriteToStringAsObject(item, options);
            if (text.IndexOfAny(s_separators) >= 0)
            {
                throw new InvalidOperationException($"The list item '{text}' contains whitespace and cannot be written in a whitespace-separated list attribute.");
            }

            if (sb.Length > 0)
            {
                sb.Append(' ');
            }

            sb.Append(text);
        }

        return sb.ToString();
    }
}
