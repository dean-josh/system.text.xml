using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;

namespace XmlNext.Text.Xml.Nodes;

/// <summary>
/// A mutable XML element with ordered attributes and child nodes. Counterpart of <c>JsonObject</c>.
/// </summary>
public sealed partial class XmlElementNode : XmlNode
{
    private string _name;
    private XmlAttributeCollection? _attributes;
    private XmlNodeCollection? _childNodes;

    // A single text child that has not been turned into an XmlTextNode yet (set by the parser and the Text setter).
    // Most leaf elements hold exactly one text run, so this saves a node, a collection and an array per leaf.
    // Invariant: non-null only while _childNodes is null or empty; ChildNodes materializes it first.
    private string? _pendingText;

    /// <summary>Creates an element with the given qualified name.</summary>
    public XmlElementNode(string name)
    {
        _name = ValidateName(name);
    }

    /// <summary>Creates an element with the given name and text content.</summary>
    public XmlElementNode(string name, string? text) : this(name)
    {
        if (text is not null)
        {
            ChildNodes.Add(new XmlTextNode(text));
        }
    }

    /// <summary>Creates an element with the given name and child nodes.</summary>
    public XmlElementNode(string name, params XmlNode[] children) : this(name)
    {
        if (children is not null)
        {
            foreach (XmlNode child in children)
            {
                ChildNodes.Add(child);
            }
        }
    }

    internal XmlElementNode(string name, bool validate)
    {
        _name = validate ? ValidateName(name) : name;
    }

    private static string ValidateName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (!XmlCharacters.IsValidQualifiedName(name))
        {
            throw new ArgumentException($"'{name}' is not a valid XML element name.", nameof(name));
        }

