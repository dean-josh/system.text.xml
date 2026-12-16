using System.ServiceModel;
using System.ServiceModel.Channels;
using System.ServiceModel.Description;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SX = System.Xml.Serialization;

namespace XmlNext.Text.Xml.Soap.Tests;

// Message contracts shaped as dotnet-svcutil generates them for XmlSerializer services: System.Xml.Serialization
// attributes on the parts and headers. Used to discover WCF's behavior before it is matched (see WcfSampleCaptureTests).

[MessageContract(WrapperName = "GetItems", WrapperNamespace = "urn:svc", IsWrapped = true)]
public class SvcutilRequest
{
    [MessageHeader(Namespace = "urn:h")]
    public string? Zeta;

    [MessageHeader(Namespace = "urn:h")]
    public string? Alpha;

    [MessageBodyMember(Namespace = "urn:svc", Order = 0)]
    [SX.XmlElement(ElementName = "item-id")]
    public string? id;

    [MessageBodyMember(Namespace = "urn:svc", Order = 1)]
    [SX.XmlArray(ElementName = "Codes", IsNullable = true)]
    [SX.XmlArrayItem("code", IsNullable = false)]
    public string[]? codes;

    [MessageBodyMember(Namespace = "urn:svc", Order = 2)]
    [SX.XmlElement(Form = System.Xml.Schema.XmlSchemaForm.Unqualified)]
    public int count;

    [MessageBodyMember(Namespace = "urn:svc", Order = 3)]
    [SX.XmlElement(DataType = "date")]
    public DateTime day;

    [MessageBodyMember(Namespace = "urn:svc", Order = 4)]
    [SX.XmlElement(IsNullable = true)]
    public string? missing;

    [MessageBodyMember(Namespace = "urn:svc", Order = 5)]
    public string? absent;

    [MessageBodyMember(Namespace = "urn:svc", Order = 6)]
    [SX.XmlElement("tag")]
    public string[]? tags;
}

[MessageContract(IsWrapped = false)]
public class SvcutilUnwrapped
{
    [MessageHeader(Name = "Session", Namespace = "urn:h")]
    [SX.XmlElement(DataType = "token")]
    public string? session;

    [MessageBodyMember(Namespace = "urn:svc", Order = 0)]
    [SX.XmlArray(ElementName = "Lines")]
    [SX.XmlArrayItem("Line")]
    public int[]? lines;

    [MessageBodyMember(Namespace = "urn:svc", Order = 1)]
    public int? optional;
}

/// <summary>
/// Which name wins when both WCF's attribute and System.Xml.Serialization's name a part, [XmlElement]'s namespace on a
/// part, and System.Xml.Serialization's rules on headers (DataType, IsNullable, Nullable&lt;T&gt;). (A header whose
/// [XmlElement] names it differently is rejected by WCF: see HeaderElementNameMustMatch.)
/// </summary>
[MessageContract]
public class PrecedenceSample
{
    [MessageHeader(Name = "H1", Namespace = "urn:h")]
    public string? header;

    [MessageHeader(Namespace = "urn:h")]
    [SX.XmlElement(DataType = "date")]
    public DateTime day;

    [MessageHeader(Namespace = "urn:h")]
    [SX.XmlElement(IsNullable = true)]
    public string? nilHeader;

    [MessageHeader(Namespace = "urn:h")]
    public int? optionalHeader;

    [MessageBodyMember(Name = "PartName", Namespace = "urn:svc")]
    [SX.XmlElement("ElementName")]
    public string? part;

    [MessageBodyMember(Namespace = "urn:svc")]
    [SX.XmlElement(Namespace = "urn:other")]
    public string? other;
}

/// <summary>
/// Not a check: writes WCF's and XmlNext.Text.Xml.Soap's envelope for each sample (and whether they have the same infoset)
/// to <c>wcf-samples</c> in the test output folder, to find out what WCF does before matching it.
/// </summary>
[TestClass]
public class WcfSampleCaptureTests
{
    public static SvcutilRequest FullRequest() => new()
    {
        Zeta = "z",
        Alpha = "a",
        id = "I1",
        codes = ["c1", "c2"],
        count = 2,
        day = new DateTime(2026, 10, 12),
        missing = null,
        absent = null,
        tags = ["t1", "t2"],
    };

    // The svcutil shapes above are now compared in WcfDifferentialTests; these are still being discovered.
    public static IEnumerable<object[]> Samples()
    {
        yield return ["precedence", new PrecedenceSample { header = "h", day = new DateTime(2026, 10, 12), part = "p", other = "o" }];
    }

    [TestMethod]
    [DynamicData(nameof(Samples))]
    public void CaptureEnvelopes(string name, object message)
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "wcf-samples");
        Directory.CreateDirectory(folder);
        Type type = message.GetType();
        var report = new StringBuilder();

        string? wcf = Capture(report, "WCF", () =>
        {
            TypedMessageConverter converter = TypedMessageConverter.Create(type, "urn:test", "http://tempuri.org/", new XmlSerializerFormatAttribute());
            Message wcfMessage = converter.ToMessage(message, MessageVersion.Soap11);
            wcfMessage.Headers.Action = null;
            var text = new StringBuilder();
            using (XmlWriter writer = XmlWriter.Create(text, new XmlWriterSettings { OmitXmlDeclaration = true, Indent = true }))
            {
                wcfMessage.WriteMessage(writer);
            }

            return text.ToString();
        });

        string? ours = Capture(report, "XmlNext.Text.Xml", () =>
            (string)typeof(SoapSerializer).GetMethods()
                .Single(m => m.Name == nameof(SoapSerializer.SerializeMessage) && m.GetParameters() is [{ Name: "message" }, { ParameterType.Name: nameof(SoapSerializerOptions) }])
                .MakeGenericMethod(type).Invoke(null, [message, null])!);

        if (wcf is not null && ours is not null)
        {
            string a = Normalize(wcf), b = Normalize(ours);
            report.Insert(0, a == b ? "SAME INFOSET\n\n" : "DIFFERENT\n\n");
            if (a != b)
            {
                report.AppendLine("WCF (normalized):").AppendLine(a).AppendLine().AppendLine("XmlNext.Text.Xml (normalized):").AppendLine(b);
            }
        }

        File.WriteAllText(Path.Combine(folder, name + ".txt"), report.ToString());
    }

    private static string? Capture(StringBuilder report, string who, Func<string> write)
    {
        try
        {
            string xml = write();
            report.AppendLine($"--- {who}").AppendLine(xml).AppendLine();
            return xml;
        }
        catch (Exception e)
        {
            Exception inner = e is System.Reflection.TargetInvocationException { InnerException: { } x } ? x : e;
            report.AppendLine($"--- {who} FAILED").AppendLine(inner.ToString()).AppendLine();
            return null;
        }
    }

    private static string Normalize(string xml)
    {
        XDocument document = XDocument.Parse(xml);
        foreach (XElement element in document.Descendants().ToList())
        {
            element.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
        }

        return document.Root!.ToString(SaveOptions.DisableFormatting);
    }
}

/// <summary>Invalid, as in WCF: the header's [XmlElement] names it differently from the header.</summary>
[MessageContract]
public class MismatchedHeaderName
{
    [MessageHeader(Name = "H1", Namespace = "urn:h")]
    [SX.XmlElement("HeaderElement")]
    public string? header;
}
