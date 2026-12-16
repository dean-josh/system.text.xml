using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>Covers XPath 1.0 selection and evaluation on both DOMs.</summary>
[TestClass]
public class XPathTests
{
    private const string OrdersXml =
        """<Orders xmlns:x="urn:x"><Order id="1" date="2024-01-01"><Line sku="A" qty="2">10.5</Line><Line sku="B" qty="1">4</Line></Order><!-- note --><Order id="2"><Line sku="C" qty="5">1</Line><x:Note xml:lang="en-GB">hi</x:Note></Order></Orders>""";

    private static readonly Dictionary<string, string> s_x = new() { ["x"] = "urn:x" };

    private static XmlElementNode Mutable() => XmlNode.Parse(OrdersXml);

    private static List<string> Skus(IEnumerable<XmlNode> nodes) => nodes.Select(n => ((XmlElementNode)n).GetAttribute("sku")!).ToList();

    private static List<string> Skus(IEnumerable<XmlElement> nodes) => nodes.Select(n => n.GetAttribute("sku")!).ToList();

    // ------------------------------------------------------------------ location paths (mutable DOM)

    [TestMethod]
    public void SelectsWithAbsoluteAndRelativePaths()
    {
        XmlElementNode root = Mutable();

        Assert.HasCount(3, root.SelectNodes("//Line"));
        Assert.AreSequenceEqual(["C"], Skus(root.SelectNodes("/Orders/Order[@id='2']/Line")));
        Assert.AreSequenceEqual(["B"], Skus(root.SelectNodes("Order[1]/Line[last()]")));
        Assert.AreSequenceEqual(["A", "C"], Skus(root.SelectNodes("//Line[@qty > 1]")));
        Assert.AreSequenceEqual(["B", "C"], Skus(root.SelectNodes("//Line[position() = last()]")));
        Assert.AreEqual("Orders", ((XmlElementNode)root.SelectSingleNode("/*")!).Name);
        Assert.IsNull(root.SelectSingleNode("//Missing"));

        // Relative to a nested context node, and '..'.
        XmlNode lineC = root.SelectSingleNode("//Line[@sku='C']")!;
        Assert.AreEqual("2", ((XmlElementNode)lineC.SelectSingleNode("..")!).GetAttribute("id"));
        Assert.AreSequenceEqual(["C"], Skus(lineC.SelectNodes("self::Line")));
    }

    [TestMethod]
    public void PositionalPredicatesFollowXPathRules()
    {
        XmlElementNode root = Mutable();

        Assert.AreSequenceEqual(["B"], Skus(root.SelectNodes("//Line[2]")));          // 2nd Line child of each Order
        Assert.AreSequenceEqual(["B"], Skus(root.SelectNodes("(//Line)[2]")));        // 2nd Line in the document
        Assert.AreSequenceEqual(["C"], Skus(root.SelectNodes("(//Line)[last()]")));

        // Reverse axes count from the context node outwards.
        Assert.AreEqual("Order", ((XmlElementNode)root.SelectSingleNode("//Line[@sku='C']/ancestor::*[1]")!).Name);
        Assert.AreSequenceEqual(["Orders", "Order"], root.SelectNodes("//Line[@sku='C']/ancestor::*").Select(n => ((XmlElementNode)n).Name).ToList());
    }

    [TestMethod]
    public void SupportsAllAxes()
    {
        XmlElementNode root = Mutable();

        Assert.AreSequenceEqual(["A"], Skus(root.SelectNodes("//Line[@sku='B']/preceding-sibling::Line")));
        Assert.AreSequenceEqual(["B"], Skus(root.SelectNodes("//Line[@sku='A']/following-sibling::*")));
        Assert.AreSequenceEqual(["C"], Skus(root.SelectNodes("//Line[@sku='B']/following::Line")));
        Assert.AreSequenceEqual(["A", "B", "C"], Skus(root.SelectNodes("//x:Note/preceding::Line", s_x)));
        Assert.AreSequenceEqual(["A", "B", "C"], Skus(root.SelectNodes("descendant::Line")));
        Assert.HasCount(7, root.SelectNodes("descendant-or-self::*"));
        Assert.HasCount(2, root.SelectNodes("//Line[@sku='A']/ancestor-or-self::Order | //Line[@sku='C']/parent::Order"));
        Assert.HasCount(2, root.SelectAttributes("//Line[@sku='A']/attribute::*"));
        Assert.ThrowsExactly<XPathException>(() => XPathExpression.Compile("namespace::*"));
    }

