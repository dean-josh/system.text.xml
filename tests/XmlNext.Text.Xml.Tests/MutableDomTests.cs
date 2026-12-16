using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>Covers the compact mutable DOM: lazily materialized text children and the array-backed child collection.</summary>
[TestClass]
public class MutableDomTests
{
    [TestMethod]
    public void LeafTextIsMaterializedOnlyWhenChildNodesAreAccessed()
    {
        XmlElementNode root = XmlNode.Parse("<a><b>hi</b><c>x<d/>y</c></a>");
        XmlElementNode b = root.Element("b")!;
        Assert.AreEqual("hi", b.Text);
        Assert.AreEqual("<a><b>hi</b><c>x<d />y</c></a>", root.ToXmlString());

        // Accessing ChildNodes turns the text into a real node with the right parent; edits are visible.
        var text = AssertEx.IsType<XmlTextNode>(AssertEx.Single(b.ChildNodes));
        Assert.AreSame(b, text.Parent);
        text.Value = "changed";
        Assert.AreEqual("changed", b.Text);
        Assert.AreSame(text, b.ChildNodes[0]);

        // Mixed content keeps document order.
        XmlElementNode c = root.Element("c")!;
        Assert.AreEqual(3, c.ChildNodes.Count);
        Assert.AreEqual("xy", c.Text);
        AssertEx.IsType<XmlElementNode>(c.ChildNodes[1]);
    }

    [TestMethod]
    public void TextSetterCloneAndAddKeepContentCorrect()
    {
        var e = new XmlElementNode("e") { Text = "one" };
        XmlElementNode clone = (XmlElementNode)e.DeepClone();
        e.Add(new XmlElementNode("child"));
        Assert.AreEqual("<e>one<child /></e>", e.ToXmlString());
        Assert.AreEqual("<e>one</e>", clone.ToXmlString());

        e.Text = "";
        Assert.AreEqual(0, e.ChildNodes.Count);
        Assert.AreEqual("<e />", e.ToXmlString());
    }

    [TestMethod]
    public void ChildCollectionMaintainsParentsAndOrder()
    {
        var root = new XmlElementNode("r");
        var a = new XmlElementNode("a");
        var b = new XmlElementNode("b");
        var c = new XmlElementNode("c");
        root.ChildNodes.Add(a);
        root.ChildNodes.Add(c);
        root.ChildNodes.Insert(1, b);
        Assert.AreEqual("<r><a /><b /><c /></r>", root.ToXmlString());

        var d = new XmlElementNode("d");
        root.ChildNodes[1] = d;
        Assert.IsNull(b.Parent);
        Assert.AreSame(root, d.Parent);

        root.ChildNodes.RemoveAt(0);
        Assert.IsNull(a.Parent);
        Assert.IsTrue(root.ChildNodes.Remove(c));
        Assert.IsFalse(root.ChildNodes.Remove(c));
        Assert.AreEqual("<r><d /></r>", root.ToXmlString());

        var names = new List<string>();
        foreach (XmlNode node in root.ChildNodes)
        {
            names.Add(((XmlElementNode)node).Name);
        }

        Assert.AreSequenceEqual(["d"], names.ToList());
        Assert.ThrowsExactly<InvalidOperationException>(() => d.ChildNodes.Add(root)); // cycle
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => root.ChildNodes[5]);

        root.ChildNodes.Clear();
        Assert.IsNull(d.Parent);
        Assert.AreEqual(0, root.ChildNodes.Count);
    }
}
