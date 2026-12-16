using System.Collections.Generic;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml.XPath;

/// <summary>The node types of the XPath 1.0 data model (namespace nodes are not supported).</summary>
internal enum XPathNodeType : byte
{
    Root,
    Element,
    Attribute,
    Text,
    Comment,
    ProcessingInstruction,
}

/// <summary>
/// A node handle shared by both DOMs. For the mutable DOM <see cref="Owner"/> is the <see cref="XmlNode"/> (for an
/// attribute: the owning element, with <see cref="Index"/> the attribute position). For the read-only DOM
/// <see cref="Owner"/> is the <see cref="XmlDocument"/> and <see cref="Index"/> the row.
/// </summary>
internal readonly struct XPathNode : IEquatable<XPathNode>
{
    public XPathNode(XPathNodeType type, object owner, int index)
    {
        Type = type;
        Owner = owner;
        Index = index;
    }

    public XPathNodeType Type { get; }

    public object Owner { get; }

    public int Index { get; }

    public bool Equals(XPathNode other) => Type == other.Type && Index == other.Index && ReferenceEquals(Owner, other.Owner);

    public override bool Equals(object? obj) => obj is XPathNode other && Equals(other);

    public override int GetHashCode() => (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(Owner) * 397) ^ (Index * 31) ^ (int)Type;
}

/// <summary>Tree access for the XPath engine. One instance per evaluation (it may cache document order).</summary>
internal abstract class XPathModel
{
    public abstract XPathNode GetRoot(XPathNode node);

    public abstract bool TryGetParent(XPathNode node, out XPathNode parent);

    /// <summary>Adds the children (elements, text, comments, PIs) in document order.</summary>
    public abstract void AddChildren(XPathNode node, List<XPathNode> result);

    /// <summary>Adds the attributes (namespace declarations excluded) in document order.</summary>
    public abstract void AddAttributes(XPathNode node, List<XPathNode> result);

    public abstract string GetLocalName(XPathNode node);

    public abstract string GetNamespaceUri(XPathNode node);

    /// <summary>The qualified name as written (the PI target for processing instructions).</summary>
    public abstract string GetName(XPathNode node);

    public abstract string GetStringValue(XPathNode node);

    /// <summary>Compares two nodes in document order.</summary>
    public abstract int Compare(XPathNode x, XPathNode y);

    /// <summary>Adds the children that match <paramref name="test"/>, in document order.</summary>
    public virtual void AddChildren(XPathNode node, NodeTest test, List<XPathNode> result)
    {
        int start = result.Count;
        AddChildren(node, result);
        if (!ReferenceEquals(test, NodeTest.AnyNode))
        {
            int write = start;
            for (int read = start; read < result.Count; read++)
            {
                if (test.Matches(result[read], this))
                {
                    result[write++] = result[read];
                }
            }

            result.RemoveRange(write, result.Count - write);
        }
    }

    /// <summary>Adds the descendants (not attributes) that match <paramref name="test"/>, in document order.</summary>
    public virtual void AddDescendants(XPathNode node, NodeTest test, List<XPathNode> result)
    {
        if (node.Type is not (XPathNodeType.Root or XPathNodeType.Element))
        {
            return;
        }

        // Iterative pre-order walk.
        var stack = new Stack<XPathNode>();
        var children = new List<XPathNode>();
        AddChildren(node, children);
        for (int i = children.Count - 1; i >= 0; i--)
        {
            stack.Push(children[i]);
        }

        while (stack.Count > 0)
        {
            XPathNode current = stack.Pop();
            if (test.Matches(current, this))
            {
                result.Add(current);
            }

            if (current.Type == XPathNodeType.Element)
            {
                children.Clear();
                AddChildren(current, children);
                for (int i = children.Count - 1; i >= 0; i--)
                {
                    stack.Push(children[i]);
                }
            }
        }
    }

