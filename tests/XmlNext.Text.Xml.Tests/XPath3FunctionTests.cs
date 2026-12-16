using System.Collections.Generic;
using System.Linq;
using XmlNext.Text.Xml.XPath;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>Custom functions of XPath 3.1 expressions (XPath3CompileOptions.Functions).</summary>
[TestClass]
public class XPath3FunctionTests
{
    private const string Xml = "<o><v>3</v><v>4</v><n>ann</n></o>";

    private static XPath3CompileOptions Options(params XPath3Function[] functions)
    {
        var options = new XPath3CompileOptions();
        options.Namespaces["my"] = "urn:my";
        foreach (XPath3Function function in functions)
        {
            options.Functions.Add(function);
        }

        return options;
    }

    [TestMethod]
    public void FunctionsGetSequencesAndReturnValues()
    {
        XPath3CompileOptions options = Options(
            new XPath3Function("my:upper", 1, a => a[0].ToString().ToUpperInvariant()),
            new XPath3Function("my:total", 1, a => a[0].Sum(item => Convert.ToDecimal(double.Parse(item.StringValue, System.Globalization.CultureInfo.InvariantCulture)))),
            new XPath3Function("Q{urn:my}pair", 2, a => new object[] { a[0].Count, a[1].Count }),
            new XPath3Function("my:none", 0, _ => null),
            new XPath3Function("my:map", 0, _ => new Dictionary<string, int> { ["a"] = 1 }),
            new XPath3Function("my:total", 2, a => "two"));

        using XmlDocument document = XmlDocument.Parse(Xml);
        Assert.AreEqual("ANN", XPath3Expression.Compile("my:upper(/o/n)", options).Evaluate(document).ToString());
        Assert.AreEqual("7", XPath3Expression.Compile("my:total(//v)", options).Evaluate(document).ToString());
        Assert.AreEqual("2 1", XPath3Expression.Compile("my:pair(//v, 'x')", options).Evaluate(document).ToString());
        Assert.AreEqual("0", XPath3Expression.Compile("count(my:none())", options).Evaluate(document).ToString());
        Assert.AreEqual("1", XPath3Expression.Compile("my:map()?a", options).Evaluate(document).ToString());
        Assert.AreEqual("two", XPath3Expression.Compile("my:total(1, 2)", options).Evaluate(document).ToString());

        // Function items and higher-order use.
        Assert.AreEqual("A B", XPath3Expression.Compile("('a', 'b') ! my:upper(.)", options).Evaluate().ToString());
        Assert.AreEqual("A B", XPath3Expression.Compile("for-each(('a', 'b'), my:upper#1)", options).Evaluate().ToString());
    }

    [TestMethod]
    public void ErrorsAndNames()
    {
        var unknown = Assert.ThrowsExactly<XPathException>(() => XPath3Expression.Compile("my:upper('a', 'b')", Options(new XPath3Function("my:upper", 1, a => "x"))));
        Assert.AreEqual("XPST0017", unknown.ErrorCode);

        Assert.ThrowsExactly<ArgumentException>(() => XPath3Expression.Compile("1", Options(new XPath3Function("plain", 0, _ => 1))));
        Assert.ThrowsExactly<ArgumentException>(() => XPath3Expression.Compile("1", Options(new XPath3Function("fn:mine", 0, _ => 1))));
        Assert.ThrowsExactly<ArgumentException>(() => XPath3Expression.Compile("1", Options(new XPath3Function("my:f", 0, _ => 1), new XPath3Function("Q{urn:my}f", 0, _ => 2))));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new XPath3Function("my:f", -1, _ => 1));

        var thrown = Assert.ThrowsExactly<XPathException>(() => XPath3Expression.Compile("my:fail()", Options(new XPath3Function("my:fail", 0, _ => throw new InvalidOperationException("boom")))).Evaluate());
        Assert.AreEqual("FOER0000", thrown.ErrorCode);
        Assert.IsInstanceOfType<InvalidOperationException>(thrown.InnerException);

        var coded = Assert.ThrowsExactly<XPathException>(() => XPath3Expression.Compile("my:fail()", Options(new XPath3Function("my:fail", 0, _ => throw new XPathException("mine") { }))).Evaluate());
        Assert.AreEqual("mine", coded.Message);

        var badResult = Assert.ThrowsExactly<XPathException>(() => XPath3Expression.Compile("my:bad()", Options(new XPath3Function("my:bad", 0, _ => new Uri("http://x")))).Evaluate());
        Assert.AreEqual("XPTY0004", badResult.ErrorCode);
    }
}
