using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml.Serialization.Converters;

/// <summary>
/// System.Xml's DOM types in <c>[XmlAnyElement]</c> (<c>System.Xml.XmlElement</c>, <c>System.Xml.XmlNode</c>) and
/// <c>[XmlAnyAttribute]</c> (<c>System.Xml.XmlAttribute</c>) members, as xsd.exe and dotnet-svcutil generate them. The
/// content goes through the library's own nodes; these are converted at the edge (only for such members).
/// </summary>
/// <remarks>
/// System.Private.Xml is only loaded when such a member is met: the checks look at the namespace name first, and the
/// methods that refer to System.Xml types are not inlined into the general code paths.
/// </remarks>
internal static class SystemXmlNodes
{
    private static bool InSystemXml(Type type) => type.Namespace is "System.Xml" or "System.Xml.Serialization";

    public static bool IsNodeType(Type type) => InSystemXml(type) && IsNodeTypeCore(type);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsNodeTypeCore(Type type) => type == typeof(System.Xml.XmlElement) || type == typeof(System.Xml.XmlNode);

    /// <summary>System.Xml's <c>XmlNode</c>: the item type of an <c>[XmlAnyElement][XmlText]</c> mixed content member.</summary>
    public static bool IsMixedNodeType(Type? type) => type is not null && InSystemXml(type) && IsMixedNodeTypeCore(type);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsMixedNodeTypeCore(Type type) => type == typeof(System.Xml.XmlNode);

    /// <summary>A System.Xml text or CDATA node, for mixed content captured into System.Xml nodes.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static object CreateText(string text, bool cdata)
    {
        var document = new System.Xml.XmlDocument { XmlResolver = null };
        return cdata ? document.CreateCDataSection(text) : (System.Xml.XmlNode)document.CreateTextNode(text);
    }

    /// <summary>
    /// The content of the element the reader is on as XmlSerializer reads an <c>object</c> member without a known
    /// <c>xsi:type</c>: a <c>System.Xml.XmlNode[]</c> of its attributes (namespace declarations excluded) and child nodes.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static object ReadAnyType(ref Utf8XmlReader reader)
    {
        System.Xml.XmlElement element = ParseElement(ref reader);
        var nodes = new List<System.Xml.XmlNode>();
        foreach (System.Xml.XmlAttribute attribute in element.Attributes)
        {
            if (attribute.Name != "xmlns" && attribute.Prefix != "xmlns")
            {
                nodes.Add(attribute);
            }
        }

        foreach (System.Xml.XmlNode child in element.ChildNodes)
        {
            nodes.Add(child);
        }

        return nodes.ToArray();
    }

    /// <summary>Writes a <c>System.Xml.XmlNode[]</c> held by an <c>object</c> member (attributes, then content); false for another value.</summary>
    public static bool TryWriteAnyType(Utf8XmlWriter writer, object value) => value.GetType().IsArray && InSystemXml(value.GetType()) && TryWriteAnyTypeCore(writer, value);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryWriteAnyTypeCore(Utf8XmlWriter writer, object value)
    {
        if (value is not System.Xml.XmlNode[] nodes)
        {
            return false;
        }

        var attributes = new List<System.Xml.XmlAttribute>();
        foreach (System.Xml.XmlNode node in nodes)
        {
            if (node is System.Xml.XmlAttribute attribute)
            {
                attributes.Add(attribute);
            }
        }

        WriteAttributes(writer, attributes);
        foreach (System.Xml.XmlNode node in nodes)
        {
            if (node is not System.Xml.XmlAttribute)
            {
                Write(writer, node);
            }
        }

        return true;
    }

