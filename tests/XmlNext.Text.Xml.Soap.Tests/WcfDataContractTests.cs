using System.Reflection;
using System.Runtime.Serialization;
using System.ServiceModel;
using System.ServiceModel.Channels;
using System.ServiceModel.Description;
using System.ServiceModel.Dispatcher;
using XmlNext.Text.Xml.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Soap.Tests;

// WCF's default format (no [XmlSerializerFormat]): DataContractSerializer for the parts, headers and parameters.

[DataContract(Name = "Address", Namespace = "urn:addr")]
public class DcsAddress
{
    [DataMember]
    public string? Street { get; set; }

    [DataMember]
    public string? City { get; set; }
}

[MessageContract]
public class DcsTransfer
{
    [MessageHeader]
    public string? Session;

    [MessageBodyMember]
    public DcsAddress? From;

    [MessageBodyMember]
    public int Amount;

    [MessageBodyMember]
    public List<string>? Notes;
}

[MessageContract(IsWrapped = false)]
public class DcsReceipt
{
    [MessageBodyMember]
    public string? Reference;

    [MessageHeader]
    public int? Code;
}

[ServiceContract(Namespace = "urn:dc")]
public interface IDataContractCalculator
{
    [OperationContract]
    int Add(int a, int b);

    [OperationContract]
    string? Echo(string? text);

    [OperationContract]
    void Reset();

    [OperationContract]
    decimal Split(decimal total, out decimal tax, ref int count);

    [OperationContract]
    DcsAddress? Find(string number);

    [OperationContract]
    List<string> Tags(string[] input);

    [OperationContract]
    DateTimeOffset When(char c);

    [OperationContract]
    DcsReceipt Transfer(DcsTransfer request);
}

/// <summary>The same contract with XmlNext.Text.Xml.Soap's attributes ([SoapDataContractFormat]: data contract rules).</summary>
[SoapServiceContract(Name = "IDataContractCalculator", Namespace = "urn:dc")]
[SoapDataContractFormat]
public interface INativeDataContractCalculator
{
    [SoapOperationContract]
    int Add(int a, int b);

    [SoapOperationContract]
    string? Echo(string? text);

    [SoapOperationContract]
    void Reset();

    [SoapOperationContract]
    decimal Split(decimal total, out decimal tax, ref int count);

    [SoapOperationContract]
    DcsAddress? Find(string number);

    [SoapOperationContract]
    List<string> Tags(string[] input);

    [SoapOperationContract]
    DateTimeOffset When(char c);

    [SoapOperationContract]
    DcsReceipt Transfer(DcsTransfer request);
}

/// <summary>Format attributes on operations override the contract's.</summary>
[ServiceContract(Namespace = "urn:mixed")]
[XmlSerializerFormat]
public interface IMixedFormatWcf
{
    [OperationContract]
    int Plain(int a);

    [OperationContract]
    [DataContractFormat(Style = OperationFormatStyle.Rpc)]
    int DataContract(int a);
}

[SoapServiceContract(Namespace = "urn:mixed")]
public interface IMixedFormatNative
{
    [SoapOperationContract]
    int Plain(int a);

    [SoapOperationContract(Style = SoapOperationStyle.Rpc)]
    [SoapDataContractFormat]
    int DataContract(int a);
}

[XmlSerializable(typeof(IDataContractCalculator))]
[XmlSerializable(typeof(INativeDataContractCalculator))]
[XmlSerializable(typeof(IMixedFormatWcf))]
[XmlSerializable(typeof(IMixedFormatNative))]
internal partial class WcfDataContractContext : XmlSerializerContext
{
}

