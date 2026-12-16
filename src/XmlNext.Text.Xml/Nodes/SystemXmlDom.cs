using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml;

/// <summary>
/// Conversions between the library's DOMs and System.Xml's (<c>XmlDocument</c>, LINQ to XML) and System.Xml's readers and
/// writers. Only reached from the public methods that take or return System.Xml types, so other code never loads
/// System.Private.Xml.
/// </summary>
/// <remarks>
/// <para>Conversions walk the nodes; no XML text is produced. Prefixes and namespace declarations are kept as they are,
/// and declarations are added where a name's namespace has none in scope (trees built in code). The root of a converted
/// subtree also gets the declarations it inherits, so prefixes in attribute values and text (<c>xsi:type="p:T"</c>) still
/// resolve.</para>
/// <para>A DOCTYPE is copied as data. The library never processes it; System.Xml's <c>XmlDocument</c> parses the
/// internal subset of a DOCTYPE it is given (without resolving anything external), but no entity reference is created,
/// because the library's DOMs hold no entity references.</para>
/// </remarks>
internal static class SystemXmlDom
{
    private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";
    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";

    /// <summary>Options for reading the library's own output back (everything kept, any depth).</summary>
    internal static XmlDocumentOptions CopyOptions => new()
    {
        MaxDepth = int.MaxValue / 2,
        CommentHandling = XmlCommentHandling.Allow,
        PreserveWhitespace = true,
        ReadProcessingInstructions = true,
        DocumentTypeHandling = XmlDocumentTypeHandling.Allow,
    };

    // ------------------------------------------------------------------ System.Xml.XmlReader → the library's DOMs

    public static XmlElementNode ParseElement(System.Xml.XmlReader reader, XmlDocumentOptions options)
    {
        options.PreserveLineInfo = false; // lines of the copy, not of the System.Xml reader's document
        var input = new SystemXmlReaderInput(reader, 16 * 1024, WriterDepth(options), document: false);
        try
        {
            return XmlNode.Parse(ReadAll(input), options);
        }
        catch (XmlException ex)
        {
            input.MapLineInfo(ex);
            throw;
        }
    }

    public static XmlDocumentNode ParseDocumentNode(System.Xml.XmlReader reader, XmlDocumentOptions options)
    {
        options.PreserveLineInfo = false; // lines of the copy, not of the System.Xml reader's document
        var input = new SystemXmlReaderInput(reader, 16 * 1024, WriterDepth(options), document: true);
        XmlDocumentNode document;
        try
        {
            document = XmlDocumentNode.Parse(ReadAll(input), options);
        }
        catch (XmlException ex)
        {
            input.MapLineInfo(ex);
            throw;
        }

        if (document.Declaration is XmlDeclarationNode declaration)
        {
            declaration.Encoding = input.DeclaredEncoding; // the copy said utf-8
        }

        return document;
    }

    public static XmlDocument ParseDocument(System.Xml.XmlReader reader, XmlDocumentOptions options)
    {
        var input = new SystemXmlReaderInput(reader, 16 * 1024, WriterDepth(options), document: true);
        try
        {
            XmlDocument document = XmlDocument.Parse(new ReadOnlyMemory<byte>(ReadAll(input)), options);
            document.ClearLineInfo(); // lines of the copy, not of the System.Xml reader's document
            return document;
        }
        catch (XmlException ex)
        {
            input.MapLineInfo(ex);
            throw;
        }
    }

    /// <summary>The copy's depth limit: at least the parser's own, so the parser reports a document that is too deep.</summary>
    private static int WriterDepth(XmlDocumentOptions options) => options.MaxDepth == 0 ? 0 : Math.Max(options.MaxDepth + 1, 1000);