    /// <summary>System.Xml's <c>XmlAttribute[]</c>, or a list type a <c>List&lt;XmlAttribute&gt;</c> can be assigned to.</summary>
    public static bool IsAttributeCollection(Type type) =>
        (type.IsArray ? InSystemXml(type.GetElementType()!) : type.IsGenericType && InSystemXml(type.GetGenericArguments()[0])) &&
        IsAttributeCollectionCore(type);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsAttributeCollectionCore(Type type) =>
        type == typeof(System.Xml.XmlAttribute[]) || type.IsAssignableFrom(typeof(List<System.Xml.XmlAttribute>));

    /// <summary>Builds the array or list of System.Xml nodes an [XmlAnyElement] member takes.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static object BuildCollection(bool array, Type elementType, List<object> captured)
    {
        if (elementType == typeof(System.Xml.XmlElement))
        {
            var elements = new List<System.Xml.XmlElement>(captured.Count);
            foreach (object item in captured)
            {
                elements.Add((System.Xml.XmlElement)item);
            }

            return array ? elements.ToArray() : elements;
        }

        var nodes = new List<System.Xml.XmlNode>(captured.Count);
        foreach (object item in captured)
        {
            nodes.Add((System.Xml.XmlNode)item);
        }

        return array ? nodes.ToArray() : nodes;
    }

    /// <summary>Writes the value when it is a System.Xml node; false otherwise.</summary>
    public static bool TryWrite(Utf8XmlWriter writer, object value) => InSystemXml(value.GetType()) && TryWriteCore(writer, value);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool TryWriteCore(Utf8XmlWriter writer, object value)
    {
        if (value is System.Xml.XmlNode node)
        {
            Write(writer, node);
            return true;
        }

        return false;
    }

    public static bool IsNamespacesType(Type type) => InSystemXml(type) && IsNamespacesTypeCore(type);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsNamespacesTypeCore(Type type) => type == typeof(System.Xml.Serialization.XmlSerializerNamespaces);

    /// <summary>The declarations read, as the member's type takes them (the library's or System.Xml's).</summary>
    public static object ToMemberValue(Type memberType, XmlSerializerNamespaces namespaces) =>
        IsNamespacesType(memberType) ? ToSystemXml(namespaces) : namespaces;

    /// <summary>
    /// The element the reader is on (complete; left on its end tag) as a System.Xml element, as XmlSerializer's
    /// <c>ReadNode</c> gives it: namespace declarations inherited from its ancestors are not copied onto it (the nodes keep
    /// their namespaces; a writer declares them where needed).
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static System.Xml.XmlElement ParseElement(ref Utf8XmlReader reader)
    {
        List<KeyValuePairOfStrings> inherited = XmlDocument.FilterInherited(reader.GetInheritedNamespaces(), reader.TokenFrame!.Namespaces);
        System.Xml.XmlElement element = ToElement(XmlNode.Parse(ref reader));
        foreach (KeyValuePairOfStrings ns in inherited)
        {
            element.Attributes.RemoveNamedItem(ns.Key.Length == 0 ? "xmlns" : "xmlns:" + ns.Key);
        }

        return element;
    }

    /// <summary>A System.Xml element (in a new document of its own) with the content of <paramref name="node"/>.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static System.Xml.XmlElement ToElement(XmlElementNode node)
    {
        var document = new System.Xml.XmlDocument { XmlResolver = null };
        var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null };
        using (var reader = System.Xml.XmlReader.Create(new StringReader(node.ToXmlString()), settings))
        {
            document.Load(reader);
        }

