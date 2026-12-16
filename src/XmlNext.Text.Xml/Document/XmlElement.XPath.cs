using System.Collections.Generic;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml;

/// <summary>XPath 1.0 selection over the read-only DOM, with this node as the context node.</summary>
public readonly partial struct XmlElement
{
    /// <summary>
    /// Selects the nodes (elements, text, comments, processing instructions) matching <paramref name="xpath"/>, in document order.
    /// </summary>
    /// <param name="xpath">An XPath 1.0 expression, e.g. <c>Order[@id='2']/Line</c>.</param>
    /// <param name="namespaces">Prefix to namespace URI bindings for the prefixes used in <paramref name="xpath"/>.</param>
    /// <exception cref="XPathException">The expression is invalid, does not select nodes, or selects attributes.</exception>
    public IReadOnlyList<XmlElement> SelectNodes(string xpath, IEnumerable<KeyValuePair<string, string>>? namespaces = null) =>
        SelectNodes(XPathExpression.Compile(xpath, namespaces));

    /// <summary>Selects the nodes matching a compiled expression, in document order.</summary>
    public IReadOnlyList<XmlElement> SelectNodes(XPathExpression expression) => ReadOnlyXPath.SelectNodes(ReadOnlyXPathModel.FromElement(this), expression);

    /// <summary>Selects the first node (in document order) matching <paramref name="xpath"/>, or null.</summary>
    public XmlElement? SelectSingleNode(string xpath, IEnumerable<KeyValuePair<string, string>>? namespaces = null) =>
        SelectSingleNode(XPathExpression.Compile(xpath, namespaces));

    /// <summary>Selects the first node (in document order) matching a compiled expression, or null.</summary>
    public XmlElement? SelectSingleNode(XPathExpression expression) => ReadOnlyXPath.SelectSingleNode(ReadOnlyXPathModel.FromElement(this), expression);

    /// <summary>Selects the attributes matching <paramref name="xpath"/> (e.g. <c>Line/@sku</c>), in document order.</summary>
    public IReadOnlyList<XmlAttribute> SelectAttributes(string xpath, IEnumerable<KeyValuePair<string, string>>? namespaces = null) =>
        SelectAttributes(XPathExpression.Compile(xpath, namespaces));

    /// <summary>Selects the attributes matching a compiled expression, in document order.</summary>
    public IReadOnlyList<XmlAttribute> SelectAttributes(XPathExpression expression) => ReadOnlyXPath.SelectAttributes(ReadOnlyXPathModel.FromElement(this), expression);

    /// <summary>
    /// Evaluates <paramref name="xpath"/>: the result is a <see cref="bool"/>, a <see cref="double"/>, a <see cref="string"/>,
    /// or for node-sets an <see cref="IReadOnlyList{T}"/> of boxed <see cref="XmlElement"/> and <see cref="XmlAttribute"/> items.
    /// </summary>
    public object Evaluate(string xpath, IEnumerable<KeyValuePair<string, string>>? namespaces = null) =>
        Evaluate(XPathExpression.Compile(xpath, namespaces));

    /// <summary>Evaluates a compiled expression.</summary>
    public object Evaluate(XPathExpression expression) => ReadOnlyXPath.Evaluate(ReadOnlyXPathModel.FromElement(this), expression);
}

/// <summary>XPath 1.0 selection over the read-only DOM, with the document root as the context node.</summary>
public sealed partial class XmlDocument
{
    /// <summary>Selects the nodes matching <paramref name="xpath"/> (e.g. <c>//Order/Line</c>), in document order.</summary>
    /// <exception cref="XPathException">The expression is invalid, does not select nodes, or selects attributes or the root.</exception>
    public IReadOnlyList<XmlElement> SelectNodes(string xpath, IEnumerable<KeyValuePair<string, string>>? namespaces = null) =>
        SelectNodes(XPathExpression.Compile(xpath, namespaces));

    /// <summary>Selects the nodes matching a compiled expression, in document order.</summary>
    public IReadOnlyList<XmlElement> SelectNodes(XPathExpression expression) => ReadOnlyXPath.SelectNodes(Root, expression);

