namespace XmlNext.Text.Xml;

/// <summary>
/// Raw access to the UTF-8 text a read-only <see cref="XmlDocument"/> was parsed from, without copying it. Counterpart of
/// <c>System.Runtime.InteropServices.JsonMarshal</c>.
/// </summary>
/// <remarks>
/// The spans point into the document's buffer: they are valid only until the document is disposed. The text is the
/// document's UTF-8 (input in other encodings was transcoded when parsed), as written: entity references are not expanded
/// and line endings are as they were read.
/// </remarks>
public static class XmlMarshal
{
    /// <summary>
    /// Gets the markup of <paramref name="element"/> as it was parsed (for an element, from its start tag to its end tag;
    /// for other nodes, their text), as <see cref="XmlElement.GetRawXml"/> without the string.
    /// </summary>
    /// <exception cref="InvalidOperationException">The value is default-initialized.</exception>
    public static ReadOnlySpan<byte> GetRawUtf8Xml(XmlElement element) => element.GetRawUtf8Xml();

    /// <summary>Gets the qualified name of <paramref name="element"/> (prefix included) as it was parsed.</summary>
    /// <exception cref="InvalidOperationException">The value is default-initialized, or not an element.</exception>
    public static ReadOnlySpan<byte> GetRawUtf8Name(XmlElement element) => element.GetRawUtf8Name();
}
