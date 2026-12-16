using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml;

/// <summary>
/// System.Xml's <see cref="System.Xml.XmlReader"/> over a node of the mutable DOM (counterpart of <c>XmlNodeReader</c> and
/// <c>XNode.CreateReader</c>): the nodes are reported as they are in the tree, with no XML text in between.
/// </summary>
/// <remarks>
/// <para>Names and namespaces are atomized in the reader's <see cref="NameTable"/>, as System.Xml's consumers expect
/// (<c>ReadToDescendant</c>, System.Xml's <c>XmlSerializer</c> compare them by reference). Namespace declarations are
/// attributes, as in any reader; prefixes declared above the node the reader was created for still resolve.</para>
/// <para>Whitespace-only text is <c>Whitespace</c>, or <c>SignificantWhitespace</c> under <c>xml:space="preserve"</c>. An
/// element without child nodes is an empty element (no <c>EndElement</c>). The XML declaration and DOCTYPE are reported
/// with their pseudo-attributes (<c>version</c>, <c>encoding</c>, <c>standalone</c>; <c>PUBLIC</c>, <c>SYSTEM</c>).</para>
/// <para>The reader does not change the tree; it must not be changed while it is read.</para>
/// </remarks>
internal sealed class SystemXmlNodeReader : System.Xml.XmlReader, System.Xml.IXmlNamespaceResolver, System.Xml.IXmlLineInfo
{
    private const string XmlnsNamespace = "http://www.w3.org/2000/xmlns/";
    private const string XmlNamespace = "http://www.w3.org/XML/1998/namespace";

    private readonly XmlNode _root;
    private readonly System.Xml.NameTable _names = new();
    private readonly List<Frame> _frames = new();
    private readonly List<NodeAttribute> _attributes = new();
    private System.Xml.ReadState _state = System.Xml.ReadState.Initial;
    private Item _current;
    private List<Item>? _currentChildren; // the children of the current element start
    private int _elementFrames;
    private int _attributeIndex = -1;
    private bool _onAttributeValue;
    private string _currentNamespace = string.Empty; // of the current element (start or end)
    private byte[]? _binary; // ReadContentAsBase64 / ReadElementContentAsBase64 in progress
    private int _binaryOffset;
    private bool _binaryOfElement;

    public SystemXmlNodeReader(XmlNode root)
    {
        _root = root;

        // Atomized up front, as System.Xml's readers do: XPathDocument looks them up with NameTable.Get.
        _names.Add(XmlnsNamespace);
        _names.Add(XmlNamespace);
    }

    // ------------------------------------------------------------------ moving

    public override bool Read()
    {
        if (_state == System.Xml.ReadState.Initial)
        {
            _state = System.Xml.ReadState.Interactive;
            return Start();
        }

        if (_state != System.Xml.ReadState.Interactive)
        {
            return false;
        }

        _attributeIndex = -1;
        _onAttributeValue = false;
        _binary = null;
        if (!_current.IsEnd && _current.Node is XmlElementNode element && _currentChildren is { Count: > 0 } children)
        {
            _frames.Add(new Frame(children, element));
            _elementFrames++;
            SetCurrent(children[0]);
            return true;
        }

        return Advance();
    }

    private bool Start()
    {
        if (_root is XmlDocumentNode document)
        {
            List<Item> children = ChildrenOf(document);
            if (children.Count == 0)
            {
                return End();
            }

            _frames.Add(new Frame(children, null));
            SetCurrent(children[0]);
            return true;
        }

        SetCurrent(_root is XmlTextNode text ? new Item(null, text.Value, false) : new Item(_root, null, false));
        return true;
    }

    private bool Advance()
    {
        while (_frames.Count > 0)
        {
            Frame frame = _frames[_frames.Count - 1];
            frame.Index++;
            if (frame.Index < frame.Children.Count)
            {
                SetCurrent(frame.Children[frame.Index]);
                return true;
            }

            _frames.RemoveAt(_frames.Count - 1);
            if (frame.Owner is XmlElementNode owner)
            {
                _elementFrames--;
                SetCurrent(new Item(owner, null, true));
                return true;
            }
        }

        return End();
    }

    private bool End()
    {
        _state = System.Xml.ReadState.EndOfFile;
        _current = default;
        _currentChildren = null;
        _attributes.Clear();
        return false;
    }

