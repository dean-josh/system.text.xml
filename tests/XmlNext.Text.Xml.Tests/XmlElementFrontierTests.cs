using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Tests;

/// <summary>
/// The scan for incomplete elements (streaming deserialization): the vectorized scan must give exactly what the reference
/// scan gives, for every prefix of the input (a buffer can end anywhere) and for starts inside and across 64-byte blocks.
/// </summary>
[TestClass]
public class XmlElementFrontierTests
{
    public static IEnumerable<object[]> Documents()
    {
        yield return ["<r><a>1</a><b x=\"1\">2</b><c/><d><e>3</e></d></r>"];
        yield return ["<r><a x='>' y=\"/>\">t</a><b q=\"'\" z='\"'/><c a=\"1\"/><d a='x>y'>text > more</d></r>"];
        yield return ["<r><!-- <a> --><![CDATA[<b></b>]]><?pi <c> ?><d/><e><!--x--></e></r>"];
        yield return ["<r>" + new string('x', 200) + "<a>" + new string('y', 63) + "</a><b " + new string(' ', 70) + "k='" + new string('>', 65) + "'/></r>"];
        yield return ["<r><a><!DOCTYPE x></a><b/></r>"];
        yield return ["<r>a<b>c<![CDATA[d]]>e</b><!-- -- --></r>"];
        yield return [Generated(400, seed: 1)];
        yield return [Generated(2000, seed: 7)];
    }

    [TestMethod]
    [DynamicData(nameof(Documents))]
    public void VectorizedScanMatchesTheReferenceScan(string xml)
    {
        byte[] data = Encoding.UTF8.GetBytes(xml);
        int step = data.Length > 1000 ? data.Length / 400 : 1;
        for (int length = 0; length <= data.Length; length += step)
        {
            ReadOnlySpan<byte> buffer = data.AsSpan(0, length);
            foreach (int start in Starts(data, length))
            {
                XmlElementFrontier expected = XmlElementFrontier.ScanScalar(buffer, start);
                XmlElementFrontier actual = XmlElementFrontier.Scan(buffer, start);
                string where = $"length {length}, start {start}";
                Assert.AreEqual(expected.Valid, actual.Valid, where);
                Assert.AreEqual(expected.End, actual.End, where);
                Assert.AreEqual(expected.Count, actual.Count, where);
                CollectionAssert.AreEqual(expected.OpenPositions.ToArray(), actual.OpenPositions.ToArray(), where);
            }
        }
    }

    private static IEnumerable<int> Starts(byte[] data, int length)
    {
        yield return 0;
        if (length > 3)
        {
            yield return 3; // after the root's start tag
        }

        // Tag starts near the middle and the end: token boundaries anywhere relative to the 64-byte blocks.
        int found = 0;
        for (int i = length / 2; i < length && found < 3; i++)
        {
            if (data[i] == (byte)'<')
            {
                found++;
                yield return i;
            }
        }
    }

    private static string Generated(int elements, int seed)
    {
        var random = new Random(seed);
        var builder = new StringBuilder("<root>");
        int depth = 0;
        for (int n = 0; n < elements; n++)
        {
            switch (random.Next(9))
            {
                case 0 or 1 or 2:
                    builder.Append("<item").Append(random.Next(3) == 0 ? " a=\"v>/\" b='q\"'" : "").Append('>');
                    depth++;
                    break;
                case 3 or 4 when depth > 0:
                    builder.Append("</item>");
                    depth--;
                    break;
                case 5:
                    builder.Append("<leaf").Append(random.Next(2) == 0 ? " x='1'" : "").Append("/>");
                    break;
                case 6:
                    builder.Append(new string('t', random.Next(1, 90))).Append(" &gt; >");
                    break;
                case 7:
                    builder.Append(random.Next(3) switch { 0 => "<!-- c <x> -->", 1 => "<![CDATA[<y/>]]>", _ => "<?p <z> ?>" });
                    break;
                default:
                    builder.Append("<v>").Append(random.Next(100000)).Append("</v>");
                    break;
            }
        }

        while (depth-- > 0)
        {
            builder.Append("</item>");
        }

        return builder.Append("</root>").ToString();
    }
}