/// <summary>
/// Differential tests against WCF's own DataContractSerializer operation formatter: requests and replies are compared,
/// and each side reads the other's.
/// </summary>
[TestClass]
public class WcfDataContractTests
{
    public static IEnumerable<object?[]> Operations()
    {
        // operation, request parameters, reply parameters, result
        yield return ["Add", new object?[] { 2, 3 }, new object?[] { 2, 3 }, 5];
        yield return ["Echo", new object?[] { "hi" }, new object?[] { "hi" }, "hi"];
        yield return ["Echo", new object?[] { null }, new object?[] { null }, null];
        yield return ["Reset", Array.Empty<object?>(), Array.Empty<object?>(), null];
        yield return ["Split", new object?[] { 100m, null, 3 }, new object?[] { 100m, 20m, 4 }, 80m];
        yield return ["Find", new object?[] { "A1" }, new object?[] { "A1" }, new DcsAddress { Street = "Main", City = null }];
        yield return ["Find", new object?[] { "x" }, new object?[] { "x" }, null];
        yield return ["Tags", new object?[] { new[] { "a", "b" } }, new object?[] { new[] { "a", "b" } }, new List<string> { "c" }];
        yield return ["When", new object?[] { 'A' }, new object?[] { 'A' }, new DateTimeOffset(2026, 10, 13, 9, 0, 0, TimeSpan.FromHours(-5))];
    }

    private static SoapOperation Reflected(string name)
    {
#pragma warning disable IL2026
        return SoapServiceContract.FromType(typeof(IDataContractCalculator)).FindOperation(name)!;
#pragma warning restore IL2026
    }

    private static SoapOperation Generated(string name) => WcfDataContractContext.Default.IDataContractCalculator.FindOperation(name)!;

    [TestMethod]
    [DynamicData(nameof(Operations))]
    public void NativeAttributesWithSoapDataContractFormatMatch(string name, object?[] request, object?[] replyParameters, object? result)
    {
#pragma warning disable IL2026
        SoapOperation native = SoapServiceContract.FromType(typeof(INativeDataContractCalculator)).FindOperation(name)!;
#pragma warning restore IL2026
        SoapOperation generated = WcfDataContractContext.Default.INativeDataContractCalculator.FindOperation(name)!;
        Assert.IsFalse(native.IsXmlSerializerFormat);
        Assert.IsFalse(generated.IsXmlSerializerFormat);

        string expected = SoapSerializer.SerializeRequest(Reflected(name), request);
        Assert.AreEqual(expected, SoapSerializer.SerializeRequest(native, request));
        Assert.AreEqual(expected, SoapSerializer.SerializeRequest(generated, request), "generated");
        string reply = SoapSerializer.SerializeReply(Reflected(name), result, replyParameters);
        Assert.AreEqual(reply, SoapSerializer.SerializeReply(native, result, replyParameters));
        Assert.AreEqual(reply, SoapSerializer.SerializeReply(generated, result, replyParameters), "generated");
    }

    [TestMethod]
    public void OperationFormatAttributesOverrideTheContracts()
    {
#pragma warning disable IL2026
        SoapServiceContract[] contracts =
        [
            SoapServiceContract.FromType(typeof(IMixedFormatWcf)),
            SoapServiceContract.FromType(typeof(IMixedFormatNative)),
            WcfDataContractContext.Default.IMixedFormatWcf,
            WcfDataContractContext.Default.IMixedFormatNative,
        ];
#pragma warning restore IL2026
        foreach (SoapServiceContract contract in contracts)
        {
            SoapOperation plain = contract.FindOperation("Plain")!;
            SoapOperation dataContract = contract.FindOperation("DataContract")!;
            Assert.IsTrue(plain.IsXmlSerializerFormat, contract.Name);
            Assert.AreEqual(SoapOperationStyle.Document, plain.Style, contract.Name);
            Assert.IsFalse(dataContract.IsXmlSerializerFormat, contract.Name);
            Assert.AreEqual(SoapOperationStyle.Rpc, dataContract.Style, contract.Name);
        }
    }