    private void SetCurrent(Item item)
    {
        _current = item;
        _currentChildren = null;
        _attributes.Clear();
        if (item.Node is XmlElementNode named)
        {
            // Resolved here, so an undeclared prefix is reported by Read.
            _currentNamespace = named.LookupNamespace(named.Prefix)
                ?? throw new System.Xml.XmlException($"The prefix '{named.Prefix}' of the element '{named.Name}' is not declared.");
        }

        if (item.IsEnd)
        {
            return;
        }

        switch (item.Node)
        {
            case XmlElementNode element:
                _currentChildren = ChildrenOf(element);
                if (element.ExistingAttributes is XmlAttributeCollection attributes)
                {
                    foreach (KeyValuePair<string, string> attribute in attributes)
                    {
                        _attributes.Add(ElementAttribute(element, attribute.Key, attribute.Value));
                    }
                }

                break;
            case XmlDeclarationNode declaration:
                _attributes.Add(new NodeAttribute(string.Empty, "version", string.Empty, declaration.Version));
                if (declaration.Encoding is string encoding)
                {
                    _attributes.Add(new NodeAttribute(string.Empty, "encoding", string.Empty, encoding));
                }

                if (declaration.Standalone is bool standalone)
                {
                    _attributes.Add(new NodeAttribute(string.Empty, "standalone", string.Empty, standalone ? "yes" : "no"));
                }

                break;
            case XmlDocumentTypeNode doctype:
                if (doctype.PublicId is string publicId)
                {
                    _attributes.Add(new NodeAttribute(string.Empty, "PUBLIC", string.Empty, publicId));
                }

                if (doctype.SystemId is string systemId)
                {
                    _attributes.Add(new NodeAttribute(string.Empty, "SYSTEM", string.Empty, systemId));
                }

                break;
        }
    }

    private static List<Item> ChildrenOf(XmlNode container)
    {
        var items = new List<Item>();
        if (container is XmlDocumentNode document)
        {
            foreach (XmlNode child in document.ChildNodes)
            {
                if (child is not XmlTextNode)
                {
                    items.Add(new Item(child, null, false));
                }
            }
        }
        else if (container is XmlElementNode element)
        {
            if (element.PendingText is string text)
            {
                if (text.Length > 0)
                {
                    items.Add(new Item(null, text, false));
                }
            }
            else if (element.ExistingChildNodes is XmlNodeCollection children)
            {
                foreach (XmlNode child in children)
                {
                    if (child is XmlTextNode textNode)
                    {
                        if (textNode.Value.Length > 0)
                        {
                            items.Add(new Item(null, textNode.Value, false));
                        }
                    }
                    else
                    {
                        items.Add(new Item(child, null, false));
                    }
                }
            }
        }

        return items;
    }

    private static NodeAttribute ElementAttribute(XmlElementNode element, string name, string value)
    {
        int colon = name.IndexOf(':');
        string prefix = colon < 0 ? string.Empty : name.Substring(0, colon);
        string localName = colon < 0 ? name : name.Substring(colon + 1);
        string ns;
        if (prefix == "xmlns" || (prefix.Length == 0 && localName == "xmlns"))
        {
            ns = XmlnsNamespace;
        }
        else if (prefix.Length == 0)
        {
            ns = string.Empty;
        }
        else
        {
            ns = element.LookupNamespace(prefix)
                ?? throw new System.Xml.XmlException($"The prefix '{prefix}' of the attribute '{name}' on the element '{element.Name}' is not declared.");
        }

        return new NodeAttribute(prefix, localName, ns, value);
    }

    // ------------------------------------------------------------------ the current node

    public override System.Xml.XmlNodeType NodeType
    {
        get
        {
            if (_state != System.Xml.ReadState.Interactive)
            {
                return System.Xml.XmlNodeType.None;
            }

            if (_onAttributeValue)
            {
                return System.Xml.XmlNodeType.Text;
            }

            if (_attributeIndex >= 0)
            {
                return System.Xml.XmlNodeType.Attribute;
            }

            if (_current.IsEnd)
            {
                return System.Xml.XmlNodeType.EndElement;
            }

            return _current.Node switch
            {
                null => TextType(_current.Text!),
                XmlElementNode => System.Xml.XmlNodeType.Element,
                XmlCDataNode => System.Xml.XmlNodeType.CDATA,
                XmlCommentNode => System.Xml.XmlNodeType.Comment,
                XmlProcessingInstructionNode => System.Xml.XmlNodeType.ProcessingInstruction,
                XmlDeclarationNode => System.Xml.XmlNodeType.XmlDeclaration,
                XmlDocumentTypeNode => System.Xml.XmlNodeType.DocumentType,
                _ => System.Xml.XmlNodeType.None,
            };
        }
    }