    [TestMethod]
    public void NodeTypeTestsAndUnions()
    {
        XmlElementNode root = Mutable();

        Assert.IsInstanceOfType<XmlCommentNode>(root.SelectSingleNode("/Orders/comment()"));
        Assert.AreEqual("10.5", ((XmlTextNode)root.SelectSingleNode("//Line[@sku='A']/text()")!).Value);
        Assert.HasCount(3, root.SelectNodes("/Orders/node()"));

        // Results are in document order: Line A comes before Order 2.
        IReadOnlyList<XmlNode> union = root.SelectNodes("//Order[@id='2'] | //Line[@sku='A']");
        Assert.AreSequenceEqual(["Line", "Order"], union.Select(n => ((XmlElementNode)n).Name).ToList());
    }

    [TestMethod]
    public void NamespacesAreMatchedByUri()
    {
        XmlElementNode root = Mutable();

        Assert.HasCount(1, root.SelectNodes("//x:Note", s_x));
        Assert.HasCount(1, root.SelectNodes("//y:*", new Dictionary<string, string> { ["y"] = "urn:x" })); // the prefix in the document does not matter
        Assert.IsEmpty(root.SelectNodes("//Note"));                                                         // unprefixed = no namespace
        Assert.HasCount(1, root.SelectNodes("//*[local-name() = 'Note']"));
        Assert.HasCount(1, root.SelectNodes("//*[lang('en')]"));
        Assert.ThrowsExactly<XPathException>(() => root.SelectNodes("//x:Note"));                            // unknown prefix
    }

    [TestMethod]
    public void SelectsAttributes()
    {
        XmlElementNode root = Mutable();

        IReadOnlyList<XmlNodeAttribute> skus = root.SelectAttributes("//Line/@sku");
        Assert.AreSequenceEqual(["A", "B", "C"], skus.Select(a => a.Value).ToList());
        Assert.AreEqual("Line", skus[0].OwnerElement.Name);

        // Namespace declarations are not attributes in XPath.
        Assert.IsEmpty(root.SelectAttributes("/Orders/@*"));
        Assert.AreEqual("http://www.w3.org/XML/1998/namespace", root.SelectAttributes("//@xml:lang")[0].NamespaceUri);

        Assert.ThrowsExactly<XPathException>(() => root.SelectNodes("//@sku"));
        Assert.ThrowsExactly<XPathException>(() => root.SelectAttributes("//Line"));
    }

    // ------------------------------------------------------------------ expressions and functions

    [TestMethod]
    public void EvaluatesNumbersStringsAndBooleans()
    {
        XmlElementNode root = Mutable();

        Assert.AreEqual(3.0, root.Evaluate("count(//Line)"));
        Assert.AreEqual(15.5, root.Evaluate("sum(//Line)"));
        Assert.AreEqual("2", root.Evaluate("string(//Order[2]/@id)"));
        Assert.AreEqual(true, root.Evaluate("//Line[@sku='C'] and not(//Line[@sku='Z'])"));
        Assert.AreEqual(6.0, root.Evaluate("2*3"));
        Assert.AreEqual(1.0, root.Evaluate("7 mod 3"));
        Assert.AreEqual(-1.0, root.Evaluate("-7 mod 3"));
        Assert.AreEqual(2.5, root.Evaluate("5 div 2"));
        Assert.AreEqual("Infinity", root.Evaluate("string(1 div 0)"));
        Assert.AreEqual("3", root.Evaluate("string(6 div 2)"));
        Assert.AreEqual("0.5", root.Evaluate("string(0.5)"));
        Assert.IsTrue(double.IsNaN((double)root.Evaluate("number('x')")));

        // Node-set results.
        var ids = (IReadOnlyList<object>)root.Evaluate("//Order/@id");
        Assert.HasCount(2, ids);
        Assert.AreEqual("1", ((XmlNodeAttribute)ids[0]).Value);
    }

