using System.Collections;
using System.Collections.Generic;

namespace XmlNext.Text.Xml;

/// <summary>Controls how namespaces are written by <see cref="Utf8XmlWriter"/>.</summary>
public enum XmlNamespaceHandling
{
    /// <summary>Namespaces are written normally.</summary>
    Default = 0,

    /// <summary>
    /// No namespaces are written: namespace declarations are dropped and element and attribute names are written
    /// without prefixes (<c>xml:</c> attributes are kept). Like <c>System.Xml</c>, the <c>xsi</c> namespace (and
    /// <c>xsd</c>, used by <c>xsi:type</c> values of built-in types) is still declared on elements that need
    /// <c>xsi:nil</c> or <c>xsi:type</c>, so no data is lost.
    /// </summary>
    Omit = 1,
}

/// <summary>
/// An ordered list of namespace prefix bindings. Used by <see cref="XmlWriterOptions.Namespaces"/>: the bindings are
/// declared on the root element in list order, and the writer uses these exact prefixes for elements, attributes and
/// <c>xsi:type</c> values in those namespaces (instead of a default namespace or generated <c>q1</c>, <c>q2</c> prefixes).
/// An empty prefix declares the default namespace.
/// </summary>
/// <example>
/// <code>
/// var namespaces = new XmlNamespaceList
/// {
///     { "soap", "http://schemas.xmlsoap.org/soap/envelope/" },
///     { "ord", "urn:orders" },
/// };
/// </code>
/// </example>
public class XmlNamespaceList : IEnumerable<KeyValuePair<string, string>>
{
    private readonly List<KeyValuePair<string, string>> _items = [];

    public XmlNamespaceList()
    {
    }

    public XmlNamespaceList(IEnumerable<KeyValuePair<string, string>> namespaces)
    {
        ArgumentNullException.ThrowIfNull(namespaces);

        foreach (KeyValuePair<string, string> pair in namespaces)
        {
            Add(pair.Key, pair.Value);
        }
    }

    /// <summary>Gets the number of bindings.</summary>
    public int Count => _items.Count;

    /// <summary>
    /// Adds a prefix binding at the end of the list, or replaces the namespace of an existing prefix in place
    /// (keeping its position). An empty or null prefix binds the default namespace.
    /// </summary>
    public void Add(string? prefix, string? namespaceUri)
    {
        prefix ??= string.Empty;
        namespaceUri ??= string.Empty;
        if (prefix.Length > 0 && (prefix.IndexOf(':') >= 0 || !XmlCharacters.IsValidQualifiedName(prefix)))
        {
            throw new ArgumentException($"'{prefix}' is not a valid namespace prefix.", nameof(prefix));
        }

        if (prefix == "xmlns")
        {
            throw new ArgumentException("The prefix 'xmlns' is reserved and cannot be declared.", nameof(prefix));
        }

        if (prefix == "xml" && namespaceUri != XmlConstants.XmlNamespace)
        {
            throw new ArgumentException("The prefix 'xml' can only be bound to the XML namespace.", nameof(prefix));
        }

        var item = new KeyValuePair<string, string>(prefix, namespaceUri);
        int index = IndexOf(prefix);
        if (index >= 0)
        {
            _items[index] = item;
        }
        else
        {
            _items.Add(item);
        }
    }

    /// <summary>Removes the binding for <paramref name="prefix"/>. Returns false when it was not present.</summary>
    public bool Remove(string? prefix)
    {
        int index = IndexOf(prefix ?? string.Empty);
        if (index < 0)
        {
            return false;
        }

        _items.RemoveAt(index);
        return true;
    }

    /// <summary>Removes all bindings.</summary>
    public void Clear() => _items.Clear();

    /// <summary>Returns the namespace bound to <paramref name="prefix"/>, or null.</summary>
    public string? LookupNamespace(string? prefix)
    {
        int index = IndexOf(prefix ?? string.Empty);
        return index < 0 ? null : _items[index].Value;
    }

    /// <summary>Returns the first prefix bound to <paramref name="namespaceUri"/> (empty = default namespace), or null.</summary>
    public string? LookupPrefix(string namespaceUri)
    {
        foreach (KeyValuePair<string, string> item in _items)
        {
            if (item.Value == namespaceUri)
            {
                return item.Key;
            }
        }

        return null;
    }

    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>
    /// The bindings that produce a declaration, in order. Skips <c>xml</c>, <c>("", "")</c> and
    /// <c>("prefix", "")</c> (the <c>XmlSerializerNamespaces</c> "suppress" convention; a prefix cannot be undeclared in XML 1.0).
    /// </summary>
    internal KeyValuePair<string, string>[] ToDeclarations()
    {
        var result = new List<KeyValuePair<string, string>>(_items.Count);
        foreach (KeyValuePair<string, string> item in _items)
        {
            if (item.Value.Length == 0 || item.Key == "xml")
            {
                continue;
            }

            result.Add(item);
        }

        return result.ToArray();
    }

    private int IndexOf(string prefix)
    {
        for (int i = 0; i < _items.Count; i++)
        {
            if (_items[i].Key == prefix)
            {
                return i;
            }
        }

        return -1;
    }
}
