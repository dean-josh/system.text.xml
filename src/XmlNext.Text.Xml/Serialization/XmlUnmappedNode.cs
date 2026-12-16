using System.Runtime.CompilerServices;

namespace XmlNext.Text.Xml.Serialization;

/// <summary>The kind of content <see cref="XmlSerializerOptions.OnUnmappedNode"/> reports.</summary>
public enum XmlUnmappedNodeType
{
    /// <summary>An element with no member (or a repeated element of a single-valued member), skipped with its content.</summary>
    Element,

    /// <summary>An attribute with no member.</summary>
    Attribute,

    /// <summary>Text (or CDATA), other than whitespace, in an element whose type has no text member.</summary>
    Text,
}

/// <summary>
/// Content the serializer skipped because nothing maps it (the counterpart of the <c>UnknownElement</c>,
/// <c>UnknownAttribute</c> and <c>UnknownNode</c> events of System.Xml's XmlSerializer), given to
/// <see cref="XmlSerializerOptions.OnUnmappedNode"/>.
/// </summary>
public readonly struct XmlUnmappedNode
{
    internal XmlUnmappedNode(XmlUnmappedNodeType nodeType, string name, string localName, string namespaceUri, string? value, Type declaringType, long lineNumber, long charPositionInLine)
    {
        NodeType = nodeType;
        Name = name;
        LocalName = localName;
        NamespaceUri = namespaceUri;
        Value = value;
        DeclaringType = declaringType;
        LineNumber = lineNumber;
        CharPositionInLine = charPositionInLine;
    }

    /// <summary>Gets what was skipped.</summary>
    public XmlUnmappedNodeType NodeType { get; }

    /// <summary>Gets the qualified name as written (empty for text).</summary>
    public string Name { get; }

    /// <summary>Gets the local name (empty for text).</summary>
    public string LocalName { get; }

    /// <summary>Gets the namespace URI (empty for no namespace and for text).</summary>
    public string NamespaceUri { get; }

    /// <summary>Gets the attribute's value or the text; null for an element (capture elements with <see cref="XmlAnyElementAttribute"/>).</summary>
    public string? Value { get; }

    /// <summary>Gets the type being read: the object, or the collection whose items are being read.</summary>
    public Type DeclaringType { get; }

    /// <summary>Gets the zero-based line of the node (see <see cref="Utf8XmlReader.LineNumber"/>).</summary>
    public long LineNumber { get; }

    /// <summary>Gets the zero-based position of the node in its line, in UTF-16 characters.</summary>
    public long CharPositionInLine { get; }

    /// <inheritdoc/>
    public override string ToString() => NodeType == XmlUnmappedNodeType.Text
        ? $"Text in {DeclaringType} at {LineNumber}:{CharPositionInLine}"
        : $"{NodeType} '{Name}' in {DeclaringType} at {LineNumber}:{CharPositionInLine}";
}

/// <summary>Reports skipped content to <see cref="XmlSerializerOptions.OnUnmappedNode"/> (only called when one is set).</summary>
internal static class UnmappedNodes
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static XmlUnmappedNode Capture(ref Utf8XmlReader reader, XmlUnmappedNodeType nodeType, Type declaringType)
    {
        long line = reader.LineNumber, position = reader.CharPositionInLine;
        return nodeType == XmlUnmappedNodeType.Text
            ? new XmlUnmappedNode(nodeType, string.Empty, string.Empty, string.Empty, reader.GetString(), declaringType, line, position)
            : new XmlUnmappedNode(nodeType, reader.GetName(), reader.GetLocalName(), reader.GetNamespaceUri(),
                nodeType == XmlUnmappedNodeType.Attribute ? reader.GetString() : null, declaringType, line, position);
    }

    /// <summary>Reports an attribute or text token the reader is on.</summary>
    public static void Report(ref Utf8XmlReader reader, XmlSerializerOptions options, XmlUnmappedNodeType nodeType, Type declaringType)
    {
        if (options.OnUnmappedNode is { } handler)
        {
            handler(Capture(ref reader, nodeType, declaringType));
        }
    }

    /// <summary>Skips the element the reader is on and reports it.</summary>
    public static void SkipElement(ref Utf8XmlReader reader, XmlSerializerOptions options, Type declaringType)
    {
        if (options.OnUnmappedNode is not { } handler)
        {
            reader.Skip();
            return;
        }

        XmlUnmappedNode node = Capture(ref reader, XmlUnmappedNodeType.Element, declaringType);
        reader.Skip();
        handler(node);
    }
}