    private System.Xml.XmlNodeType TextType(string text)
    {
        if (text.Length == 0)
        {
            return System.Xml.XmlNodeType.Text; // a reader over an empty text node
        }

        foreach (char c in text)
        {
            if (c is not (' ' or '\t' or '\n' or '\r'))
            {
                return System.Xml.XmlNodeType.Text;
            }
        }

        return IsSpacePreserved(ContextElement) ? System.Xml.XmlNodeType.SignificantWhitespace : System.Xml.XmlNodeType.Whitespace;
    }

    private static bool IsSpacePreserved(XmlElementNode? element)
    {
        for (XmlElementNode? e = element; e is not null; e = e.Parent as XmlElementNode)
        {
            if (e.ExistingAttributes is XmlAttributeCollection attributes && attributes.TryGetValue("xml:space", out string? space))
            {
                return space == "preserve";
            }
        }

        return false;
    }

    /// <summary>The element whose namespace scope applies: the element itself, an attribute's element, or a node's parent.</summary>
    private XmlElementNode? ContextElement
    {
        get
        {
            if (_current.Node is XmlElementNode element)
            {
                return element;
            }

            if (_frames.Count > 0)
            {
                return _frames[_frames.Count - 1].Owner;
            }

            return _root.Parent as XmlElementNode; // a leaf the reader was created for
        }
    }

    private bool OnAttribute => _attributeIndex >= 0;

    public override string Name
    {
        get
        {
            if (OnAttribute)
            {
                return _onAttributeValue ? string.Empty : _names.Add(_attributes[_attributeIndex].Name);
            }

            return _current.Node switch
            {
                XmlElementNode element => _names.Add(element.Name),
                XmlProcessingInstructionNode instruction => _names.Add(instruction.Target),
                XmlDocumentTypeNode doctype => _names.Add(doctype.Name),
                XmlDeclarationNode => _names.Add("xml"),
                _ => string.Empty,
            };
        }
    }

    public override string LocalName
    {
        get
        {
            if (OnAttribute)
            {
                return _onAttributeValue ? string.Empty : _names.Add(_attributes[_attributeIndex].LocalName);
            }

            return _current.Node is XmlElementNode element ? _names.Add(element.LocalName) : Name;
        }
    }

    public override string Prefix
    {
        get
        {
            if (OnAttribute)
            {
                return _onAttributeValue ? string.Empty : _names.Add(_attributes[_attributeIndex].Prefix);
            }

            return _current.Node is XmlElementNode element ? _names.Add(element.Prefix) : string.Empty;
        }
    }

    public override string NamespaceURI
    {
        get
        {
            if (OnAttribute)
            {
                return _onAttributeValue ? string.Empty : _names.Add(_attributes[_attributeIndex].Namespace);
            }

            return _current.Node is XmlElementNode ? _names.Add(_currentNamespace) : string.Empty;
        }
    }

    public override string Value
    {
        get
        {
            if (OnAttribute)
            {
                return _attributes[_attributeIndex].Value;
            }

            if (_current.IsEnd)
            {
                return string.Empty;
            }

            return _current.Node switch
            {
                null => _current.Text ?? string.Empty,
                XmlCDataNode cdata => cdata.Value,
                XmlCommentNode comment => comment.Value,
                XmlProcessingInstructionNode instruction => instruction.Data,
                XmlDocumentTypeNode doctype => doctype.InternalSubset ?? string.Empty,
                XmlDeclarationNode => DeclarationText(),
                _ => string.Empty,
            };
        }
    }

    private string DeclarationText()
    {
        var text = new StringBuilder();
        foreach (NodeAttribute attribute in _attributes)
        {
            if (text.Length > 0)
            {
                text.Append(' ');
            }

            text.Append(attribute.LocalName).Append("=\"").Append(attribute.Value).Append('"');
        }

        return text.ToString();
    }

