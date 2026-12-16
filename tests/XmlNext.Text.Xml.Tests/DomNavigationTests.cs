using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>Covers navigation, paths and deep equality on both DOMs.</summary>
[TestClass]
public class DomNavigationTests
{
    private const string OrdersXml = """<Orders xmlns:x="urn:x"><Order id="1"><Line>a</Line><Line>b</Line></Order><!-- c --><Order id="2"><Line>c</Line><x:Note>n</x:Note></Order></Orders>""";

    // ------------------------------------------------------------------ mutable DOM

    [TestMethod]
    public void DescendantsAreInDocumentOrder()
    {
        XmlElementNode root = XmlNode.Parse(OrdersXml);

        Assert.AreSequenceEqual(["a", "b", "c"], root.Descendants("Line").Select(e => e.Text).ToList());
        Assert.AreSequenceEqual(["Order", "Line", "Line", "Order", "Line", "x:Note"], root.Descendants().Select(e => e.Name).ToList());
        Assert.AreEqual("Orders", root.DescendantsAndSelf().First().Name);
        Assert.AreEqual("n", root.Descendants("Note", "urn:x").Single().Text);
        Assert.IsEmpty(root.Descendants("Note", ""));

        // Every node, including text and comments.
        Assert.HasCount(11, root.DescendantNodes().ToList());
    }

    [TestMethod]
    public void AncestorsAndSiblings()
    {
        XmlElementNode root = XmlNode.Parse(OrdersXml);
        XmlElementNode note = root.Descendants("x:Note").Single();

        Assert.AreSequenceEqual(["Order", "Orders"], note.Ancestors().Select(e => e.Name).ToList());
        Assert.AreSequenceEqual(["x:Note", "Order", "Orders"], note.AncestorsAndSelf().Select(e => e.Name).ToList());

        XmlElementNode firstOrder = root.Elements("Order").First();
        XmlCommentNode comment = AssertEx.IsType<XmlCommentNode>(firstOrder.NextSibling);
        Assert.AreSame(firstOrder, comment.PreviousSibling);
        Assert.IsNull(root.Elements("Order").Last().NextSibling);
        Assert.AreEqual("2", firstOrder.ElementsAfterSelf("Order").Single().GetAttribute("id"));

        Assert.IsTrue(firstOrder.HasElements);
        Assert.IsFalse(note.HasElements);
        Assert.AreEqual("n", root.Elements("Order").Last().Element("Note", "urn:x")!.Text);
    }

    [TestMethod]
    public void GetPathSelectsTheNode()
    {
        XmlElementNode root = XmlNode.Parse(OrdersXml);
        XmlElementNode secondLine = root.Descendants("Line").ElementAt(1);

        Assert.AreEqual("/Orders", root.GetPath());
        Assert.AreEqual("/Orders/Order[1]/Line[2]", secondLine.GetPath());
        Assert.AreEqual("/Orders/Order[1]/Line[2]/text()", secondLine.ChildNodes[0].GetPath());
        Assert.AreEqual("/Orders/comment()", root.ChildNodes[1].GetPath());
        Assert.AreEqual("/Orders/Order[2]/x:Note", root.Descendants("x:Note").Single().GetPath());

        XmlDocumentNode document = XmlDocumentNode.Parse("<?xml version=\"1.0\"?><r><a/></r>");
        Assert.AreEqual("/", document.GetPath());
        Assert.AreEqual("/r/a", document.Descendants("a").Single().GetPath());
    }

    [TestMethod]
    public void ReplaceWithSwapsTheNode()
    {
        XmlElementNode root = XmlNode.Parse("<r><a/><b/></r>");
        XmlElementNode a = root.Element("a")!;
        a.ReplaceWith(new XmlElementNode("z", "1"));

        Assert.AreEqual("<r><z>1</z><b /></r>", root.ToXmlString());
        Assert.IsNull(a.Parent);
        Assert.ThrowsExactly<InvalidOperationException>(() => a.ReplaceWith(new XmlTextNode("x")));
    }

