using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml.Security;

/// <summary>Walks the read-only DOM (<see cref="XmlDocument"/>, <see cref="XmlElement"/>) into a <see cref="CanonicalWriter"/>.</summary>
internal static class ReadOnlyDomWalker
{
    public static void WriteDocument(CanonicalWriter writer, XmlDocument document, Func<XmlElement, bool>? exclude)
    {
        Check(document, writer);
        foreach (XmlElement child in document.EnumerateChildren())
        {
            WriteNode(writer, child, exclude);
        }
    }

    /// <summary>The subtree of an element as a document subset: its ancestors' namespaces and xml:* attributes are its context.</summary>
    public static void WriteSubset(CanonicalWriter writer, XmlElement element, Func<XmlElement, bool>? exclude)
    {
        Check(element.Document, writer);
        var ancestors = new List<XmlElement>();
        for (XmlElement current = element; current.TryGetParent(out XmlElement parent);)
        {
            ancestors.Add(parent);
            current = parent;
        }

        var namespaces = new Dictionary<string, string>(StringComparer.Ordinal);
        var xmlAttributes = new List<CanonicalAttribute>();
        for (int i = ancestors.Count - 1; i >= 0; i--)
        {
            foreach (XmlAttribute attribute in ancestors[i].EnumerateAttributes())
            {
                if (Declaration(attribute) is { } declaration)
                {
                    namespaces[declaration.Key] = declaration.Value;
                }
                else if (attribute.Prefix == "xml")
                {
                    xmlAttributes.Add(new CanonicalAttribute("xml", attribute.LocalName, CanonicalWriter.XmlNamespace, attribute.Value));
                }
            }
        }

        writer.BeginSubset([.. namespaces], xmlAttributes);
        WriteNode(writer, element, exclude);
    }

    private static void Check(XmlDocument document, CanonicalWriter writer)
    {
        if (!document.PreservesWhitespace)
        {
            throw new InvalidOperationException("The document was parsed without its whitespace: canonicalization needs XmlDocumentOptions.PreserveWhitespace = true.");
        }

        if (!document.KeepsProcessingInstructions)
        {
            throw new InvalidOperationException("The document was parsed without its processing instructions: canonicalization needs XmlDocumentOptions.ReadProcessingInstructions = true.");
        }

        if (writer.WithComments && !document.KeepsComments)
        {
            throw new InvalidOperationException("The document was parsed without its comments: canonicalization with comments needs XmlDocumentOptions.CommentHandling = Allow.");
        }
    }

    private static KeyValuePair<string, string>? Declaration(XmlAttribute attribute)
    {
        string name = attribute.Name;
        if (name == "xmlns")
        {
            return new KeyValuePair<string, string>(string.Empty, attribute.Value);
        }

        return name.StartsWith("xmlns:", StringComparison.Ordinal) ? new KeyValuePair<string, string>(name.Substring(6), attribute.Value) : null;
    }

    internal static InvalidOperationException Undeclared(string prefix, string name) =>
        new($"The prefix '{prefix}' of '{name}' is not declared: the canonical form needs every namespace declared.");

    private static void WriteNode(CanonicalWriter writer, XmlElement node, Func<XmlElement, bool>? exclude)
    {
        switch (node.NodeKind)
        {
            case XmlNodeKind.Element:
                if (exclude is not null && exclude(node))
                {
                    return;
                }

                var declarations = new List<KeyValuePair<string, string>>();
                var attributes = new List<CanonicalAttribute>();
                foreach (XmlAttribute attribute in node.EnumerateAttributes())
                {
                    if (Declaration(attribute) is { } declaration)
                    {
                        declarations.Add(declaration);
                    }
                    else
                    {
                        string prefix = attribute.Prefix;
                        string namespaceUri = prefix == "xml" ? CanonicalWriter.XmlNamespace : attribute.NamespaceUri;
                        if (prefix.Length > 0 && namespaceUri.Length == 0)
                        {
                            throw Undeclared(prefix, attribute.Name);
                        }

                        attributes.Add(new CanonicalAttribute(prefix, attribute.LocalName, namespaceUri, attribute.Value));
                    }
                }

                string elementPrefix = node.Prefix;
                if (elementPrefix.Length > 0 && elementPrefix != "xml" && node.NamespaceUri.Length == 0)
                {
                    throw Undeclared(elementPrefix, node.Name);
                }

                writer.StartElement(elementPrefix, node.LocalName, declarations, attributes);
                foreach (XmlElement child in node.EnumerateChildren())
                {
                    WriteNode(writer, child, exclude);
                }

                writer.EndElement();
                break;
            case XmlNodeKind.Text or XmlNodeKind.CData:
                writer.Text(node.GetString());
                break;
            case XmlNodeKind.Comment:
                writer.Comment(node.GetString());
                break;
            case XmlNodeKind.ProcessingInstruction:
                writer.ProcessingInstruction(node.Name, node.GetString());
                break;
        }
    }
}

