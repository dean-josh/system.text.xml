using System.Collections;
using System.Reflection;
using System.ServiceModel;
using System.ServiceModel.Channels;
using System.ServiceModel.Description;
using System.ServiceModel.Dispatcher;
using System.Xml;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SX = System.Xml.Serialization;

namespace XmlNext.Text.Xml.Soap.Tests;

// Operations whose messages are made of their parameters (no message contracts), in WCF's XmlSerializer format.

[ServiceContract(Namespace = "urn:calc")]
[XmlSerializerFormat]
public interface ICalculator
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
    [return: MessageParameter(Name = "sum")]
    double Sum([MessageParameter(Name = "values")] double[] items);

    [OperationContract]
    Account? Find(string number, int? limit);

    [OperationContract(Name = "Lookup")]
    Task<string[]> LookupAsync(DateTime from);

    /// <summary>WCF does not apply System.Xml.Serialization attributes of parameters and return values (nor do we).</summary>
    [OperationContract]
    [return: SX.XmlArrayItem("code")]
    string[] Codes([SX.XmlElement(DataType = "date")] DateTime day);

    [OperationContract(IsOneWay = true)]
    void Notify(string message);
}

[ServiceContract(Namespace = "urn:rpc")]
[XmlSerializerFormat(Style = OperationFormatStyle.Rpc)]
public interface IRpcCalculator
{
    [OperationContract]
    int Add(int a, int b);

    [OperationContract]
    string Greet(string name, out int length);
}

/// <summary>
/// Differential tests against WCF's own operation formatter (the one its XmlSerializer format creates for the operation):
/// the request and reply envelopes are compared, and each side reads the other's.
/// </summary>
[TestClass]
public class WcfOperationTests
{
    public static IEnumerable<object?[]> Operations()
    {
        // contract, operation, request parameters, reply parameters, result
        yield return [typeof(ICalculator), "Add", new object?[] { 2, 3 }, new object?[] { 2, 3 }, 5];
        yield return [typeof(ICalculator), "Echo", new object?[] { "hi" }, new object?[] { "hi" }, "hi"];
        yield return [typeof(ICalculator), "Echo", new object?[] { null }, new object?[] { null }, null];
        yield return [typeof(ICalculator), "Reset", Array.Empty<object?>(), Array.Empty<object?>(), null];
        yield return [typeof(ICalculator), "Split", new object?[] { 100m, null, 3 }, new object?[] { 100m, 20m, 4 }, 80m];
        yield return [typeof(ICalculator), "Sum", new object?[] { new[] { 1.5, 2.5 } }, new object?[] { new[] { 1.5, 2.5 } }, 4.0];
        yield return [typeof(ICalculator), "Find", new object?[] { "A1", 5 }, new object?[] { "A1", 5 }, new Account { Number = "A1" }];
        yield return [typeof(ICalculator), "Find", new object?[] { "x", null }, new object?[] { "x", null }, null];
        yield return [typeof(ICalculator), "Lookup", new object?[] { new DateTime(2026, 10, 12, 8, 0, 0) }, new object?[] { new DateTime(2026, 10, 12, 8, 0, 0) }, new[] { "a", "b" }];
        yield return [typeof(ICalculator), "Codes", new object?[] { new DateTime(2026, 10, 12) }, new object?[] { new DateTime(2026, 10, 12) }, new[] { "c1", "c2" }];
        yield return [typeof(ICalculator), "Notify", new object?[] { "n" }, null, null];
        yield return [typeof(IRpcCalculator), "Add", new object?[] { 2, 3 }, new object?[] { 2, 3 }, 5];
        yield return [typeof(IRpcCalculator), "Greet", new object?[] { "Ann", null }, new object?[] { "Ann", 3 }, "Hello Ann"];
    }

    private static SoapOperation Reflected(Type contract, string name)
    {
#pragma warning disable IL2026
        return SoapServiceContract.FromType(contract).FindOperation(name)!;
#pragma warning restore IL2026
    }

    private static SoapOperation Generated(Type contract, string name) =>
        (contract == typeof(ICalculator) ? WcfTestContext.Default.ICalculator : WcfTestContext.Default.IRpcCalculator).FindOperation(name)!;

