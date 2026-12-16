using System.ServiceModel;
using XmlNext.Text.Xml.Serialization;

namespace XmlNext.Text.Xml.Soap.Tests;

// WCF contracts as they are written for WCF (System.ServiceModel attributes only), taken from the WCF documentation
// ("Using Message Contracts", MessageContractAttribute): XmlNext.Text.Xml.Soap reads them unchanged.

[ServiceContract(Namespace = "Microsoft.WCF.Documentation")]
[XmlSerializerFormat] // without it WCF would use the DataContractSerializer
public interface IMessagingHello
{
    [OperationContract(Action = "http://GreetingMessage/Action", ReplyAction = "http://HelloResponseMessage/Action")]
    HelloResponseMessage Hello(HelloGreetingMessage msg);
}

[MessageContract]
public class HelloResponseMessage
{
    [MessageBodyMember(Name = "ResponseToGreeting", Namespace = "http://www.examples.com")]
    public string? Response { get; set; }

    [MessageHeader(Name = "OutOfBandData", Namespace = "http://www.examples.com", MustUnderstand = true)]
    public string? ExtraValues { get; set; }
}

[MessageContract]
public class HelloGreetingMessage
{
    [MessageBodyMember(Name = "Salutations", Namespace = "http://www.examples.com")]
    public string? Greeting { get; set; }
}

public class Account
{
    public string? Number { get; set; }
}

/// <summary>Headers and body parts named after their members, in the service's namespace; parts in alphabetical order.</summary>
[MessageContract]
public class BankingTransaction
{
    [MessageHeader]
    public string? operation;

    [MessageHeader]
    public DateTime transactionDate;

    [MessageBodyMember]
    public Account? sourceAccount;

    [MessageBodyMember]
    public Account? targetAccount;

    [MessageBodyMember]
    public int amount;

    /// <summary>Not marked: not part of the message (as in WCF).</summary>
    public string? Note;
}

/// <summary>Order puts amount last; not wrapped: the parts are the children of Body.</summary>
[MessageContract(IsWrapped = false)]
public class OrderedTransfer
{
    [MessageBodyMember(Order = 1)]
    public Account? sourceAccount;

    [MessageBodyMember(Order = 2)]
    public Account? targetAccount;

    [MessageBodyMember(Order = 3)]
    public int amount;

    [MessageHeaderArray(Namespace = "urn:audit")]
    public string[]? Audit;
}

[MessageContract(WrapperName = "Receipt", WrapperNamespace = "urn:bank")]
public class BankingReceipt
{
    [MessageBodyMember(Namespace = "urn:bank")]
    public string? Reference { get; set; }
}

/// <summary>Inheritance (WCF): headers and parts of the base and derived classes, the parts sorted all together.</summary>
[MessageContract]
public class PersonRecord
{
    [MessageHeader(Name = "ID")]
    public int personID;

    [MessageBodyMember]
    public string? patientName;
}

[MessageContract]
public class PatientRecord : PersonRecord
{
    [MessageHeader(Name = "PatientID")]
    public int patientID;

    [MessageBodyMember]
    public string? diagnosis;
}

[ServiceContract]
[XmlSerializerFormat]
public interface IBankService
{
    [OperationContract]
    BankingReceipt Transfer(BankingTransaction transaction);

    [OperationContract(IsOneWay = true)]
    [XmlSerializerFormat(Style = OperationFormatStyle.Rpc)]
    void Audit(string entry);

    [OperationContract(Name = "GetBalance")]
    Task<decimal> GetBalanceAsync(string account);

    [OperationContract]
    Task PingAsync();

    [OperationContract]
    PatientRecord Admit(PersonRecord person);

    /// <summary>Not an operation (no [OperationContract]).</summary>
    void Helper();
}

/// <summary>Invalid, as in WCF: a derived class declares a header of the same name as the base class's.</summary>
[MessageContract]
public class DuplicateHeaderRecord : PersonRecord
{
    [MessageHeader(Name = "ID")]
    public int otherID;
}

