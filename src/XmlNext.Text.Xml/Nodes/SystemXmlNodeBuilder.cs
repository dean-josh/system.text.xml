using System.Collections.Generic;
using System.IO;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml;

/// <summary>
/// The writer behind <c>CreateWriter()</c>: System.Xml's <c>XmlWriter</c> calls become nodes of the mutable DOM
/// (counterpart of LINQ to XML's <c>XContainer.CreateWriter</c>). Wrapped by System.Xml's own well-formed writer
/// (<c>XmlWriter.Create(builder, settings)</c>, because <see cref="Settings"/> reports conformance level Auto), which
/// checks the calls and supplies the namespace declarations; the builder tells it the declarations in scope at the target.
/// </summary>
/// <remarks>
/// <para>Consecutive text calls make one text node. Base64 is written as text (LINQ to XML's builder refuses it, so
/// System.Xml's <c>XmlSerializer</c> cannot write <c>byte[]</c> into an <c>XDocument</c>; it can into this one).
/// <c>WriteRaw</c> is taken as text, as LINQ to XML does. Entity references other than the five predefined ones are not
/// supported.</para>
/// </remarks>
internal sealed class SystemXmlNodeBuilder : System.Xml.XmlWriter, System.Xml.IXmlNamespaceResolver
{
    private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";

    private readonly XmlNode _target;
    private XmlNode _current; // the element or document receiving nodes
    private string? _attributeName;
    private StringBuilder? _attributeValue;
    private StringBuilder? _text;
    private MemoryStream? _base64;
    private System.Xml.WriteState _state = System.Xml.WriteState.Start;
    private bool _declarationCreated; // a declaration made by WriteStartDocument, which the "xml" PI may still replace

    public SystemXmlNodeBuilder(XmlNode target)
    {
        _target = target;
        _current = target;
    }

    /// <summary>
    /// Conformance level Auto, as LINQ to XML's builder reports: <c>XmlWriter.Create(builder, settings)</c> then wraps the
    /// builder in System.Xml's well-formed writer (which checks the calls, chooses prefixes and declares namespaces), and
    /// adds no new-line replacement.
    /// </summary>
    public override System.Xml.XmlWriterSettings Settings => new() { ConformanceLevel = System.Xml.ConformanceLevel.Auto };

    /// <summary>A writer appending to <paramref name="target"/> (an element or a document).</summary>
    public static System.Xml.XmlWriter Create(XmlNode target) =>
        System.Xml.XmlWriter.Create(new SystemXmlNodeBuilder(target), new System.Xml.XmlWriterSettings
        {
            ConformanceLevel = target is XmlDocumentNode ? System.Xml.ConformanceLevel.Document : System.Xml.ConformanceLevel.Fragment,
        });

    public override System.Xml.WriteState WriteState => _state;

    public override void WriteStartDocument() => WriteStartDocument(null);

    public override void WriteStartDocument(bool standalone) => WriteStartDocument((bool?)standalone);

    private void WriteStartDocument(bool? standalone)
    {
        // The well-formed writer calls this (without the standalone flag) before the first node of a document, also when
        // the caller did not; the declaration it then passes on as an "xml" processing instruction replaces this one.
        if (_current is XmlDocumentNode document && document.Declaration is null)
        {
            document.Declaration = new XmlDeclarationNode(standalone: standalone);
            _declarationCreated = true;
        }

        _state = System.Xml.WriteState.Prolog;
    }

    public override void WriteEndDocument()
    {
        FlushText();
        _state = System.Xml.WriteState.Start;
    }

    public override void WriteDocType(string name, string? pubid, string? sysid, string? subset)
    {
        FlushText();
        if (_current is XmlDocumentNode document)
        {
            document.ChildNodes.Add(new XmlDocumentTypeNode(name, pubid, sysid, subset));
        }
    }

    public override void WriteStartElement(string? prefix, string localName, string? ns)
    {
        FlushText();
        var element = new XmlElementNode(string.IsNullOrEmpty(prefix) ? localName : prefix + ":" + localName);
        Add(element);
        _current = element;
        _state = System.Xml.WriteState.Element;
    }