    [TestMethod]
    [DynamicData(nameof(Operations))]
    public void RequestsMatchWcf(Type contract, string name, object?[] request, object?[]? replyParameters, object? result)
    {
        object formatter = WcfFormatter(contract, name);
        SoapOperation operation = Reflected(contract, name);
        bool[] inRequest = operation.Parameters.Select(p => p.Direction != SoapParameterDirection.Out).ToArray();

        string wcf = Write(((IClientMessageFormatter)formatter).SerializeRequest(MessageVersion.Soap11, Pick(request, inRequest)));
        string ours = SoapSerializer.SerializeRequest(operation, request);
        Assert.AreEqual(Normalize(wcf), Normalize(ours), $"\nWCF: {wcf}\nXmlNext.Text.Xml: {ours}");
        Assert.AreEqual(ours, SoapSerializer.SerializeRequest(Generated(contract, name), request), "generated");

        // Each reads the other's request.
        object?[] wcfRead = new object?[inRequest.Count(x => x)];
        InvokeDispatch(formatter, "DeserializeRequest", Read(ours), wcfRead);
        AssertValues(Pick(request, inRequest), wcfRead, "WCF reading XmlNext.Text.Xml's request");
        AssertValues(Pick(request, inRequest), Pick(SoapSerializer.DeserializeRequest(operation, wcf), inRequest), "XmlNext.Text.Xml reading WCF's request");
    }

    [TestMethod]
    [DynamicData(nameof(Operations))]
    public void RepliesMatchWcf(Type contract, string name, object?[] request, object?[]? replyParameters, object? result)
    {
        SoapOperation operation = Reflected(contract, name);
        if (replyParameters is null)
        {
            Assert.IsTrue(operation.IsOneWay);
            Assert.ThrowsExactly<InvalidOperationException>(() => SoapSerializer.SerializeReply(operation, null));
            return;
        }

        object formatter = WcfFormatter(contract, name);
        bool[] inReply = operation.Parameters.Select(p => p.Direction != SoapParameterDirection.In).ToArray();

        string wcf = Write((Message)InvokeDispatch(formatter, "SerializeReply", MessageVersion.Soap11, Pick(replyParameters, inReply), result)!);
        string ours = SoapSerializer.SerializeReply(operation, result, replyParameters);
        Assert.AreEqual(Normalize(wcf), Normalize(ours), $"\nWCF: {wcf}\nXmlNext.Text.Xml: {ours}");
        Assert.AreEqual(ours, SoapSerializer.SerializeReply(Generated(contract, name), result, replyParameters), "generated");

        // Each reads the other's reply.
        object?[] wcfOuts = new object?[inReply.Count(x => x)];
        object? wcfResult = ((IClientMessageFormatter)formatter).DeserializeReply(Read(ours), wcfOuts);
        AssertValue(result, wcfResult, "WCF reading XmlNext.Text.Xml's reply: result");
        AssertValues(Pick(replyParameters, inReply), wcfOuts, "WCF reading XmlNext.Text.Xml's reply");

        object?[] ourOuts = new object?[operation.Parameters.Count];
        object? ourResult = SoapSerializer.DeserializeReply(operation, wcf, ourOuts);
        AssertValue(result, ourResult, "XmlNext.Text.Xml reading WCF's reply: result");
        AssertValues(Pick(replyParameters, inReply), Pick(ourOuts, inReply), "XmlNext.Text.Xml reading WCF's reply");
    }

    [TestMethod]
    public void OperationsDescribeTheirParameters()
    {
        foreach (SoapOperation split in new[] { Reflected(typeof(ICalculator), "Split"), Generated(typeof(ICalculator), "Split") })
        {
            CollectionAssert.AreEqual(new[] { "total", "tax", "count" }, split.Parameters.Select(p => p.Name).ToArray());
            CollectionAssert.AreEqual(
                new[] { SoapParameterDirection.In, SoapParameterDirection.Out, SoapParameterDirection.InOut },
                split.Parameters.Select(p => p.Direction).ToArray());
            Assert.AreEqual("SplitResult", split.ReturnParameter!.Name);
            Assert.AreEqual(typeof(int), split.Parameters[2].Type);
        }

        foreach (SoapOperation sum in new[] { Reflected(typeof(ICalculator), "Sum"), Generated(typeof(ICalculator), "Sum") })
        {
            Assert.AreEqual("values", sum.Parameters[0].Name);
            Assert.AreEqual("sum", sum.ReturnParameter!.Name);
        }

        Assert.AreEqual("LookupResult", Reflected(typeof(ICalculator), "Lookup").ReturnParameter!.Name);
        Assert.IsNull(Reflected(typeof(ICalculator), "Reset").ReturnParameter);
    }

    [TestMethod]
    public void ParameterCountsAreChecked()
    {
        SoapOperation add = Reflected(typeof(ICalculator), "Add");
        Assert.ThrowsExactly<ArgumentException>(() => SoapSerializer.SerializeRequest(add, [1]));
        Assert.ThrowsExactly<ArgumentException>(() => SoapSerializer.DeserializeReply(add, SoapSerializer.SerializeReply(add, 3), new object?[1]));
    }

