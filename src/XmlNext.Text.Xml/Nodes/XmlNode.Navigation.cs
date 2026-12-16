using System.Collections.Generic;
using System.Globalization;

namespace XmlNext.Text.Xml.Nodes;

public abstract partial class XmlNode
{
    // ------------------------------------------------------------------ siblings and ancestors

    /// <summary>Gets the node that follows this one in its parent, or null.</summary>
    public XmlNode? NextSibling
    {
        get
        {
            XmlNodeCollection? siblings = GetSiblings();
            if (siblings is null)
            {
                return null;
            }

            int index = siblings.IndexOf(this);
            return index + 1 < siblings.Count ? siblings[index + 1] : null;
        }
    }

    /// <summary>Gets the node that precedes this one in its parent, or null.</summary>
    public XmlNode? PreviousSibling
    {
        get
        {
            XmlNodeCollection? siblings = GetSiblings();
            if (siblings is null)
            {
                return null;
            }

            int index = siblings.IndexOf(this);
            return index > 0 ? siblings[index - 1] : null;
        }
    }

    /// <summary>Gets the ancestor elements, nearest first, optionally filtered by qualified name. Counterpart of LINQ to XML <c>Ancestors</c>.</summary>
    public IEnumerable<XmlElementNode> Ancestors(string? name = null)
    {
        for (XmlNode? node = Parent; node is not null; node = node.Parent)
        {
            if (node is XmlElementNode element && (name is null || element.Name == name))
            {
                yield return element;
            }
        }
    }

    /// <summary>Gets the following sibling nodes in document order.</summary>
    public IEnumerable<XmlNode> NodesAfterSelf()
    {
        XmlNodeCollection? siblings = GetSiblings();
        if (siblings is null)
        {
            yield break;
        }

        for (int i = siblings.IndexOf(this) + 1; i < siblings.Count; i++)
        {
            yield return siblings[i];
        }
    }

    /// <summary>Gets the following sibling elements, optionally filtered by qualified name.</summary>
    public IEnumerable<XmlElementNode> ElementsAfterSelf(string? name = null)
    {
        foreach (XmlNode node in NodesAfterSelf())
        {
            if (node is XmlElementNode element && (name is null || element.Name == name))
            {
                yield return element;
            }
        }
    }

    private XmlNodeCollection? GetSiblings() => Parent switch
    {
        XmlElementNode element => element.ChildNodes,
        XmlDocumentNode document => document.ChildNodes,
        _ => null,
    };

    // ------------------------------------------------------------------ editing

    /// <summary>Replaces this node in its parent with <paramref name="node"/>. Counterpart of <c>JsonNode.ReplaceWith</c>.</summary>
    /// <exception cref="InvalidOperationException">This node has no parent.</exception>
    public void ReplaceWith(XmlNode node)
    {
        ArgumentNullException.ThrowIfNull(node);

        XmlNodeCollection siblings = GetSiblings() ?? throw new InvalidOperationException("The node has no parent.");
        if (ReferenceEquals(node, this))
        {
            return;
        }

        siblings[siblings.IndexOf(this)] = node;
    }

    // ------------------------------------------------------------------ paths

    /// <summary>
    /// Gets an XPath location of this node from the root of its tree, e.g. <c>/Orders/Order[2]/Line[1]/text()</c>.
    /// A position (1-based) is added when the parent has more than one node with the same name or kind, so the path
    /// selects exactly this node. Counterpart of <c>JsonNode.GetPath</c>.
    /// </summary>
    public string GetPath()
    {
        if (Parent is null)
        {
            return this is XmlDocumentNode ? "/" : "/" + GetStep(this, null);
        }

        var steps = new List<string>();
        for (XmlNode node = this; node.Parent is not null; node = node.Parent)
        {
            steps.Add(GetStep(node, node.GetSiblings()));
        }

        XmlNode root = Root;
        if (root is not XmlDocumentNode)
        {
            steps.Add(GetStep(root, null));
        }

        var path = new StringBuilder();
        for (int i = steps.Count - 1; i >= 0; i--)
        {
            path.Append('/').Append(steps[i]);
        }

        return path.ToString();
    }

    private static string GetStep(XmlNode node, XmlNodeCollection? siblings)
    {
        string test = node switch
        {
            XmlElementNode element => element.Name,
            XmlTextNode or XmlCDataNode => "text()",
            XmlCommentNode => "comment()",
            XmlProcessingInstructionNode pi => "processing-instruction('" + pi.Target + "')",
            _ => "node()",
        };

        if (siblings is null)
        {
            return test;
        }

        int position = 0;
        int count = 0;
        foreach (XmlNode sibling in siblings)
        {
            if (MatchesStep(sibling, node))
            {
                count++;
                if (ReferenceEquals(sibling, node))
                {
                    position = count;
                }
            }
        }

        return count > 1 ? test + "[" + position.ToString(CultureInfo.InvariantCulture) + "]" : test;
    }

