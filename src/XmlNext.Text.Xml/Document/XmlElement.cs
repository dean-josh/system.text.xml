using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

namespace XmlNext.Text.Xml;

/// <summary>
/// Represents a specific node (element, text, CDATA, comment, processing instruction, XML declaration or DOCTYPE)
/// within an <see cref="XmlDocument"/>.
/// Counterpart of <c>System.Text.Json.JsonElement</c>.
/// </summary>
[DebuggerDisplay("{DebuggerDisplay,nq}")]
public readonly partial struct XmlElement
{
    private readonly XmlDocument _parent;
    private readonly int _idx;

    internal XmlElement(XmlDocument parent, int idx)
    {
        _parent = parent;
        _idx = idx;
    }

    internal XmlDocument Document => _parent;
    internal int Index => _idx;

    private ref readonly DbRow Row
    {
        get
        {
            if (_parent is null)
            {
                throw new InvalidOperationException("The XmlElement is default-initialized and does not belong to a document.");
            }

            return ref _parent.GetRow(_idx);
        }
    }

    /// <summary>Gets the kind of this node.</summary>
    public XmlNodeKind NodeKind => _parent is null ? XmlNodeKind.Undefined : Row.Kind;

    private void CheckKind(XmlNodeKind expected)
    {
        XmlNodeKind actual = NodeKind;
        if (actual != expected)
        {
            throw new InvalidOperationException($"The requested operation requires a node of kind '{expected}', but the node is '{actual}'.");
        }
    }

    // ------------------------------------------------------------------ names

    /// <summary>Gets the qualified name of an element (or the target of a processing instruction).</summary>
    public string Name
    {
        get
        {
            XmlNodeKind kind = NodeKind;
            if (kind == XmlNodeKind.DocumentType)
            {
                return XmlPrologParser.ParseDocumentType(_parent.GetRawValueSpan(_idx)).Name;
            }

            if (kind != XmlNodeKind.Element && kind != XmlNodeKind.ProcessingInstruction && kind != XmlNodeKind.XmlDeclaration)
            {
                throw new InvalidOperationException($"A node of kind '{kind}' does not have a name.");
            }

            return Utf8Util.GetString(_parent.GetNameSpan(_idx));
        }
    }

    /// <summary>Gets the local name of an element.</summary>
    public string LocalName
    {
        get
        {
            CheckKind(XmlNodeKind.Element);
            ReadOnlySpan<byte> name = _parent.GetNameSpan(_idx);
            int colon = name.IndexOf(XmlConstants.Colon);
            return Utf8Util.GetString(colon < 0 ? name : name.Slice(colon + 1));
        }
    }

    /// <summary>Gets the namespace prefix of an element (empty when unprefixed).</summary>
    public string Prefix
    {
        get
        {
            CheckKind(XmlNodeKind.Element);
            ReadOnlySpan<byte> name = _parent.GetNameSpan(_idx);
            int colon = name.IndexOf(XmlConstants.Colon);
            return colon < 0 ? string.Empty : Utf8Util.GetString(name.Slice(0, colon));
        }
    }

    /// <summary>Gets the namespace URI of an element ("" when it is not in a namespace).</summary>
    public string NamespaceUri
    {
        get
        {
            CheckKind(XmlNodeKind.Element);
            ReadOnlySpan<byte> name = _parent.GetNameSpan(_idx);
            int colon = name.IndexOf(XmlConstants.Colon);
            ReadOnlySpan<byte> prefix = colon < 0 ? default : name.Slice(0, colon);
            return _parent.ResolvePrefix(_idx, prefix) ?? string.Empty;
        }
    }

    /// <summary>Compares the element's qualified name with <paramref name="name"/>.</summary>
    public bool NameEquals(string name)
    {
        CheckKind(XmlNodeKind.Element);
        return Utf8Util.EqualsString(_parent.GetNameSpan(_idx), name);
    }

    /// <summary>Compares the element's qualified name with UTF-8 text.</summary>
    public bool NameEquals(ReadOnlySpan<byte> utf8Name)
    {
        CheckKind(XmlNodeKind.Element);
        return _parent.GetNameSpan(_idx).SequenceEqual(utf8Name);
    }

    // ------------------------------------------------------------------ attributes

    /// <summary>Gets the number of attributes on this element.</summary>
    public int GetAttributeCount()
    {
        CheckKind(XmlNodeKind.Element);
        return Row.AttributeCount;
    }

    /// <summary>Gets an enumerator over the attributes of this element (including namespace declarations).</summary>
    public AttributeEnumerator EnumerateAttributes()
    {
        CheckKind(XmlNodeKind.Element);
        return new AttributeEnumerator(this);
    }

    /// <summary>Looks up an attribute by qualified name.</summary>
    public bool TryGetAttribute(string name, [NotNullWhen(true)] out string? value)
    {
        CheckKind(XmlNodeKind.Element);
        int count = Row.AttributeCount;
        for (int a = _idx + 1; a <= _idx + count; a++)
        {
            if (Utf8Util.EqualsString(_parent.GetNameSpan(a), name))
            {
                value = _parent.GetUnescapedValueString(a);
                return true;
            }
        }

        value = null;
        return false;
    }

    /// <summary>Looks up an attribute by local name and namespace URI.</summary>
    public bool TryGetAttribute(string localName, string namespaceUri, [NotNullWhen(true)] out string? value)
    {
        foreach (XmlAttribute attribute in EnumerateAttributes())
        {
            if (attribute.LocalName == localName && attribute.NamespaceUri == (namespaceUri ?? string.Empty))
            {
                value = attribute.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    /// <summary>Gets the value of an attribute by qualified name, or null when it is absent.</summary>
    public string? GetAttribute(string name) => TryGetAttribute(name, out string? value) ? value : null;

    // ------------------------------------------------------------------ children

    /// <summary>Gets an enumerator over all child nodes (elements, text, CDATA, comments, PIs).</summary>
    public ChildEnumerator EnumerateChildren()
    {
        CheckKind(XmlNodeKind.Element);
        return new ChildEnumerator(this, elementsOnly: false, name: null);
    }

    /// <summary>Gets an enumerator over child elements, optionally filtered by qualified name.</summary>
    public ChildEnumerator EnumerateElements(string? name = null)
    {
        CheckKind(XmlNodeKind.Element);
        return new ChildEnumerator(this, elementsOnly: true, name);
    }

    /// <summary>
    /// Gets the number of child elements (not text, comments or PIs). Counted without allocating, by skipping each child's
    /// subtree; the counterpart of <c>JsonElement.GetArrayLength</c>.
    /// </summary>
    public int GetElementCount()
    {
        int count = 0;
        foreach (XmlElement _ in EnumerateElements())
        {
            count++;
        }

        return count;
    }

    /// <summary>Gets the number of child nodes (elements, text, CDATA, comments, PIs), counted as <see cref="GetElementCount"/>.</summary>
    public int GetChildCount()
    {
        int count = 0;
        foreach (XmlElement _ in EnumerateChildren())
        {
            count++;
        }

        return count;
    }

    /// <summary>Looks for the first child element with the given qualified name.</summary>
    public bool TryGetElement(string name, out XmlElement element)
    {
        foreach (XmlElement child in EnumerateElements(name))
        {
            element = child;
            return true;
        }

        element = default;
        return false;
    }

    /// <summary>Gets the first child element with the given qualified name.</summary>
    /// <exception cref="KeyNotFoundException">No such child element exists.</exception>
    public XmlElement GetElement(string name)
    {
        if (TryGetElement(name, out XmlElement element))
        {
            return element;
        }

        throw new KeyNotFoundException($"The element '{Name}' has no child element named '{name}'.");
    }

    /// <summary>Gets the first child element with the given qualified name.</summary>
    public XmlElement this[string name] => GetElement(name);

    // ------------------------------------------------------------------ values

    /// <summary>
    /// For an element, gets the concatenated text of all descendant text and CDATA nodes (like InnerText).
    /// For text, CDATA and comment nodes, gets the value; for processing instructions, the data.
    /// </summary>
    public string GetString()
    {
        XmlNodeKind kind = NodeKind;
        if (kind != XmlNodeKind.Element)
        {
            if (kind == XmlNodeKind.Undefined)
            {
                throw new InvalidOperationException("The XmlElement is default-initialized.");
            }

            return _parent.GetUnescapedValueString(_idx);
        }

        return Utf8Util.GetString(GetTextUtf8());
    }

    /// <summary>Gets the text value as UTF-8, avoiding allocation when there is a single unescaped text child.</summary>
    internal ReadOnlySpan<byte> GetTextUtf8()
    {
        if (NodeKind != XmlNodeKind.Element)
        {
            return _parent.GetUnescapedValueSpan(_idx);
        }

        ref readonly DbRow row = ref Row;
        int first = _idx + 1 + row.AttributeCount;
        int end = _idx + 1 + row.SubtreeRows;
        int textRows = 0;
        int textIndex = -1;
        for (int i = first; i < end; i++)
        {
            XmlNodeKind k = _parent.GetRow(i).Kind;
            if (k == XmlNodeKind.Text || k == XmlNodeKind.CData)
            {
                textRows++;
                textIndex = i;
            }
        }

        if (textRows == 0)
        {
            return default;
        }

        if (textRows == 1)
        {
            return _parent.GetUnescapedValueSpan(textIndex);
        }

        var buffer = new List<byte>();
        for (int i = first; i < end; i++)
        {
            XmlNodeKind k = _parent.GetRow(i).Kind;
            if (k == XmlNodeKind.Text || k == XmlNodeKind.CData)
            {
                foreach (byte b in _parent.GetUnescapedValueSpan(i))
                {
                    buffer.Add(b);
                }
            }
        }

        return buffer.ToArray();
    }

    /// <summary>Decodes the text content as base64.</summary>
    public byte[] GetBytesFromBase64() => TryGetBytesFromBase64(out byte[]? value) ? value : throw new FormatException("The XML value is not in a valid base64 format.");

    /// <summary>Attempts to decode the text content as base64.</summary>
    public bool TryGetBytesFromBase64([NotNullWhen(true)] out byte[]? value) => Utf8XmlReader.TryDecodeBase64(GetTextUtf8(), out value);

    /// <summary>Gets the raw (original) XML text of this node.</summary>
    public string GetRawXml()
    {
        XmlNodeKind kind = NodeKind;
        if (kind == XmlNodeKind.Undefined)
        {
            throw new InvalidOperationException("The XmlElement is default-initialized.");
        }

        return Utf8Util.GetString(_parent.GetRawValueSpan(_idx));
    }

    /// <summary>The raw UTF-8 markup of this node (see <see cref="XmlMarshal.GetRawUtf8Xml"/>).</summary>
    internal ReadOnlySpan<byte> GetRawUtf8Xml()
    {
        if (NodeKind == XmlNodeKind.Undefined)
        {
            throw new InvalidOperationException("The XmlElement is default-initialized.");
        }

        return _parent.GetRawValueSpan(_idx);
    }

    /// <summary>The raw UTF-8 qualified name of this element (see <see cref="XmlMarshal.GetRawUtf8Name"/>).</summary>
    internal ReadOnlySpan<byte> GetRawUtf8Name()
    {
        CheckKind(XmlNodeKind.Element);
        return _parent.GetNameSpan(_idx);
    }

    // ------------------------------------------------------------------ writing & cloning

    /// <summary>Writes this node to the provided writer.</summary>
    public void WriteTo(Utf8XmlWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        WriteNode(writer, _idx, writeElementTag: true);
    }

    /// <summary>Writes the attributes and child nodes of this element (but not the element's own tags) to the writer.</summary>
    internal void WriteContentTo(Utf8XmlWriter writer) => WriteNode(writer, _idx, writeElementTag: false);

    private void WriteNode(Utf8XmlWriter writer, int index, bool writeElementTag)
    {
        ref readonly DbRow row = ref _parent.GetRow(index);
        switch (row.Kind)
        {
            case XmlNodeKind.Element:
                if (writeElementTag)
                {
                    writer.WriteStartElement(_parent.GetNameSpan(index));
                }

                int attrEnd = index + row.AttributeCount;
                for (int a = index + 1; a <= attrEnd; a++)
                {
                    writer.WriteAttributeString(_parent.GetNameSpan(a), _parent.GetUnescapedValueSpan(a));
                }

                int end = index + 1 + row.SubtreeRows;
                int child = attrEnd + 1;
                while (child < end)
                {
                    WriteNode(writer, child, writeElementTag: true);
                    ref readonly DbRow c = ref _parent.GetRow(child);
                    child += 1 + (c.Kind == XmlNodeKind.Element ? c.SubtreeRows : 0);
                }

                if (writeElementTag)
                {
                    writer.WriteEndElement();
                }

                break;
            case XmlNodeKind.Text:
                writer.WriteStringValue(_parent.GetUnescapedValueSpan(index));
                break;
            case XmlNodeKind.CData:
                writer.WriteCData(_parent.GetUnescapedValueString(index));
                break;
            case XmlNodeKind.Comment:
                writer.WriteComment(_parent.GetUnescapedValueString(index));
                break;
            case XmlNodeKind.ProcessingInstruction:
                writer.WriteProcessingInstruction(Utf8Util.GetString(_parent.GetNameSpan(index)), _parent.GetUnescapedValueString(index));
                break;
            case XmlNodeKind.XmlDeclaration:
                XmlDeclarationInfo declaration = XmlPrologParser.ParseDeclaration(_parent.GetRawValueSpan(index));
                // The writer produces UTF-8, so a declared encoding is rewritten accordingly.
                writer.WriteXmlDeclaration(declaration.Encoding is not null ? "utf-8" : null, declaration.Standalone);
                break;
            case XmlNodeKind.DocumentType:
                XmlDocumentTypeInfo doctype = XmlPrologParser.ParseDocumentType(_parent.GetRawValueSpan(index));
                writer.WriteDocumentType(doctype.Name, doctype.PublicId, doctype.SystemId, doctype.InternalSubset);
                break;
        }
    }

    /// <summary>
    /// Gets an element that can be safely stored beyond the lifetime of the original <see cref="XmlDocument"/>.
    /// Namespace declarations inherited from ancestors are copied onto the clone.
    /// </summary>
    /// <exception cref="InvalidOperationException">The node is not an element.</exception>
    public XmlElement Clone()
    {
        CheckKind(XmlNodeKind.Element);
        ref readonly DbRow row = ref Row;
        ReadOnlySpan<byte> raw = _parent.GetRawValueSpan(_idx);
        byte[] bytes = XmlDocument.BuildStandaloneElement(raw, row.NameLength, _parent.GetInheritedNamespaces(_idx));
        var options = new XmlDocumentOptions { MaxDepth = int.MaxValue / 2, CommentHandling = XmlCommentHandling.Allow, PreserveWhitespace = true, ReadProcessingInstructions = true };
        var reader = new Utf8XmlReader(bytes, options.GetReaderOptions());
        XmlDocument clone = XmlDocument.ParseValue(ref reader);
        if (_parent.TryGetLineInfo(_idx, out XmlLineInfo origin))
        {
            // The clone keeps the original's lines. The declarations it inserts follow those a copy already had (the root of
            // a ParseValue copy): both are not in the original.
            int alreadyInserted = _parent.InsertedBytes(row.ValueStart, row.ValueStart + raw.Length);
            clone.SetLineOrigin(origin, 1 + row.NameLength, bytes.Length - raw.Length + alreadyInserted);
        }
        else
        {
            clone.ClearLineInfo();
        }

        return clone.RootElement;
    }

    /// <summary>
    /// Gets where the node starts in the document it was parsed from (zero-based; elements at their '&lt;', text at its
    /// first character). Computed from the text when asked for. False for a document that came from a System.Xml reader.
    /// </summary>
    public bool TryGetLineInfo(out XmlLineInfo lineInfo)
    {
        if (_parent is null)
        {
            lineInfo = default;
            return false;
        }

        return _parent.TryGetLineInfo(_idx, out lineInfo);
    }

    /// <summary>
    /// Parses one element from the provided reader (see <see cref="XmlDocument.ParseValue"/>). The returned element owns its memory.
    /// </summary>
    public static XmlElement ParseValue(ref Utf8XmlReader reader) => XmlDocument.ParseValue(ref reader).RootElement;

    /// <summary>For elements returns the raw XML; for other nodes, the value.</summary>
    public override string ToString()
    {
        switch (NodeKind)
        {
            case XmlNodeKind.Undefined:
                return string.Empty;
            case XmlNodeKind.Element:
                return GetRawXml();
            default:
                return GetString();
        }
    }

    private string DebuggerDisplay => NodeKind == XmlNodeKind.Element ? $"Element <{Name}>" : $"{NodeKind}: {ToString()}";

    // ------------------------------------------------------------------ enumerators

    /// <summary>An enumerable and enumerator over the child nodes of an element. Counterpart of <c>JsonElement.ArrayEnumerator</c>.</summary>
    public struct ChildEnumerator : IEnumerable<XmlElement>, IEnumerator<XmlElement>
    {
        private readonly XmlDocument _document;
        private readonly bool _elementsOnly;
        private readonly string? _name;
        private readonly int _first;
        private readonly int _end;
        private int _current;

        internal ChildEnumerator(XmlElement target, bool elementsOnly, string? name)
        {
            _document = target._parent;
            _elementsOnly = elementsOnly;
            _name = name;
            ref readonly DbRow row = ref target._parent.GetRow(target._idx);
            _first = target._idx + 1 + row.AttributeCount;
            _end = target._idx + 1 + row.SubtreeRows;
            _current = -1;
        }

        /// <summary>Enumerates the sibling rows in [first, end) (used for the top-level nodes of a document).</summary>
        internal ChildEnumerator(XmlDocument document, int first, int end, bool elementsOnly, string? name)
        {
            _document = document;
            _elementsOnly = elementsOnly;
            _name = name;
            _first = first;
            _end = end;
            _current = -1;
        }

        public XmlElement Current => _current < 0 ? default : new XmlElement(_document, _current);

        object IEnumerator.Current => Current;

        public ChildEnumerator GetEnumerator()
        {
            ChildEnumerator copy = this;
            copy._current = -1;
            return copy;
        }

        IEnumerator<XmlElement> IEnumerable<XmlElement>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public bool MoveNext()
        {
            XmlDocument doc = _document;
            while (true)
            {
                if (_current < 0)
                {
                    _current = _first;
                }
                else
                {
                    ref readonly DbRow cur = ref doc.GetRow(_current);
                    _current += 1 + (cur.Kind == XmlNodeKind.Element ? cur.SubtreeRows : 0);
                }

                if (_current >= _end)
                {
                    _current = _end;
                    return false;
                }

                ref readonly DbRow row = ref doc.GetRow(_current);
                if (_elementsOnly && row.Kind != XmlNodeKind.Element)
                {
                    continue;
                }

                if (_name is not null && !Utf8Util.EqualsString(doc.GetNameSpan(_current), _name))
                {
                    continue;
                }

                return true;
            }
        }

        public void Reset() => _current = -1;

        public void Dispose() => _current = _end;
    }

    /// <summary>An enumerable and enumerator over the attributes of an element. Counterpart of <c>JsonElement.ObjectEnumerator</c>.</summary>
    public struct AttributeEnumerator : IEnumerable<XmlAttribute>, IEnumerator<XmlAttribute>
    {
        private readonly XmlElement _target;
        private readonly int _last;
        private int _current;

        internal AttributeEnumerator(XmlElement target)
        {
            _target = target;
            _last = target._idx + target._parent.GetRow(target._idx).AttributeCount;
            _current = -1;
        }

        public XmlAttribute Current => _current < 0 ? default : new XmlAttribute(_target._parent, _current, _target._idx);

        object IEnumerator.Current => Current;

        public AttributeEnumerator GetEnumerator()
        {
            AttributeEnumerator copy = this;
            copy._current = -1;
            return copy;
        }

        IEnumerator<XmlAttribute> IEnumerable<XmlAttribute>.GetEnumerator() => GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public bool MoveNext()
        {
            _current = _current < 0 ? _target._idx + 1 : _current + 1;
            if (_current > _last)
            {
                _current = _last + 1;
                return false;
            }

            return true;
        }

        public void Reset() => _current = -1;

        public void Dispose() => _current = _last + 1;
    }
}

/// <summary>Represents an attribute of an <see cref="XmlElement"/>. Counterpart of <c>JsonProperty</c>.</summary>
[DebuggerDisplay("{ToString(),nq}")]
public readonly struct XmlAttribute
{
    private readonly XmlDocument _parent;
    private readonly int _idx;
    private readonly int _ownerIdx;

    internal XmlAttribute(XmlDocument parent, int idx, int ownerIdx)
    {
        _parent = parent;
        _idx = idx;
        _ownerIdx = ownerIdx;
    }

    /// <summary>Gets the qualified name of the attribute.</summary>
    public string Name => Utf8Util.GetString(_parent.GetNameSpan(_idx));

    /// <summary>Gets where the attribute's name starts in the document it was parsed from (see <see cref="XmlElement.TryGetLineInfo"/>).</summary>
    public bool TryGetLineInfo(out XmlLineInfo lineInfo)
    {
        if (_parent is null)
        {
            lineInfo = default;
            return false;
        }

        return _parent.TryGetLineInfo(_idx, out lineInfo);
    }

    internal ReadOnlySpan<byte> NameSpan => _parent.GetNameSpan(_idx);

    internal ReadOnlySpan<byte> ValueSpan => _parent.GetUnescapedValueSpan(_idx);

    /// <summary>Gets the local name of the attribute.</summary>
    public string LocalName
    {
        get
        {
            ReadOnlySpan<byte> name = _parent.GetNameSpan(_idx);
            int colon = name.IndexOf(XmlConstants.Colon);
            return Utf8Util.GetString(colon < 0 ? name : name.Slice(colon + 1));
        }
    }

    /// <summary>Gets the prefix of the attribute (empty when unprefixed).</summary>
    public string Prefix
    {
        get
        {
            ReadOnlySpan<byte> name = _parent.GetNameSpan(_idx);
            int colon = name.IndexOf(XmlConstants.Colon);
            return colon < 0 ? string.Empty : Utf8Util.GetString(name.Slice(0, colon));
        }
    }

    /// <summary>Gets the namespace URI of the attribute. Unprefixed attributes are in no namespace ("").</summary>
    public string NamespaceUri
    {
        get
        {
            ReadOnlySpan<byte> name = _parent.GetNameSpan(_idx);
            int colon = name.IndexOf(XmlConstants.Colon);
            if (colon < 0)
            {
                return name.SequenceEqual(XmlConstants.XmlnsBytes) ? XmlConstants.XmlnsNamespace : string.Empty;
            }

            return _parent.ResolvePrefix(_ownerIdx, name.Slice(0, colon)) ?? string.Empty;
        }
    }

    /// <summary>Gets the unescaped attribute value.</summary>
    public string Value => _parent.GetUnescapedValueString(_idx);

    /// <summary>Compares the unescaped value with <paramref name="text"/>.</summary>
    public bool ValueEquals(string? text) => Utf8Util.EqualsString(_parent.GetUnescapedValueSpan(_idx), text);

    /// <summary>Compares the qualified name with <paramref name="name"/>.</summary>
    public bool NameEquals(string name) => Utf8Util.EqualsString(_parent.GetNameSpan(_idx), name);

    /// <summary>Gets the element this attribute belongs to.</summary>
    public XmlElement OwnerElement => new XmlElement(_parent, _ownerIdx);

    public override string ToString() => _parent is null ? string.Empty : $"{Name}=\"{Value}\"";
}