    /// <summary>Whether <paramref name="node"/> is in the subtree of <paramref name="ancestor"/> (its descendants and their attributes).</summary>
    public virtual bool Contains(XPathNode ancestor, XPathNode node)
    {
        for (XPathNode current = node; TryGetParent(current, out XPathNode parent); current = parent)
        {
            if (parent.Equals(ancestor))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether the node's local name is the name test's local name.</summary>
    public virtual bool LocalNameEquals(XPathNode node, NodeTest test) => GetLocalName(node) == test.LocalName;

    /// <summary>Adds the namespace declarations written on an element (prefix, "" for the default namespace, and URI).</summary>
    public virtual void AddNamespaceDeclarations(XPathNode node, List<KeyValuePair<string, string>> result)
    {
    }

    /// <summary>The node's string-value converted to a number (XPath <c>number()</c>).</summary>
    public virtual double GetNumberValue(XPathNode node) => Expr.ParseNumber(GetStringValue(node));

    public void SortAndDeduplicate(List<XPathNode> nodes)
    {
        if (nodes.Count < 2)
        {
            return;
        }

        nodes.Sort(Compare);
        int write = 1;
        for (int read = 1; read < nodes.Count; read++)
        {
            if (!nodes[read].Equals(nodes[write - 1]))
            {
                nodes[write++] = nodes[read];
            }
        }

        nodes.RemoveRange(write, nodes.Count - write);
    }
}

/// <summary>The mutable DOM. A tree without an <see cref="XmlDocumentNode"/> gets a virtual root above its top node.</summary>
/// <remarks>
/// Evaluation only reads the tree. An element's single text run that has not been turned into an
/// <see cref="XmlTextNode"/> yet (<see cref="XmlElementNode.PendingText"/>) is represented as a text node with
/// <see cref="PendingTextIndex"/>, so it is never materialized during evaluation.
/// </remarks>
internal sealed class MutableXPathModel : XPathModel
{
    /// <summary>Marks the pending text run of the element in <see cref="XPathNode.Owner"/>.</summary>
    public const int PendingTextIndex = -2;

    private Dictionary<XmlNode, int>? _order;

    public static XPathNode FromNode(XmlNode node) => node switch
    {
        XmlDocumentNode => new XPathNode(XPathNodeType.Root, node, -1),
        XmlElementNode => new XPathNode(XPathNodeType.Element, node, -1),
        XmlTextNode or XmlCDataNode => new XPathNode(XPathNodeType.Text, node, -1),
        XmlCommentNode => new XPathNode(XPathNodeType.Comment, node, -1),
        XmlProcessingInstructionNode => new XPathNode(XPathNodeType.ProcessingInstruction, node, -1),
        _ => throw new XPathException($"A node of kind '{node.Kind}' cannot be used as an XPath context node."),
    };

    public override XPathNode GetRoot(XPathNode node)
    {
        XmlNode top = ((XmlNode)node.Owner).Root;
        return new XPathNode(XPathNodeType.Root, top, -1);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<XmlElementNode, object> s_attributeHolders = new();

    /// <summary>
    /// A parentless attribute node (XSLT 2.0+ constructs them): kept on a hidden holder element, which the model does not
    /// report as its parent.
    /// </summary>
    public static XPathNode DetachedAttribute(string prefix, string localName, string namespaceUri, string value)
    {
        var holder = new XmlElementNode("attribute-holder");
        if (namespaceUri.Length == 0)
        {
            holder.SetAttribute(localName, value);
        }
        else
        {
            if (prefix.Length == 0 || prefix == "xmlns")
            {
                prefix = "ns0";
            }

            if (prefix != "xml")
            {
                holder.SetAttribute("xmlns:" + prefix, namespaceUri);
            }

            holder.SetAttribute(prefix + ":" + localName, value);
        }

        s_attributeHolders.Add(holder, holder);
        return new XPathNode(XPathNodeType.Attribute, holder, holder.Attributes.Count - 1);
    }

    /// <summary>Whether an attribute node is a parentless one (<see cref="DetachedAttribute"/>).</summary>
    public static bool IsDetachedAttribute(XPathNode node) =>
        node.Type == XPathNodeType.Attribute && node.Owner is XmlElementNode holder && s_attributeHolders.TryGetValue(holder, out _);

    public override bool TryGetParent(XPathNode node, out XPathNode parent)
    {
        var owner = (XmlNode)node.Owner;
        switch (node.Type)
        {
            case XPathNodeType.Root:
                parent = default;
                return false;
            case XPathNodeType.Attribute when IsDetachedAttribute(node):
                parent = default;
                return false;
            case XPathNodeType.Attribute:
            case XPathNodeType.Text when node.Index == PendingTextIndex:
                parent = new XPathNode(XPathNodeType.Element, owner, -1);
                return true;
        }

        if (owner.Parent is { } p)
        {
            parent = FromNode(p);
            return true;
        }

        // The top node of a detached tree: its parent is the virtual root.
        parent = new XPathNode(XPathNodeType.Root, owner, -1);
        return true;
    }

    public override void AddChildren(XPathNode node, List<XPathNode> result)
    {
        switch (node.Type)
        {
            case XPathNodeType.Root when node.Owner is XmlDocumentNode document:
                XmlNodeCollection top = document.ChildNodes;
                for (int i = 0; i < top.Count; i++)
                {
                    // Text at the top level: a tree built in code (an XSLT result tree fragment); parsed documents have none.
                    XmlNode child = top[i];
                    if (child is XmlElementNode or XmlCommentNode or XmlProcessingInstructionNode or XmlTextNode or XmlCDataNode)
                    {
                        result.Add(FromNode(child));
                    }
                }

                break;
            case XPathNodeType.Root:
                result.Add(FromNode((XmlNode)node.Owner)); // virtual root of a detached tree
                break;
            case XPathNodeType.Element:
                var element = (XmlElementNode)node.Owner;
                if (element.PendingText is not null)
                {
                    result.Add(new XPathNode(XPathNodeType.Text, element, PendingTextIndex));
                }
                else if (element.ExistingChildNodes is { } children)
                {
                    for (int i = 0; i < children.Count; i++)
                    {
                        result.Add(FromNode(children[i]));
                    }
                }

                break;
        }
    }

    /// <summary>An element's matching children, tested as they are found (no list of all children first).</summary>
    public override void AddChildren(XPathNode node, NodeTest test, List<XPathNode> result)
    {
        if (node.Type != XPathNodeType.Element)
        {
            base.AddChildren(node, test, result);
            return;
        }

        AddMatchingChildren((XmlElementNode)node.Owner, test, result);
    }

    private void AddMatchingChildren(XmlElementNode element, NodeTest test, List<XPathNode> result)
    {
        if (element.PendingText is not null)
        {
            var text = new XPathNode(XPathNodeType.Text, element, PendingTextIndex);
            if (test.Matches(text, this))
            {
                result.Add(text);
            }
        }
        else if (element.ExistingChildNodes is { } children)
        {
            for (int i = 0; i < children.Count; i++)
            {
                XPathNode child = FromNode(children[i]);
                if (test.Matches(child, this))
                {
                    result.Add(child);
                }
            }
        }
    }

    /// <summary>A pre-order walk over the nodes themselves (one stack, no list of children per element).</summary>
    public override void AddDescendants(XPathNode node, NodeTest test, List<XPathNode> result)
    {
        if (node.Type is not (XPathNodeType.Root or XPathNodeType.Element))
        {
            return;
        }

        var stack = new Stack<XmlNode>();
        if (node.Type == XPathNodeType.Element)
        {
            PushChildren((XmlElementNode)node.Owner, test, result, stack);
        }
        else
        {
            var children = new List<XPathNode>();
            AddChildren(node, children); // the root: the document's top-level nodes, or the top node of a detached tree
            for (int i = children.Count - 1; i >= 0; i--)
            {
                stack.Push((XmlNode)children[i].Owner);
            }
        }

        while (stack.Count > 0)
        {
            XmlNode current = stack.Pop();
            XPathNode currentNode = FromNode(current);
            if (test.Matches(currentNode, this))
            {
                result.Add(currentNode);
            }

            if (current is XmlElementNode element)
            {
                PushChildren(element, test, result, stack);
            }
        }
    }

    /// <summary>Pushes the element's children in reverse; a pending text run (its only child) is tested at once, which is its place in document order.</summary>
    private void PushChildren(XmlElementNode element, NodeTest test, List<XPathNode> result, Stack<XmlNode> stack)
    {
        if (element.PendingText is not null)
        {
            var text = new XPathNode(XPathNodeType.Text, element, PendingTextIndex);
            if (test.Matches(text, this))
            {
                result.Add(text);
            }
        }
        else if (element.ExistingChildNodes is { } children)
        {
            for (int i = children.Count - 1; i >= 0; i--)
            {
                stack.Push(children[i]);
            }
        }
    }

    public override void AddAttributes(XPathNode node, List<XPathNode> result)
    {
        if (node.Type != XPathNodeType.Element || ((XmlElementNode)node.Owner).ExistingAttributes is not { } attributes)
        {
            return;
        }

        for (int i = 0; i < attributes.Count; i++)
        {
            if (!IsNamespaceDeclaration(attributes.GetAt(i).Key))
            {
                result.Add(new XPathNode(XPathNodeType.Attribute, node.Owner, i));
            }
        }
    }

    internal static bool IsNamespaceDeclaration(string name) => name == "xmlns" || name.StartsWith("xmlns:", StringComparison.Ordinal);

    public override string GetLocalName(XPathNode node)
    {
        string name = GetName(node);
        int colon = name.IndexOf(':');
        return node.Type is XPathNodeType.Element or XPathNodeType.Attribute && colon >= 0 ? name.Substring(colon + 1) : name;
    }

    public override bool LocalNameEquals(XPathNode node, NodeTest test)
    {
        if (node.Type is not (XPathNodeType.Element or XPathNodeType.Attribute))
        {
            return base.LocalNameEquals(node, test);
        }

        string name = GetName(node);
        int colon = name.IndexOf(':');
        return name.AsSpan(colon + 1).SequenceEqual(test.LocalName.AsSpan());
    }

    public override string GetNamespaceUri(XPathNode node)
    {
        switch (node.Type)
        {
            case XPathNodeType.Element:
                return ((XmlElementNode)node.Owner).GetNamespaceUri();
            case XPathNodeType.Attribute:
                string name = GetName(node);
                int colon = name.IndexOf(':');
                return colon < 0 ? string.Empty : ((XmlElementNode)node.Owner).LookupNamespace(name.Substring(0, colon)) ?? string.Empty;
            default:
                return string.Empty;
        }
    }

    public override string GetName(XPathNode node) => node.Type switch
    {
        XPathNodeType.Element => ((XmlElementNode)node.Owner).Name,
        XPathNodeType.Attribute => ((XmlElementNode)node.Owner).ExistingAttributes!.GetAt(node.Index).Key,
        XPathNodeType.ProcessingInstruction => ((XmlProcessingInstructionNode)node.Owner).Target,
        _ => string.Empty,
    };

    public override string GetStringValue(XPathNode node) => node.Type switch
    {
        XPathNodeType.Attribute => ((XmlElementNode)node.Owner).ExistingAttributes!.GetAt(node.Index).Value,
        XPathNodeType.Root when node.Owner is XmlDocumentNode document => DocumentText(document),
        _ => ((XmlNode)node.Owner).GetText(),
    };

    /// <summary>The text of every top-level element and text node (a document has one element; a tree built in code may have more, and text).</summary>
    private static string DocumentText(XmlDocumentNode document)
    {
        XmlNodeCollection top = document.ChildNodes;
        string? single = null;
        StringBuilder? builder = null;
        for (int i = 0; i < top.Count; i++)
        {
            if (top[i] is XmlElementNode or XmlTextNode or XmlCDataNode)
            {
                string text = top[i].GetText();
                if (single is null)
                {
                    single = text;
                }
                else
                {
                    (builder ??= new StringBuilder(single)).Append(text);
                }
            }
        }

        return builder?.ToString() ?? single ?? string.Empty;
    }

    public override void AddNamespaceDeclarations(XPathNode node, List<KeyValuePair<string, string>> result)
    {
        if (node.Type != XPathNodeType.Element || ((XmlElementNode)node.Owner).ExistingAttributes is not { } attributes)
        {
            return;
        }

        for (int i = 0; i < attributes.Count; i++)
        {
            KeyValuePair<string, string> attribute = attributes.GetAt(i);
            if (IsNamespaceDeclaration(attribute.Key))
            {
                result.Add(new KeyValuePair<string, string>(attribute.Key.Length == 5 ? string.Empty : attribute.Key.Substring(6), attribute.Value));
            }
        }
    }

    public override int Compare(XPathNode x, XPathNode y)
    {
        if (x.Equals(y))
        {
            return 0;
        }

        int c = GetOrder(x).CompareTo(GetOrder(y));
        if (c != 0)
        {
            return c;
        }

        // Same owner: the element (or root) comes first, then its attributes in order, then its pending text run.
        c = SubOrder(x).CompareTo(SubOrder(y));
        return c != 0 ? c : x.Type.CompareTo(y.Type); // virtual root (Root) before the top node
    }

    private static int SubOrder(XPathNode node) => node.Type switch
    {
        XPathNodeType.Attribute => node.Index,
        XPathNodeType.Text when node.Index == PendingTextIndex => int.MaxValue,
        _ => -1,
    };

    private int GetOrder(XPathNode node)
    {
        if (_order is null)
        {
            // Number the whole tree once in document order.
            _order = new Dictionary<XmlNode, int>(ReferenceEqualityComparer.Instance);
            int next = 0;
            var stack = new Stack<XmlNode>();
            stack.Push(((XmlNode)node.Owner).Root);
            while (stack.Count > 0)
            {
                XmlNode current = stack.Pop();
                _order[current] = next++;
                IList<XmlNode>? children = current switch
                {
                    XmlDocumentNode d => d.ChildNodes,
                    XmlElementNode e => e.ExistingChildNodes, // a pending text run is ordered by SubOrder
                    _ => null,
                };

                if (children is not null)
                {
                    for (int i = children.Count - 1; i >= 0; i--)
                    {
                        stack.Push(children[i]);
                    }
                }
            }
        }

        if (_order.TryGetValue((XmlNode)node.Owner, out int order))
        {
            return order;
        }

        // A node of another tree (XSLT: several trees in one evaluation): that tree is numbered after the ones before,
        // so trees are ordered by when they were first compared.
        XmlNode root = ((XmlNode)node.Owner).Root;
        if (_order.ContainsKey(root))
        {
            return -1; // added to a numbered tree after it was numbered
        }

        int nextOrder = _order.Count;
        var pending = new Stack<XmlNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            XmlNode current = pending.Pop();
            _order[current] = nextOrder++;
            IList<XmlNode>? children = current switch
            {
                XmlDocumentNode d => d.ChildNodes,
                XmlElementNode e => e.ExistingChildNodes,
                _ => null,
            };

            if (children is not null)
            {
                for (int i = children.Count - 1; i >= 0; i--)
                {
                    pending.Push(children[i]);
                }
            }
        }

        return _order.TryGetValue((XmlNode)node.Owner, out order) ? order : -1;
    }

    private sealed class ReferenceEqualityComparer : IEqualityComparer<XmlNode>
    {
        public static readonly ReferenceEqualityComparer Instance = new();

        public bool Equals(XmlNode? x, XmlNode? y) => ReferenceEquals(x, y);

        public int GetHashCode(XmlNode obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }
}

/// <summary>The read-only DOM: rows are in document order, so the row index is the document order.</summary>
internal sealed class ReadOnlyXPathModel : XPathModel
{
    public static readonly ReadOnlyXPathModel Instance = new();

    public static XPathNode FromElement(XmlElement element) => element.NodeKind switch
    {
        XmlNodeKind.Element => new XPathNode(XPathNodeType.Element, element.Document, element.Index),
        XmlNodeKind.Text or XmlNodeKind.CData => new XPathNode(XPathNodeType.Text, element.Document, element.Index),
        XmlNodeKind.Comment => new XPathNode(XPathNodeType.Comment, element.Document, element.Index),
        XmlNodeKind.ProcessingInstruction => new XPathNode(XPathNodeType.ProcessingInstruction, element.Document, element.Index),
        _ => throw new XPathException($"A node of kind '{element.NodeKind}' cannot be used as an XPath context node."),
    };

    public static XPathNode RootOf(XmlDocument document) => new(XPathNodeType.Root, document, -1);

    private static XmlDocument Doc(XPathNode node) => (XmlDocument)node.Owner;

    public override XPathNode GetRoot(XPathNode node) => RootOf(Doc(node));

    public override bool TryGetParent(XPathNode node, out XPathNode parent)
    {
        if (node.Type == XPathNodeType.Root)
        {
            parent = default;
            return false;
        }

        int index = Doc(node).GetRow(node.Index).Parent;
        parent = index < 0 ? RootOf(Doc(node)) : new XPathNode(XPathNodeType.Element, node.Owner, index);
        return true;
    }

    public override void AddChildren(XPathNode node, List<XPathNode> result)
    {
        XmlDocument document = Doc(node);
        int first;
        int end;
        if (node.Type == XPathNodeType.Root)
        {
            first = 0;
            end = document.RowCount;
        }
        else if (node.Type == XPathNodeType.Element)
        {
            ref readonly DbRow row = ref document.GetRow(node.Index);
            first = node.Index + 1 + row.AttributeCount;
            end = node.Index + 1 + row.SubtreeRows;
        }
        else
        {
            return;
        }

        for (int i = first; i < end;)
        {
            ref readonly DbRow row = ref document.GetRow(i);
            XPathNodeType? type = row.Kind switch
            {
                XmlNodeKind.Element => XPathNodeType.Element,
                XmlNodeKind.Text or XmlNodeKind.CData => XPathNodeType.Text,
                XmlNodeKind.Comment => XPathNodeType.Comment,
                XmlNodeKind.ProcessingInstruction => XPathNodeType.ProcessingInstruction,
                _ => null, // XML declaration, DOCTYPE
            };

            if (type is not null)
            {
                result.Add(new XPathNode(type.Value, document, i));
            }

            i += 1 + (row.Kind == XmlNodeKind.Element ? row.SubtreeRows : 0);
        }
    }

    public override void AddAttributes(XPathNode node, List<XPathNode> result)
    {
        if (node.Type != XPathNodeType.Element)
        {
            return;
        }

        XmlDocument document = Doc(node);
        int last = node.Index + document.GetRow(node.Index).AttributeCount;
        for (int a = node.Index + 1; a <= last; a++)
        {
            ReadOnlySpan<byte> name = document.GetNameSpan(a);
            bool isDeclaration = name.Length >= 5 && name.Slice(0, 5).SequenceEqual("xmlns"u8) && (name.Length == 5 || name[5] == (byte)':');
            if (!isDeclaration)
            {
                result.Add(new XPathNode(XPathNodeType.Attribute, document, a));
            }
        }
    }

    public override string GetLocalName(XPathNode node) => node.Type switch
    {
        XPathNodeType.Element => ToElement(node).LocalName,
        XPathNodeType.Attribute => ToAttribute(node).LocalName,
        XPathNodeType.ProcessingInstruction => ToElement(node).Name,
        _ => string.Empty,
    };

    public override string GetNamespaceUri(XPathNode node) => node.Type switch
    {
        XPathNodeType.Element => ToElement(node).NamespaceUri,
        XPathNodeType.Attribute => ToAttribute(node).NamespaceUri,
        _ => string.Empty,
    };

    public override string GetName(XPathNode node) => node.Type switch
    {
        XPathNodeType.Element or XPathNodeType.ProcessingInstruction => ToElement(node).Name,
        XPathNodeType.Attribute => ToAttribute(node).Name,
        _ => string.Empty,
    };

    public override string GetStringValue(XPathNode node) => node.Type switch
    {
        XPathNodeType.Root => Doc(node).RootElement.GetString(),
        XPathNodeType.Attribute => ToAttribute(node).Value,
        _ => ToElement(node).GetString(),
    };

    public override int Compare(XPathNode x, XPathNode y) => x.Index.CompareTo(y.Index);

    public override void AddNamespaceDeclarations(XPathNode node, List<KeyValuePair<string, string>> result)
    {
        if (node.Type != XPathNodeType.Element)
        {
            return;
        }

        XmlDocument document = Doc(node);
        int last = node.Index + document.GetRow(node.Index).AttributeCount;
        for (int a = node.Index + 1; a <= last; a++)
        {
            ReadOnlySpan<byte> name = document.GetNameSpan(a);
            if (name.Length >= 5 && name.Slice(0, 5).SequenceEqual("xmlns"u8) && (name.Length == 5 || name[5] == (byte)':'))
            {
                XmlAttribute attribute = new(document, a, node.Index);
                result.Add(new KeyValuePair<string, string>(name.Length == 5 ? string.Empty : attribute.LocalName, attribute.Value));
            }
        }
    }

    /// <summary>The XPath node type of a row (null for rows that are not nodes: attributes, the XML declaration, DOCTYPE).</summary>
    private static XPathNodeType? NodeTypeOf(XmlNodeKind kind) => kind switch
    {
        XmlNodeKind.Element => XPathNodeType.Element,
        XmlNodeKind.Text or XmlNodeKind.CData => XPathNodeType.Text,
        XmlNodeKind.Comment => XPathNodeType.Comment,
        XmlNodeKind.ProcessingInstruction => XPathNodeType.ProcessingInstruction,
        _ => null,
    };

    public override void AddChildren(XPathNode node, NodeTest test, List<XPathNode> result)
    {
        XmlDocument document = Doc(node);
        int first;
        int end;
        if (node.Type == XPathNodeType.Root)
        {
            first = 0;
            end = document.RowCount;
        }
        else if (node.Type == XPathNodeType.Element)
        {
            ref readonly DbRow row = ref document.GetRow(node.Index);
            first = node.Index + 1 + row.AttributeCount;
            end = node.Index + 1 + row.SubtreeRows;
        }
        else
        {
            return;
        }

        for (int i = first; i < end;)
        {
            ref readonly DbRow row = ref document.GetRow(i);
            if (NodeTypeOf(row.Kind) is { } type)
            {
                var child = new XPathNode(type, document, i);
                if (test.Matches(child, this))
                {
                    result.Add(child);
                }
            }

            i += 1 + (row.Kind == XmlNodeKind.Element ? row.SubtreeRows : 0);
        }
    }

    /// <summary>The rows are in document order, so the descendants are the subtree's rows (attribute rows skipped).</summary>
    public override void AddDescendants(XPathNode node, NodeTest test, List<XPathNode> result)
    {
        XmlDocument document = Doc(node);
        int first;
        int end;
        if (node.Type == XPathNodeType.Root)
        {
            first = 0;
            end = document.RowCount;
        }
        else if (node.Type == XPathNodeType.Element)
        {
            ref readonly DbRow row = ref document.GetRow(node.Index);
            first = node.Index + 1 + row.AttributeCount;
            end = node.Index + 1 + row.SubtreeRows;
        }
        else
        {
            return;
        }

        for (int i = first; i < end; i++)
        {
            if (NodeTypeOf(document.GetRow(i).Kind) is { } type)
            {
                var descendant = new XPathNode(type, document, i);
                if (test.Matches(descendant, this))
                {
                    result.Add(descendant);
                }
            }
        }
    }

    public override bool Contains(XPathNode ancestor, XPathNode node)
    {
        if (!ReferenceEquals(ancestor.Owner, node.Owner))
        {
            return false;
        }

        return ancestor.Type switch
        {
            XPathNodeType.Root => node.Type != XPathNodeType.Root,
            XPathNodeType.Element => node.Index > ancestor.Index && node.Index <= ancestor.Index + Doc(ancestor).GetRow(ancestor.Index).SubtreeRows,
            _ => false,
        };
    }

    public override bool LocalNameEquals(XPathNode node, NodeTest test)
    {
        if (node.Type is not (XPathNodeType.Element or XPathNodeType.Attribute))
        {
            return base.LocalNameEquals(node, test);
        }

        ReadOnlySpan<byte> name = Doc(node).GetNameSpan(node.Index);
        int colon = name.IndexOf((byte)':');
        return name.Slice(colon + 1).SequenceEqual(test.LocalNameUtf8);
    }

    /// <summary>Integers (the common case: counts, quantities, ids) are read from the UTF-8 text without a string.</summary>
    public override double GetNumberValue(XPathNode node)
    {
        ReadOnlySpan<byte> text = node.Type switch
        {
            XPathNodeType.Element => ToElement(node).GetTextUtf8(),
            XPathNodeType.Attribute or XPathNodeType.Text => Doc(node).GetUnescapedValueSpan(node.Index),
            _ => default,
        };

        return node.Type != XPathNodeType.Root && TryParseInteger(text, out double value) ? value : base.GetNumberValue(node);
    }

    /// <summary>
    /// An optional '-' and at most 15 digits, between XPath whitespace: exactly the value <see cref="Expr.ParseNumber"/>
    /// gives. Anything else (fractions, '-0', more digits, other text) is left to it.
    /// </summary>
    private static bool TryParseInteger(ReadOnlySpan<byte> text, out double value)
    {
        value = 0;
        int start = 0;
        int end = text.Length;
        while (start < end && IsXPathWhitespace(text[start]))
        {
            start++;
        }

        while (end > start && IsXPathWhitespace(text[end - 1]))
        {
            end--;
        }

        bool negative = start < end && text[start] == (byte)'-';
        int digits = start + (negative ? 1 : 0);
        if (digits == end || end - digits > 15)
        {
            return false;
        }

        long number = 0;
        for (int i = digits; i < end; i++)
        {
            int digit = text[i] - '0';
            if ((uint)digit > 9)
            {
                return false;
            }

            number = (number * 10) + digit;
        }

        if (negative && number == 0)
        {
            return false;
        }

        value = negative ? -number : number;
        return true;
    }

    private static bool IsXPathWhitespace(byte b) => b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';

    public static XmlElement ToElement(XPathNode node) => new(Doc(node), node.Index);

    public static XmlAttribute ToAttribute(XPathNode node) => new(Doc(node), node.Index, Doc(node).GetRow(node.Index).Parent);
}
