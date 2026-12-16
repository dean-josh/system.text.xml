namespace XmlNext.Text.Xml.Nodes;

public sealed partial class XmlElementNode
{
    /// <summary>
    /// Converts the element (with its content) to System.Xml's DOM: an element of <paramref name="ownerDocument"/>, not
    /// inserted anywhere, or, when it is null, the document element of a new <c>System.Xml.XmlDocument</c>.
    /// </summary>
    /// <remarks>
    /// Prefixes and namespace declarations are kept, and the element also gets the declarations it inherits from its
    /// ancestors in this tree. Whitespace-only text becomes <c>XmlWhitespace</c> nodes (<c>XmlSignificantWhitespace</c>
    /// under <c>xml:space="preserve"</c>), as <c>XmlDocument.Load</c> makes them with <c>PreserveWhitespace</c>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">An element or attribute uses a prefix that is not declared.</exception>
    public System.Xml.XmlElement ToSystemXmlElement(System.Xml.XmlDocument? ownerDocument = null) => SystemXmlDom.ToSystemXml(this, ownerDocument);

    /// <summary>
    /// Creates System.Xml's <see cref="System.Xml.XmlWriter"/> that appends what is written to this element's child nodes
    /// (counterpart of <c>XContainer.CreateWriter</c>; fragment conformance). Dispose it to complete the last text node.
    /// </summary>
    /// <remarks>
    /// System.Xml's well-formed writer checks the calls and declares namespaces where they are not in scope (the
    /// declarations of this element and its ancestors count). Base64 is written as text; entity references other than the
    /// predefined ones are not supported.
    /// </remarks>
    public System.Xml.XmlWriter CreateWriter() => SystemXmlNodeBuilder.Create(this);

    /// <summary>Converts the element (with its content) to LINQ to XML, with the declarations it inherits from its ancestors in this tree.</summary>
    /// <exception cref="InvalidOperationException">An element or attribute uses a prefix that is not declared.</exception>
    public System.Xml.Linq.XElement ToXElement() => SystemXmlDom.ToLinq(this, root: true);

    /// <summary>
    /// Converts a System.Xml element (with its content) to a new mutable element. Prefixes and declarations are kept; the
    /// declarations the element inherits from its ancestors, and any a namespace needs that has none in scope (elements
    /// created in code), are declared on the new elements. Entity references become their content.
    /// </summary>
    public static XmlElementNode FromSystemXml(System.Xml.XmlElement element)
    {
        ArgumentNullException.ThrowIfNull(element);

        return SystemXmlDom.FromSystemXml(element);
    }

    /// <summary>
    /// Converts a LINQ to XML element (with its content) to a new mutable element, with the prefixes LINQ to XML would write
    /// and the declarations the element inherits from its ancestors.
    /// </summary>
    public static XmlElementNode FromXElement(System.Xml.Linq.XElement element)
    {
        ArgumentNullException.ThrowIfNull(element);

        return SystemXmlDom.FromLinq(element);
    }
}
