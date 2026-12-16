using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>XPath 3.1 expressions: results as the specifications give them (XPath 3.1, Functions and Operators 3.1).</summary>
[TestClass]
public class XPath3Tests
{
    private const string Order = "<order id=\"7\"><item sku=\"A\" qty=\"2\">Apple</item><item sku=\"B\" qty=\"5\">Pear</item><note>hi</note></order>";

    private static string Eval(string xpath)
    {
        using XmlDocument document = XmlDocument.Parse(Order);
        return XPath3Expression.Compile(xpath).Evaluate(document).ToString();
    }

    [TestMethod]
    [DataRow("1 + 2", "3")]
    [DataRow("7 div 2", "3.5")]
    [DataRow("7 idiv 2", "3")]
    [DataRow("-7 mod 3", "-1")]
    [DataRow("1.5 * 2", "3")]
    [DataRow("0.1 + 0.2", "0.3")]
    [DataRow("1e0 + 1", "2")]
    [DataRow("1 div 0e0", "INF")]
    [DataRow("0e0 div 0", "NaN")]
    [DataRow("1e6", "1.0E6")]
    [DataRow("1e-7", "1.0E-7")]
    [DataRow("123456.5e0", "123456.5")]
    [DataRow("0.000001e0", "0.000001")]
    [DataRow("1.234567890123456E-5", "0.00001234567890123456")]
    [DataRow("round(/order/@id)", "7")]
    [DataRow("abs(-(//item[2]/@qty))", "5")]
    [DataRow("1e0 div 3", "0.3333333333333333")]
    [DataRow("-0e0", "-0")]
    [DataRow("xs:float('0.1')", "0.1")]
    [DataRow("xs:double('1.0E7')", "1.0E7")]
    [DataRow("1 to 5", "1 2 3 4 5")]
    [DataRow("sum(1 to 100)", "5050")]
    [DataRow("avg((1, 2, 3))", "2")]
    [DataRow("max((3, 1.5, 2))", "3")]
    [DataRow("min(('b', 'a', 'c'))", "a")]
    [DataRow("round(2.5)", "3")]
    [DataRow("round(-2.5)", "-2")]
    [DataRow("round-half-to-even(2.5)", "2")]
    [DataRow("round(3.14159, 2)", "3.14")]
    [DataRow("round(1234, -2)", "1200")]
    [DataRow("abs(-3)", "3")]
    [DataRow("floor(-1.5)", "-2")]
    [DataRow("ceiling(1.1)", "2")]
    [DataRow("math:sqrt(16)", "4")]
    [DataRow("math:pow(2, 10)", "1024")]
    [DataRow("math:pi() > 3.14", "true")]
    public void Numbers(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    [TestMethod]
    [DataRow("string-join(('a', 'b', 'c'), '-')", "a-b-c")]
    [DataRow("concat('a', 1, true())", "a1true")]
    [DataRow("upper-case('abc')", "ABC")]
    [DataRow("substring('12345', 2, 3)", "234")]
    [DataRow("string-length('héllo')", "5")]
    [DataRow("normalize-space('  a  b ')", "a b")]
    [DataRow("translate('abc', 'ab', 'X')", "Xc")]
    [DataRow("contains('abc', 'b')", "true")]
    [DataRow("ends-with('hello', 'lo')", "true")]
    [DataRow("compare('a', 'b')", "-1")]
    [DataRow("codepoints-to-string((72, 105))", "Hi")]
    [DataRow("string-to-codepoints('AB')", "65 66")]
    [DataRow("encode-for-uri('a b/c')", "a%20b%2Fc")]
    [DataRow("contains-token('red green blue', 'green')", "true")]
    [DataRow("1 || 2 || 'x'", "12x")]
    [DataRow(@"matches('abc123', '^[a-z]+\d+$')", "true")]
    [DataRow("matches('ABC', 'abc', 'i')", "true")]
    [DataRow("replace('a-b-c', '-', '+')", "a+b+c")]
    [DataRow(@"replace('a-b c!', '[\w-]+', 'X')", "X X!")]
    [DataRow("replace('abc', '(b)', '[$1]')", "a[b]c")]
    [DataRow(@"string-join(tokenize('a, b,c', ',\s*'), '|')", "a|b|c")]
    [DataRow("tokenize(' a  b ')", "a b")]
    [DataRow(@"string-join(analyze-string('a1b22', '\d+')/*/string(), '|')", "a|1|b|22")]
    [DataRow(@"string-join(analyze-string('a1', '(\d)')/*/local-name(), ',')", "non-match,match")]
    [DataRow(@"analyze-string('x12', '(\d)(\d)')//*:group[@nr = 2]/string()", "2")]
    public void Strings(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    [TestMethod]
    [DataRow("for $x in 1 to 3 return $x * 2", "2 4 6")]
    [DataRow("for $x in (1, 2), $y in ('a', 'b') return $x || $y", "1a 1b 2a 2b")]
    [DataRow("let $a := 2, $b := 3 return $a * $b", "6")]
    [DataRow("if (1 < 2) then 'yes' else 'no'", "yes")]
    [DataRow("some $x in (1, 2, 3) satisfies $x > 2", "true")]
    [DataRow("every $x in (1, 2, 3) satisfies $x > 2", "false")]
    [DataRow("(1, 2, 3)[. > 1]", "2 3")]
    [DataRow("(1, 2, 3)[2]", "2")]
    [DataRow("(5 to 10)[last()]", "10")]
    [DataRow("(1, 2, 3) ! (. * .)", "1 4 9")]
    [DataRow("'abc' => upper-case()", "ABC")]
    [DataRow("reverse(1 to 3)", "3 2 1")]
    [DataRow("subsequence(1 to 10, 3, 2)", "3 4")]
    [DataRow("distinct-values((1, 2, 1, '1', 2.0))", "1 2 1")]
    [DataRow("index-of((10, 20, 10), 10)", "1 3")]
    [DataRow("insert-before((1, 2), 2, 9)", "1 9 2")]
    [DataRow("remove((1, 2, 3), 2)", "1 3")]
    [DataRow("head((4, 5))", "4")]
    [DataRow("tail((4, 5, 6))", "5 6")]
    [DataRow("empty(())", "true")]
    [DataRow("exists(1)", "true")]
    [DataRow("deep-equal((1, 'a'), (1, 'a'))", "true")]
    [DataRow("boolean('')", "false")]
    [DataRow("not(())", "true")]
    [DataRow("1 eq 1.0", "true")]
    [DataRow("'a' lt 'b'", "true")]
    [DataRow("(1, 2) = (2, 3)", "true")]
    [DataRow("(1, 2) != (1, 2)", "true")]
    public void ExpressionsAndSequences(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    [TestMethod]
    [DataRow("xs:integer('42') + 1", "43")]
    [DataRow("'42' cast as xs:integer", "42")]
    [DataRow("'abc' castable as xs:integer", "false")]
    [DataRow("3 instance of xs:integer", "true")]
    [DataRow("3 instance of xs:decimal", "true")]
    [DataRow("3.0 instance of xs:integer", "false")]
    [DataRow("(1, 2) instance of xs:integer+", "true")]
    [DataRow("() instance of empty-sequence()", "true")]
    [DataRow("xs:double('1.5') * 2", "3")]
    [DataRow("xs:boolean('1')", "true")]
    [DataRow("string(xs:decimal('1.50'))", "1.5")]
    [DataRow("xs:byte('127')", "127")]
    [DataRow("xs:NCName('a-b')", "a-b")]
    [DataRow("string(QName('urn:x', 'p:local'))", "p:local")]
    [DataRow("local-name-from-QName(QName('urn:x', 'p:local'))", "local")]
    public void TypesAndCasts(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    [TestMethod]
    [DataRow("for-each(1 to 3, function($x) { $x + 1 })", "2 3 4")]
    [DataRow("filter(1 to 6, function($x) { $x mod 2 = 0 })", "2 4 6")]
    [DataRow("fold-left(1 to 4, 0, function($a, $b) { $a + $b })", "10")]
    [DataRow("fold-right(('a', 'b', 'c'), '', concat#2)", "abc")]
    [DataRow("let $f := function($x, $y) { $x - $y } return $f(10, 3)", "7")]
    [DataRow("let $add := function($a) { function($b) { $a + $b } } return $add(2)(3)", "5")]
    [DataRow("let $f := substring#2 return $f('hello', 2)", "ello")]
    [DataRow("let $f := concat('a', ?, 'c') return $f('b')", "abc")]
    [DataRow("sort((3, 1, 2))", "1 2 3")]
    [DataRow("sort(('b', 'a', 'c'), (), function($s) { $s })", "a b c")]
    [DataRow("function-arity(substring#3)", "3")]
    [DataRow("let $f := function($n as xs:integer) as xs:integer { $n * 2 } return $f(xs:untypedAtomic('4'))", "8")]
    [DataRow("map { 'a': 1, 'b': 2 }?b", "2")]
    [DataRow("[10, 20, 30]?2", "20")]
    [DataRow("array { 1 to 3 }?*", "1 2 3")]
    [DataRow("map { 1: 'one' }(1)", "one")]
    [DataRow("count(map { 'a': 1, 'b': 2 }?*)", "2")]
    [DataRow("[1, (2, 3), ()]?* ! (. + 1)", "2 3 4")]
    public void FunctionsMapsAndArrays(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    [TestMethod]
    [DataRow("/order/item[@qty > 3]/@sku/string()", "B")]
    [DataRow("sum(//item/@qty)", "7")]
    [DataRow("//item[1]/string()", "Apple")]
    [DataRow("count(//*)", "4")]
    [DataRow("string-join(//item ! @sku, ',')", "A,B")]
    [DataRow("/order/@id + 1", "8")]
    [DataRow("name(/*)", "order")]
    [DataRow("//note/parent::*/name()", "order")]
    [DataRow("(//item)[last()]/text()", "Pear")]
    [DataRow("//item[. = 'Pear']/@sku = 'B'", "true")]
    [DataRow("path(//note)", "/Q{}order[1]/Q{}note[1]")]
    [DataRow("count(//item/@sku | //note)", "3")]
    [DataRow("string-join((//item except //item[1])/string(), ',')", "Pear")]
    [DataRow("//item[1] << //item[2]", "true")]
    [DataRow("//item[1] is (//item)[1]", "true")]
    [DataRow("has-children(//note)", "true")]
    [DataRow("data(//item[1]/@qty) instance of xs:untypedAtomic", "true")]
    [DataRow("//item[@qty = 2]/string()", "Apple")]
    [DataRow("//item[@qty eq '2']/string()", "Apple")]
    [DataRow("//item/(@qty * 10)", "20 50")]
    [DataRow("descendant::item[last()]/preceding-sibling::*/@sku/string()", "A")]
    [DataRow("//element(item)[2]/@sku/string()", "B")]
    [DataRow("count(//text())", "3")]
    [DataRow("/order instance of element(order)", "true")]
    [DataRow("(/) instance of document-node(element(order))", "true")]
    public void Paths(string xpath, string expected)
    {
        Assert.AreEqual(expected, Eval(xpath), xpath);

        // The mutable DOM gives the same results.
        XmlDocumentNode mutable = XmlDocumentNode.Parse(Order);
        Assert.AreEqual(expected, XPath3Expression.Compile(xpath).Evaluate(mutable).ToString(), xpath + " (mutable DOM)");
    }

    [TestMethod]
    [DataRow("1 + 'a'", "XPTY0004")]
    [DataRow("xs:integer('x')", "FORG0001")]
    [DataRow("1 div 0", "FOAR0001")]
    [DataRow("(1, 2) eq 1", "XPTY0004")]
    [DataRow("exactly-one(())", "FORG0005")]
    [DataRow("error(QName('urn:e', 'E1'), 'boom')", "Q{urn:e}E1")]
    [DataRow("error(QName('http://www.w3.org/2005/xqt-errors', 'XYZ0001'), 'boom')", "XYZ0001")]
    [DataRow("[1, 2]?5", "FOAY0001")]
    [DataRow("map { 'a': 1, 'a': 2 }", "XQDY0137")]
    [DataRow("replace('a', '', 'x')", "FORX0003")]
    [DataRow("(1 div 0) castable as xs:integer", "FOAR0001")]
    [DataRow("sort((1, 'a'))", "XPTY0004")]
    [DataRow("matches('a', '(?<n>a)')", "FORX0002")]
    public void DynamicErrors(string xpath, string code)
    {
        var error = Assert.ThrowsExactly<XPathException>(() => Eval(xpath));
        Assert.AreEqual(code, error.ErrorCode, error.Message);
    }

    [TestMethod]
    [DataRow("1 +", "XPST0003")]
    [DataRow("$undeclared", "XPST0008")]
    [DataRow("unknown-function()", "XPST0017")]
    [DataRow("nope:x", "XPST0081")]
    [DataRow("3 cast as xs:nonsense", "XPST0051")]
    public void StaticErrors(string xpath, string code)
    {
        var error = Assert.ThrowsExactly<XPathException>(() => XPath3Expression.Compile(xpath));
        Assert.AreEqual(code, error.ErrorCode, error.Message);
    }

    [TestMethod]
    public void VariablesAndNamespaces()
    {
        var options = new XPath3CompileOptions();
        options.Namespaces["o"] = "urn:orders";
        options.Variables.Add("min");
        options.Variables.Add("o:factor");
        XPath3Expression expression = XPath3Expression.Compile("//o:line[@qty >= $min] ! (@qty * $o:factor)", options);

        using XmlDocument document = XmlDocument.Parse("<o:order xmlns:o=\"urn:orders\"><o:line qty=\"1\"/><o:line qty=\"3\"/><o:line qty=\"5\"/></o:order>");
        XPathSequence result = expression.Evaluate(document, new Dictionary<string, object?> { ["min"] = 3, ["o:factor"] = 2.5 });
        Assert.AreEqual("7.5 12.5", result.ToString());

        Assert.ThrowsExactly<ArgumentException>(() => expression.Evaluate(document, new Dictionary<string, object?> { ["other"] = 1 }));

        var defaults = new XPath3CompileOptions();
        defaults.Namespaces[""] = "urn:orders";
        Assert.AreEqual("3", XPath3Expression.Compile("count(//line)", defaults).Evaluate(document).ToString(), "the default element namespace");
    }

    [TestMethod]
    public void ItemsAsDotNetValues()
    {
        using XmlDocument document = XmlDocument.Parse(Order);
        XPathSequence result = XPath3Expression.Compile("(1, 1.5, 2e0, 'x', true(), map { 'k': 'v' }, [1, 2], //item[1], //item[1]/@sku)").Evaluate(document);
        Assert.AreEqual(9, result.Count);
        Assert.AreEqual(1L, result[0].Value);
        Assert.AreEqual("xs:integer", result[0].TypeName);
        Assert.AreEqual(1.5m, result[1].Value);
        Assert.AreEqual(2.0, result[2].Value);
        Assert.AreEqual("x", result[3].Value);
        Assert.AreEqual(true, result[4].Value);
        Assert.AreEqual(XPathItemKind.Map, result[5].Kind);
        Assert.AreEqual("v", result[5].AsMap()!.Single().Value.ToString());
        Assert.HasCount(2, result[6].AsArray()!);
        Assert.IsTrue(result[7].TryGetElement(out XmlElement element));
        Assert.AreEqual("item", element.LocalName);
        Assert.IsTrue(result[8].TryGetAttribute(out XmlAttribute attribute));
        Assert.AreEqual("A", attribute.Value);

        XmlDocumentNode mutable = XmlDocumentNode.Parse(Order);
        XPathSequence nodes = XPath3Expression.Compile("//item[2], //item[2]/@sku").Evaluate(mutable);
        Assert.IsTrue(nodes[0].TryGetNode(out XmlNode? node, out string? attributeName));
        Assert.AreEqual("Pear", ((XmlElementNode)node).Text);
        Assert.IsNull(attributeName);
        Assert.IsTrue(nodes[1].TryGetNode(out _, out attributeName));
        Assert.AreEqual("sku", attributeName);
    }

    [TestMethod]
    public void ExpressionsAreThreadSafe()
    {
        XPath3Expression expression = XPath3Expression.Compile("for $i in 1 to 100 return let $f := function($x) { $x * $i } return $f(2)");
        Parallel.For(0, 32, _ => Assert.AreEqual(10100L, expression.Evaluate().Sum(i => (long)i.Value!)));
    }
}
