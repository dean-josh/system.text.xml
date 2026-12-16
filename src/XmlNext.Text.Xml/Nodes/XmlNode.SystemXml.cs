namespace XmlNext.Text.Xml.Nodes;

public abstract partial class XmlNode
{
    /// <summary>
    /// Writes the node to System.Xml's <see cref="System.Xml.XmlWriter"/> at its current position: a document with its
    /// declaration (only when the writer has written nothing yet; the writer declares its own encoding), DOCTYPE and
    /// top-level nodes, or an element with its content. The root of an element written on its own also gets the namespace
    /// declarations it inherits from its ancestors in this tree.
    /// </summary>
    /// <exception cref="InvalidOperationException">An element or attribute uses a prefix that is not declared.</exception>
    public void WriteTo(System.Xml.XmlWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        SystemXmlDom.Write(this, writer);
    }

    /// <summary>
    /// Creates System.Xml's <see cref="System.Xml.XmlReader"/> over the node (counterpart of <c>XNode.CreateReader</c>): a
    /// document with its declaration, DOCTYPE and top-level nodes, an element with its content, or a single other node.
    /// The nodes are read from the tree as they are; no XML text is produced. The tree must not change while it is read.
    /// </summary>
    /// <remarks>
    /// The reader implements <see cref="System.Xml.IXmlNamespaceResolver"/>, and names are atomized in its
    /// <c>NameTable</c>, so System.Xml's consumers (<c>XmlDocument.Load</c>, <c>XDocument.Load</c>,
    /// <c>XslCompiledTransform</c>, System.Xml's <c>XmlSerializer</c>, validating readers) read it as they read any reader.
    /// Whitespace-only text is reported as <c>Whitespace</c> (<c>SignificantWhitespace</c> under
    /// <c>xml:space="preserve"</c>).
    /// </remarks>
    public System.Xml.XmlReader CreateReader() => new SystemXmlNodeReader(this);

    /// <summary>
    /// Parses the element System.Xml's reader is on (or the next one, as <c>MoveToContent</c> finds it) into a mutable
    /// element, and leaves the reader on the node after the element's end tag, as <c>XNode.ReadFrom</c> does.
    /// </summary>
    /// <remarks>
    /// Namespaces declared on the element's ancestors are declared on the new root. The reader's settings decide DTD
    /// processing and entities; <paramref name="options"/> decide which comments, processing instructions and whitespace
    /// are kept.
    /// </remarks>
    public static XmlElementNode Parse(System.Xml.XmlReader reader, XmlDocumentOptions options = default)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return SystemXmlDom.ParseElement(reader, options);
    }
}