    public override int Depth
    {
        get
        {
            if (_state != System.Xml.ReadState.Interactive)
            {
                return 0;
            }

            return _elementFrames + (OnAttribute ? 1 : 0) + (_onAttributeValue ? 1 : 0);
        }
    }

    public override bool IsEmptyElement => !OnAttribute && !_current.IsEnd && _current.Node is XmlElementNode && _currentChildren is { Count: 0 };

    public override string BaseURI => string.Empty;

    public override bool EOF => _state == System.Xml.ReadState.EndOfFile;

    public override System.Xml.ReadState ReadState => _state;

    public override System.Xml.XmlNameTable NameTable => _names;

    // ------------------------------------------------------------------ attributes

    public override int AttributeCount => _state == System.Xml.ReadState.Interactive && !_current.IsEnd ? _attributes.Count : 0;

    public override string GetAttribute(int i)
    {
        if ((uint)i >= (uint)AttributeCount)
        {
            throw new ArgumentOutOfRangeException(nameof(i));
        }

        return _attributes[i].Value;
    }

    public override string? GetAttribute(string name)
    {
        int index = IndexOf(name);
        return index < 0 ? null : _attributes[index].Value;
    }

    public override string? GetAttribute(string name, string? namespaceURI)
    {
        int index = IndexOf(name, namespaceURI ?? string.Empty);
        return index < 0 ? null : _attributes[index].Value;
    }

    public override void MoveToAttribute(int i)
    {
        if ((uint)i >= (uint)AttributeCount)
        {
            throw new ArgumentOutOfRangeException(nameof(i));
        }

        _attributeIndex = i;
        _onAttributeValue = false;
    }

    public override bool MoveToAttribute(string name) => MoveTo(IndexOf(name));

    public override bool MoveToAttribute(string name, string? ns) => MoveTo(IndexOf(name, ns ?? string.Empty));

    public override bool MoveToFirstAttribute() => MoveTo(AttributeCount > 0 ? 0 : -1);

    public override bool MoveToNextAttribute() => MoveTo(_attributeIndex + 1 < AttributeCount ? _attributeIndex + 1 : -1);

    public override bool MoveToElement()
    {
        if (!OnAttribute)
        {
            return false;
        }

        _binary = null;

        _attributeIndex = -1;
        _onAttributeValue = false;
        return true;
    }

    public override bool ReadAttributeValue()
    {
        if (!OnAttribute || _onAttributeValue)
        {
            return false;
        }

        _onAttributeValue = true;
        return true;
    }

    private bool MoveTo(int index)
    {
        if (index < 0)
        {
            return false;
        }

        _binary = null;

        _attributeIndex = index;
        _onAttributeValue = false;
        return true;
    }

    private int IndexOf(string name)
    {
        for (int i = 0; i < AttributeCount; i++)
        {
            if (_attributes[i].Name == name)
            {
                return i;
            }
        }

        return -1;
    }

    private int IndexOf(string localName, string namespaceUri)
    {
        for (int i = 0; i < AttributeCount; i++)
        {
            if (_attributes[i].LocalName == localName && _attributes[i].Namespace == namespaceUri)
            {
                return i;
            }
        }

        return -1;
    }

    // ------------------------------------------------------------------ binary content (System.Xml's XmlSerializer reads byte[] this way)

    public override bool CanReadBinaryContent => true;

    /// <summary>
    /// Decodes the text of the current element (it must have no child elements) and, once every byte was returned, moves
    /// past the element, as System.Xml's readers do.
    /// </summary>
    public override int ReadElementContentAsBase64(byte[] buffer, int index, int count) => ReadElementBinary(buffer, index, count, hex: false);

    /// <summary>As <see cref="ReadElementContentAsBase64"/>, for <c>xs:hexBinary</c> text.</summary>
    public override int ReadElementContentAsBinHex(byte[] buffer, int index, int count) => ReadElementBinary(buffer, index, count, hex: true);

    /// <summary>Decodes the text nodes from the current one on; the reader is then on the node after them.</summary>
    public override int ReadContentAsBase64(byte[] buffer, int index, int count) => ReadContentBinary(buffer, index, count, hex: false);

    /// <summary>As <see cref="ReadContentAsBase64"/>, for <c>xs:hexBinary</c> text.</summary>
    public override int ReadContentAsBinHex(byte[] buffer, int index, int count) => ReadContentBinary(buffer, index, count, hex: true);

