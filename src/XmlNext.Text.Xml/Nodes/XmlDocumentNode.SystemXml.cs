namespace XmlNext.Text.Xml.Nodes;

public sealed partial class XmlDocumentNode
{
    /// <summary>
    /// Parses the rest of System.Xml's reader into a mutable document: the XML declaration (with its original encoding
    /// name), the DOCTYPE (as data; <paramref name="options"/> must allow it), comments and processing instructions around
    /// the document element, and the document element. The reader is read to its end.
    /// </summary>
    public static new XmlDocumentNode Parse(System.Xml.XmlReader reader, XmlDocumentOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return SystemXmlDom.ParseDocumentNode(reader, options);
    }

    /// <summary>
    /// Converts the document to System.Xml's <c>XmlDocument</c> (with <c>PreserveWhitespace</c> set and no
    /// <c>XmlResolver</c>): declaration, DOCTYPE, top-level comments and processing instructions, and the document element.
    /// </summary>
    /// <remarks>
    /// System.Xml parses the internal subset of a DOCTYPE when the document type node is created (nothing external is
    /// resolved). No entity references are created: the library's DOMs hold none.
    /// </remarks>
    public System.Xml.XmlDocument ToSystemXmlDocument() => SystemXmlDom.ToSystemXml(this);

    /// <summary>
    /// Creates System.Xml's <see cref="System.Xml.XmlWriter"/> that builds this document (document conformance): what is
    /// written is appended to its top-level nodes. A document without a declaration gets one, as a document written by an
    /// <c>XmlWriter</c> does; a declaration written as an <c>xml</c> processing instruction (<c>XmlDocument.WriteTo</c>)
    /// keeps its version, encoding and standalone values, while <c>WriteStartDocument(bool)</c> loses the standalone flag
    /// (System.Xml's well-formed writer does not pass it on). Whitespace outside the document element is not kept. See
    /// <see cref="XmlElementNode.CreateWriter"/>.
    /// </summary>
    public System.Xml.XmlWriter CreateWriter() => SystemXmlNodeBuilder.Create(this);

    /// <summary>
    /// Validates the document against <paramref name="schemas"/> with System.Xml's validator (the counterpart of
    /// <c>System.Xml.XmlDocument.Validate</c>). Errors and, with
    /// <see cref="System.Xml.Schema.XmlSchemaValidationFlags.ReportValidationWarnings"/>, warnings go to
    /// <paramref name="validationEventHandler"/>; without a handler the first error throws System.Xml's
    /// <see cref="System.Xml.Schema.XmlSchemaValidationException"/>. Its line numbers are the document's: elements have them when the document was parsed with <see cref="XmlDocumentOptions.PreserveLineInfo"/>.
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

        XmlNext.Text.Xml.Schema.SchemaValidation.Validate(CreateReader(), schemas, validationEventHandler, flags);
    }

    /// <summary>Converts the document to LINQ to XML.</summary>
    public System.Xml.Linq.XDocument ToXDocument() => SystemXmlDom.ToLinq(this);

    /// <summary>
    /// Converts a System.Xml document to a mutable document. Whitespace outside the document element is not kept, as when
    /// parsing; entity references become their content.
    /// </summary>
    public static XmlDocumentNode FromSystemXml(System.Xml.XmlDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        return SystemXmlDom.FromSystemXml(document);
    }

    /// <summary>Converts a LINQ to XML document to a mutable document.</summary>
    public static XmlDocumentNode FromXDocument(System.Xml.Linq.XDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        return SystemXmlDom.FromLinq(document);
    }
}
