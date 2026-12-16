using XmlNext.Text.Xml.XPath;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>XPath 3.1 map:, array:, JSON, fn:serialize and fn:parse-xml (Functions and Operators 3.1 sections 14 and 17).</summary>
[TestClass]
public class XPath3MapsJsonTests
{
    private static string Eval(string xpath) => XPath3Expression.Compile(xpath).Evaluate().ToString();

    [TestMethod]
    [DataRow("map:size(map{'a':1,'b':2})", "2")]
    [DataRow("sort(map:keys(map{'b':1,'a':2}))", "a b")]
    [DataRow("map:contains(map{1:'x'}, 1.0)", "true")]
    [DataRow("map:get(map{'a':(1,2)}, 'a')", "1 2")]
    [DataRow("map:merge((map{'a':1}, map{'a':2,'b':3}))?a", "1")]
    [DataRow("map:size(map:merge((map{'a':1}, map{'a':2,'b':3})))", "2")]
    [DataRow("map:merge((map{'a':1}, map{'a':2}), map{'duplicates':'use-last'})?a", "2")]
    [DataRow("map:merge((map{'a':1}, map{'a':2}), map{'duplicates':'combine'})?a", "1 2")]
    [DataRow("map:size(map:put(map{'a':1}, 'b', 2))", "2")]
    [DataRow("map:entry('k', 'v')?k", "v")]
    [DataRow("map:size(map:remove(map{'a':1,'b':2}, 'a'))", "1")]
    [DataRow("sort(map:for-each(map{'a':1,'b':2}, function($k, $v) { $k || $v }))", "a1 b2")]
    [DataRow("map:find([map{'id':1}, map{'x':map{'id':2}}], 'id')?*", "1 2")]
    public void Maps(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    [TestMethod]
    [DataRow("array:size([1,2,3])", "3")]
    [DataRow("array:get([4,5], 2)", "5")]
    [DataRow("array:put([1,2], 1, 'x')?*", "x 2")]
    [DataRow("array:append([1], (2,3))?2", "2 3")]
    [DataRow("array:subarray([1,2,3,4], 2)?*", "2 3 4")]
    [DataRow("array:subarray([1,2,3,4], 2, 2)?*", "2 3")]
    [DataRow("array:remove([1,2,3], (1,3))?*", "2")]
    [DataRow("array:insert-before([1,3], 2, 2)?*", "1 2 3")]
    [DataRow("array:head([[1,2],3])?*", "1 2")]
    [DataRow("array:tail([1,2,3])?*", "2 3")]
    [DataRow("array:reverse([1,2,3])?*", "3 2 1")]
    [DataRow("array:join(([1],[2,3]))?*", "1 2 3")]
    [DataRow("array:for-each([1,2], function($x) { $x * 10 })?*", "10 20")]
    [DataRow("array:filter([1,2,3,4], function($x) { $x mod 2 = 0 })?*", "2 4")]
    [DataRow("array:fold-left([1,2,3], 0, function($a, $b) { $a + $b })", "6")]
    [DataRow("array:fold-right(['a','b'], '', concat#2)", "ab")]
    [DataRow("array:for-each-pair([1,2], [10,20], function($a, $b) { $a + $b })?*", "11 22")]
    [DataRow("array:sort([3,1,2])?*", "1 2 3")]
    [DataRow("array:sort(['bb','a','ccc'], (), string-length#1)?*", "a bb ccc")]
    [DataRow("array:flatten([1,[2,[3]],4])", "1 2 3 4")]
    public void Arrays(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    [TestMethod]
    [DataRow(@"parse-json('{""a"":[1,true,null,""x""]}')?a?*", "1 true x")]
    [DataRow(@"parse-json('1.5e3')", "1500")]
    [DataRow(@"string-to-codepoints(parse-json('""A\n""'))", "65 10")]
    [DataRow(@"parse-json('{""a"":1,""a"":2}')?a", "1")]
    [DataRow(@"parse-json('{""a"":1,""a"":2}', map{'duplicates':'use-last'})?a", "2")]
    [DataRow(@"parse-json('""a\\b""', map{'escape':true()})", @"a\\b")]
    [DataRow(@"parse-json('""\u0001""', map{'fallback': function($s) { '[' || $s || ']' }})", @"[\u0001]")]
    [DataRow(@"parse-json('null')", "")]
    [DataRow(@"serialize(json-to-xml('{""a"":[1,""x""],""b"":null}'))", @"<map xmlns=""http://www.w3.org/2005/xpath-functions""><array key=""a""><number>1</number><string>x</string></array><null key=""b""/></map>")]
    [DataRow(@"json-to-xml('[true]')/*:array/*:boolean/string()", "true")]
    [DataRow(@"xml-to-json(json-to-xml('{""a"":[1,""x/y""],""b"":null}'))", @"{""a"":[1,""x\/y""],""b"":null}")]
    [DataRow(@"xml-to-json(parse-xml('<array xmlns=""http://www.w3.org/2005/xpath-functions""><number>1e2</number><boolean>0</boolean></array>'))", "[100,false]")]
    [DataRow(@"xml-to-json(json-to-xml('{""a"":1}'), map{'indent':true()})", "{\n  \"a\":1\n}")]
    public void Json(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    [TestMethod]
    [DataRow(@"serialize(parse-xml('<a x=""1""><b>t &amp; u</b></a>'))", @"<a x=""1""><b>t &amp; u</b></a>")]
    [DataRow(@"serialize((1, 2, 'x'))", "1 2 x")]
    [DataRow(@"serialize(parse-xml('<a/>'), map{'omit-xml-declaration': false()})", @"<?xml version=""1.0"" encoding=""UTF-8""?><a/>")]
    [DataRow(@"serialize(map{'a':[1,true(),()]}, map{'method':'json'})", @"{""a"":[1,true,null]}")]
    [DataRow(@"serialize('a/b', map{'method':'json'})", @"""a\/b""")]
    [DataRow(@"serialize((1, 'a', true(), map{'k':(1,2)}), map{'method':'adaptive'})", "1\n\"a\"\ntrue()\nmap{\"k\":(1,2)}")]
    [DataRow(@"serialize(1.5e0, map{'method':'adaptive'})", "1.5e0")]
    [DataRow(@"serialize(0.1e0 + 0.2e0, map{'method':'adaptive'})", "3.0000000000000004e-1")]
    [DataRow(@"serialize((1, [2, 'x']))", "1 2 x")]
    [DataRow(@"serialize(parse-xml('<a><b/><c>x</c></a>'), map{'indent':true()})", "<a>\n  <b/>\n  <c>x</c>\n</a>")]
    [DataRow(@"serialize(parse-xml('<p:a xmlns:p=""u""><p:b/></p:a>')//*:b)", @"<p:b xmlns:p=""u""/>")]
    [DataRow(@"serialize(parse-xml('<a xmlns=""u""><b xmlns=""""/></a>'))", @"<a xmlns=""u""><b xmlns=""""/></a>")]
    [DataRow(@"parse-xml('<a>x</a>')/a/string()", "x")]
    [DataRow(@"count(parse-xml-fragment('a<b/>c<d/>')/node())", "4")]
    [DataRow(@"parse-xml-fragment('<?xml version=""1.0"" encoding=""utf-8""?><x/>')/*/name()", "x")]
    public void SerializeAndParseXml(string xpath, string expected) => Assert.AreEqual(expected, Eval(xpath), xpath);

    [TestMethod]
    [DataRow(@"parse-json('{')", "FOJS0001")]
    [DataRow(@"parse-json('[1,]')", "FOJS0001")]
    [DataRow(@"parse-json(string-join((for $i in 1 to 2000 return '['), ''))", "FOJS0001")]
    [DataRow(@"parse-json('{""a"":1,""a"":2}', map{'duplicates':'reject'})", "FOJS0003")]
    [DataRow(@"parse-json('1', map{'duplicates':'x'})", "FOJS0005")]
    [DataRow(@"parse-json('1', map{'escape':'yes'})", "XPTY0004")]
    [DataRow(@"json-to-xml('1', map{'validate':true()})", "FOJS0004")]
    [DataRow(@"xml-to-json(parse-xml('<x/>'))", "FOJS0006")]
    [DataRow(@"xml-to-json(parse-xml('<string xmlns=""http://www.w3.org/2005/xpath-functions"" escaped=""true"">\q</string>'))", "FOJS0007")]
    [DataRow(@"serialize(map{}, map{'method':'xml'})", "SENR0001")]
    [DataRow(@"serialize((1,2), map{'method':'json'})", "SERE0023")]
    [DataRow(@"serialize(xs:double('INF'), map{'method':'json'})", "SERE0020")]
    [DataRow(@"parse-xml('<a>')", "FODC0006")]
    [DataRow(@"array:get([1], 2)", "FOAY0001")]
    [DataRow(@"array:subarray([1], 1, -1)", "FOAY0002")]
    [DataRow(@"array:head([])", "FOAY0001")]
    [DataRow(@"array:subarray([1], 1, 9223372036854775807)", "FOAY0001")]
    [DataRow(@"array:subarray([1], 3)", "FOAY0001")]
    [DataRow(@"parse-xml-fragment('x</fragment>junk<')", "FODC0006")]
    [DataRow(@"serialize(fold-left(1 to 2000, [], function($a, $x) { [$a] }), map{'method':'adaptive'})", "SERE0023")]
    [DataRow(@"array:flatten(fold-left(1 to 2000, [], function($a, $x) { [$a] }))", "FOAY0001")]
    [DataRow(@"map:merge((map{'a':1}, map{'a':2}), map{'duplicates':'reject'})", "FOJS0003")]
    public void Errors(string xpath, string code)
    {
        var error = Assert.ThrowsExactly<XPathException>(() => Eval(xpath));
        Assert.AreEqual(code, error.ErrorCode, error.Message);
    }
}