    [TestMethod]
    public void MissingValueTypePartsAreTheirDefault()
    {
        SoapOperation add = Reflected(typeof(ICalculator), "Add");
        string xml = SoapSerializer.SerializeRequest(add, [2, 3]).Replace("<a>2</a>", "");
        object?[] values = SoapSerializer.DeserializeRequest(add, xml);
        Assert.AreEqual(0, values[0]);
        Assert.AreEqual(3, values[1]);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// The operation formatter WCF's XmlSerializer format creates for the operation (internal: the one its client and
    /// dispatcher use); it implements IClientMessageFormatter and the service-side IDispatchMessageFormatter.
    /// </summary>
    internal static object WcfFormatter(Type contract, string name)
    {
        OperationDescription operation = ContractDescription.GetContract(contract).Operations.Find(name)
            ?? throw new InvalidOperationException($"WCF has no operation '{name}'.");
        // OfType: OperationBehaviors is a KeyedCollection<Type, IOperationBehavior> (no Find<T>).
        XmlSerializerOperationBehavior behavior = operation.OperationBehaviors.OfType<XmlSerializerOperationBehavior>().FirstOrDefault()
            ?? throw new InvalidOperationException($"The operation '{name}' does not use the XmlSerializer format.");
        MethodInfo create = typeof(XmlSerializerOperationBehavior).GetMethod("CreateFormatter", BindingFlags.Instance | BindingFlags.NonPublic, Type.EmptyTypes)
            ?? throw new InvalidOperationException("XmlSerializerOperationBehavior.CreateFormatter() was not found in this WCF version.");
        return create.Invoke(behavior, null)!;
    }

    /// <summary>
    /// Calls the formatter's service-side method (IDispatchMessageFormatter is not public in the WCF client packages, but
    /// WCF's operation formatter implements it).
    /// </summary>
    internal static object? InvokeDispatch(object formatter, string name, params object?[] arguments)
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        for (Type? type = formatter.GetType(); type is not null; type = type.BaseType)
        {
            foreach (MethodInfo method in type.GetMethods(Flags | BindingFlags.DeclaredOnly))
            {
                if ((method.Name == name || method.Name.EndsWith("." + name, StringComparison.Ordinal)) && method.GetParameters().Length == arguments.Length)
                {
                    try
                    {
                        return method.Invoke(formatter, arguments);
                    }
                    catch (TargetInvocationException e) when (e.InnerException is not null)
                    {
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                    }
                }
            }
        }

        throw new InvalidOperationException($"WCF's operation formatter '{formatter.GetType()}' has no {name} method.");
    }

    internal static object?[] Pick(object?[] values, bool[] keep)
    {
        var picked = new List<object?>();
        for (int i = 0; i < values.Length; i++)
        {
            if (keep[i])
            {
                picked.Add(values[i]);
            }
        }

        return picked.ToArray();
    }

    internal static void AssertValues(object?[] expected, object?[] actual, string message)
    {
        Assert.HasCount(expected.Length, actual, message);
        for (int i = 0; i < expected.Length; i++)
        {
            AssertValue(expected[i], actual[i], $"{message} [{i}]");
        }
    }

    internal static void AssertValue(object? expected, object? actual, string message)
    {
        switch (expected)
        {
            case Account account:
                Account? actualAccount = actual as Account;
                Assert.IsNotNull(actualAccount, message);
                Assert.AreEqual(account.Number, actualAccount.Number, message);
                break;
            case DcsAddress address:
                DcsAddress? actualAddress = actual as DcsAddress;
                Assert.IsNotNull(actualAddress, message);
                Assert.AreEqual(address.Street, actualAddress.Street, message);
                Assert.AreEqual(address.City, actualAddress.City, message);
                break;
            case IEnumerable items when expected is not string:
                IEnumerable? actualItems = actual as IEnumerable;
                Assert.IsNotNull(actualItems, message);
                CollectionAssert.AreEqual(items.Cast<object>().ToArray(), actualItems.Cast<object>().ToArray(), message);
                break;
            default:
                Assert.AreEqual(expected, actual, message);
                break;
        }
    }

    internal static string Write(Message message)
    {
        message.Headers.Action = null; // WCF's internal addressing-none header (its HTTP transport sends the action as SOAPAction)
        var text = new StringBuilder();
        using (XmlWriter writer = XmlWriter.Create(text, new XmlWriterSettings { OmitXmlDeclaration = true }))
        {
            message.WriteMessage(writer);
        }

        return text.ToString();
    }

    internal static Message Read(string envelope) =>
        Message.CreateMessage(XmlReader.Create(new StringReader(envelope)), int.MaxValue, MessageVersion.Soap11);

    internal static string Normalize(string xml)
    {
        XDocument document = XDocument.Parse(xml);
        foreach (XElement element in document.Descendants().ToList())
        {
            element.Attributes().Where(a => a.IsNamespaceDeclaration).Remove();
        }

        return document.Root!.ToString(SaveOptions.DisableFormatting);
    }
}
