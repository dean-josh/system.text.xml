using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml.Xsl.Runtime;

/// <summary>A transformation's result: the tree, and its text nodes written with <c>disable-output-escaping</c>.</summary>
internal sealed class ResultTree(XmlDocumentNode document, HashSet<XmlTextNode> disabledEscaping)
{
    public XmlDocumentNode Document => document;

    /// <summary>The tree as a document: one element at the top, and no text there (else an <see cref="XsltException"/>).</summary>
    public XmlDocumentNode ToDocument()
    {
        // Whitespace around the element is dropped (a document cannot hold it).
        for (int i = document.ChildNodes.Count - 1; i >= 0; i--)
        {
            if (document.ChildNodes[i] is XmlTextNode text && text.GetText().Trim(' ', '\t', '\r', '\n').Length == 0)
            {
                document.ChildNodes.RemoveAt(i);
            }
        }

        int elements = 0;
        foreach (XmlNode node in document.ChildNodes)
        {
            if (node is XmlTextNode or XmlCDataNode || (node is XmlElementNode && ++elements > 1))
            {
                throw new XsltException("The result is not a document: it has text, or more than one element, at the top. Transform to a string, a stream or a writer instead.");
            }
        }

        return document;
    }

    public HashSet<XmlTextNode> DisabledEscaping => disabledEscaping;
}

/// <summary>Where instructions write the nodes they make (XSLT 1.0 section 7).</summary>
internal abstract class ResultBuilder
{
    public abstract void StartElement(string prefix, string localName, string namespaceUri);

    /// <summary>A namespace node of the element just started (before its attributes and content).</summary>
    public abstract void Namespace(string prefix, string namespaceUri);

    public abstract void Attribute(string prefix, string localName, string namespaceUri, string value);

    public abstract void Text(string text, bool disableEscaping = false);

    public abstract void Comment(string text);

    public abstract void ProcessingInstruction(string name, string text);

    public abstract void EndElement();
}

/// <summary>Collects only text: the content of attributes, comments and processing instructions (other nodes are ignored, as the recommendation allows).</summary>
internal sealed class TextBuilder : ResultBuilder
{
    private readonly StringBuilder _text = new();
    private int _depth;

    public override void StartElement(string prefix, string localName, string namespaceUri) => _depth++;

    public override void Namespace(string prefix, string namespaceUri)
    {
    }

    public override void Attribute(string prefix, string localName, string namespaceUri, string value)
    {
    }

    public override void Text(string text, bool disableEscaping = false)
    {
        if (_depth == 0)
        {
            _text.Append(text);
        }
    }

    public override void Comment(string text)
    {
    }

    public override void ProcessingInstruction(string name, string text)
    {
    }

    public override void EndElement() => _depth--;

    public override string ToString() => _text.ToString();
}

/// <summary>
/// Builds a result tree (a mutable document): adjacent text is merged, and namespace declarations are added where the
/// names need them (namespace fixup), without repeating ones already in scope.
/// </summary>
internal sealed class TreeBuilder : ResultBuilder
{
    private readonly XmlDocumentNode _document = new();
    private readonly HashSet<XmlTextNode> _disabledEscaping;
    private readonly StringBuilder _text = new();
    private bool _textDisablesEscaping;
    private XmlNode _current;
    private bool _attributesAllowed;
    private int _generatedPrefixes;

    public TreeBuilder(HashSet<XmlTextNode> disabledEscaping)
    {
        _disabledEscaping = disabledEscaping;
        _current = _document;
    }

    public ResultTree Finish()
    {
        FlushText();
        return new ResultTree(_document, _disabledEscaping);
    }

    public XmlDocumentNode Document
    {
        get
        {
            FlushText();
            return _document;
        }
    }

    private void Add(XmlNode node)
    {
        if (_current is XmlElementNode element)
        {
            element.Add(node);
        }
        else
        {
            // A result tree fragment may have text and several elements at the top: no document checks.
            _document.ChildNodes.AddParsed(node);
        }

        _attributesAllowed = false;
    }

    private void FlushText()
    {
        if (_text.Length == 0)
        {
            return;
        }

        var node = new XmlTextNode(_text.ToString());
        _text.Clear();
        Add(node);
        if (_textDisablesEscaping)
        {
            _disabledEscaping.Add(node);
        }
    }

    public override void StartElement(string prefix, string localName, string namespaceUri)
    {
        FlushText();
        if (namespaceUri.Length == 0)
        {
            prefix = string.Empty; // a prefix needs a namespace
        }

        var element = new XmlElementNode(prefix.Length == 0 ? localName : prefix + ":" + localName);
        Add(element);
        _current = element;
        _attributesAllowed = true;
        if (prefix != "xml" && Bound(element, prefix) != namespaceUri)
        {
            element.SetAttribute(prefix.Length == 0 ? "xmlns" : "xmlns:" + prefix, namespaceUri);
        }
    }

