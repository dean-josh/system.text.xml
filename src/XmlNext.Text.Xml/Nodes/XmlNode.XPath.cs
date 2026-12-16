using System.Collections.Generic;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.Nodes;

/// <summary>An attribute selected by XPath from the mutable DOM (attributes are not <see cref="XmlNode"/>s).</summary>
public readonly struct XmlNodeAttribute
{
    internal XmlNodeAttribute(XmlElementNode ownerElement, string name)
    {
        OwnerElement = ownerElement;
        Name = name;
    }

    /// <summary>Gets the element the attribute belongs to.</summary>
    public XmlElementNode OwnerElement { get; }

    /// <summary>Gets the qualified name of the attribute.</summary>
    public string Name { get; }

    /// <summary>Gets the local part of the name.</summary>
    public string LocalName => Name.IndexOf(':') is int colon and >= 0 ? Name.Substring(colon + 1) : Name;

    /// <summary>Gets the prefix (empty when unprefixed).</summary>
    public string Prefix => Name.IndexOf(':') is int colon and >= 0 ? Name.Substring(0, colon) : string.Empty;

    /// <summary>Gets the namespace URI (empty for unprefixed attributes).</summary>
    public string NamespaceUri => Prefix.Length == 0 ? string.Empty : OwnerElement.LookupNamespace(Prefix) ?? string.Empty;

    /// <summary>Gets the current value (set it with <c>SetAttribute</c> on <see cref="OwnerElement"/>).</summary>
    public string Value => OwnerElement.GetAttribute(Name) ?? string.Empty;

    public override string ToString() => $"{Name}=\"{Value}\"";
}

/// <summary>XPath 1.0 selection (<see cref="XPathExpression"/>).</summary>
public abstract partial class XmlNode
{
    /// <summary>
    /// Selects the nodes (elements, text, comments, processing instructions) matching <paramref name="xpath"/>, in document
    /// order, with this node as the context node. Counterpart of <c>System.Xml.XmlNode.SelectNodes</c>.
    /// </summary>
    /// <param name="xpath">An XPath 1.0 expression, e.g. <c>//Order[@id='2']/Line</c>.</param>
    /// <param name="namespaces">Prefix to namespace URI bindings for the prefixes used in <paramref name="xpath"/>.</param>
    /// <exception cref="XPathException">The expression is invalid, does not select nodes, or selects attributes (use <c>SelectAttributes</c>).</exception>
    public IReadOnlyList<XmlNode> SelectNodes(string xpath, IEnumerable<KeyValuePair<string, string>>? namespaces = null) =>
        SelectNodes(XPathExpression.Compile(xpath, namespaces));

    /// <summary>Selects the nodes matching a compiled expression, in document order.</summary>
    public IReadOnlyList<XmlNode> SelectNodes(XPathExpression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        NodeSet nodes = expression.SelectNodes(new MutableXPathModel(), MutableXPathModel.FromNode(this));
        var result = new List<XmlNode>(nodes.Count);
        foreach (XPathNode node in nodes)
        {
            result.Add(ToNode(node, expression));
        }

        return result;
    }

    /// <summary>Selects the first node (in document order) matching <paramref name="xpath"/>, or null.</summary>
    public XmlNode? SelectSingleNode(string xpath, IEnumerable<KeyValuePair<string, string>>? namespaces = null) =>
        SelectSingleNode(XPathExpression.Compile(xpath, namespaces));

    /// <summary>Selects the first node (in document order) matching a compiled expression, or null.</summary>
    public XmlNode? SelectSingleNode(XPathExpression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        NodeSet nodes = expression.SelectNodes(new MutableXPathModel(), MutableXPathModel.FromNode(this));
        return nodes.Count == 0 ? null : ToNode(nodes[0], expression);
    }

    /// <summary>Selects the attributes matching <paramref name="xpath"/> (e.g. <c>//Order/@id</c>), in document order.</summary>
    public IReadOnlyList<XmlNodeAttribute> SelectAttributes(string xpath, IEnumerable<KeyValuePair<string, string>>? namespaces = null) =>
        SelectAttributes(XPathExpression.Compile(xpath, namespaces));

    /// <summary>Selects the attributes matching a compiled expression, in document order.</summary>
    public IReadOnlyList<XmlNodeAttribute> SelectAttributes(XPathExpression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        var model = new MutableXPathModel();
        NodeSet nodes = expression.SelectNodes(model, MutableXPathModel.FromNode(this));
        var result = new List<XmlNodeAttribute>(nodes.Count);
        foreach (XPathNode node in nodes)
        {
            if (node.Type != XPathNodeType.Attribute)
            {
                throw new XPathException($"The expression '{expression}' selects nodes other than attributes; use SelectNodes.");
            }

            result.Add(new XmlNodeAttribute((XmlElementNode)node.Owner, model.GetName(node)));
        }

        return result;
    }

    /// <summary>
    /// Evaluates <paramref name="xpath"/>: the result is a <see cref="bool"/>, a <see cref="double"/>, a <see cref="string"/>,
    /// or for node-sets an <see cref="IReadOnlyList{T}"/> of <see cref="XmlNode"/> and <see cref="XmlNodeAttribute"/> items.
    /// Counterpart of <c>XPathNavigator.Evaluate</c>.
    /// </summary>
    public object Evaluate(string xpath, IEnumerable<KeyValuePair<string, string>>? namespaces = null) =>
        Evaluate(XPathExpression.Compile(xpath, namespaces));

    /// <summary>Evaluates a compiled expression (see <c>Evaluate(string, ...)</c>).</summary>
    public object Evaluate(XPathExpression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        var model = new MutableXPathModel();
        object value = expression.Evaluate(model, MutableXPathModel.FromNode(this));
        if (value is not NodeSet nodes)
        {
            return value;
        }

        var result = new List<object>(nodes.Count);
        foreach (XPathNode node in nodes)
        {
            result.Add(node.Type == XPathNodeType.Attribute
                ? new XmlNodeAttribute((XmlElementNode)node.Owner, model.GetName(node))
                : (object)ToNode(node, expression));
        }

        return result;
    }

    private static XmlNode ToNode(XPathNode node, XPathExpression expression) => node.Type switch
    {
        XPathNodeType.Attribute => throw new XPathException($"The expression '{expression}' selects attributes; use SelectAttributes or Evaluate."),
        XPathNodeType.Root when node.Owner is not XmlDocumentNode =>
            throw new XPathException($"The expression '{expression}' selects the root of a tree that has no XmlDocumentNode, which is not a node; select '/*' for the top element."),
        // A pending text run becomes a real text node only when it is returned to the caller.
        XPathNodeType.Text when node.Index == MutableXPathModel.PendingTextIndex => ((XmlElementNode)node.Owner).ChildNodes[0],
        _ => (XmlNode)node.Owner,
    };
}