    [TestMethod]
    public void CoreFunctionLibrary()
    {
        XmlElementNode root = Mutable();

        Assert.AreEqual("ab-c", root.Evaluate("concat('a', 'b', '-', 'c')"));
        Assert.AreEqual("234", root.Evaluate("substring('12345', 1.5, 2.6)"));
        Assert.AreEqual("12", root.Evaluate("substring('12345', 0, 3)"));
        Assert.AreEqual("345", root.Evaluate("substring('12345', 3)"));
        Assert.AreEqual("BAr", root.Evaluate("translate('bar', 'abc', 'ABC')"));
        Assert.AreEqual("a b", root.Evaluate("normalize-space('  a \n b  ')"));
        Assert.AreEqual("1999", root.Evaluate("substring-before('1999/04/01', '/')"));
        Assert.AreEqual("04/01", root.Evaluate("substring-after('1999/04/01', '/')"));
        Assert.AreEqual(true, root.Evaluate("starts-with('abc', 'ab')"));
        Assert.AreEqual(true, root.Evaluate("contains('abc', 'bc')"));
        Assert.AreEqual(3.0, root.Evaluate("string-length('abc')"));
        Assert.AreEqual(3.0, root.Evaluate("round(2.5)"));
        Assert.AreEqual(-2.0, root.Evaluate("round(-2.5)"));
        Assert.AreEqual(2.0, root.Evaluate("floor(2.7)"));
        Assert.AreEqual(3.0, root.Evaluate("ceiling(2.1)"));
        Assert.AreEqual(false, root.Evaluate("boolean('')"));
        Assert.AreEqual("x:Note", root.Evaluate("name(//x:Note)", s_x));
        Assert.AreEqual("Note", root.Evaluate("local-name(//x:Note)", s_x));
        Assert.AreEqual("urn:x", root.Evaluate("namespace-uri(//x:Note)", s_x));
        Assert.IsEmpty((IReadOnlyList<object>)root.Evaluate("id('a')"));
    }

    [TestMethod]
    public void NumbersAndCharactersFollowTheSpec()
    {
        XmlElementNode root = Mutable();

        // No exponent notation and no lost digits.
        Assert.AreEqual("1234567890123456", root.Evaluate("string(1234567890123456)"));
        Assert.AreEqual("0.0000001", root.Evaluate("string(0.0000001)"));
        Assert.AreEqual("-0.5", root.Evaluate("string(-0.5)"));

        // round() is exact where floor(x + 0.5) is not.
        Assert.AreEqual(0.0, root.Evaluate("round(0.49999999999999994)"));

        // A character outside the BMP (a surrogate pair) counts once.
        Assert.AreEqual(2.0, root.Evaluate("string-length('\U0001F600a')"));
        Assert.AreEqual("ab", root.Evaluate("substring('\U0001F600ab', 2)"));
    }

    [TestMethod]
    public void EvaluationDoesNotModifyTheTree()
    {
        // A parsed leaf keeps its text as a pending string; XPath must not turn it into a node while reading.
        XmlElementNode root = XmlNode.Parse("<r><a>1</a><a>2</a></r>");
        Assert.AreEqual(3.0, root.Evaluate("sum(//a/text())"));
        Assert.AreEqual(2.0, root.Evaluate("count(//text())"));
        Assert.IsTrue(XmlNode.DeepEquals(root, XmlNode.Parse("<r><a>1</a><a>2</a></r>")));
        Assert.AreEqual("/r/a[2]/text()", root.SelectNodes("//text()")[1].GetPath());
    }

    [TestMethod]
    public void ComparisonsFollowNodeSetRules()
    {
        XmlElementNode root = Mutable();

        // node-set = node-set: true when any pair of string values is equal.
        Assert.AreEqual("2", ((XmlElementNode)root.SelectSingleNode("//Order[Line/@sku = //Line[@qty='5']/@sku]")!).GetAttribute("id"));
        Assert.HasCount(1, root.SelectNodes("//Line[@qty * 2 = 10]"));
        Assert.AreEqual(true, root.Evaluate("//Line = 4"));          // some Line has the value 4
        Assert.AreEqual(true, root.Evaluate("//Line != 4"));         // and some does not
        Assert.AreEqual(true, root.Evaluate("//Missing = false()"));  // empty node-set converts to false
    }