    /// <summary>The namespace a prefix is bound to in scope ("" for an undeclared default namespace, null for an undeclared prefix).</summary>
    private static string? Bound(XmlElementNode element, string prefix) =>
        element.LookupNamespace(prefix) ?? (prefix.Length == 0 ? string.Empty : null);

    public override void Namespace(string prefix, string namespaceUri)
    {
        if (!_attributesAllowed || _current is not XmlElementNode element || prefix == "xml" || prefix == "xmlns")
        {
            return;
        }

        string key = prefix.Length == 0 ? "xmlns" : "xmlns:" + prefix;
        if (element.Attributes.ContainsKey(key) ||
            (prefix.Length != 0 && namespaceUri.Length == 0) ||                                   // a prefix cannot be undeclared
            (prefix.Length == 0 && element.Prefix.Length == 0 && element.GetNamespaceUri() != namespaceUri) || // would move the element
            Bound(element, prefix) == namespaceUri)
        {
            return;
        }

        element.SetAttribute(key, namespaceUri);
    }

    public override void Attribute(string prefix, string localName, string namespaceUri, string value)
    {
        if (_current is not XmlElementNode element)
        {
            return; // an attribute of the root: ignored, as the recommendation allows
        }

        if (!_attributesAllowed)
        {
            throw new XsltException($"The attribute '{localName}' cannot be added to the element '{element.Name}' after its children or text.") { ErrorCode = "XTDE0410" };
        }

        if (namespaceUri.Length == 0)
        {
            element.SetAttribute(localName, value);
            return;
        }

        if (prefix == "xml" || namespaceUri == XmlConstants.XmlNamespace)
        {
            element.SetAttribute("xml:" + localName, value);
            return;
        }

        // The prefix asked for, if it is free or already means this namespace; else one that means it; else a new one.
        if (prefix.Length == 0 || prefix == "xmlns" || (Bound(element, prefix) is { } bound && bound != namespaceUri))
        {
            prefix = FindPrefix(element, namespaceUri) ?? NewPrefix(element);
        }

        RemoveSameName(element, localName, namespaceUri, prefix + ":" + localName);
        if (Bound(element, prefix) != namespaceUri)
        {
            element.SetAttribute("xmlns:" + prefix, namespaceUri);
        }

        element.SetAttribute(prefix + ":" + localName, value);
    }

    private static string? FindPrefix(XmlElementNode element, string namespaceUri)
    {
        for (XmlNode? node = element; node is XmlElementNode current; node = current.Parent)
        {
            foreach (KeyValuePair<string, string> attribute in current.Attributes)
            {
                if (attribute.Value == namespaceUri && attribute.Key.StartsWith("xmlns:", StringComparison.Ordinal))
                {
                    string prefix = attribute.Key.Substring(6);
                    if (element.LookupNamespace(prefix) == namespaceUri)
                    {
                        return prefix;
                    }
                }
            }
        }

        return null;
    }

    private string NewPrefix(XmlElementNode element)
    {
        while (true)
        {
            string prefix = "ns" + _generatedPrefixes++.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (element.LookupNamespace(prefix) is null)
            {
                return prefix;
            }
        }
    }

    /// <summary>A later attribute with the same expanded name replaces an earlier one, whatever its prefix.</summary>
    private static void RemoveSameName(XmlElementNode element, string localName, string namespaceUri, string qualifiedName)
    {
        string? existing = null;
        foreach (KeyValuePair<string, string> attribute in element.Attributes)
        {
            int colon = attribute.Key.IndexOf(':');
            if (colon > 0 && attribute.Key != qualifiedName && attribute.Key.Substring(colon + 1) == localName &&
                !attribute.Key.StartsWith("xmlns:", StringComparison.Ordinal) &&
                element.LookupNamespace(attribute.Key.Substring(0, colon)) == namespaceUri)
            {
                existing = attribute.Key;
            }
        }

        if (existing is not null)
        {
            element.Attributes.Remove(existing);
        }
    }

    public override void Text(string text, bool disableEscaping = false)
    {
        if (text.Length == 0)
        {
            return;
        }

        if (_text.Length > 0 && disableEscaping != _textDisablesEscaping)
        {
            FlushText();
        }

        _text.Append(text);
        _textDisablesEscaping = disableEscaping;
        _attributesAllowed = false;
    }

    public override void Comment(string text)
    {
        FlushText();
        Add(new XmlCommentNode(text));
    }

    public override void ProcessingInstruction(string name, string text)
    {
        FlushText();
        Add(new XmlProcessingInstructionNode(name, text));
    }

    public override void EndElement()
    {
        FlushText();
        _current = _current.Parent ?? _document;
        _attributesAllowed = false;
    }
}