    [TestMethod]
    [DynamicData(nameof(Operations))]
    public void RequestsMatchWcf(string name, object?[] request, object?[] replyParameters, object? result)
    {
        object formatter = WcfFormatter(name);
        SoapOperation operation = Reflected(name);
        Assert.IsFalse(operation.IsXmlSerializerFormat);
        bool[] inRequest = operation.Parameters.Select(p => p.Direction != SoapParameterDirection.Out).ToArray();

        string wcf = WcfOperationTests.Write(((IClientMessageFormatter)formatter).SerializeRequest(MessageVersion.Soap11, WcfOperationTests.Pick(request, inRequest)));
        string ours = SoapSerializer.SerializeRequest(operation, request);
        Assert.AreEqual(WcfOperationTests.Normalize(wcf), WcfOperationTests.Normalize(ours), $"\nWCF: {wcf}\nXmlNext.Text.Xml: {ours}");
        Assert.AreEqual(ours, SoapSerializer.SerializeRequest(Generated(name), request), "generated");

        object?[] wcfRead = new object?[inRequest.Count(x => x)];
        WcfOperationTests.InvokeDispatch(formatter, "DeserializeRequest", WcfOperationTests.Read(ours), wcfRead);
        WcfOperationTests.AssertValues(WcfOperationTests.Pick(request, inRequest), wcfRead, "WCF reading XmlNext.Text.Xml's request");
        WcfOperationTests.AssertValues(
            WcfOperationTests.Pick(request, inRequest), WcfOperationTests.Pick(SoapSerializer.DeserializeRequest(operation, wcf), inRequest), "XmlNext.Text.Xml reading WCF's request");
    }

    [TestMethod]
    [DynamicData(nameof(Operations))]
    public void RepliesMatchWcf(string name, object?[] request, object?[] replyParameters, object? result)
    {
        object formatter = WcfFormatter(name);
        SoapOperation operation = Reflected(name);
        bool[] inReply = operation.Parameters.Select(p => p.Direction != SoapParameterDirection.In).ToArray();

        string wcf = WcfOperationTests.Write((Message)WcfOperationTests.InvokeDispatch(formatter, "SerializeReply", MessageVersion.Soap11, WcfOperationTests.Pick(replyParameters, inReply), result)!);
        string ours = SoapSerializer.SerializeReply(operation, result, replyParameters);
        Assert.AreEqual(WcfOperationTests.Normalize(wcf), WcfOperationTests.Normalize(ours), $"\nWCF: {wcf}\nXmlNext.Text.Xml: {ours}");
        Assert.AreEqual(ours, SoapSerializer.SerializeReply(Generated(name), result, replyParameters), "generated");

        object?[] wcfOuts = new object?[inReply.Count(x => x)];
        object? wcfResult = ((IClientMessageFormatter)formatter).DeserializeReply(WcfOperationTests.Read(ours), wcfOuts);
        WcfOperationTests.AssertValue(result, wcfResult, "WCF reading XmlNext.Text.Xml's reply: result");
        WcfOperationTests.AssertValues(WcfOperationTests.Pick(replyParameters, inReply), wcfOuts, "WCF reading XmlNext.Text.Xml's reply");

        object?[] ourOuts = new object?[operation.Parameters.Count];
        WcfOperationTests.AssertValue(result, SoapSerializer.DeserializeReply(operation, wcf, ourOuts), "XmlNext.Text.Xml reading WCF's reply: result");
        WcfOperationTests.AssertValues(WcfOperationTests.Pick(replyParameters, inReply), WcfOperationTests.Pick(ourOuts, inReply), "XmlNext.Text.Xml reading WCF's reply");
    }

    public static IEnumerable<object?[]> MessageContracts()
    {
        yield return [new DcsTransfer { Session = "s1", From = new DcsAddress { Street = "Main" }, Amount = 5, Notes = ["n1", "n2"] }, new DcsReceipt { Reference = "R1", Code = 7 }];
        yield return [new DcsTransfer(), new DcsReceipt()];
    }