        return name;
    }

    public override XmlNodeKind Kind => XmlNodeKind.Element;

    /// <summary>Gets or sets the qualified name of the element.</summary>
    public string Name
    {
        get => _name;
        set => _name = ValidateName(value);
    }

    /// <summary>Gets the local part of the name.</summary>
    public string LocalName
    {
        get
        {
            int colon = _name.IndexOf(':');
            return colon < 0 ? _name : _name.Substring(colon + 1);
        }
    }

    /// <summary>Gets the prefix part of the name (empty when unprefixed).</summary>
    public string Prefix
    {
        get
        {
            int colon = _name.IndexOf(':');
            return colon < 0 ? string.Empty : _name.Substring(0, colon);
        }
    }

    /// <summary>Gets the attributes of this element (namespace declarations are ordinary <c>xmlns</c> attributes).</summary>
    public XmlAttributeCollection Attributes => _attributes ??= new XmlAttributeCollection();

    /// <summary>Gets the child nodes of this element.</summary>
    public XmlNodeCollection ChildNodes
    {
        get
        {
            XmlNodeCollection children = _childNodes ??= new XmlNodeCollection(this);
            if (_pendingText is not null)
            {
                string text = _pendingText;
                _pendingText = null;
                children.AddParsed(new XmlTextNode(text));
            }

            return children;
        }
    }

    /// <summary>The single text child not materialized yet (see <see cref="ChildNodes"/>), for read-only traversal.</summary>
    internal string? PendingText => _pendingText;

    /// <summary>The child collection if it was created, without materializing pending text.</summary>
    internal XmlNodeCollection? ExistingChildNodes => _childNodes;

    /// <summary>The attributes if any were created.</summary>
    internal XmlAttributeCollection? ExistingAttributes => _attributes;

    internal bool HasAttributes => _attributes is not null && _attributes.Count > 0;
    internal bool HasChildNodes => _pendingText is not null || (_childNodes is not null && _childNodes.Count > 0);

    /// <summary>Parser fast path: a text run is kept as a string until the child nodes are actually accessed.</summary>
    internal void AddParsedText(string text)
    {
        if (_pendingText is null && (_childNodes is null || _childNodes.Count == 0))
        {
            _pendingText = text;
        }
        else
        {
            ChildNodes.AddParsed(new XmlTextNode(text));
        }
    }

    /// <summary>Parser fast path: appends a freshly created child without ownership/cycle checks.</summary>
    internal void AddParsedChild(XmlNode child) => ChildNodes.AddParsed(child);

    /// <summary>Resolves the namespace URI of this element by walking the <c>xmlns</c> declarations of it and its ancestors.</summary>
    public string GetNamespaceUri() => LookupNamespace(Prefix) ?? string.Empty;

    /// <summary>Resolves a namespace prefix (empty = default namespace) in scope at this element, or null if undeclared.</summary>
    public string? LookupNamespace(string prefix)
    {
        if (prefix == "xml")
        {
            return XmlConstants.XmlNamespace;
        }

        if (prefix == "xmlns")
        {
            return XmlConstants.XmlnsNamespace;
        }

        string attributeName = prefix.Length == 0 ? "xmlns" : "xmlns:" + prefix;
        for (XmlElementNode? e = this; e is not null; e = e.Parent as XmlElementNode)
        {
            if (e._attributes is not null && e._attributes.TryGetValue(attributeName, out string? uri))
            {
                return uri;
            }
        }

        return prefix.Length == 0 ? string.Empty : null;
    }

    // ------------------------------------------------------------------ navigation

    /// <summary>Gets the child elements, optionally filtered by qualified name.</summary>
    public IEnumerable<XmlElementNode> Elements(string? name = null)
    {
        if (_childNodes is null)
        {
            yield break;
        }

        foreach (XmlNode node in _childNodes)
        {
            if (node is XmlElementNode element && (name is null || element._name == name))
            {
                yield return element;
            }
        }
    }

    /// <summary>Gets the first child element with the given qualified name, or null.</summary>
    public XmlElementNode? Element(string name)
    {
        if (_childNodes is not null)
        {
            foreach (XmlNode node in _childNodes)
            {
                if (node is XmlElementNode element && element._name == name)
                {
                    return element;
                }
            }
        }

        return null;
    }

    /// <summary>Gets the first child element with the given name (or null); setting replaces/adds/removes it.</summary>
    public XmlElementNode? this[string name]
    {
        get => Element(name);
        set
        {
            XmlElementNode? existing = Element(name);
            if (value is null)
            {
                existing?.Remove();
                return;
            }

            if (existing is not null)
            {
                ChildNodes[ChildNodes.IndexOf(existing)] = value;
            }
            else
            {
                ChildNodes.Add(value);
            }
        }
    }

    /// <summary>Gets or sets the text of the element. Setting replaces all child nodes with a single text node.</summary>
    public string Text
    {
        get => GetText();
        set
        {
            _pendingText = null;
            _childNodes?.Clear();
            if (!string.IsNullOrEmpty(value))
            {
                _pendingText = value; // becomes an XmlTextNode if ChildNodes is accessed
            }
        }
    }

    public override string GetText()
    {
        if (_pendingText is not null)
        {
            return _pendingText;
        }

        if (_childNodes is null || _childNodes.Count == 0)
        {
            return string.Empty;
        }

        if (_childNodes.Count == 1 && _childNodes[0] is not XmlElementNode && _childNodes[0] is not XmlCommentNode && _childNodes[0] is not XmlProcessingInstructionNode)
        {
            return _childNodes[0].GetText();
        }

        var sb = new StringBuilder();
        AppendText(sb);
        return sb.ToString();
    }

    private void AppendText(StringBuilder sb)
    {
        if (_pendingText is not null)
        {
            sb.Append(_pendingText);
            return;
        }

        if (_childNodes is null)
        {
            return;
        }

        foreach (XmlNode node in _childNodes)
        {
            switch (node)
            {
                case XmlElementNode e:
                    e.AppendText(sb);
                    break;
                case XmlTextNode t:
                    sb.Append(t.Value);
                    break;
                case XmlCDataNode c:
                    sb.Append(c.Value);
                    break;
            }
        }
    }

    // ------------------------------------------------------------------ mutation helpers

    /// <summary>Gets an attribute value by qualified name, or null.</summary>
    public string? GetAttribute(string name) => _attributes is not null && _attributes.TryGetValue(name, out string? value) ? value : null;

    /// <summary>Sets an attribute value; a null value removes the attribute.</summary>
    public void SetAttribute(string name, string? value)
    {
        if (value is null)
        {
            _attributes?.Remove(name);
        }
        else
        {
            Attributes[name] = value;
        }
    }

    /// <summary>Appends a child node.</summary>
    public void Add(XmlNode node) => ChildNodes.Add(node);

    /// <summary>Appends a new child element (optionally with text) and returns it.</summary>
    public XmlElementNode AddElement(string name, string? text = null)
    {
        var element = new XmlElementNode(name, text);
        ChildNodes.Add(element);
        return element;
    }

    // ------------------------------------------------------------------ XmlNode

    public override XmlNode DeepClone()
    {
        var clone = new XmlElementNode(_name, validate: false);
        if (_attributes is not null)
        {
            foreach (KeyValuePair<string, string> attribute in _attributes)
            {
                clone.Attributes.AddUnchecked(attribute.Key, attribute.Value);
            }
        }

        clone._pendingText = _pendingText;
        if (_childNodes is not null)
        {
            foreach (XmlNode child in _childNodes)
            {
                clone.ChildNodes.AddParsed(child.DeepClone());
            }
        }

        return clone;
    }

    public override void WriteTo(Utf8XmlWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.WriteStartElement(_name);
        WriteContentTo(writer);
        writer.WriteEndElement();
    }

    /// <summary>Writes the attributes and children (but not the element's own tags).</summary>
    internal void WriteContentTo(Utf8XmlWriter writer)
    {
        if (_attributes is not null)
        {
            foreach (KeyValuePair<string, string> attribute in _attributes)
            {
                writer.WriteAttributeString(attribute.Key, attribute.Value);
            }
        }

        if (_pendingText is not null)
        {
            writer.WriteStringValue(_pendingText);
        }
        else if (_childNodes is not null)
        {
            foreach (XmlNode child in _childNodes)
            {
                child.WriteTo(writer);
            }
        }
    }
}

