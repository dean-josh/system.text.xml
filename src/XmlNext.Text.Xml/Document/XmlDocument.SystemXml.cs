using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml;

public sealed partial class XmlDocument
{
    /// <summary>
    /// Parses the rest of System.Xml's reader into a read-only document (see
    /// <see cref="XmlDocumentNode.Parse(System.Xml.XmlReader, XmlDocumentOptions)"/>). The document's
    /// <see cref="Declaration"/> names utf-8 as the encoding, since the document is held as UTF-8.
    /// </summary>
    public static XmlDocument Parse(System.Xml.XmlReader reader, XmlDocumentOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return SystemXmlDom.ParseDocument(reader, options);
    }

    /// <summary>
    /// Writes the whole document to System.Xml's writer (see <see cref="XmlNode.WriteTo(System.Xml.XmlWriter)"/>), through
    /// a mutable copy.
    /// </summary>
    public void WriteTo(System.Xml.XmlWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        SystemXmlDom.Write(ToNodes(), writer);
    }

    /// <summary>
    /// Creates System.Xml's <see cref="System.Xml.XmlReader"/> over the whole document (see
    /// <see cref="XmlNode.CreateReader"/>), through a mutable copy.
    /// </summary>
    public System.Xml.XmlReader CreateReader()
    {
        XmlDocumentNode nodes = ToNodes();
        if (nodes.DocumentElement is XmlElementNode root)
        {
            XmlElement.CopyLineInfo(RootElement, root); // the reader's IXmlLineInfo reports this document's lines
        }

        return new SystemXmlNodeReader(nodes);
    }

    /// <summary>
    /// Validates the document against <paramref name="schemas"/> with System.Xml's validator (the counterpart of
    /// <c>System.Xml.XmlDocument.Validate</c>). Errors and, with
    /// <see cref="System.Xml.Schema.XmlSchemaValidationFlags.ReportValidationWarnings"/>, warnings go to
    /// <paramref name="validationEventHandler"/>; without a handler the first error throws System.Xml's
    /// <see cref="System.Xml.Schema.XmlSchemaValidationException"/>. Its line numbers are the document's: every element of a read-only document has its position.
    /// The document is not changed (no default attributes are added).
    /// </summary>
    /// <param name="schemas">The schemas (compiled first if they are not).</param>
    /// <param name="validationEventHandler">Receives errors and warnings; null to throw on the first error.</param>
    /// <param name="flags">What is checked; by default identity constraints, and <c>xml:*</c> attributes are allowed (as for <see cref="System.Xml.XmlReaderSettings"/>).</param>
    public void Validate(
        System.Xml.Schema.XmlSchemaSet schemas,
        System.Xml.Schema.ValidationEventHandler? validationEventHandler = null,
        System.Xml.Schema.XmlSchemaValidationFlags flags = System.Xml.Schema.XmlSchemaValidationFlags.ProcessIdentityConstraints | System.Xml.Schema.XmlSchemaValidationFlags.AllowXmlAttributes)
    {
        ArgumentNullException.ThrowIfNull(schemas);

        Schema.SchemaValidation.Validate(CreateReader(), schemas, validationEventHandler, flags);
    }

    /// <summary>Converts the document to System.Xml's <c>XmlDocument</c> (see <see cref="XmlDocumentNode.ToSystemXmlDocument"/>).</summary>
    public System.Xml.XmlDocument ToSystemXmlDocument() => SystemXmlDom.ToSystemXml(ToNodes());

    /// <summary>Converts the document to LINQ to XML.</summary>
    public System.Xml.Linq.XDocument ToXDocument() => SystemXmlDom.ToLinq(ToNodes());

    /// <summary>The document as a mutable document, with the declaration's original encoding name.</summary>
    private XmlDocumentNode ToNodes()
    {
        CheckNotDisposed();
        var buffer = new PooledByteBufferWriter(Math.Max(_utf8Xml.Length + 64, 256));
        try
        {
            using (var writer = new Utf8XmlWriter(buffer, new XmlWriterOptions { MaxDepth = int.MaxValue / 2 }))
            {
                WriteTo(writer);
            }

            XmlDocumentNode document = XmlDocumentNode.Parse(buffer.WrittenSpan, SystemXmlDom.CopyOptions);
            if (document.Declaration is XmlDeclarationNode declaration)
            {
                declaration.Encoding = Declaration?.Encoding; // the copy said utf-8
            }

            return document;
        }
        finally
        {
            buffer.Dispose();
        }
    }
}