    [TestMethod]
    public void DeepEqualsComparesStructure()
    {
        XmlElementNode a = XmlNode.Parse("""<r x="1" y="2"><a>t</a><!-- c --><b/></r>""");
        XmlElementNode b = XmlNode.Parse("""<r y="2" x="1"><a>t</a><!-- c --><b/></r>""");

        Assert.IsTrue(XmlNode.DeepEquals(a, b)); // attribute order does not matter
        Assert.IsTrue(XmlNode.DeepEquals(a, a.DeepClone()));
        Assert.IsTrue(XmlNode.DeepEquals(null, null));
        Assert.IsFalse(XmlNode.DeepEquals(a, null));

        Assert.IsFalse(XmlNode.DeepEquals(a, XmlNode.Parse("""<r x="1" y="3"><a>t</a><!-- c --><b/></r>""")));
        Assert.IsFalse(XmlNode.DeepEquals(a, XmlNode.Parse("""<r x="1" y="2"><a>u</a><!-- c --><b/></r>""")));
        Assert.IsFalse(XmlNode.DeepEquals(a, XmlNode.Parse("""<r x="1" y="2"><a>t</a><b/></r>""")));
        Assert.IsFalse(XmlNode.DeepEquals(new XmlTextNode("t"), new XmlCDataNode("t")));

        // A parsed text run (kept as a pending string) equals an explicit text node.
        Assert.IsTrue(XmlNode.DeepEquals(XmlNode.Parse("<a>t</a>"), new XmlElementNode("a", new XmlTextNode("t"))));
        Assert.IsTrue(XmlNode.DeepEquals(new XmlElementNode("a"), XmlNode.Parse("<a/>")));
    }

    // ------------------------------------------------------------------ read-only DOM

    [TestMethod]
    public void ReadOnlyDescendantsAndParent()
    {
        using XmlDocument document = XmlDocument.Parse(OrdersXml);
        XmlElement root = document.RootElement;

        Assert.AreSequenceEqual(["a", "b", "c"], root.EnumerateDescendants("Line").Select(e => e.GetString()).ToList());
        Assert.HasCount(6, root.EnumerateDescendants().ToList());

        XmlElement note = root.EnumerateDescendants("x:Note").Single();
        Assert.IsTrue(note.TryGetParent(out XmlElement order));
        Assert.AreEqual("2", order.GetAttribute("id"));
        Assert.IsFalse(root.TryGetParent(out _));

        Assert.IsTrue(order.TryGetElement("Note", "urn:x", out XmlElement found));
        Assert.AreEqual("n", found.GetString());
        Assert.IsFalse(order.TryGetElement("Note", "", out _));
    }

    [TestMethod]
    public void ReadOnlyGetPath()
    {
        using XmlDocument document = XmlDocument.Parse(OrdersXml, new XmlDocumentOptions { CommentHandling = XmlCommentHandling.Allow });
        XmlElement root = document.RootElement;
        XmlElement secondLine = root.EnumerateDescendants("Line").ElementAt(1);

        Assert.AreEqual("/Orders", root.GetPath());
        Assert.AreEqual("/Orders/Order[1]/Line[2]", secondLine.GetPath());
        Assert.AreEqual("/Orders/Order[1]/Line[2]/text()", secondLine.EnumerateChildren().Single().GetPath());
        Assert.AreEqual("/Orders/Order[2]/x:Note", root.EnumerateDescendants("x:Note").Single().GetPath());
    }

    [TestMethod]
    public void ReadOnlyDeepEquals()
    {
        using XmlDocument a = XmlDocument.Parse("""<r x="1" y="&amp;"><a>t&lt;</a><b/></r>""");
        using XmlDocument b = XmlDocument.Parse("""<r y="&#38;" x="1"><a><![CDATA[t<]]></a><b></b></r>""");
        using XmlDocument c = XmlDocument.Parse("""<r y="&amp;" x="1"><a>t&#60;</a><b></b></r>""");

        Assert.IsFalse(XmlElement.DeepEquals(a.RootElement, b.RootElement)); // text vs CDATA
        Assert.IsTrue(XmlElement.DeepEquals(a.RootElement, c.RootElement));  // escaping and attribute order do not matter
        Assert.IsFalse(XmlElement.DeepEquals(a.RootElement, a.RootElement.GetElement("a")));
        Assert.IsTrue(XmlElement.DeepEquals(default, default));
    }
}