        return document.DocumentElement!;
    }

    /// <summary>Writes a System.Xml node (an element with the namespace declarations it needs; text as text).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Write(Utf8XmlWriter writer, System.Xml.XmlNode node)
    {
        switch (node.NodeType)
        {
            case System.Xml.XmlNodeType.Element:
                XmlNode.Parse(node.OuterXml).WriteTo(writer);
                break;
            case System.Xml.XmlNodeType.Text:
            case System.Xml.XmlNodeType.CDATA:
            case System.Xml.XmlNodeType.SignificantWhitespace:
                writer.WriteStringValue(node.Value ?? string.Empty);
                break;
        }
    }

    /// <summary>The declarations read, as System.Xml's <c>XmlSerializerNamespaces</c>.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static System.Xml.Serialization.XmlSerializerNamespaces ToSystemXml(XmlSerializerNamespaces namespaces)
    {
        var result = new System.Xml.Serialization.XmlSerializerNamespaces();
        foreach (XmlQualifiedName name in namespaces.ToArray())
        {
            result.Add(name.Name, name.Namespace);
        }

        return result;
    }

    /// <summary>System.Xml's <c>XmlSerializerNamespaces</c> as the library's, or null for another value.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static XmlSerializerNamespaces? FromSystemXml(object value)
    {
        if (value is not System.Xml.Serialization.XmlSerializerNamespaces namespaces)
        {
            return null;
        }

        var result = new XmlSerializerNamespaces();
        foreach (System.Xml.XmlQualifiedName name in namespaces.ToArray())
        {
            result.Add(name.Name, name.Namespace);
        }

        return result;
    }

    /// <summary>The captured attributes as System.Xml attributes (an array or a list, whichever the member takes).</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static object ToAttributes(Type memberType, List<KeyValuePair<string, string>> attributes, List<string> namespaces)
    {
        var document = new System.Xml.XmlDocument { XmlResolver = null };
        var result = new List<System.Xml.XmlAttribute>(attributes.Count);
        for (int i = 0; i < attributes.Count; i++)
        {
            System.Xml.XmlAttribute attribute = document.CreateAttribute(attributes[i].Key, namespaces[i]);
            attribute.Value = attributes[i].Value;
            result.Add(attribute);
        }

        return memberType.IsArray ? result.ToArray() : result;
    }

    /// <summary>Writes System.Xml attributes on the current start tag, declaring their namespaces when needed.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void WriteAttributes(Utf8XmlWriter writer, object? value)
    {
        if (value is not IEnumerable attributes)
        {
            return;
        }

        foreach (object? item in attributes)
        {
            if (item is not System.Xml.XmlAttribute attribute || attribute.Name == "xmlns" || attribute.Prefix == "xmlns")
            {
                continue;
            }

            if (string.IsNullOrEmpty(attribute.NamespaceURI))
            {
                writer.WriteAttributeString(attribute.LocalName, attribute.Value);
                continue;
            }

            string? prefix = writer.GetOrDeclarePrefix(attribute.NamespaceURI, string.IsNullOrEmpty(attribute.Prefix) ? null : attribute.Prefix);
            writer.WriteAttributeString(string.IsNullOrEmpty(prefix) ? attribute.LocalName : prefix + ":" + attribute.LocalName, attribute.Value);
        }
    }
}

/// <summary>A System.Xml element member: read from the member's element, written as its content (as <see cref="XmlElementNodeConverter"/>).</summary>
internal sealed class SystemXmlElementConverter : XmlConverter<System.Xml.XmlElement>
{
    public override System.Xml.XmlElement? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        SystemXmlNodes.ParseElement(ref reader);

    public override void Write(Utf8XmlWriter writer, System.Xml.XmlElement value, XmlSerializerOptions options) =>
        XmlNode.Parse(value.OuterXml).WriteContentTo(writer);
}

/// <summary>A System.Xml node member: read as the member's element; an element is written as its content, other nodes as text.</summary>
internal sealed class SystemXmlNodeConverter : XmlConverter<System.Xml.XmlNode>
{
    public override System.Xml.XmlNode? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options) =>
        SystemXmlNodes.ParseElement(ref reader);

    public override void Write(Utf8XmlWriter writer, System.Xml.XmlNode value, XmlSerializerOptions options)
    {
        if (value is System.Xml.XmlElement element)
        {
            XmlNode.Parse(element.OuterXml).WriteContentTo(writer);
        }
        else
        {
            SystemXmlNodes.Write(writer, value);
        }
    }
}
