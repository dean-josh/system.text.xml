using System.Collections.Generic;
using System.Linq;
using XmlNext.Text.Xml.Nodes;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SX = System.Xml;

namespace XmlNext.Text.Xml.Tests;

/// <summary>
/// Differential tests of the XPath engine against System.Xml's XmlDocument.SelectNodes, on both DOMs. The document nests
/// elements of the same name, so the '//' rewrite (descendant::a for //a[b], not for //a[1]) and the sorting decisions
/// are exercised where they could go wrong.
/// </summary>
[TestClass]
public class XPathCompatibilityTests
{
    private const string Xml =
        """<r id="r" xmlns:x="urn:x"><a id="a1" k="1"><n id="n1">2</n><b id="b1" k="x">t1</b><a id="a2"><b id="b2"/><b id="b3" k="y">t2</b><a id="a3"><n id="n2">5</n></a></a><!--c1--><b id="b4"/></a><?pi data?><a id="a4"><x:c id="c1">u</x:c><b id="b5"/>mixed<n id="n3"> -7 </n></a><x:c id="c2"><a id="a5" k="2"/></x:c></r>""";

    private static readonly Dictionary<string, string> s_namespaces = new() { ["x"] = "urn:x" };

    public static IEnumerable<object[]> NodeQueries() => new[]
    {
        "/r/a/b", "//a", "//a[1]", "//a[last()]", "//a[2]", "//a[b]", "//a[@k]", "//a[n > 1]", "//a[n = 5]", "//a[n < 0]",
        "//a[b][1]", "//a[1][b]", "//a[position() > 1]", "//a[count(b) = 2]", "//a/b", "//a//b", "//a[b]/b[1]", "(//a)[2]",
        "(//b)[last()]", "//b/..", "//b[@k]/../@id", "//@k", "//a/@k", "//text()", "//a/text()", "//comment()", "//processing-instruction()",
        "//node()", "//*", "//*[@id][2]", "//x:c", "//x:c//a", "//*[local-name() = 'c']", "//a[.//n]", "//a[not(b)]",
        "//b/ancestor::a", "//b/ancestor::a[1]", "//b[@id='b3']/preceding-sibling::*", "//b[@id='b2']/following-sibling::*[1]",
        "//b[@id='b3']/following::*", "//n[@id='n3']/preceding::b", "//a[@id='a2']/descendant-or-self::a", "//a/self::a[b]",
        "//a[b] | //n", "/descendant::a[2]", "//a[@id='a1']//a[1]", "//n/parent::*[b]", "//a[starts-with(@id, 'a')][2]",
        "/r/*[3]", "//a/following-sibling::a", "//a//n[1]", "//a[1]/n", "//*[n][last()]",
        "//a[n != 2]", "//a[n >= '5']", "//a[n <= 2.5]", "//a[b = 't1']", "//a[b != 't1']", "//a[text() = 'mixed']",
        "//a[n = -7]", "//a[5 = n]", "//a[n > 1 and b]", "//a[n < 3 or n = 5]", "//a[n = ' -7 ']", "//*[n = 2][1]",
        "//a[*[1] = 2]", "//a[nope = 1]", "//a[n > 'x']",
    }.Select(q => new object[] { q });

    [TestMethod]
    [DynamicData(nameof(NodeQueries))]
    public void SelectsTheSameNodesAsSystemXml(string query)
    {
        var expected = SystemXml(query);
        Assert.AreSequenceEqual(expected, Mutable(query), $"mutable DOM: {query}");
        Assert.AreSequenceEqual(expected, ReadOnly(query), $"read-only DOM: {query}");
    }

    [TestMethod]
    [DataRow("count(//a[b])")]
    [DataRow("count(//a[1])")]
    [DataRow("sum(//n)")]
    [DataRow("sum(//a[n > 1]/n)")]
    [DataRow("count(//a[n = 2]//b)")]
    [DataRow("//n[@id='n3'] < 0")]
    [DataRow("number(//n[@id='n3'])")]
    public void EvaluatesTheSameValuesAsSystemXml(string query)
    {
        var document = new SX.XmlDocument();
        document.LoadXml(Xml);
        var manager = new SX.XmlNamespaceManager(document.NameTable);
        manager.AddNamespace("x", "urn:x");
        object expected = document.CreateNavigator()!.Evaluate(query, manager);

        Assert.AreEqual(expected, XmlDocumentNode.Parse(Xml).Evaluate(query, s_namespaces), $"mutable DOM: {query}");
        using XmlDocument readOnly = XmlDocument.Parse(Encoding.UTF8.GetBytes(Xml));
        Assert.AreEqual(expected, readOnly.Evaluate(query, s_namespaces), $"read-only DOM: {query}");
    }

    private static List<string> SystemXml(string query)
    {
        var document = new SX.XmlDocument();
        document.LoadXml(Xml);
        var manager = new SX.XmlNamespaceManager(document.NameTable);
        manager.AddNamespace("x", "urn:x");
        var keys = new List<string>();
        foreach (SX.XmlNode node in document.SelectNodes(query, manager)!)
        {
            keys.Add(node switch
            {
                SX.XmlElement e => "e:" + e.GetAttribute("id"),
                SX.XmlAttribute a => "a:" + a.OwnerElement!.GetAttribute("id") + "/" + a.Name,
                SX.XmlText t => "t:" + ((SX.XmlElement)t.ParentNode!).GetAttribute("id") + "/" + t.Value,
                SX.XmlComment c => "c:" + c.Value,
                SX.XmlProcessingInstruction p => "p:" + p.Target,
                _ => "?" + node.NodeType,
            });
        }

        return keys;
    }

    private static List<string> Mutable(string query)
    {
        var keys = new List<string>();
        foreach (object item in (IEnumerable<object>)XmlDocumentNode.Parse(Xml).Evaluate(query, s_namespaces))
        {
            keys.Add(item switch
            {
                XmlElementNode e => "e:" + e.GetAttribute("id"),
                XmlNodeAttribute a => "a:" + a.OwnerElement.GetAttribute("id") + "/" + a.Name,
                XmlTextNode t => "t:" + ((XmlElementNode)t.Parent!).GetAttribute("id") + "/" + t.Value,
                XmlCommentNode c => "c:" + c.Value,
                XmlProcessingInstructionNode p => "p:" + p.Target,
                _ => "?" + item,
            });
        }

        return keys;
    }

    private static List<string> ReadOnly(string query)
    {
        using XmlDocument document = XmlDocument.Parse(Encoding.UTF8.GetBytes(Xml));
        var keys = new List<string>();
        foreach (object item in (IEnumerable<object>)document.Evaluate(query, s_namespaces))
        {
            keys.Add(item switch
            {
                XmlAttribute a => "a:" + a.OwnerElement.GetAttribute("id") + "/" + a.Name,
                XmlElement { NodeKind: XmlNodeKind.Element } e => "e:" + e.GetAttribute("id"),
                XmlElement { NodeKind: XmlNodeKind.Text } t => "t:" + Parent(t).GetAttribute("id") + "/" + t.GetString(),
                XmlElement { NodeKind: XmlNodeKind.Comment } c => "c:" + c.GetString(),
                XmlElement { NodeKind: XmlNodeKind.ProcessingInstruction } p => "p:" + p.Name,
                _ => "?" + item,
            });
        }

        return keys;
    }

    private static XmlElement Parent(XmlElement node)
    {
        Assert.IsTrue(node.TryGetParent(out XmlElement parent));
        return parent;
    }
}
