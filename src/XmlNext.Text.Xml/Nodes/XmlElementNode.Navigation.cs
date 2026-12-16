using System.Collections.Generic;

namespace XmlNext.Text.Xml.Nodes;

/// <summary>LINQ to XML style navigation (<c>Descendants</c>, <c>Ancestors</c>, namespace-aware lookups).</summary>
public sealed partial class XmlElementNode
{
    /// <summary>Gets whether this element has at least one child element.</summary>
    public bool HasElements
    {
        get
        {
            if (_childNodes is not null)
            {
                foreach (XmlNode node in _childNodes)
                {
                    if (node is XmlElementNode)
                    {
                        return true;
                    }
                }
            }

            return false;
        }
    }

    /// <summary>Gets the child elements with the given local name and namespace URI (empty = no namespace).</summary>
    public IEnumerable<XmlElementNode> Elements(string localName, string namespaceUri)
    {
        ArgumentNullException.ThrowIfNull(localName);
        ArgumentNullException.ThrowIfNull(namespaceUri);

        if (_childNodes is null)
        {
            yield break;
        }

        foreach (XmlNode node in _childNodes)
        {
            if (node is XmlElementNode element && element.Matches(localName, namespaceUri))
            {
                yield return element;
            }
        }
    }

    /// <summary>Gets the first child element with the given local name and namespace URI, or null.</summary>
    public XmlElementNode? Element(string localName, string namespaceUri)
    {
        foreach (XmlElementNode element in Elements(localName, namespaceUri))
        {
            return element;
        }

        return null;
    }

    /// <summary>Gets the child nodes (an empty sequence when there are none, without creating the collection).</summary>
    public IEnumerable<XmlNode> Nodes()
    {
        if (_pendingText is null && _childNodes is null)
        {
            return Array.Empty<XmlNode>();
        }

        return ChildNodes;
    }

    /// <summary>Gets the descendant elements in document order, optionally filtered by qualified name.</summary>
    public IEnumerable<XmlElementNode> Descendants(string? name = null) => DescendantsCore(this, includeSelf: false, name, localName: null, namespaceUri: null);

    /// <summary>Gets the descendant elements with the given local name and namespace URI, in document order.</summary>
    public IEnumerable<XmlElementNode> Descendants(string localName, string namespaceUri)
    {
        ArgumentNullException.ThrowIfNull(localName);
        ArgumentNullException.ThrowIfNull(namespaceUri);

        return DescendantsCore(this, includeSelf: false, name: null, localName, namespaceUri);
    }

    /// <summary>Gets this element and its descendant elements in document order, optionally filtered by qualified name.</summary>
    public IEnumerable<XmlElementNode> DescendantsAndSelf(string? name = null) => DescendantsCore(this, includeSelf: true, name, localName: null, namespaceUri: null);

    /// <summary>Gets all descendant nodes (elements, text, comments, ...) in document order.</summary>
    public IEnumerable<XmlNode> DescendantNodes()
    {
        var stack = new Stack<(XmlElementNode Element, int Index)>();
        stack.Push((this, 0));
        while (stack.Count > 0)
        {
            (XmlElementNode element, int index) = stack.Pop();
            if (element._pendingText is null && element._childNodes is null)
            {
                continue;
            }

            XmlNodeCollection children = element.ChildNodes;
            if (index >= children.Count)
            {
                continue;
            }

            XmlNode child = children[index];
            stack.Push((element, index + 1));
            yield return child;
            if (child is XmlElementNode childElement)
            {
                stack.Push((childElement, 0));
            }
        }
    }

    /// <summary>Gets this element and its ancestor elements, nearest first, optionally filtered by qualified name.</summary>
    public IEnumerable<XmlElementNode> AncestorsAndSelf(string? name = null)
    {
        if (name is null || _name == name)
        {
            yield return this;
        }

        foreach (XmlElementNode ancestor in Ancestors(name))
        {
            yield return ancestor;
        }
    }

    private bool Matches(string localName, string namespaceUri) => LocalName == localName && GetNamespaceUri() == namespaceUri;

    private static IEnumerable<XmlElementNode> DescendantsCore(XmlElementNode root, bool includeSelf, string? name, string? localName, string? namespaceUri)
    {
        if (includeSelf && Accept(root))
        {
            yield return root;
        }

        // Depth-first, document order, without recursion (deep trees cannot overflow the stack).
        var stack = new Stack<(XmlNodeCollection Children, int Index)>();
        if (root._childNodes is not null)
        {
            stack.Push((root._childNodes, 0));
        }

        while (stack.Count > 0)
        {
            (XmlNodeCollection children, int index) = stack.Pop();
            if (index >= children.Count)
            {
                continue;
            }

            stack.Push((children, index + 1));
            if (children[index] is XmlElementNode element)
            {
                if (Accept(element))
                {
                    yield return element;
                }

                if (element._childNodes is not null)
                {
                    stack.Push((element._childNodes, 0));
                }
            }
        }

        bool Accept(XmlElementNode element) =>
            localName is not null ? element.Matches(localName, namespaceUri!) : name is null || element._name == name;
    }
}

public sealed partial class XmlDocumentNode
{
    /// <summary>Gets the elements of the document in document order, optionally filtered by qualified name.</summary>
    public IEnumerable<XmlElementNode> Descendants(string? name = null) =>
        DocumentElement?.DescendantsAndSelf(name) ?? Array.Empty<XmlElementNode>();

    /// <summary>Gets the elements of the document with the given local name and namespace URI, in document order.</summary>
    public IEnumerable<XmlElementNode> Descendants(string localName, string namespaceUri)
    {
        ArgumentNullException.ThrowIfNull(localName);
        ArgumentNullException.ThrowIfNull(namespaceUri);

        XmlElementNode? root = DocumentElement;
        if (root is null)
        {
            yield break;
        }

        if (root.LocalName == localName && root.GetNamespaceUri() == namespaceUri)
        {
            yield return root;
        }

        foreach (XmlElementNode element in root.Descendants(localName, namespaceUri))
        {
            yield return element;
        }
    }
}
