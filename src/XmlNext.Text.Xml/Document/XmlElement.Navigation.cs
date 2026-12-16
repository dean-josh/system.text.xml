using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace XmlNext.Text.Xml;

/// <summary>Navigation (parent, descendants, namespace-aware lookups), paths and deep equality.</summary>
public readonly partial struct XmlElement
{
    /// <summary>Gets the parent element. Returns false for the root element and other top-level nodes.</summary>
    public bool TryGetParent(out XmlElement parent)
    {
        if (NodeKind == XmlNodeKind.Undefined)
        {
            throw new InvalidOperationException("The XmlElement is default-initialized.");
        }

        int index = Row.Parent;
        parent = index < 0 ? default : new XmlElement(_parent, index);
        return index >= 0;
    }

    /// <summary>Gets the descendant elements in document order, optionally filtered by qualified name.</summary>
    public DescendantEnumerator EnumerateDescendants(string? name = null)
    {
        CheckKind(XmlNodeKind.Element);
        return new DescendantEnumerator(this, name);
    }

    /// <summary>Gets the child elements with the given local name and namespace URI (empty = no namespace).</summary>
    public IEnumerable<XmlElement> EnumerateElements(string localName, string namespaceUri)
    {
        ArgumentNullException.ThrowIfNull(localName);
        ArgumentNullException.ThrowIfNull(namespaceUri);

        foreach (XmlElement child in EnumerateElements())
        {
            if (child.LocalName == localName && child.NamespaceUri == namespaceUri)
            {
                yield return child;
            }
        }
    }

    /// <summary>Looks for the first child element with the given local name and namespace URI.</summary>
    public bool TryGetElement(string localName, string namespaceUri, out XmlElement element)
    {
        foreach (XmlElement child in EnumerateElements(localName, namespaceUri))
        {
            element = child;
            return true;
        }

        element = default;
        return false;
    }

    // ------------------------------------------------------------------ paths

    /// <summary>
    /// Gets an XPath location of this node, e.g. <c>/Orders/Order[2]/Line[1]/text()</c>. A position (1-based) is added when
    /// the parent has more than one node with the same name or kind. Counterpart of <c>JsonNode.GetPath</c>.
    /// </summary>
    public string GetPath()
    {
        if (NodeKind == XmlNodeKind.Undefined)
        {
            throw new InvalidOperationException("The XmlElement is default-initialized.");
        }

        var steps = new List<string>();
        int index = _idx;
        while (true)
        {
            int parent = _parent.GetRow(index).Parent;
            ChildEnumerator siblings = parent < 0
                ? new ChildEnumerator(_parent, 0, _parent.RowCount, elementsOnly: false, name: null)
                : new ChildEnumerator(new XmlElement(_parent, parent), elementsOnly: false, name: null);
            steps.Add(GetStep(index, siblings));
            if (parent < 0)
            {
                break;
            }

            index = parent;
        }

        var path = new StringBuilder();
        for (int i = steps.Count - 1; i >= 0; i--)
        {
            path.Append('/').Append(steps[i]);
        }

        return path.ToString();
    }

    private string GetStep(int index, ChildEnumerator siblings)
    {
        XmlNodeKind kind = _parent.GetRow(index).Kind;
        string test = kind switch
        {
            XmlNodeKind.Element => Utf8Util.GetString(_parent.GetNameSpan(index)),
            XmlNodeKind.Text or XmlNodeKind.CData => "text()",
            XmlNodeKind.Comment => "comment()",
            XmlNodeKind.ProcessingInstruction => "processing-instruction('" + Utf8Util.GetString(_parent.GetNameSpan(index)) + "')",
            _ => "node()",
        };

        int position = 0;
        int count = 0;
        foreach (XmlElement sibling in siblings)
        {
            if (MatchesStep(sibling._idx, index))
            {
                count++;
                if (sibling._idx == index)
                {
                    position = count;
                }
            }
        }

        return count > 1 ? test + "[" + position.ToString(CultureInfo.InvariantCulture) + "]" : test;
    }

    private bool MatchesStep(int candidate, int index)
    {
        XmlNodeKind a = _parent.GetRow(candidate).Kind;
        XmlNodeKind b = _parent.GetRow(index).Kind;
        return (a, b) switch
        {
            (XmlNodeKind.Element, XmlNodeKind.Element) or (XmlNodeKind.ProcessingInstruction, XmlNodeKind.ProcessingInstruction) =>
                _parent.GetNameSpan(candidate).SequenceEqual(_parent.GetNameSpan(index)),
            (XmlNodeKind.Text or XmlNodeKind.CData, XmlNodeKind.Text or XmlNodeKind.CData) => true,
            (XmlNodeKind.Comment, XmlNodeKind.Comment) => true,
            _ => false,
        };
    }

    // ------------------------------------------------------------------ equality

    /// <summary>
    /// Compares two nodes and their descendants (the nodes may belong to different documents).
    /// Counterpart of <c>JsonElement.DeepEquals</c>.
    /// </summary>
    /// <remarks>
    /// Elements are equal when their qualified names, attributes (in any order, namespace declarations included) and child
    /// nodes (in order) are equal. Text and CDATA are compared by kind and unescaped value.
    /// </remarks>
    public static bool DeepEquals(XmlElement element1, XmlElement element2)
    {
        XmlNodeKind kind = element1.NodeKind;
        if (kind != element2.NodeKind)
        {
            return false;
        }

        XmlDocument d1 = element1._parent;
        XmlDocument d2 = element2._parent;
        int i1 = element1._idx;
        int i2 = element2._idx;
        switch (kind)
        {
            case XmlNodeKind.Undefined:
                return true;

            case XmlNodeKind.Element:
                return d1.GetNameSpan(i1).SequenceEqual(d2.GetNameSpan(i2)) &&
                       AttributesEqual(element1, element2) &&
                       ChildrenEqual(element1.EnumerateChildren(), element2.EnumerateChildren());

            case XmlNodeKind.ProcessingInstruction:
                return d1.GetNameSpan(i1).SequenceEqual(d2.GetNameSpan(i2)) &&
                       d1.GetUnescapedValueSpan(i1).SequenceEqual(d2.GetUnescapedValueSpan(i2));

            case XmlNodeKind.XmlDeclaration:
            case XmlNodeKind.DocumentType:
                return d1.GetRawValueSpan(i1).SequenceEqual(d2.GetRawValueSpan(i2));

            default:
                return d1.GetUnescapedValueSpan(i1).SequenceEqual(d2.GetUnescapedValueSpan(i2));
        }
    }

    private static bool AttributesEqual(XmlElement element1, XmlElement element2)
    {
        if (element1.GetAttributeCount() != element2.GetAttributeCount())
        {
            return false;
        }

        foreach (XmlAttribute attribute in element1.EnumerateAttributes())
        {
            bool found = false;
            foreach (XmlAttribute other in element2.EnumerateAttributes())
            {
                if (attribute.NameSpan.SequenceEqual(other.NameSpan))
                {
                    found = attribute.ValueSpan.SequenceEqual(other.ValueSpan);
                    break;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        return true;
    }

    private static bool ChildrenEqual(ChildEnumerator children1, ChildEnumerator children2)
    {
        while (true)
        {
            bool has1 = children1.MoveNext();
            bool has2 = children2.MoveNext();
            if (has1 != has2)
            {
                return false;
            }

            if (!has1)
            {
                return true;
            }

            if (!DeepEquals(children1.Current, children2.Current))
            {
                return false;
            }
        }
    }

    // ------------------------------------------------------------------ descendant enumerator

    /// <summary>An enumerable and enumerator over the descendant elements of an element, in document order.</summary>
    public struct DescendantEnumerator : IEnumerable<XmlElement>, IEnumerator<XmlElement>
    {
        private readonly XmlDocument _document;
        private readonly string? _name;
        private readonly int _first;
        private readonly int _end;
        private int _current;

        internal DescendantEnumerator(XmlElement target, string? name)
        {
            _document = target._parent;
            _name = name;
            _first = target._idx + 1;
            _end = target._idx + 1 + target._parent.GetRow(target._idx).SubtreeRows;
            _current = -1;
        }

        public readonly XmlElement Current => _current < 0 ? default : new XmlElement(_document, _current);

        readonly object IEnumerator.Current => Current;

        public readonly DescendantEnumerator GetEnumerator()
        {
            DescendantEnumerator copy = this;
            copy._current = -1;
            return copy;
        }

        readonly IEnumerator<XmlElement> IEnumerable<XmlElement>.GetEnumerator() => GetEnumerator();

        readonly IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public bool MoveNext()
        {
            // Rows are in document order, so the subtree is a contiguous range; attribute and text rows are skipped.
            for (int i = _current < 0 ? _first : _current + 1; i < _end; i++)
            {
                if (_document.GetRow(i).Kind == XmlNodeKind.Element &&
                    (_name is null || Utf8Util.EqualsString(_document.GetNameSpan(i), _name)))
                {
                    _current = i;
                    return true;
                }
            }

            _current = _end;
            return false;
        }

        public void Reset() => _current = -1;

        public void Dispose() => _current = _end;
    }
}