/// <summary>The same contract with XmlNext.Text.Xml.Soap's own attributes.</summary>
[SoapMessageContract(WrapperName = "Order", WrapperNamespace = "urn:orders")]
public class OwnOrderMessage
{
    [SoapHeader(Namespace = "urn:h")]
    public string? Session { get; set; }

    [SoapBody(Order = 2, Namespace = "urn:orders")]
    public string? Note { get; set; }

    [SoapBody(Order = 1)]
    public int Quantity { get; set; }

    [SoapHeaderArray(Name = "Tag", Namespace = "urn:h")]
    public string[]? Tags { get; set; }

    public string? NotPart { get; set; }
}

public class BankFault
{
    public string? Reason { get; set; }
}

public class LimitFault<T>
{
    public T? Limit { get; set; }
}

/// <summary>
/// Faults (default and explicit names, actions and namespaces), a synchronous method with its task-based twin (one
/// operation), ReplyAction "*" (no reply action) and a contract without a namespace (actions start with "urn:").
/// </summary>
[ServiceContract(Namespace = "")]
[XmlSerializerFormat]
public interface IFaultingService
{
    [OperationContract]
    [FaultContract(typeof(BankFault))]
    [FaultContract(typeof(LimitFault<int>), Name = "Limit", Namespace = "urn:limits")]
    string Withdraw(string account);

    /// <summary>WCF: the twin's other attributes (faults included) must be on the synchronous method only.</summary>
    [OperationContract]
    Task<string> WithdrawAsync(string account);

    [OperationContract(ReplyAction = "*")]
    string Legacy(string input);

    [OperationContract(Action = "urn:custom/Notify")]
    [FaultContract(typeof(BankFault), Action = "urn:custom/NotifyFault")]
    [FaultContract(typeof(LimitFault<string>))]
    void Notify(string text);
}

/// <summary>Non-public headers and body parts are part of the message (as in WCF).</summary>
[MessageContract]
public class PrivatePartsMessage
{
    [MessageHeader]
    private string? token;

    [MessageBodyMember]
    internal int count;

    [MessageBodyMember]
    private string? Label { get; set; }

    public PrivatePartsMessage()
    {
    }

    public PrivatePartsMessage(string token, int count, string label)
    {
        this.token = token;
        this.count = count;
        Label = label;
    }

    public override string ToString() => $"{token}/{count}/{Label}";
}

/// <summary>WCF orders headers by namespace, then name (ordinal), whatever the declaration order.</summary>
[MessageContract]
public class HeaderOrderMessage
{
    [MessageHeader(Namespace = "urn:z")]
    public string? A;

    [MessageHeader(Namespace = "urn:a")]
    public string? b;

    [MessageHeader(Namespace = "urn:a")]
    public string? C;

    [MessageBodyMember]
    public string? Body;
}

/// <summary>Service contracts and their messages from a generated context (no reflection on WCF's attributes).</summary>
[XmlSerializable(typeof(IMessagingHello))]
[XmlSerializable(typeof(IBankService))]
[XmlSerializable(typeof(ICalculator))]
[XmlSerializable(typeof(IRpcCalculator))]
[XmlSerializable(typeof(IFaultingService))]
[XmlSerializable(typeof(PrivatePartsMessage))]
[XmlSerializable(typeof(HeaderOrderMessage))]
[XmlSerializable(typeof(SvcutilRequest))]
[XmlSerializable(typeof(SvcutilUnwrapped))]
[XmlSerializable(typeof(HelloGreetingMessage))]
[XmlSerializable(typeof(HelloResponseMessage))]
[XmlSerializable(typeof(BankingTransaction))]
[XmlSerializable(typeof(OrderedTransfer))]
[XmlSerializable(typeof(PatientRecord))]
[XmlSerializable(typeof(OwnOrderMessage))]
internal partial class WcfTestContext : XmlSerializerContext
{
}
