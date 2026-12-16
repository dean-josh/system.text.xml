using System.Collections.Generic;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.Xsl.Runtime;

/// <summary>
/// The trees of one transformation together: read-only documents (the input, <c>document()</c>) and mutable ones
/// (result tree fragments, mutable inputs). Documents are in a stable order: read-only ones by first use, then mutable ones.
/// </summary>
internal sealed class XsltModel : XPathModel
{
    private readonly MutableXPathModel _mutable = new();
    private readonly Dictionary<XmlDocument, int> _documents = new();

    private XPathModel For(XPathNode node) => node.Owner is XmlDocument ? ReadOnlyXPathModel.Instance : _mutable;

    public override XPathNode GetRoot(XPathNode node) => For(node).GetRoot(node);

    public override bool TryGetParent(XPathNode node, out XPathNode parent) => For(node).TryGetParent(node, out parent);

    public override void AddChildren(XPathNode node, List<XPathNode> result) => For(node).AddChildren(node, result);

    public override void AddChildren(XPathNode node, NodeTest test, List<XPathNode> result) => For(node).AddChildren(node, test, result);

    public override void AddDescendants(XPathNode node, NodeTest test, List<XPathNode> result) => For(node).AddDescendants(node, test, result);

    public override void AddAttributes(XPathNode node, List<XPathNode> result) => For(node).AddAttributes(node, result);

    public override void AddNamespaceDeclarations(XPathNode node, List<KeyValuePair<string, string>> result) => For(node).AddNamespaceDeclarations(node, result);

    public override string GetLocalName(XPathNode node) => For(node).GetLocalName(node);

    public override string GetNamespaceUri(XPathNode node) => For(node).GetNamespaceUri(node);

    public override string GetName(XPathNode node) => For(node).GetName(node);

    public override string GetStringValue(XPathNode node) => For(node).GetStringValue(node);

    public override bool LocalNameEquals(XPathNode node, NodeTest test) => For(node).LocalNameEquals(node, test);

    public override double GetNumberValue(XPathNode node) => For(node).GetNumberValue(node);

    public override bool Contains(XPathNode ancestor, XPathNode node) =>
        (ancestor.Owner is XmlDocument) == (node.Owner is XmlDocument) && For(node).Contains(ancestor, node);

    public override int Compare(XPathNode x, XPathNode y)
    {
        bool readOnlyX = x.Owner is XmlDocument;
        bool readOnlyY = y.Owner is XmlDocument;
        if (readOnlyX != readOnlyY)
        {
            return readOnlyX ? -1 : 1;
        }

        if (!readOnlyX)
        {
            return _mutable.Compare(x, y);
        }

        return ReferenceEquals(x.Owner, y.Owner)
            ? ReadOnlyXPathModel.Instance.Compare(x, y)
            : Number((XmlDocument)x.Owner).CompareTo(Number((XmlDocument)y.Owner));
    }

    private int Number(XmlDocument document)
    {
        if (!_documents.TryGetValue(document, out int number))
        {
            number = _documents.Count;
            _documents[document] = number;
        }

        return number;
    }

    /// <summary>A number for the document a node is in (for generate-id).</summary>
    public int DocumentNumber(XPathNode node)
    {
        if (node.Owner is XmlDocument document)
        {
            return Number(document);
        }

        return -1;
    }
}