    private static byte[] ReadAll(SystemXmlReaderInput input)
    {
        byte[] chunk = ArrayPool<byte>.Shared.Rent(16 * 1024);
        var output = new PooledByteBufferWriter(16 * 1024);
        try
        {
            int read;
            while ((read = input.Read(chunk, 0, chunk.Length)) > 0)
            {
                chunk.AsSpan(0, read).CopyTo(output.GetSpan(read));
                output.Advance(read);
            }

            return output.ToArray();
        }
        finally
        {
            input.Release();
            output.Dispose();
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }

    // ------------------------------------------------------------------ the mutable DOM → System.Xml.XmlWriter

    /// <summary>Writes a node (a whole document, an element, or a leaf) to System.Xml's writer at its position.</summary>
    public static void Write(XmlNode node, System.Xml.XmlWriter writer)
    {
        switch (node)
        {
            case XmlDocumentNode document:
                foreach (XmlNode child in document.ChildNodes)
                {
                    Write(child, writer);
                }

                break;
            case XmlElementNode element:
                WriteElement(element, writer, root: true);
                break;
            case XmlTextNode text:
                writer.WriteString(text.Value);
                break;
            case XmlCDataNode cdata:
                writer.WriteCData(cdata.Value);
                break;
            case XmlCommentNode comment:
                writer.WriteComment(comment.Value);
                break;
            case XmlProcessingInstructionNode instruction:
                writer.WriteProcessingInstruction(instruction.Target, instruction.Data);
                break;
            case XmlDeclarationNode declaration:
                // As System.Xml's serializer: only a writer that has written nothing yet, and not a fragment writer. The
                // writer declares its own encoding.
                if (writer.WriteState == System.Xml.WriteState.Start && writer.Settings?.ConformanceLevel != System.Xml.ConformanceLevel.Fragment)
                {
                    if (declaration.Standalone is bool standalone)
                    {
                        writer.WriteStartDocument(standalone);
                    }
                    else
                    {
                        writer.WriteStartDocument();
                    }
                }

                break;
            case XmlDocumentTypeNode doctype:
                writer.WriteDocType(doctype.Name, doctype.PublicId, doctype.SystemId, doctype.InternalSubset);
                break;
        }
    }

    private static void WriteElement(XmlElementNode element, System.Xml.XmlWriter writer, bool root)
    {
        writer.WriteStartElement(element.Prefix, element.LocalName, ElementNamespace(element));
        if (root)
        {
            foreach (KeyValuePair<string, string> declaration in InheritedDeclarations(element))
            {
                if (writer.LookupPrefix(declaration.Value) != declaration.Key)
                {
                    WriteDeclaration(writer, declaration.Key, declaration.Value);
                }
            }
        }

        if (element.ExistingAttributes is XmlAttributeCollection attributes)
        {
            foreach (KeyValuePair<string, string> attribute in attributes)
            {
                SplitName(attribute.Key, out string prefix, out string localName);
                if (IsDeclaration(prefix, localName))
                {
                    WriteDeclaration(writer, prefix.Length == 0 ? string.Empty : localName, attribute.Value);
                }
                else
                {
                    writer.WriteAttributeString(prefix.Length == 0 ? null : prefix, localName, AttributeNamespace(element, prefix, attribute.Key), attribute.Value);
                }
            }
        }

        if (element.PendingText is string text)
        {
            writer.WriteString(text);
        }
        else if (element.ExistingChildNodes is XmlNodeCollection children)
        {
            foreach (XmlNode child in children)
            {
                if (child is XmlElementNode childElement)
                {
                    WriteElement(childElement, writer, root: false);
                }
                else
                {
                    Write(child, writer);
                }
            }
        }

        writer.WriteEndElement();
    }

    private static void WriteDeclaration(System.Xml.XmlWriter writer, string prefix, string namespaceUri)
    {
        if (prefix.Length == 0)
        {
            writer.WriteAttributeString(null, "xmlns", XmlnsNamespace, namespaceUri);
        }
        else
        {
            writer.WriteAttributeString("xmlns", prefix, XmlnsNamespace, namespaceUri);
        }
    }

    // ------------------------------------------------------------------ the mutable DOM → System.Xml.XmlDocument

    public static System.Xml.XmlDocument ToSystemXml(XmlDocumentNode document)
    {
        System.Xml.XmlDocument target = NewSystemXmlDocument();
        foreach (XmlNode child in document.ChildNodes)
        {
            System.Xml.XmlNode? node = child switch
            {
                XmlDeclarationNode declaration => target.CreateXmlDeclaration(declaration.Version, declaration.Encoding, StandaloneText(declaration.Standalone)),
                XmlDocumentTypeNode doctype => target.CreateDocumentType(doctype.Name, doctype.PublicId, doctype.SystemId, doctype.InternalSubset),
                XmlElementNode element => ToSystemXml(element, target, root: true, preserveSpace: false),
                XmlCommentNode comment => target.CreateComment(comment.Value),
                XmlProcessingInstructionNode instruction => target.CreateProcessingInstruction(instruction.Target, instruction.Data),
                _ => null,
            };

            if (node is not null)
            {
                target.AppendChild(node);
            }
        }

        return target;
    }

    /// <summary>
    /// The element in <paramref name="ownerDocument"/> (not inserted), or as the document element of a new document when
    /// it is null.
    /// </summary>
    public static System.Xml.XmlElement ToSystemXml(XmlElementNode element, System.Xml.XmlDocument? ownerDocument)
    {
        System.Xml.XmlDocument target = ownerDocument ?? NewSystemXmlDocument();
        System.Xml.XmlElement result = ToSystemXml(element, target, root: true, preserveSpace: IsSpacePreserved(element.Parent as XmlElementNode, false));
        if (ownerDocument is null)
        {
            target.AppendChild(result);
        }

        return result;
    }

    private static System.Xml.XmlDocument NewSystemXmlDocument() => new() { XmlResolver = null, PreserveWhitespace = true };

    private static System.Xml.XmlElement ToSystemXml(XmlElementNode element, System.Xml.XmlDocument target, bool root, bool preserveSpace)
    {
        System.Xml.XmlElement result = target.CreateElement(element.Prefix, element.LocalName, ElementNamespace(element));
        if (root)
        {
            foreach (KeyValuePair<string, string> declaration in InheritedDeclarations(element))
            {
                result.Attributes.Append(declaration.Key.Length == 0
                    ? CreateSystemXmlAttribute(target, string.Empty, "xmlns", XmlnsNamespace, declaration.Value)
                    : CreateSystemXmlAttribute(target, "xmlns", declaration.Key, XmlnsNamespace, declaration.Value));
            }
        }

        if (element.ExistingAttributes is XmlAttributeCollection attributes)
        {
            foreach (KeyValuePair<string, string> attribute in attributes)
            {
                SplitName(attribute.Key, out string prefix, out string localName);
                string ns = IsDeclaration(prefix, localName) ? XmlnsNamespace : AttributeNamespace(element, prefix, attribute.Key);
                result.Attributes.Append(CreateSystemXmlAttribute(target, prefix, localName, ns, attribute.Value));
            }
        }

        if (element.ExistingAttributes is XmlAttributeCollection own && own.TryGetValue("xml:space", out string? space))
        {
            preserveSpace = space == "preserve";
        }

        if (element.PendingText is string text)
        {
            result.AppendChild(CreateSystemXmlText(target, text, preserveSpace));
        }
        else if (element.ExistingChildNodes is XmlNodeCollection children)
        {
            foreach (XmlNode child in children)
            {
                System.Xml.XmlNode? node = child switch
                {
                    XmlElementNode childElement => ToSystemXml(childElement, target, root: false, preserveSpace),
                    XmlTextNode textNode => CreateSystemXmlText(target, textNode.Value, preserveSpace),
                    XmlCDataNode cdata => target.CreateCDataSection(cdata.Value),
                    XmlCommentNode comment => target.CreateComment(comment.Value),
                    XmlProcessingInstructionNode instruction => target.CreateProcessingInstruction(instruction.Target, instruction.Data),
                    _ => null,
                };

                if (node is not null)
                {
                    result.AppendChild(node);
                }
            }
        }

        return result;
    }

    private static System.Xml.XmlAttribute CreateSystemXmlAttribute(System.Xml.XmlDocument target, string prefix, string localName, string ns, string value)
    {
        System.Xml.XmlAttribute attribute = target.CreateAttribute(prefix, localName, ns);
        attribute.Value = value;
        return attribute;
    }

    /// <summary>Text as System.Xml's <c>XmlDocument.Load</c> keeps it with <c>PreserveWhitespace</c>: whitespace-only runs are whitespace nodes.</summary>
    private static System.Xml.XmlNode CreateSystemXmlText(System.Xml.XmlDocument target, string text, bool preserveSpace)
    {
        if (text.Length > 0 && IsWhitespace(text))
        {
            return preserveSpace ? target.CreateSignificantWhitespace(text) : target.CreateWhitespace(text);
        }

        return target.CreateTextNode(text);
    }

    // ------------------------------------------------------------------ the mutable DOM → LINQ to XML

    public static System.Xml.Linq.XDocument ToLinq(XmlDocumentNode document)
    {
        var result = new System.Xml.Linq.XDocument();
        foreach (XmlNode child in document.ChildNodes)
        {
            switch (child)
            {
                case XmlDeclarationNode declaration:
                    result.Declaration = new System.Xml.Linq.XDeclaration(declaration.Version, declaration.Encoding, StandaloneText(declaration.Standalone));
                    break;
                case XmlDocumentTypeNode doctype:
                    result.Add(new System.Xml.Linq.XDocumentType(doctype.Name, doctype.PublicId, doctype.SystemId, doctype.InternalSubset));
                    break;
                case XmlElementNode element:
                    result.Add(ToLinq(element, root: true));
                    break;
                case XmlCommentNode comment:
                    result.Add(new System.Xml.Linq.XComment(comment.Value));
                    break;
                case XmlProcessingInstructionNode instruction:
                    result.Add(new System.Xml.Linq.XProcessingInstruction(instruction.Target, instruction.Data));
                    break;
            }
        }

        return result;
    }

    public static System.Xml.Linq.XElement ToLinq(XmlElementNode element, bool root)
    {
        var result = new System.Xml.Linq.XElement(System.Xml.Linq.XName.Get(element.LocalName, ElementNamespace(element)));
        if (root)
        {
            foreach (KeyValuePair<string, string> declaration in InheritedDeclarations(element))
            {
                result.Add(LinqDeclaration(declaration.Key, declaration.Value));
            }
        }

        if (element.ExistingAttributes is XmlAttributeCollection attributes)
        {
            foreach (KeyValuePair<string, string> attribute in attributes)
            {
                SplitName(attribute.Key, out string prefix, out string localName);
                result.Add(IsDeclaration(prefix, localName)
                    ? LinqDeclaration(prefix.Length == 0 ? string.Empty : localName, attribute.Value)
                    : new System.Xml.Linq.XAttribute(System.Xml.Linq.XName.Get(localName, AttributeNamespace(element, prefix, attribute.Key)), attribute.Value));
            }
        }

        if (element.PendingText is string text)
        {
            result.Add(new System.Xml.Linq.XText(text));
        }
        else if (element.ExistingChildNodes is XmlNodeCollection children)
        {
            foreach (XmlNode child in children)
            {
                System.Xml.Linq.XNode? node = child switch
                {
                    XmlElementNode childElement => ToLinq(childElement, root: false),
                    XmlTextNode textNode => new System.Xml.Linq.XText(textNode.Value),
                    XmlCDataNode cdata => new System.Xml.Linq.XCData(cdata.Value),
                    XmlCommentNode comment => new System.Xml.Linq.XComment(comment.Value),
                    XmlProcessingInstructionNode instruction => new System.Xml.Linq.XProcessingInstruction(instruction.Target, instruction.Data),
                    _ => null,
                };

                if (node is not null)
                {
                    result.Add(node);
                }
            }
        }

        return result;
    }

    private static System.Xml.Linq.XAttribute LinqDeclaration(string prefix, string namespaceUri) =>
        prefix.Length == 0
            ? new System.Xml.Linq.XAttribute("xmlns", namespaceUri)
            : new System.Xml.Linq.XAttribute(System.Xml.Linq.XNamespace.Xmlns + prefix, namespaceUri);

    // ------------------------------------------------------------------ System.Xml.XmlDocument → the mutable DOM

    public static XmlDocumentNode FromSystemXml(System.Xml.XmlDocument document)
    {
        var result = new XmlDocumentNode();
        for (System.Xml.XmlNode? child = document.FirstChild; child is not null; child = child.NextSibling)
        {
            XmlNode? node = child switch
            {
                System.Xml.XmlDeclaration declaration => new XmlDeclarationNode(declaration.Version, NullIfEmpty(declaration.Encoding), ParseStandalone(declaration.Standalone)),
                System.Xml.XmlDocumentType doctype => new XmlDocumentTypeNode(doctype.Name, NullIfEmpty(doctype.PublicId), NullIfEmpty(doctype.SystemId), NullIfEmpty(doctype.InternalSubset)),
                System.Xml.XmlElement element => FromSystemXml(element),
                System.Xml.XmlComment comment => new XmlCommentNode(comment.Value ?? string.Empty),
                System.Xml.XmlProcessingInstruction instruction => new XmlProcessingInstructionNode(instruction.Target, instruction.Data),
                _ => null, // whitespace outside the document element is not kept, as when parsing
            };

            if (node is not null)
            {
                result.ChildNodes.Add(node);
            }
        }

        return result;
    }

    /// <summary>The element as the root of a new tree, with the declarations it inherits from its ancestors.</summary>
    public static XmlElementNode FromSystemXml(System.Xml.XmlElement element)
    {
        var result = new XmlElementNode(element.Name);
        CopySystemXmlAttributes(element, result);

        // Inherited declarations, nearest first, for prefixes used in values. A nearer xmlns="" hides higher default
        // declarations, so every name is recorded, copied or not.
        var seen = new HashSet<string>(result.Attributes.Keys, StringComparer.Ordinal);
        for (System.Xml.XmlNode? ancestor = element.ParentNode; ancestor is System.Xml.XmlElement ancestorElement; ancestor = ancestor.ParentNode)
        {
            foreach (System.Xml.XmlAttribute attribute in ancestorElement.Attributes)
            {
                if (attribute.NamespaceURI == XmlnsNamespace && seen.Add(attribute.Name) && !(attribute.Prefix.Length == 0 && attribute.Value.Length == 0))
                {
                    result.Attributes[attribute.Name] = attribute.Value;
                }
            }
        }

        FixSystemXmlNamespaces(element, result);
        AppendSystemXmlChildren(element, result);
        return result;
    }

    private static void CopySystemXmlAttributes(System.Xml.XmlElement source, XmlElementNode target)
    {
        foreach (System.Xml.XmlAttribute attribute in source.Attributes)
        {
            if (attribute.NamespaceURI == XmlnsNamespace)
            {
                target.Attributes[attribute.Name] = attribute.Value;
            }
        }
    }

    /// <summary>The element's name and its other attributes, declaring namespaces the tree does not have in scope.</summary>
    private static void FixSystemXmlNamespaces(System.Xml.XmlElement source, XmlElementNode target)
    {
        EnsureBinding(target, source.Prefix, source.NamespaceURI);
        foreach (System.Xml.XmlAttribute attribute in source.Attributes)
        {
            if (attribute.NamespaceURI != XmlnsNamespace)
            {
                target.Attributes[AttributeName(target, attribute.Prefix, attribute.LocalName, attribute.NamespaceURI)] = attribute.Value;
            }
        }
    }

    private static void AppendSystemXmlChildren(System.Xml.XmlNode source, XmlElementNode target)
    {
        for (System.Xml.XmlNode? child = source.FirstChild; child is not null; child = child.NextSibling)
        {
            switch (child.NodeType)
            {
                case System.Xml.XmlNodeType.Element:
                    var element = (System.Xml.XmlElement)child;
                    var childNode = new XmlElementNode(element.Name);
                    target.AddParsedChild(childNode); // attached first, so the ancestors' declarations are in scope
                    CopySystemXmlAttributes(element, childNode);
                    FixSystemXmlNamespaces(element, childNode);
                    AppendSystemXmlChildren(element, childNode);
                    break;
                case System.Xml.XmlNodeType.Text:
                case System.Xml.XmlNodeType.Whitespace:
                case System.Xml.XmlNodeType.SignificantWhitespace:
                    target.AddParsedText(child.Value ?? string.Empty);
                    break;
                case System.Xml.XmlNodeType.CDATA:
                    target.AddParsedChild(new XmlCDataNode(child.Value ?? string.Empty));
                    break;
                case System.Xml.XmlNodeType.Comment:
                    target.AddParsedChild(new XmlCommentNode(child.Value ?? string.Empty));
                    break;
                case System.Xml.XmlNodeType.ProcessingInstruction:
                    var instruction = (System.Xml.XmlProcessingInstruction)child;
                    target.AddParsedChild(new XmlProcessingInstructionNode(instruction.Target, instruction.Data));
                    break;
                case System.Xml.XmlNodeType.EntityReference:
                    AppendSystemXmlChildren(child, target); // the entity's content, as System.Xml expanded it
                    break;
            }
        }
    }

    // ------------------------------------------------------------------ LINQ to XML → the mutable DOM

    public static XmlDocumentNode FromLinq(System.Xml.Linq.XDocument document)
    {
        var result = new XmlDocumentNode();
        if (document.Declaration is System.Xml.Linq.XDeclaration declaration)
        {
            result.ChildNodes.Add(new XmlDeclarationNode(declaration.Version ?? "1.0", NullIfEmpty(declaration.Encoding), ParseStandalone(declaration.Standalone)));
        }

        foreach (System.Xml.Linq.XNode child in document.Nodes())
        {
            XmlNode? node = child switch
            {
                System.Xml.Linq.XDocumentType doctype => new XmlDocumentTypeNode(doctype.Name, NullIfEmpty(doctype.PublicId), NullIfEmpty(doctype.SystemId), NullIfEmpty(doctype.InternalSubset)),
                System.Xml.Linq.XElement element => FromLinq(element),
                System.Xml.Linq.XComment comment => new XmlCommentNode(comment.Value),
                System.Xml.Linq.XProcessingInstruction instruction => new XmlProcessingInstructionNode(instruction.Target, instruction.Data),
                _ => null,
            };

            if (node is not null)
            {
                result.ChildNodes.Add(node);
            }
        }

        return result;
    }

    /// <summary>The element as the root of a new tree, with the declarations it inherits from its ancestors.</summary>
    public static XmlElementNode FromLinq(System.Xml.Linq.XElement element)
    {
        var result = new XmlElementNode(LinqElementName(element));
        CopyLinqDeclarations(element, result);
        var seen = new HashSet<string>(result.Attributes.Keys, StringComparer.Ordinal); // as for System.Xml elements
        for (System.Xml.Linq.XElement? ancestor = element.Parent; ancestor is not null; ancestor = ancestor.Parent)
        {
            foreach (System.Xml.Linq.XAttribute attribute in ancestor.Attributes())
            {
                if (attribute.IsNamespaceDeclaration)
                {
                    string name = DeclarationName(attribute);
                    if (seen.Add(name) && !(name == "xmlns" && attribute.Value.Length == 0))
                    {
                        result.Attributes[name] = attribute.Value;
                    }
                }
            }
        }

        FixLinqNamespaces(element, result);
        AppendLinqChildren(element, result);
        return result;
    }

    /// <summary>
    /// The qualified name: unprefixed when the namespace is the default one in scope (or has no declaration), otherwise
    /// with a prefix declared for it.
    /// </summary>
    private static string LinqElementName(System.Xml.Linq.XElement element)
    {
        System.Xml.Linq.XNamespace ns = element.Name.Namespace;
        if (ns == System.Xml.Linq.XNamespace.None)
        {
            return element.Name.LocalName;
        }

        // GetPrefixOfNamespace looks at prefixed declarations only: the nearest default declaration comes first.
        foreach (System.Xml.Linq.XElement scope in element.AncestorsAndSelf())
        {
            if (scope.Attribute("xmlns") is System.Xml.Linq.XAttribute defaultDeclaration)
            {
                if (defaultDeclaration.Value == ns.NamespaceName)
                {
                    return element.Name.LocalName;
                }

                break;
            }
        }

        string? prefix = element.GetPrefixOfNamespace(ns);
        return string.IsNullOrEmpty(prefix) ? element.Name.LocalName : prefix + ":" + element.Name.LocalName;
    }

    private static string DeclarationName(System.Xml.Linq.XAttribute declaration) =>
        declaration.Name.Namespace == System.Xml.Linq.XNamespace.None ? "xmlns" : "xmlns:" + declaration.Name.LocalName;

    private static void CopyLinqDeclarations(System.Xml.Linq.XElement source, XmlElementNode target)
    {
        foreach (System.Xml.Linq.XAttribute attribute in source.Attributes())
        {
            if (attribute.IsNamespaceDeclaration)
            {
                target.Attributes[DeclarationName(attribute)] = attribute.Value;
            }
        }
    }

    private static void FixLinqNamespaces(System.Xml.Linq.XElement source, XmlElementNode target)
    {
        EnsureBinding(target, target.Prefix, source.Name.NamespaceName);
        foreach (System.Xml.Linq.XAttribute attribute in source.Attributes())
        {
            if (!attribute.IsNamespaceDeclaration)
            {
                System.Xml.Linq.XNamespace ns = attribute.Name.Namespace;
                string? prefix = ns == System.Xml.Linq.XNamespace.None || ns == System.Xml.Linq.XNamespace.Xml ? null : source.GetPrefixOfNamespace(ns);
                target.Attributes[AttributeName(target, prefix, attribute.Name.LocalName, ns.NamespaceName)] = attribute.Value;
            }
        }
    }

    private static void AppendLinqChildren(System.Xml.Linq.XElement source, XmlElementNode target)
    {
        foreach (System.Xml.Linq.XNode child in source.Nodes())
        {
            switch (child)
            {
                case System.Xml.Linq.XElement element:
                    var childNode = new XmlElementNode(LinqElementName(element));
                    target.AddParsedChild(childNode);
                    CopyLinqDeclarations(element, childNode);
                    FixLinqNamespaces(element, childNode);
                    AppendLinqChildren(element, childNode);
                    break;
                case System.Xml.Linq.XCData cdata: // before XText, its base class
                    target.AddParsedChild(new XmlCDataNode(cdata.Value));
                    break;
                case System.Xml.Linq.XText text:
                    target.AddParsedText(text.Value);
                    break;
                case System.Xml.Linq.XComment comment:
                    target.AddParsedChild(new XmlCommentNode(comment.Value));
                    break;
                case System.Xml.Linq.XProcessingInstruction instruction:
                    target.AddParsedChild(new XmlProcessingInstructionNode(instruction.Target, instruction.Data));
                    break;
            }
        }
    }

    // ------------------------------------------------------------------ names and namespaces

    private static void SplitName(string name, out string prefix, out string localName)
    {
        int colon = name.IndexOf(':');
        prefix = colon < 0 ? string.Empty : name.Substring(0, colon);
        localName = colon < 0 ? name : name.Substring(colon + 1);
    }

    private static bool IsDeclaration(string prefix, string localName) => prefix == "xmlns" || (prefix.Length == 0 && localName == "xmlns");

    private static string ElementNamespace(XmlElementNode element) =>
        element.LookupNamespace(element.Prefix)
        ?? throw new InvalidOperationException($"The prefix '{element.Prefix}' of the element '{element.Name}' is not declared.");

    private static string AttributeNamespace(XmlElementNode element, string prefix, string name)
    {
        if (prefix.Length == 0)
        {
            return string.Empty; // unprefixed attributes are in no namespace
        }

        return element.LookupNamespace(prefix)
            ?? throw new InvalidOperationException($"The prefix '{prefix}' of the attribute '{name}' on the element '{element.Name}' is not declared.");
    }

    /// <summary>The declarations in scope at the element that its ancestors make and it does not override.</summary>
    private static List<KeyValuePair<string, string>> InheritedDeclarations(XmlElementNode element)
    {
        var result = new List<KeyValuePair<string, string>>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (element.ExistingAttributes is XmlAttributeCollection own)
        {
            foreach (KeyValuePair<string, string> attribute in own)
            {
                seen.Add(attribute.Key);
            }
        }

        for (XmlElementNode? ancestor = element.Parent as XmlElementNode; ancestor is not null; ancestor = ancestor.Parent as XmlElementNode)
        {
            if (ancestor.ExistingAttributes is not XmlAttributeCollection attributes)
            {
                continue;
            }

            foreach (KeyValuePair<string, string> attribute in attributes)
            {
                SplitName(attribute.Key, out string prefix, out string localName);
                if (IsDeclaration(prefix, localName) && seen.Add(attribute.Key))
                {
                    string declared = prefix.Length == 0 ? string.Empty : localName;
                    if (declared.Length > 0 || attribute.Value.Length > 0)
                    {
                        result.Add(new KeyValuePair<string, string>(declared, attribute.Value));
                    }
                }
            }
        }

        return result;
    }

    /// <summary>Declares <paramref name="prefix"/> on the element when it is not bound to <paramref name="namespaceUri"/> there.</summary>
    private static void EnsureBinding(XmlElementNode element, string prefix, string namespaceUri)
    {
        if (prefix is "xml" or "xmlns" || element.LookupNamespace(prefix) == namespaceUri)
        {
            return;
        }

        element.Attributes[prefix.Length == 0 ? "xmlns" : "xmlns:" + prefix] = namespaceUri;
    }

    /// <summary>
    /// The qualified name for an attribute in <paramref name="namespaceUri"/>: with its own prefix when that is (or can be)
    /// bound to the namespace on this element, otherwise with one in scope for it or a new one, declared on the element.
    /// </summary>
    private static string AttributeName(XmlElementNode element, string? prefix, string localName, string namespaceUri)
    {
        if (namespaceUri.Length == 0)
        {
            return localName;
        }

        if (namespaceUri == XmlNamespace)
        {
            return "xml:" + localName;
        }

        if (!string.IsNullOrEmpty(prefix) && prefix != "xmlns" && prefix != "xml")
        {
            string? bound = element.LookupNamespace(prefix!);
            if (bound == namespaceUri)
            {
                return prefix + ":" + localName;
            }

            // Free to (re)declare here: not declared on this element, not the prefix of the element's own name, and not used
            // by another attribute of the element with the binding it inherits.
            if (prefix != element.Prefix && !element.Attributes.ContainsKey("xmlns:" + prefix) && !UsesPrefix(element, prefix!))
            {
                element.Attributes["xmlns:" + prefix] = namespaceUri;
                return prefix + ":" + localName;
            }
        }

        for (int i = 1; ; i++)
        {
            string generated = "p" + i.ToString(CultureInfo.InvariantCulture);
            string? bound = element.LookupNamespace(generated);
            if (bound == namespaceUri)
            {
                return generated + ":" + localName;
            }

            if (bound is null)
            {
                element.Attributes["xmlns:" + generated] = namespaceUri;
                return generated + ":" + localName;
            }
        }
    }

    private static bool UsesPrefix(XmlElementNode element, string prefix)
    {
        foreach (string name in element.Attributes.Keys)
        {
            if (name.Length > prefix.Length && name[prefix.Length] == ':' && name.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether <c>xml:space="preserve"</c> is in effect at the element (looking at its ancestors).</summary>
    private static bool IsSpacePreserved(XmlElementNode? element, bool inherited)
    {
        for (XmlElementNode? e = element; e is not null; e = e.Parent as XmlElementNode)
        {
            if (e.ExistingAttributes is XmlAttributeCollection attributes && attributes.TryGetValue("xml:space", out string? space))
            {
                return space == "preserve";
            }
        }

        return inherited;
    }

    private static bool IsWhitespace(string text)
    {
        foreach (char c in text)
        {
            if (c is not (' ' or '\t' or '\n' or '\r'))
            {
                return false;
            }
        }

        return true;
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static string? StandaloneText(bool? standalone) => standalone is bool value ? (value ? "yes" : "no") : null;

    private static bool? ParseStandalone(string? standalone) => standalone switch
    {
        "yes" => true,
        "no" => false,
        _ => null,
    };
}