    private int ReadElementBinary(byte[] buffer, int index, int count, bool hex)
    {
        CheckBuffer(buffer, index, count);
        if (count == 0)
        {
            return 0; // as System.Xml's readers: nothing is consumed
        }

        if (_binary is null)
        {
            if (NodeType != System.Xml.XmlNodeType.Element)
            {
                throw new InvalidOperationException($"ReadElementContentAs{(hex ? "BinHex" : "Base64")} is not supported on a node of type '{NodeType}'.");
            }

            byte[] bytes = Decode(ElementText(), hex);
            _binary = bytes;
            _binaryOffset = 0;
            _binaryOfElement = true;
        }

        return NextBinaryChunk(buffer, index, count);
    }

    private int ReadContentBinary(byte[] buffer, int index, int count, bool hex)
    {
        CheckBuffer(buffer, index, count);
        if (count == 0)
        {
            return 0;
        }

        if (_binary is null)
        {
            System.Xml.XmlNodeType type = NodeType;
            if (type is System.Xml.XmlNodeType.Element or System.Xml.XmlNodeType.EndElement or System.Xml.XmlNodeType.None)
            {
                if (type == System.Xml.XmlNodeType.Element)
                {
                    throw new InvalidOperationException("ReadContentAsBase64 is not supported on an element; use ReadElementContentAsBase64.");
                }

                return 0;
            }

            var text = new StringBuilder();
            if (OnAttribute)
            {
                text.Append(Value);
            }
            else
            {
                while (NodeType is System.Xml.XmlNodeType.Text or System.Xml.XmlNodeType.CDATA or System.Xml.XmlNodeType.Whitespace or System.Xml.XmlNodeType.SignificantWhitespace)
                {
                    text.Append(Value);
                    if (!Read())
                    {
                        break;
                    }
                }
            }

            byte[] bytes = Decode(text.ToString(), hex);
            _binary = bytes;
            _binaryOffset = 0;
            _binaryOfElement = false;
        }

        return NextBinaryChunk(buffer, index, count);
    }

    private int NextBinaryChunk(byte[] buffer, int index, int count)
    {
        byte[] binary = _binary!;
        int n = Math.Min(count, binary.Length - _binaryOffset);
        if (n == 0)
        {
            bool ofElement = _binaryOfElement;
            _binary = null;
            if (ofElement)
            {
                Skip(); // past the element's end
            }

            return 0;
        }

        Array.Copy(binary, _binaryOffset, buffer, index, n);
        _binaryOffset += n;
        return n;
    }

    /// <summary>The text and CDATA content of the current element (comments and processing instructions are skipped).</summary>
    private string ElementText()
    {
        var text = new StringBuilder();
        foreach (Item item in _currentChildren!)
        {
            switch (item.Node)
            {
                case null:
                    text.Append(item.Text);
                    break;
                case XmlCDataNode cdata:
                    text.Append(cdata.Value);
                    break;
                case XmlElementNode:
                    throw new System.Xml.XmlException("ReadElementContentAs methods cannot be called on an element that has child elements.");
            }
        }

        return text.ToString();
    }

    private static byte[] Decode(string text, bool hex)
    {
        if (!hex)
        {
            return Convert.FromBase64String(text);
        }

        // xs:hexBinary: pairs of hexadecimal digits; whitespace around them is ignored, as System.Xml's decoder does.
        var bytes = new List<byte>(text.Length / 2);
        int high = -1;
        foreach (char c in text)
        {
            int digit = c >= '0' && c <= '9' ? c - '0'
                : c >= 'a' && c <= 'f' ? c - 'a' + 10
                : c >= 'A' && c <= 'F' ? c - 'A' + 10
                : -1;
            if (digit < 0)
            {
                if (c is ' ' or '\t' or '\n' or '\r')
                {
                    continue;
                }

                throw new System.Xml.XmlException($"'{c}' is not a hexadecimal digit.");
            }

            if (high < 0)
            {
                high = digit;
            }
            else
            {
                bytes.Add((byte)((high << 4) | digit));
                high = -1;
            }
        }

        if (high >= 0)
        {
            throw new System.Xml.XmlException("The hexBinary text has an odd number of digits.");
        }

        return bytes.ToArray();
    }

