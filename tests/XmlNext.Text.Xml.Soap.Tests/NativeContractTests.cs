using XmlNext.Text.Xml.Serialization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace XmlNext.Text.Xml.Soap.Tests;

/// <summary><see cref="IBankService"/> with XmlNext.Text.Xml.Soap's attributes (no System.ServiceModel).</summary>
[SoapServiceContract(Name = "IBankService")]
public interface INativeBankService
{
    [SoapOperationContract]
    BankingReceipt Transfer(BankingTransaction transaction);

    [SoapOperationContract(IsOneWay = true, Style = SoapOperationStyle.Rpc)]
    void Audit(string entry);

    [SoapOperationContract(Name = "GetBalance")]
    Task<decimal> GetBalanceAsync(string account);

    [SoapOperationContract]
    Task PingAsync();

    [SoapOperationContract]
    PatientRecord Admit(PersonRecord person);

    void Helper();
}

/// <summary><see cref="IFaultingService"/> with XmlNext.Text.Xml.Soap's attributes.</summary>
[SoapServiceContract(Name = "IFaultingService", Namespace = "")]
public interface INativeFaultingService
{
    [SoapOperationContract]
    [SoapFaultContract(typeof(BankFault))]
    [SoapFaultContract(typeof(LimitFault<int>), Name = "Limit", Namespace = "urn:limits")]
    string Withdraw(string account);

    [SoapOperationContract]
    Task<string> WithdrawAsync(string account);

    [SoapOperationContract(ReplyAction = "*")]
    string Legacy([SoapMessageParameter(Name = "in")] string input);

    [SoapOperationContract(Action = "urn:custom/Notify")]
    [SoapFaultContract(typeof(BankFault), Action = "urn:custom/NotifyFault")]
    [SoapFaultContract(typeof(LimitFault<string>))]
    void Notify(string text);
}

[XmlSerializable(typeof(INativeBankService))]
[XmlSerializable(typeof(INativeFaultingService))]
[XmlSerializable(typeof(AuthHeader))] // a header block in OperationStreamTests
internal partial class NativeContractContext : XmlSerializerContext
{
}

/// <summary>
/// The service contract attributes of XmlNext.Text.Xml.Soap describe the same operations, with the same messages, as WCF's
/// (with [XmlSerializerFormat]), through reflection and through a generated context.
/// </summary>
[TestClass]
public class NativeContractTests
{
#pragma warning disable IL2026, IL3050 // reflection on test contracts
    private static SoapServiceContract Wcf(Type type) => SoapServiceContract.FromType(type);

    private static SoapServiceContract Native(Type type) => SoapServiceContract.FromType(type);
#pragma warning restore IL2026, IL3050

    public static IEnumerable<object[]> Contracts() =>
    [
        [typeof(IBankService), typeof(INativeBankService)],
        [typeof(IFaultingService), typeof(INativeFaultingService)],
    ];

    [TestMethod]
    [DynamicData(nameof(Contracts))]
    public void DescribesTheSameOperationsAsWcfAttributes(Type wcfType, Type nativeType)
    {
        SoapServiceContract wcf = Wcf(wcfType);
        SoapServiceContract generated = nativeType == typeof(INativeBankService)
            ? NativeContractContext.Default.INativeBankService
            : NativeContractContext.Default.INativeFaultingService;

        foreach (SoapServiceContract native in new[] { Native(nativeType), generated })
        {
            Assert.AreEqual(wcf.Name, native.Name);
            Assert.AreEqual(wcf.Namespace, native.Namespace);
            CollectionAssert.AreEqual(wcf.Operations.Select(o => o.Name).ToArray(), native.Operations.Select(o => o.Name).ToArray());
            foreach (SoapOperation expected in wcf.Operations)
            {
                SoapOperation actual = native.FindOperation(expected.Name)!;
                string what = $"{native.ContractType.Name}.{expected.Name}";
                Assert.AreEqual(expected.Action, actual.Action, what);
                Assert.AreEqual(expected.ReplyAction, actual.ReplyAction, what);
                Assert.AreEqual(expected.IsOneWay, actual.IsOneWay, what);
                Assert.AreEqual(expected.Style, actual.Style, what);
                Assert.AreEqual(expected.IsXmlSerializerFormat, actual.IsXmlSerializerFormat, what);
                Assert.AreEqual(expected.MethodName, actual.MethodName, what);
                Assert.AreEqual(expected.ReturnType, actual.ReturnType, what);
                Assert.AreEqual(expected.RequestType, actual.RequestType, what);
                Assert.AreEqual(expected.ResponseType, actual.ResponseType, what);
                CollectionAssert.AreEqual(expected.ParameterTypes.ToArray(), actual.ParameterTypes.ToArray(), what);
                Assert.AreEqual(expected.ReturnParameter?.Name, actual.ReturnParameter?.Name, what);
                CollectionAssert.AreEqual(expected.Faults.Select(Describe).ToArray(), actual.Faults.Select(Describe).ToArray(), what);
                if (expected.Name != "Legacy")
                {
                    CollectionAssert.AreEqual(expected.Parameters.Select(p => p.Name).ToArray(), actual.Parameters.Select(p => p.Name).ToArray(), what);
                }
            }
        }
    }

    private static string Describe(SoapFaultContract fault) => $"{fault.DetailType}|{fault.Action}|{fault.Name}|{fault.Namespace}";

    [TestMethod]
    public void WritesTheSameMessagesAsWcfAttributes()
    {
        (Type Wcf, Type Native, string Operation, object?[] Arguments, object? Result)[] cases =
        [
            (typeof(IBankService), typeof(INativeBankService), "Audit", ["entry 1"], null),
            (typeof(IBankService), typeof(INativeBankService), "GetBalance", ["ACC-1"], 12.5m),
            (typeof(IFaultingService), typeof(INativeFaultingService), "Withdraw", ["ACC-2"], "ok"),
            (typeof(IFaultingService), typeof(INativeFaultingService), "Notify", ["text"], null),
        ];

        foreach ((Type wcfType, Type nativeType, string name, object?[] arguments, object? result) in cases)
        {
            SoapOperation wcf = Wcf(wcfType).FindOperation(name)!;
            SoapOperation native = Native(nativeType).FindOperation(name)!;
            Assert.AreEqual(SoapSerializer.SerializeRequest(wcf, arguments), SoapSerializer.SerializeRequest(native, arguments), name);
            if (!wcf.IsOneWay)
            {
                Assert.AreEqual(SoapSerializer.SerializeReply(wcf, result), SoapSerializer.SerializeReply(native, result), name);
            }
        }
    }

    [TestMethod]
    public void MessageParameterNamesTheElement()
    {
        SoapOperation legacy = Native(typeof(INativeFaultingService)).FindOperation("Legacy")!;
        Assert.AreEqual("in", legacy.Parameters[0].Name);
        Assert.AreEqual("in", NativeContractContext.Default.INativeFaultingService.FindOperation("Legacy")!.Parameters[0].Name);
        StringAssert.Contains(SoapSerializer.SerializeRequest(legacy, ["x"]), "<in>x</in>");
    }
}