    [TestMethod]
    public void OperatorNamesAreRecognisedFromContext()
    {
        XmlElementNode root = XmlNode.Parse("<r><div>6</div><and>2</and><mod>4</mod></r>");

        Assert.AreEqual(3.0, root.Evaluate("div div and"));   // element 'div' divided by element 'and'
        Assert.AreEqual(2.0, root.Evaluate("mod mod 3 * 2"));  // (4 mod 3) * 2
        Assert.AreEqual(3.0, root.Evaluate("count(*)"));
    }

    [TestMethod]
    public void RootsAndDocuments()
    {
        XmlElementNode detached = Mutable();
        Assert.ThrowsExactly<XPathException>(() => detached.SelectNodes("/"));
        Assert.AreEqual("Orders", ((XmlElementNode)detached.SelectSingleNode("/*")!).Name);

        XmlDocumentNode document = XmlDocumentNode.Parse("<?xml version=\"1.0\"?>" + OrdersXml);
        Assert.AreSame(document, document.SelectSingleNode("/"));
        Assert.HasCount(3, document.SelectNodes("//Line"));
        Assert.AreSame(document, document.DocumentElement!.SelectSingleNode("/"));
    }

    [TestMethod]
    public void InvalidExpressionsThrow()
    {
        foreach (string bad in new[] { "//", "Line[", "Line]", "count(", "unknown()", "$var", "1 +", "'unterminated", "Line/", "@" })
        {
            Assert.ThrowsExactly<XPathException>(() => XPathExpression.Compile(bad), bad);
        }

        Assert.ThrowsExactly<XPathException>(() => Mutable().SelectNodes("count(//Line)"));
        Assert.ThrowsExactly<XPathException>(() => XPathExpression.Compile("substring('a')"));
    }

    // ------------------------------------------------------------------ read-only DOM

    [TestMethod]
    public void ReadOnlyDomSupportsTheSameExpressions()
    {
        using XmlDocument document = XmlDocument.Parse(OrdersXml);
        XPathExpression lines = XPathExpression.Compile("//Line");

        Assert.AreSequenceEqual(["A", "B", "C"], Skus(document.SelectNodes(lines)));
        Assert.AreSequenceEqual(["A", "B", "C"], Skus(document.RootElement.SelectNodes(lines)));
        Assert.AreSequenceEqual(["C"], Skus(document.RootElement.SelectNodes("Order[@id='2']/Line")));
        Assert.AreSequenceEqual(["B"], Skus(document.SelectNodes("(//Line)[2]")));
        Assert.AreEqual(3.0, document.Evaluate("count(//Line)"));
        Assert.AreEqual(15.5, document.Evaluate("sum(//Line)"));
        Assert.AreSequenceEqual(["A", "B", "C"], document.SelectAttributes("//Line/@sku").Select(a => a.Value).ToList());
        Assert.HasCount(1, document.SelectNodes("//x:Note", s_x));
        Assert.AreSequenceEqual(["A", "B", "C"], Skus(document.SelectNodes("//x:Note/preceding::Line", s_x)));
        Assert.AreEqual("Order", document.SelectSingleNode("//Line[@sku='C']/ancestor::*[1]")!.Value.Name);
        Assert.AreEqual("10.5", document.SelectSingleNode("//Line[@sku='A']/text()")!.Value.GetString());
        Assert.AreEqual(XmlNodeKind.Comment, document.SelectSingleNode("/Orders/comment()")!.Value.NodeKind);
        Assert.IsNull(document.SelectSingleNode("//Missing"));

        XmlElement lineC = document.SelectSingleNode("//Line[@sku='C']")!.Value;
        Assert.AreEqual("2", lineC.SelectSingleNode("..")!.Value.GetAttribute("id"));

        Assert.ThrowsExactly<XPathException>(() => document.SelectNodes("/"));
        Assert.ThrowsExactly<XPathException>(() => document.SelectNodes("//@sku"));
    }
}