    private static void CheckBuffer(byte[] buffer, int index, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (index < 0 || count < 0 || index > buffer.Length - count)
        {
            throw new ArgumentOutOfRangeException(index < 0 ? nameof(index) : nameof(count));
        }
    }

    // ------------------------------------------------------------------ namespaces and the rest

    public override string? LookupNamespace(string prefix)
    {
        string? ns = prefix switch
        {
            "xml" => XmlNamespace,
            "xmlns" => XmlnsNamespace,
            _ => ContextElement is XmlElementNode element ? element.LookupNamespace(prefix) : (prefix.Length == 0 ? string.Empty : null),
        };

        return ns is null ? null : _names.Add(ns);
    }

    public IDictionary<string, string> GetNamespacesInScope(System.Xml.XmlNamespaceScope scope)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (XmlElementNode? element = ContextElement; element is not null; element = element.Parent as XmlElementNode)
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
                        result[_names.Add(prefix)] = _names.Add(attribute.Value);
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
            result[_names.Add("xml")] = _names.Add(XmlNamespace);
        }

        return result;
    }

    string? System.Xml.IXmlNamespaceResolver.LookupPrefix(string namespaceName)
    {
        foreach (KeyValuePair<string, string> binding in GetNamespacesInScope(System.Xml.XmlNamespaceScope.All))
        {
            if (binding.Value == namespaceName)
            {
                return binding.Key;
            }
        }

        return null;
    }

    public override void ResolveEntity() => throw new InvalidOperationException("The library's DOMs hold no entity references.");

    public override void Close()
    {
        _state = System.Xml.ReadState.Closed;
        _frames.Clear();
        _attributes.Clear();
        _current = default;
        _currentChildren = null;
    }

    // ------------------------------------------------------------------ IXmlLineInfo

    /// <summary>
    /// The position of the current node in the text the tree was parsed from (nodes parsed with
    /// <see cref="XmlDocumentOptions.PreserveLineInfo"/>, or from a read-only document), one-based as System.Xml reports
    /// it: an element's name, a comment's or CDATA section's content, a processing instruction's target. Attributes
    /// report their element's position (so a validator's attribute errors have a line); end tags and text have none.
    /// </summary>
    private bool TryGetCurrentLineInfo(out int line, out int position)
    {
        line = position = 0;
        if (_state != System.Xml.ReadState.Interactive || _current.IsEnd || _current.Node is not XmlNode node
            || !node.TryGetLineInfo(out XmlLineInfo info))
        {
            return false;
        }

        int markup = node.Kind switch
        {
            XmlNodeKind.Element => 1,               // "<"
            XmlNodeKind.CData => 9,                 // "<![CDATA["
            XmlNodeKind.Comment => 4,               // "<!--"
            XmlNodeKind.ProcessingInstruction => 2, // "<?"
            _ => 0,
        };

        line = (int)Math.Min(int.MaxValue, info.LineNumber + 1);
        position = (int)Math.Min(int.MaxValue, info.CharPositionInLine + 1 + markup);
        return true;
    }

    public bool HasLineInfo() => TryGetCurrentLineInfo(out _, out _);

    public int LineNumber => TryGetCurrentLineInfo(out int line, out _) ? line : 0;

    public int LinePosition => TryGetCurrentLineInfo(out _, out int position) ? position : 0;

    // ------------------------------------------------------------------ types

    /// <summary>A node to report: a tree node (or its end), or a text run (pending text or a text node).</summary>
    private readonly struct Item
    {
        public Item(XmlNode? node, string? text, bool isEnd)
        {
            Node = node;
            Text = text;
            IsEnd = isEnd;
        }

        public XmlNode? Node { get; }

        public string? Text { get; }

        public bool IsEnd { get; }
    }

    private sealed class Frame
    {
        public Frame(List<Item> children, XmlElementNode? owner)
        {
            Children = children;
            Owner = owner;
        }

        public List<Item> Children { get; }

        public XmlElementNode? Owner { get; }

        public int Index { get; set; }
    }

    private readonly struct NodeAttribute
    {
        public NodeAttribute(string prefix, string localName, string ns, string value)
        {
            Prefix = prefix;
            LocalName = localName;
            Namespace = ns;
            Value = value;
        }

        public string Prefix { get; }

        public string LocalName { get; }

        public string Namespace { get; }

        public string Value { get; }

        public string Name => Prefix.Length == 0 ? LocalName : Prefix + ":" + LocalName;
    }
}