    [TestMethod]
    [DynamicData(nameof(MessageContracts))]
    public void MessageContractsMatchWcf(DcsTransfer request, DcsReceipt reply)
    {
        object formatter = WcfFormatter("Transfer");
        foreach (SoapOperation operation in new[] { Reflected("Transfer"), Generated("Transfer") })
        {
            string wcfRequest = WcfOperationTests.Write(((IClientMessageFormatter)formatter).SerializeRequest(MessageVersion.Soap11, [request]));
            string ourRequest = SoapSerializer.SerializeRequest(operation, [request]);
            Assert.AreEqual(WcfOperationTests.Normalize(wcfRequest), WcfOperationTests.Normalize(ourRequest), $"\nWCF: {wcfRequest}\nXmlNext.Text.Xml: {ourRequest}");

            string wcfReply = WcfOperationTests.Write((Message)WcfOperationTests.InvokeDispatch(formatter, "SerializeReply", MessageVersion.Soap11, Array.Empty<object>(), reply)!);
            string ourReply = SoapSerializer.SerializeReply(operation, reply);
            Assert.AreEqual(WcfOperationTests.Normalize(wcfReply), WcfOperationTests.Normalize(ourReply), $"\nWCF: {wcfReply}\nXmlNext.Text.Xml: {ourReply}");

            // Each reads the other's: written again, the same envelopes.
            var read = (DcsTransfer)SoapSerializer.DeserializeRequest(operation, wcfRequest)[0]!;
            Assert.AreEqual(ourRequest, SoapSerializer.SerializeRequest(operation, [read]), "XmlNext.Text.Xml reading WCF's request");
            var readReply = (DcsReceipt)SoapSerializer.DeserializeReply(operation, wcfReply)!;
            Assert.AreEqual(ourReply, SoapSerializer.SerializeReply(operation, readReply), "XmlNext.Text.Xml reading WCF's reply");

            object?[] wcfRead = new object?[1];
            WcfOperationTests.InvokeDispatch(formatter, "DeserializeRequest", WcfOperationTests.Read(ourRequest), wcfRead);
            Assert.AreEqual(ourRequest, SoapSerializer.SerializeRequest(operation, [wcfRead[0]]), "WCF reading XmlNext.Text.Xml's request");
        }
    }

    /// <summary>
    /// The operation formatter WCF's default format creates for the operation (DataContractSerializerOperationFormatter,
    /// internal; constructed as WCF's DataContractSerializerOperationBehavior does).
    /// </summary>
    internal static object WcfFormatter(string name, Type? contract = null)
    {
        OperationDescription operation = ContractDescription.GetContract(contract ?? typeof(IDataContractCalculator)).Operations.Find(name)
            ?? throw new InvalidOperationException($"WCF has no operation '{name}'.");
        DataContractSerializerOperationBehavior behavior = operation.OperationBehaviors.OfType<DataContractSerializerOperationBehavior>().FirstOrDefault()
            ?? throw new InvalidOperationException($"The operation '{name}' does not use the DataContractSerializer format.");
        Type formatterType = typeof(DataContractSerializerOperationBehavior).Assembly.GetType("System.ServiceModel.Dispatcher.DataContractSerializerOperationFormatter")
            ?? throw new InvalidOperationException("DataContractSerializerOperationFormatter was not found in this WCF version.");
        foreach (ConstructorInfo constructor in formatterType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            ParameterInfo[] parameters = constructor.GetParameters();
            if (parameters.Length > 0 && parameters[0].ParameterType == typeof(OperationDescription))
            {
                var arguments = new object?[parameters.Length];
                arguments[0] = operation;
                for (int i = 1; i < parameters.Length; i++)
                {
                    Type type = parameters[i].ParameterType;
                    arguments[i] = type == typeof(DataContractFormatAttribute) ? behavior.DataContractFormatAttribute
                        : type.IsInstanceOfType(behavior) ? behavior
                        : throw new InvalidOperationException($"Unexpected constructor parameter '{type}' of DataContractSerializerOperationFormatter.");
                }

                return constructor.Invoke(arguments);
            }
        }

        throw new InvalidOperationException("No usable DataContractSerializerOperationFormatter constructor.");
    }
}
