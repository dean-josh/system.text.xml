using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml.Soap.Addressing;

/// <summary>DOM helpers for the WS-Addressing headers.</summary>
internal static class WsXmlHelpers
{
    /// <summary>The namespace of a qualified attribute name on <paramref name="element"/> ("" when unqualified), or null for a declaration.</summary>
    private static string? AttributeNamespace(XmlElementNode element, string name, out string localName)
    {
        if (name == "xmlns" || name.StartsWith("xmlns:", StringComparison.Ordinal))
        {
            localName = name;
            return null;
        }

        int colon = name.IndexOf(':');
        localName = colon < 0 ? name : name.Substring(colon + 1);
        return colon < 0 ? string.Empty : element.LookupNamespace(name.Substring(0, colon)) ?? string.Empty;
    }

    /// <summary>The qualified name of the attribute <paramref name="localName"/> in <paramref name="namespaceUri"/> ("" = unqualified), or null.</summary>
    public static string? FindAttribute(XmlElementNode element, string localName, string namespaceUri)
    {
        foreach (KeyValuePair<string, string> attribute in element.Attributes)
        {
            if (AttributeNamespace(element, attribute.Key, out string local) == namespaceUri && local == localName)
            {
                return attribute.Key;
            }
        }

        return null;
    }

    /// <summary>The value of the attribute <paramref name="localName"/> in <paramref name="namespaceUri"/> ("" = unqualified), or null.</summary>
    public static string? GetAttribute(XmlElementNode element, string localName, string namespaceUri) =>
        FindAttribute(element, localName, namespaceUri) is { } name ? element.Attributes[name] : null;

    /// <summary>Whether the element has the given local name and namespace.</summary>
    public static bool Is(XmlElementNode element, string localName, string namespaceUri) =>
        element.LocalName == localName && element.GetNamespaceUri() == namespaceUri;

    /// <summary>Whether an <c>xs:boolean</c> attribute value is true.</summary>
    public static bool IsTrue(string? value) => value?.Trim() is "1" or "true";

    /// <summary>
    /// Removes the SOAP attributes (<c>mustUnderstand</c>, <c>actor</c>, <c>role</c>, <c>relay</c>, in either envelope
    /// namespace) and the envelope namespace declarations that are no longer used. Returns <paramref name="element"/>.
    /// </summary>
    public static XmlElementNode RemoveSoapAttributes(XmlElementNode element)
    {
        List<string>? remove = null;
        foreach (KeyValuePair<string, string> attribute in element.Attributes)
        {
            if (AttributeNamespace(element, attribute.Key, out _) is SoapNamespaces.Soap11Envelope or SoapNamespaces.Soap12Envelope)
            {
                (remove ??= new List<string>()).Add(attribute.Key);
            }
        }

        if (remove is not null)
        {
            foreach (string name in remove)
            {
                element.Attributes.Remove(name);
            }
        }

        RemoveUnusedDeclarations(element, static uri => uri is SoapNamespaces.Soap11Envelope or SoapNamespaces.Soap12Envelope);
        return element;
    }

    /// <summary>Removes the <c>xmlns:p</c> declarations of <paramref name="element"/> whose URI matches and whose prefix is not used.</summary>
    public static void RemoveUnusedDeclarations(XmlElementNode element, Func<string, bool> uri)
    {
        List<string>? remove = null;
        foreach (KeyValuePair<string, string> attribute in element.Attributes)
        {
            if (attribute.Key.StartsWith("xmlns:", StringComparison.Ordinal) && uri(attribute.Value) &&
                !SoapContent.UsesPrefix(element, attribute.Key.Substring("xmlns:".Length)))
            {
                (remove ??= new List<string>()).Add(attribute.Key);
            }
        }

        if (remove is not null)
        {
            foreach (string name in remove)
            {
                element.Attributes.Remove(name);
            }
        }
    }

    /// <summary>
    /// A copy of <paramref name="child"/> that declares the namespaces in scope from its ancestors, so it can be written on
    /// its own (envelope and WS-Addressing declarations are left out unless the copy uses their prefix).
    /// </summary>
    public static XmlElementNode Detach(XmlElementNode child)
    {
        var copy = (XmlElementNode)child.DeepClone();
        for (XmlElementNode? ancestor = child.Parent as XmlElementNode; ancestor is not null; ancestor = ancestor.Parent as XmlElementNode)
        {
            foreach (KeyValuePair<string, string> attribute in ancestor.Attributes)
            {
                if ((attribute.Key == "xmlns" || attribute.Key.StartsWith("xmlns:", StringComparison.Ordinal)) && !copy.Attributes.ContainsKey(attribute.Key))
                {
                    copy.Attributes.Add(attribute.Key, attribute.Value); // the innermost declaration wins
                }
            }
        }

        // Envelope and WS-Addressing declarations are only kept when the copy uses their prefix.
        RemoveUnusedDeclarations(copy, static uri => uri is SoapNamespaces.Soap11Envelope or SoapNamespaces.Soap12Envelope
            or WsAddressingNamespaces.WsAddressing10 or WsAddressingNamespaces.WsAddressingAugust2004);
        return copy;
    }

    /// <summary>Parses a URI, or throws the <c>InvalidAddress</c> fault.</summary>
    public static Uri ParseUri(string text, string header, WsAddressingVersion version)
    {
        try
        {
            return new Uri(text.Trim(), UriKind.RelativeOrAbsolute);
        }
        catch (UriFormatException ex)
        {
            throw new WsAddressingException(
                WsAddressingFaultCodes.InvalidAddressingHeader(version), $"The {header} address '{text}' is not a valid URI.",
                version == WsAddressingVersion.WsAddressing10 ? WsAddressingFaultCodes.InvalidAddress : null, header, ex);
        }
    }

    /// <summary>The text of a URI as it was given (not normalized).</summary>
    public static string ToText(Uri uri) => uri.OriginalString;
}
