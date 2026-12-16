using System.Collections.Generic;
using System.Globalization;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml.Soap.Security;

/// <summary>Timestamps as WS-Security writes them: UTC <c>xs:dateTime</c> with milliseconds (<c>2026-10-06T12:00:00.000Z</c>).</summary>
internal static class WsTime
{
    public static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Local => value.ToUniversalTime(),
        DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        _ => value,
    };

    public static string Format(DateTime value) =>
        ToUtc(value).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    public static DateTime Parse(string text, string element)
    {
        try
        {
            return DateTime.Parse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
        }
        catch (FormatException ex)
        {
            throw new WsSecurityException(WsSecurityFaultCodes.InvalidSecurity, $"The {element} value '{text}' is not a valid date and time.", ex);
        }
    }
}

/// <summary>DOM helpers for parsing the Security header.</summary>
internal static class WsXml
{
    /// <summary>The value of the attribute named <paramref name="localName"/> in <paramref name="namespaceUri"/> ("" = unqualified), or null.</summary>
    public static string? GetAttribute(XmlElementNode element, string localName, string namespaceUri)
    {
        foreach (KeyValuePair<string, string> attribute in element.Attributes)
        {
            string name = attribute.Key;
            if (name == "xmlns" || name.StartsWith("xmlns:", StringComparison.Ordinal))
            {
                continue;
            }

            int colon = name.IndexOf(':');
            string local = colon < 0 ? name : name.Substring(colon + 1);
            if (local != localName)
            {
                continue;
            }

            string ns = colon < 0 ? string.Empty : element.LookupNamespace(name.Substring(0, colon)) ?? string.Empty;
            if (ns == namespaceUri)
            {
                return attribute.Value;
            }
        }

        return null;
    }

    /// <summary>Whether the element or a descendant uses <paramref name="prefix"/> in an element or attribute name.</summary>
    public static bool UsesPrefix(XmlElementNode element, string prefix)
    {
        if (element.Prefix == prefix)
        {
            return true;
        }

        foreach (KeyValuePair<string, string> attribute in element.Attributes)
        {
            if (attribute.Key.Length > prefix.Length && attribute.Key[prefix.Length] == ':' && attribute.Key.StartsWith(prefix, StringComparison.Ordinal))
            {
                return true;
            }
        }

        foreach (XmlElementNode child in element.Elements())
        {
            if (UsesPrefix(child, prefix))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Removes the envelope namespace declarations of <paramref name="element"/> whose prefix it does not use. Returns the element.</summary>
    public static XmlElementNode RemoveUnusedEnvelopeDeclarations(XmlElementNode element)
    {
        List<string>? unused = null;
        foreach (KeyValuePair<string, string> attribute in element.Attributes)
        {
            if (attribute.Value is SoapNamespaces.Soap11Envelope or SoapNamespaces.Soap12Envelope &&
                attribute.Key.StartsWith("xmlns:", StringComparison.Ordinal) && !UsesPrefix(element, attribute.Key.Substring("xmlns:".Length)))
            {
                (unused ??= new List<string>()).Add(attribute.Key);
            }
        }

        if (unused is not null)
        {
            foreach (string name in unused)
            {
                element.Attributes.Remove(name);
            }
        }

        return element;
    }

    /// <summary>Whether the element has the given local name and namespace.</summary>
    public static bool Is(XmlElementNode element, string localName, string namespaceUri) =>
        element.LocalName == localName && element.GetNamespaceUri() == namespaceUri;

    /// <summary>Compares two strings in time independent of where they differ.</summary>
    public static bool FixedTimeEquals(string a, string b)
    {
        if (a.Length != b.Length)
        {
            return false;
        }

        int difference = 0;
        for (int i = 0; i < a.Length; i++)
        {
            difference |= a[i] ^ b[i];
        }

        return difference == 0;
    }
}