    public override void WriteEndElement()
    {
        FlushText();
        if (!ReferenceEquals(_current, _target))
        {
            _current = _current.Parent!;
        }

        _state = System.Xml.WriteState.Content;
    }

    public override void WriteFullEndElement() => WriteEndElement();

    public override void WriteStartAttribute(string? prefix, string localName, string? ns)
    {
        if (ns == XmlnsNamespace)
        {
            _attributeName = prefix == "xmlns" ? "xmlns:" + localName : "xmlns";
        }
        else
        {
            _attributeName = string.IsNullOrEmpty(prefix) ? localName : prefix + ":" + localName;
        }

        _attributeValue = new StringBuilder();
        _state = System.Xml.WriteState.Attribute;
    }

    public override void WriteEndAttribute()
    {
        FlushBase64();
        if (_current is XmlElementNode element && _attributeName is not null)
        {
            element.Attributes[_attributeName] = _attributeValue?.ToString() ?? string.Empty;
        }

        _attributeName = null;
        _attributeValue = null;
        _state = System.Xml.WriteState.Element;
    }

    public override void WriteString(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        FlushBase64();
        if (_attributeValue is not null)
        {
            _attributeValue.Append(text);
        }
        else
        {
            (_text ??= new StringBuilder()).Append(text);
            _state = System.Xml.WriteState.Content;
        }
    }

    public override void WriteWhitespace(string? ws) => WriteString(ws);

    public override void WriteChars(char[] buffer, int index, int count) => WriteString(new string(buffer, index, count));

    public override void WriteRaw(char[] buffer, int index, int count) => WriteString(new string(buffer, index, count));

    public override void WriteRaw(string data) => WriteString(data);

    public override void WriteCharEntity(char ch) => WriteString(ch.ToString());

    public override void WriteSurrogateCharEntity(char lowChar, char highChar) => WriteString(new string(new[] { highChar, lowChar }));

    public override void WriteEntityRef(string name) => WriteString(name switch
    {
        "amp" => "&",
        "lt" => "<",
        "gt" => ">",
        "quot" => "\"",
        "apos" => "'",
        _ => throw new NotSupportedException($"The entity reference '&{name};' cannot be written into the library's DOM, which holds no entity references."),
    });

    public override void WriteBase64(byte[] buffer, int index, int count)
    {
        (_base64 ??= new MemoryStream()).Write(buffer, index, count);
        if (_attributeValue is null)
        {
            _state = System.Xml.WriteState.Content;
        }
    }

    public override void WriteCData(string? text)
    {
        FlushText();
        Add(new XmlCDataNode(text ?? string.Empty));
    }

    public override void WriteComment(string? text)
    {
        FlushText();
        Add(new XmlCommentNode(text ?? string.Empty));
    }

    public override void WriteProcessingInstruction(string name, string? text)
    {
        FlushText();
        if (name == "xml")
        {
            // The declaration, as the well-formed writer passes it on (XmlDocument.WriteTo writes it this way too).
            if (_current is XmlDocumentNode document && (document.Declaration is null || _declarationCreated))
            {
                _declarationCreated = false;
                document.Declaration = new XmlDeclarationNode(
                    PseudoAttribute(text, "version") ?? "1.0",
                    PseudoAttribute(text, "encoding"),
                    PseudoAttribute(text, "standalone") switch { "yes" => true, "no" => false, _ => null });
            }

            return;
        }

        Add(new XmlProcessingInstructionNode(name, text));
    }

    public override void Flush()
    {
    }

    public override void Close()
    {
        FlushText();
        _state = System.Xml.WriteState.Closed;
    }

    public override string? LookupPrefix(string ns)
    {
        for (XmlElementNode? element = _current as XmlElementNode; element is not null; element = element.Parent as XmlElementNode)
        {
            if (element.ExistingAttributes is XmlAttributeCollection attributes)
            {
                foreach (System.Collections.Generic.KeyValuePair<string, string> attribute in attributes)
                {
                    if (attribute.Value == ns)
                    {
                        if (attribute.Key == "xmlns")
                        {
                            return string.Empty;
                        }

                        if (attribute.Key.StartsWith("xmlns:", StringComparison.Ordinal))
                        {
                            return attribute.Key.Substring(6);
                        }
                    }
                }
            }
        }

        return null;
    }

