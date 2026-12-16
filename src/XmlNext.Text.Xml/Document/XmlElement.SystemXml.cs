using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml;

public readonly partial struct XmlElement
{
    /// <summary>
    /// Writes the node to System.Xml's writer at its current position. An element is written with its content and the
    /// namespace declarations it inherits from its ancestors (see <see cref="XmlNode.WriteTo(System.Xml.XmlWriter)"/>).
    /// </summary>
    public void WriteTo(System.Xml.XmlWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        SystemXmlDom.Write(ToNode(), writer);
    }

    /// <summary>
    /// Creates System.Xml's <see cref="System.Xml.XmlReader"/> over the node (see <see cref="XmlNode.CreateReader"/>);
    /// prefixes an element inherits from its ancestors resolve.
    /// </summary>
    public System.Xml.XmlReader CreateReader()
    {
        XmlNode node = ToNode();
        if (node is XmlElementNode element)
        {
            CopyLineInfo(this, element); // the reader's IXmlLineInfo reports this document's lines
        }

        return new SystemXmlNodeReader(node);
    }

    /// <summary>
    /// Gives the elements of <paramref name="target"/>, a mutable copy of <paramref name="source"/>, the line
    /// information of the elements they were copied from (both trees have the same elements in the same order).
    /// </summary>
    internal static void CopyLineInfo(XmlElement source, XmlElementNode target)
    {
        var pending = new Stack<(XmlElement Source, XmlElementNode Target)>();
        pending.Push((source, target));
        while (pending.Count > 0)
        {
            (XmlElement from, XmlElementNode to) = pending.Pop();
            if (!from.TryGetLineInfo(out XmlLineInfo info))
            {
                return; // the document has none
            }

            to.SetLineInfo(info);
            // Pushed last child first, so elements are visited in document order (the document then counts each line
            // once, continuing from the last element).
            var children = new List<(XmlElement, XmlElementNode)>();
            using IEnumerator<XmlElementNode> copies = to.Elements().GetEnumerator();
            foreach (XmlElement child in from.EnumerateElements())
            {
                if (!copies.MoveNext())
                {
                    break;
                }

                children.Add((child, copies.Current));
            }

            for (int i = children.Count - 1; i >= 0; i--)
            {
                pending.Push(children[i]);
            }
        }
    }

    /// <summary>
    /// Converts the element (with its content) to System.Xml's DOM (see <see cref="XmlElementNode.ToSystemXmlElement"/>),
    /// with the namespace declarations it inherits from its ancestors.
    /// </summary>
    /// <exception cref="InvalidOperationException">The node is not an element.</exception>
    public System.Xml.XmlElement ToSystemXmlElement(System.Xml.XmlDocument? ownerDocument = null) => SystemXmlDom.ToSystemXml(ToElementNode(), ownerDocument);

    /// <summary>Converts the element (with its content) to LINQ to XML, with the namespace declarations it inherits from its ancestors.</summary>
    /// <exception cref="InvalidOperationException">The node is not an element.</exception>
    public System.Xml.Linq.XElement ToXElement() => SystemXmlDom.ToLinq(ToElementNode(), root: true);

    /// <summary>
    /// The element as a new mutable tree: its nodes as this document holds them (whitespace, comments and processing
    /// instructions only if they were kept), with the declarations it inherits written on its start tag.
    /// </summary>
    private XmlElementNode ToElementNode()
    {
        CheckKind(XmlNodeKind.Element);
        var buffer = new PooledByteBufferWriter(256);
        try
        {
            using (var writer = new Utf8XmlWriter(buffer, new XmlWriterOptions { MaxDepth = int.MaxValue / 2 }))
            {
                writer.WriteStartElement(Name);
                foreach (KeyValuePairOfStrings ns in _parent.GetInheritedNamespaces(_idx))
                {
                    if (ns.Key.Length > 0 || ns.Value.Length > 0)
                    {
                        writer.WriteNamespaceDeclaration(ns.Key, ns.Value);
                    }
                }

                WriteContentTo(writer);
                writer.WriteEndElement();
            }

            return XmlNode.Parse(buffer.WrittenSpan, SystemXmlDom.CopyOptions);
        }
        finally
        {
            buffer.Dispose();
        }
    }

    /// <summary>The node as a mutable node, for writing.</summary>
    private XmlNode ToNode()
    {
        switch (NodeKind)
        {
            case XmlNodeKind.Element:
                return ToElementNode();
            case XmlNodeKind.XmlDeclaration:
                XmlDeclarationInfo declaration = XmlPrologParser.ParseDeclaration(_parent.GetRawValueSpan(_idx));
                return new XmlDeclarationNode(declaration.Version, declaration.Encoding, declaration.Standalone);
            case XmlNodeKind.DocumentType:
                XmlDocumentTypeInfo doctype = XmlPrologParser.ParseDocumentType(_parent.GetRawValueSpan(_idx));
                return new XmlDocumentTypeNode(doctype.Name, doctype.PublicId, doctype.SystemId, doctype.InternalSubset);
            case XmlNodeKind.Text:
            case XmlNodeKind.CData:
            case XmlNodeKind.Comment:
            case XmlNodeKind.ProcessingInstruction:
                // Written inside a wrapper element and read back: the wrapper's only child is the node.
                var buffer = new PooledByteBufferWriter(256);
                try
                {
                    using (var writer = new Utf8XmlWriter(buffer))
                    {
                        writer.WriteStartElement("_");
                        WriteTo(writer);
                        writer.WriteEndElement();
                    }

                    XmlElementNode wrapper = XmlNode.Parse(buffer.WrittenSpan, SystemXmlDom.CopyOptions);
                    XmlNode node = wrapper.ChildNodes[0];
                    node.Remove();
                    return node;
                }
                finally
                {
                    buffer.Dispose();
                }

            default:
                throw new InvalidOperationException($"A node of kind '{NodeKind}' cannot be written to an XmlWriter.");
        }
    }
}