/// <summary>
/// The ordered child nodes of an <see cref="XmlElementNode"/> or <see cref="XmlDocumentNode"/>. Maintains
/// <see cref="XmlNode.Parent"/> and enforces what each container may hold.
/// </summary>
/// <remarks>Stores its nodes in a single array (no inner list object), and enumerates with a struct enumerator.</remarks>
public sealed class XmlNodeCollection : IList<XmlNode>, IReadOnlyList<XmlNode>
{
    private readonly XmlNode _owner;
    private XmlNode[] _items = [];
    private int _count;

    internal XmlNodeCollection(XmlNode owner)
    {
        _owner = owner;
    }

    /// <summary>Gets the number of child nodes.</summary>
    public int Count => _count;

    bool ICollection<XmlNode>.IsReadOnly => false;

    /// <summary>Gets or sets the node at <paramref name="index"/>. Setting replaces (and detaches) the existing node.</summary>
    public XmlNode this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            return _items[index];
        }
        set
        {
            if ((uint)index >= (uint)_count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }

            XmlNode old = _items[index];
            if (ReferenceEquals(old, value))
            {
                return;
            }

            Attach(value, replacing: old);
            old.Parent = null;
            _items[index] = value;
        }
    }

    /// <summary>Appends a node.</summary>
    public void Add(XmlNode item) => Insert(_count, item);

    /// <summary>Inserts a node at <paramref name="index"/>.</summary>
    public void Insert(int index, XmlNode item)
    {
        if ((uint)index > (uint)_count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        Attach(item, replacing: null);
        InsertCore(index, item);
    }

    /// <summary>Appends a freshly parsed node: no ownership or cycle checks (the parser creates every node itself).</summary>
    internal void AddParsed(XmlNode item)
    {
        item.Parent = _owner;
        InsertCore(_count, item);
    }

    private void InsertCore(int index, XmlNode item)
    {
        if (_count == _items.Length)
        {
            Array.Resize(ref _items, _items.Length == 0 ? 4 : _items.Length * 2);
        }

        if (index < _count)
        {
            Array.Copy(_items, index, _items, index + 1, _count - index);
        }

        _items[index] = item;
        _count++;
    }

    /// <summary>Removes the node at <paramref name="index"/> and detaches it.</summary>
    public void RemoveAt(int index)
    {
        if ((uint)index >= (uint)_count)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        _items[index].Parent = null;
        _count--;
        if (index < _count)
        {
            Array.Copy(_items, index + 1, _items, index, _count - index);
        }

        _items[_count] = null!;
    }

    /// <summary>Removes (and detaches) <paramref name="item"/>. Returns false when it is not a child of this collection.</summary>
    public bool Remove(XmlNode item)
    {
        int index = IndexOf(item);
        if (index < 0)
        {
            return false;
        }

        RemoveAt(index);
        return true;
    }

    /// <summary>Removes and detaches all nodes.</summary>
    public void Clear()
    {
        for (int i = 0; i < _count; i++)
        {
            _items[i].Parent = null;
            _items[i] = null!;
        }

        _count = 0;
    }

    /// <summary>Returns the index of <paramref name="item"/> (by reference), or -1.</summary>
    public int IndexOf(XmlNode item)
    {
        for (int i = 0; i < _count; i++)
        {
            if (ReferenceEquals(_items[i], item))
            {
                return i;
            }
        }

        return -1;
    }

    public bool Contains(XmlNode item) => IndexOf(item) >= 0;

    public void CopyTo(XmlNode[] array, int arrayIndex) => Array.Copy(_items, 0, array, arrayIndex, _count);

    /// <summary>Returns a struct enumerator (no allocation in <c>foreach</c>).</summary>
    public Enumerator GetEnumerator() => new(this);

    IEnumerator<XmlNode> IEnumerable<XmlNode>.GetEnumerator() => GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Enumerates the child nodes.</summary>
    public struct Enumerator : IEnumerator<XmlNode>
    {
        private readonly XmlNodeCollection _collection;
        private int _index;

        internal Enumerator(XmlNodeCollection collection)
        {
            _collection = collection;
            _index = -1;
        }

        public readonly XmlNode Current => _collection._items[_index];

        readonly object IEnumerator.Current => Current;

        public bool MoveNext() => ++_index < _collection._count;

        public void Reset() => _index = -1;

        public readonly void Dispose()
        {
        }
    }

    private void Attach(XmlNode item, XmlNode? replacing)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (item.Parent is not null)
        {
            throw new InvalidOperationException("The node already has a parent. Remove it first or add a clone (DeepClone).");
        }

        if (item is XmlDocumentNode)
        {
            throw new InvalidOperationException("A document node cannot be added to another node.");
        }

        for (XmlNode? e = _owner; e is not null; e = e.Parent)
        {
            if (ReferenceEquals(e, item))
            {
                throw new InvalidOperationException("A node cannot be added to itself or to one of its descendants.");
            }
        }

        if (_owner is XmlDocumentNode)
        {
            if (item is XmlTextNode || item is XmlCDataNode)
            {
                throw new InvalidOperationException("Text and CDATA cannot appear outside the document element.");
            }

            if (item is XmlElementNode || item is XmlDeclarationNode || item is XmlDocumentTypeNode)
            {
                foreach (XmlNode existing in this)
                {
                    if (!ReferenceEquals(existing, replacing) && existing.Kind == item.Kind)
                    {
                        throw new InvalidOperationException($"A document can contain only one node of kind '{item.Kind}'.");
                    }
                }
            }
        }
        else if (item is XmlDeclarationNode || item is XmlDocumentTypeNode)
        {
            throw new InvalidOperationException($"A node of kind '{item.Kind}' can only be a child of an XmlDocumentNode.");
        }

        item.Parent = _owner;
    }
}