    private static bool MatchesStep(XmlNode candidate, XmlNode node) => (candidate, node) switch
    {
        (XmlElementNode a, XmlElementNode b) => a.Name == b.Name,
        (XmlTextNode or XmlCDataNode, XmlTextNode or XmlCDataNode) => true,
        (XmlCommentNode, XmlCommentNode) => true,
        (XmlProcessingInstructionNode a, XmlProcessingInstructionNode b) => a.Target == b.Target,
        _ => false,
    };

    // ------------------------------------------------------------------ equality

    /// <summary>
    /// Compares two nodes and their descendants. Counterpart of <c>JsonNode.DeepEquals</c>.
    /// </summary>
    /// <remarks>
    /// Elements are equal when their qualified names, attributes (in any order, namespace declarations included) and child
    /// nodes (in order) are equal. Text and CDATA are compared by kind and value; comments and processing instructions
    /// are compared too. The parent is ignored.
    /// </remarks>
    public static bool DeepEquals(XmlNode? node1, XmlNode? node2)
    {
        if (ReferenceEquals(node1, node2))
        {
            return true;
        }

        if (node1 is null || node2 is null || node1.Kind != node2.Kind)
        {
            return false;
        }

        switch (node1)
        {
            case XmlElementNode e1:
                return ElementsEqual(e1, (XmlElementNode)node2);
            case XmlDocumentNode d1:
                return SequenceEqual(d1.ChildNodes, ((XmlDocumentNode)node2).ChildNodes);
            case XmlTextNode t1:
                return t1.Value == ((XmlTextNode)node2).Value;
            case XmlCDataNode c1:
                return c1.Value == ((XmlCDataNode)node2).Value;
            case XmlCommentNode m1:
                return m1.Value == ((XmlCommentNode)node2).Value;
            case XmlProcessingInstructionNode p1:
                var p2 = (XmlProcessingInstructionNode)node2;
                return p1.Target == p2.Target && p1.Data == p2.Data;
            case XmlDeclarationNode x1:
                var x2 = (XmlDeclarationNode)node2;
                return x1.Version == x2.Version && x1.Encoding == x2.Encoding && x1.Standalone == x2.Standalone;
            case XmlDocumentTypeNode y1:
                var y2 = (XmlDocumentTypeNode)node2;
                return y1.Name == y2.Name && y1.PublicId == y2.PublicId && y1.SystemId == y2.SystemId && y1.InternalSubset == y2.InternalSubset;
            default:
                return false;
        }
    }

    private static bool ElementsEqual(XmlElementNode e1, XmlElementNode e2)
    {
        if (e1.Name != e2.Name)
        {
            return false;
        }

        XmlAttributeCollection? a1 = e1.ExistingAttributes;
        XmlAttributeCollection? a2 = e2.ExistingAttributes;
        int count1 = a1?.Count ?? 0;
        if (count1 != (a2?.Count ?? 0))
        {
            return false;
        }

        if (count1 > 0)
        {
            foreach (KeyValuePair<string, string> attribute in a1!)
            {
                if (!a2!.TryGetValue(attribute.Key, out string? other) || other != attribute.Value)
                {
                    return false;
                }
            }
        }

        // Read the children without materializing a pending text run.
        string? pending1 = e1.PendingText;
        string? pending2 = e2.PendingText;
        if (pending1 is not null || pending2 is not null)
        {
            return SingleTextEquals(pending1, e2, pending2) && SingleTextEquals(pending2, e1, pending1);
        }

        XmlNodeCollection? c1 = e1.ExistingChildNodes;
        XmlNodeCollection? c2 = e2.ExistingChildNodes;
        if ((c1?.Count ?? 0) == 0 || (c2?.Count ?? 0) == 0)
        {
            return (c1?.Count ?? 0) == (c2?.Count ?? 0);
        }

        return SequenceEqual(c1!, c2!);
    }

    /// <summary>One side holds pending text <paramref name="pending"/>: the other side must hold the same single text.</summary>
    private static bool SingleTextEquals(string? pending, XmlElementNode other, string? otherPending)
    {
        if (pending is null)
        {
            return true;
        }

        if (otherPending is not null)
        {
            return pending == otherPending;
        }

        XmlNodeCollection? children = other.ExistingChildNodes;
        return children is { Count: 1 } && children[0] is XmlTextNode text && text.Value == pending;
    }

    private static bool SequenceEqual(XmlNodeCollection c1, XmlNodeCollection c2)
    {
        if (c1.Count != c2.Count)
        {
            return false;
        }

        for (int i = 0; i < c1.Count; i++)
        {
            if (!DeepEquals(c1[i], c2[i]))
            {
                return false;
            }
        }

        return true;
    }
}