/// <summary>Walks the mutable DOM (<see cref="XmlDocumentNode"/>, <see cref="XmlElementNode"/>) into a <see cref="CanonicalWriter"/>.</summary>
internal static class MutableDomWalker
{
    public static void WriteDocument(CanonicalWriter writer, XmlDocumentNode document, Func<XmlElementNode, bool>? exclude)
    {
        foreach (XmlNode child in document.ChildNodes)
        {
            WriteNode(writer, child, exclude);
        }
    }

    public static void WriteSubset(CanonicalWriter writer, XmlElementNode element, Func<XmlElementNode, bool>? exclude)
    {
        var ancestors = new List<XmlElementNode>();
        for (XmlNode? parent = element.Parent; parent is XmlElementNode ancestor; parent = ancestor.Parent)
        {
            ancestors.Add(ancestor);
        }

        var namespaces = new Dictionary<string, string>(StringComparer.Ordinal);
        var xmlAttributes = new List<CanonicalAttribute>();
        for (int i = ancestors.Count - 1; i >= 0; i--)
        {
            foreach (KeyValuePair<string, string> attribute in ancestors[i].Attributes)
            {
                if (Declaration(attribute.Key, attribute.Value) is { } declaration)
                {
                    namespaces[declaration.Key] = declaration.Value;
                }
                else if (attribute.Key.StartsWith("xml:", StringComparison.Ordinal))
                {
                    xmlAttributes.Add(new CanonicalAttribute("xml", attribute.Key.Substring(4), CanonicalWriter.XmlNamespace, attribute.Value));
                }
            }
        }

        writer.BeginSubset([.. namespaces], xmlAttributes);
        WriteNode(writer, element, exclude);
    }

    private static KeyValuePair<string, string>? Declaration(string name, string value) =>
        name == "xmlns" ? new KeyValuePair<string, string>(string.Empty, value)
        : name.StartsWith("xmlns:", StringComparison.Ordinal) ? new KeyValuePair<string, string>(name.Substring(6), value)
        : null;

    private static void WriteNode(CanonicalWriter writer, XmlNode node, Func<XmlElementNode, bool>? exclude)
    {
        switch (node)
        {
            case XmlElementNode element:
                if (exclude is not null && exclude(element))
                {
                    return;
                }

                var declarations = new List<KeyValuePair<string, string>>();
                var attributes = new List<CanonicalAttribute>();
                foreach (KeyValuePair<string, string> attribute in element.Attributes)
                {
                    if (Declaration(attribute.Key, attribute.Value) is { } declaration)
                    {
                        declarations.Add(declaration);
                        continue;
                    }

                    int colon = attribute.Key.IndexOf(':');
                    string prefix = colon < 0 ? string.Empty : attribute.Key.Substring(0, colon);
                    string localName = colon < 0 ? attribute.Key : attribute.Key.Substring(colon + 1);
                    string namespaceUri = prefix.Length == 0 ? string.Empty
                        : prefix == "xml" ? CanonicalWriter.XmlNamespace
                        : element.LookupNamespace(prefix) is { Length: > 0 } uri ? uri : throw ReadOnlyDomWalker.Undeclared(prefix, attribute.Key);
                    attributes.Add(new CanonicalAttribute(prefix, localName, namespaceUri, attribute.Value));
                }

                if (element.Prefix.Length > 0 && element.Prefix != "xml" && string.IsNullOrEmpty(element.LookupNamespace(element.Prefix)))
                {
                    throw ReadOnlyDomWalker.Undeclared(element.Prefix, element.Name);
                }

                writer.StartElement(element.Prefix, element.LocalName, declarations, attributes);
                foreach (XmlNode child in element.ChildNodes)
                {
                    WriteNode(writer, child, exclude);
                }

                writer.EndElement();
                break;
            case XmlTextNode text:
                writer.Text(text.Value);
                break;
            case XmlCDataNode cdata:
                writer.Text(cdata.Value);
                break;
            case XmlCommentNode comment:
                writer.Comment(comment.Value);
                break;
            case XmlProcessingInstructionNode instruction:
                writer.ProcessingInstruction(instruction.Target, instruction.Data);
                break;
        }
    }
}