    // The declarations in scope at the target, which the well-formed writer asks for (IXmlNamespaceResolver), so it does
    // not repeat them or miss an xmlns="" in a target with a default namespace.

    string? System.Xml.IXmlNamespaceResolver.LookupNamespace(string prefix) => _target is XmlElementNode element
        ? element.LookupNamespace(prefix)
        : prefix switch { "xml" => "http://www.w3.org/XML/1998/namespace", "xmlns" => XmlnsNamespace, "" => string.Empty, _ => null };

    string? System.Xml.IXmlNamespaceResolver.LookupPrefix(string namespaceName)
    {
        foreach (KeyValuePair<string, string> binding in InScope(System.Xml.XmlNamespaceScope.All))
        {
            if (binding.Value == namespaceName)
            {
                return binding.Key;
            }
        }

        return null;
    }

    IDictionary<string, string> System.Xml.IXmlNamespaceResolver.GetNamespacesInScope(System.Xml.XmlNamespaceScope scope) => InScope(scope);

    private Dictionary<string, string> InScope(System.Xml.XmlNamespaceScope scope)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (XmlElementNode? element = _target as XmlElementNode; element is not null; element = element.Parent as XmlElementNode)
        {
            if (element.ExistingAttributes is XmlAttributeCollection attributes)
            {
                foreach (KeyValuePair<string, string> attribute in attributes)
                {
                    string? prefix = attribute.Key == "xmlns" ? string.Empty
                        : attribute.Key.StartsWith("xmlns:", StringComparison.Ordinal) ? attribute.Key.Substring(6)
                        : null;
                    if (prefix is not null && seen.Add(prefix) && !(prefix.Length == 0 && attribute.Value.Length == 0))
                    {
                        result[prefix] = attribute.Value;
                    }
                }
            }

            if (scope == System.Xml.XmlNamespaceScope.Local)
            {
                break;
            }
        }

        if (scope == System.Xml.XmlNamespaceScope.All)
        {
            result["xml"] = "http://www.w3.org/XML/1998/namespace";
        }

        return result;
    }

    /// <summary>A pseudo-attribute (<c>name="value"</c>) of a declaration's text, or null.</summary>
    private static string? PseudoAttribute(string? text, string name)
    {
        if (text is null)
        {
            return null;
        }

        int at = text.IndexOf(name, StringComparison.Ordinal);
        while (at >= 0)
        {
            int i = at + name.Length;
            while (i < text.Length && text[i] is ' ' or '\t' or '\r' or '\n')
            {
                i++;
            }

            if (i < text.Length && text[i] == '=')
            {
                i++;
                while (i < text.Length && text[i] is ' ' or '\t' or '\r' or '\n')
                {
                    i++;
                }

                if (i < text.Length && text[i] is '"' or '\'')
                {
                    int end = text.IndexOf(text[i], i + 1);
                    if (end > i)
                    {
                        return text.Substring(i + 1, end - i - 1);
                    }
                }
            }

            at = text.IndexOf(name, at + 1, StringComparison.Ordinal);
        }

        return null;
    }

    private void Add(XmlNode node)
    {
        switch (_current)
        {
            case XmlElementNode element:
                element.ChildNodes.Add(node);
                break;
            case XmlDocumentNode document:
                document.ChildNodes.Add(node);
                break;
        }
    }

    private void FlushBase64()
    {
        if (_base64 is null)
        {
            return;
        }

        string text = Convert.ToBase64String(_base64.GetBuffer(), 0, (int)_base64.Length);
        _base64 = null;
        if (_attributeValue is not null)
        {
            _attributeValue.Append(text);
        }
        else
        {
            (_text ??= new StringBuilder()).Append(text);
        }
    }

    private void FlushText()
    {
        FlushBase64();
        if (_text is null || _text.Length == 0)
        {
            return;
        }

        string text = _text.ToString();
        _text.Clear();
        if (_current is XmlElementNode)
        {
            Add(new XmlTextNode(text));
        }

        // Text outside the document element (whitespace) is not kept, as when parsing.
    }
}