    /// <summary>Selects the first node (in document order) matching <paramref name="xpath"/>, or null.</summary>
    public XmlElement? SelectSingleNode(string xpath, IEnumerable<KeyValuePair<string, string>>? namespaces = null) =>
        SelectSingleNode(XPathExpression.Compile(xpath, namespaces));

    /// <summary>Selects the first node (in document order) matching a compiled expression, or null.</summary>
    public XmlElement? SelectSingleNode(XPathExpression expression) => ReadOnlyXPath.SelectSingleNode(Root, expression);

    /// <summary>Selects the attributes matching <paramref name="xpath"/>, in document order.</summary>
    public IReadOnlyList<XmlAttribute> SelectAttributes(string xpath, IEnumerable<KeyValuePair<string, string>>? namespaces = null) =>
        SelectAttributes(XPathExpression.Compile(xpath, namespaces));

    /// <summary>Selects the attributes matching a compiled expression, in document order.</summary>
    public IReadOnlyList<XmlAttribute> SelectAttributes(XPathExpression expression) => ReadOnlyXPath.SelectAttributes(Root, expression);

    /// <summary>Evaluates <paramref name="xpath"/> (see <c>XmlElement.Evaluate</c>).</summary>
    public object Evaluate(string xpath, IEnumerable<KeyValuePair<string, string>>? namespaces = null) =>
        Evaluate(XPathExpression.Compile(xpath, namespaces));

    /// <summary>Evaluates a compiled expression.</summary>
    public object Evaluate(XPathExpression expression) => ReadOnlyXPath.Evaluate(Root, expression);

    private XPathNode Root
    {
        get
        {
            CheckNotDisposed();
            return ReadOnlyXPathModel.RootOf(this);
        }
    }
}

internal static class ReadOnlyXPath
{
    public static IReadOnlyList<XmlElement> SelectNodes(XPathNode context, XPathExpression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        NodeSet nodes = expression.SelectNodes(ReadOnlyXPathModel.Instance, context);
        var result = new List<XmlElement>(nodes.Count);
        foreach (XPathNode node in nodes)
        {
            result.Add(ToElement(node, expression));
        }

        return result;
    }

    public static XmlElement? SelectSingleNode(XPathNode context, XPathExpression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        NodeSet nodes = expression.SelectNodes(ReadOnlyXPathModel.Instance, context);
        return nodes.Count == 0 ? null : ToElement(nodes[0], expression);
    }

    public static IReadOnlyList<XmlAttribute> SelectAttributes(XPathNode context, XPathExpression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        NodeSet nodes = expression.SelectNodes(ReadOnlyXPathModel.Instance, context);
        var result = new List<XmlAttribute>(nodes.Count);
        foreach (XPathNode node in nodes)
        {
            if (node.Type != XPathNodeType.Attribute)
            {
                throw new XPathException($"The expression '{expression}' selects nodes other than attributes; use SelectNodes.");
            }

            result.Add(ReadOnlyXPathModel.ToAttribute(node));
        }

        return result;
    }

    public static object Evaluate(XPathNode context, XPathExpression expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        object value = expression.Evaluate(ReadOnlyXPathModel.Instance, context);
        if (value is not NodeSet nodes)
        {
            return value;
        }

        var result = new List<object>(nodes.Count);
        foreach (XPathNode node in nodes)
        {
            result.Add(node.Type == XPathNodeType.Attribute ? ReadOnlyXPathModel.ToAttribute(node) : (object)ToElement(node, expression));
        }

        return result;
    }

    private static XmlElement ToElement(XPathNode node, XPathExpression expression) => node.Type switch
    {
        XPathNodeType.Attribute => throw new XPathException($"The expression '{expression}' selects attributes; use SelectAttributes or Evaluate."),
        XPathNodeType.Root => throw new XPathException($"The expression '{expression}' selects the document root, which is not an XmlElement; select '/*' for the root element."),
        _ => ReadOnlyXPathModel.ToElement(node),
    };
}