/// <summary>The ordered attributes of an <see cref="XmlElementNode"/>, keyed by qualified name.</summary>
public sealed class XmlAttributeCollection : IDictionary<string, string>, IReadOnlyDictionary<string, string>
{
    private readonly List<KeyValuePair<string, string>> _items = [];

    /// <summary>
    /// Name → index, once there are many attributes (built on the first lookup; dropped when an attribute is removed).
    /// Keeps parsing and namespace lookups linear on elements with thousands of attributes or declarations.
    /// </summary>
    private Dictionary<string, int>? _index;

    private const int IndexThreshold = 16;

    internal XmlAttributeCollection()
    {
    }

    private int IndexOf(string name)
    {
        if (_items.Count >= IndexThreshold)
        {
            if (_index is null)
            {
                var index = new Dictionary<string, int>(_items.Count, StringComparer.Ordinal);
                for (int i = 0; i < _items.Count; i++)
                {
                    index[_items[i].Key] = i;
                }

                _index = index;
            }

            return _index.TryGetValue(name, out int found) ? found : -1;
        }

        for (int i = 0; i < _items.Count; i++)
        {
            if (_items[i].Key == name)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Appends an attribute whose name is not in the collection.</summary>
    private void Append(string name, string value)
    {
        _items.Add(new KeyValuePair<string, string>(name, value));
        _index?.Add(name, _items.Count - 1);
    }

    private static void ValidateName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        if (!XmlCharacters.IsValidQualifiedName(name))
        {
            throw new ArgumentException($"'{name}' is not a valid XML attribute name.", nameof(name));
        }
    }

    /// <summary>The attribute at <paramref name="index"/>, in document order.</summary>
    internal KeyValuePair<string, string> GetAt(int index) => _items[index];

    internal void AddUnchecked(string name, string value)
    {
        int index = IndexOf(name);
        if (index >= 0)
        {
            _items[index] = new KeyValuePair<string, string>(name, value);
        }
        else
        {
            Append(name, value);
        }
    }

    public string this[string key]
    {
        get
        {
            int index = IndexOf(key);
            if (index < 0)
            {
                throw new KeyNotFoundException($"The attribute '{key}' was not found.");
            }

            return _items[index].Value;
        }
        set
        {
            ValidateName(key);
            ArgumentNullException.ThrowIfNull(value);

            int index = IndexOf(key);
            if (index >= 0)
            {
                _items[index] = new KeyValuePair<string, string>(key, value);
            }
            else
            {
                Append(key, value);
            }
        }
    }

    public int Count => _items.Count;
    public bool IsReadOnly => false;

    public ICollection<string> Keys
    {
        get
        {
            var keys = new List<string>(_items.Count);
            foreach (KeyValuePair<string, string> item in _items)
            {
                keys.Add(item.Key);
            }

            return keys;
        }
    }

    public ICollection<string> Values
    {
        get
        {
            var values = new List<string>(_items.Count);
            foreach (KeyValuePair<string, string> item in _items)
            {
                values.Add(item.Value);
            }

            return values;
        }
    }

    IEnumerable<string> IReadOnlyDictionary<string, string>.Keys => Keys;
    IEnumerable<string> IReadOnlyDictionary<string, string>.Values => Values;

    public void Add(string key, string value)
    {
        ValidateName(key);
        ArgumentNullException.ThrowIfNull(value);

        if (IndexOf(key) >= 0)
        {
            throw new ArgumentException($"An attribute named '{key}' already exists.", nameof(key));
        }

        Append(key, value);
    }

    public void Add(KeyValuePair<string, string> item) => Add(item.Key, item.Value);

    public void Clear()
    {
        _items.Clear();
        _index = null;
    }

    public bool Contains(KeyValuePair<string, string> item)
    {
        int index = IndexOf(item.Key);
        return index >= 0 && _items[index].Value == item.Value;
    }

    public bool ContainsKey(string key) => IndexOf(key) >= 0;

    public void CopyTo(KeyValuePair<string, string>[] array, int arrayIndex) => _items.CopyTo(array, arrayIndex);

    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => _items.GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Remove(string key)
    {
        int index = IndexOf(key);
        if (index < 0)
        {
            return false;
        }

        _items.RemoveAt(index);
        _index = null; // later indexes moved
        return true;
    }

    public bool Remove(KeyValuePair<string, string> item) => Contains(item) && Remove(item.Key);

    // CS8767 is reported for only one target framework (the interfaces' nullability annotations differ between
    // netstandard2.0 and net10.0). The signature below matches Dictionary<string, string>.TryGetValue.
#pragma warning disable CS8767
    public bool TryGetValue(string key, [MaybeNullWhen(false)] out string value)
#pragma warning restore CS8767
    {
        int index = IndexOf(key);
        if (index < 0)
        {
            value = null;
            return false;
        }

        value = _items[index].Value;
        return true;
    }
}
