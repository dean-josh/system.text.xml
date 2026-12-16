using XmlNext.Text.Xml.Serialization;

namespace XmlNext.Text.Xml;

// Helpers for libraries layered on the serializer (XmlNext.Text.Xml.Soap), whose converters write and read the root element
// themselves through the internal streaming machinery.
public static partial class XmlSerializer
{
    /// <summary>The UTF-8 reader options derived from <paramref name="options"/> (depth, comments, whitespace, DTDs).</summary>
    internal static XmlReaderOptions GetReaderOptions(XmlSerializerOptions options) => options.GetReaderOptions();

    /// <summary>The writer options derived from <paramref name="options"/> (indentation, depth, namespace output).</summary>
    internal static XmlWriterOptions GetWriterOptions(XmlSerializerOptions options) => options.GetWriterOptions();
}
