using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;

namespace XmlNext.Text.Xml.Soap.Tests;

[XmlRoot(Namespace = "urn:quotes")]
public class GetQuote
{
    public string Symbol { get; set; } = "";
}

[XmlRoot(Namespace = "urn:quotes")]
public class GetQuoteResponse
{
    public decimal Price { get; set; }
}

[XmlRoot("Auth", Namespace = "urn:auth")]
public class AuthHeader
{
    public string User { get; set; } = "";

    public string Token { get; set; } = "";
}

[XmlRoot(Namespace = "urn:quotes")]
public class QuoteError
{
    public int Code { get; set; }

    public string Message { get; set; } = "";
}

/// <summary>A message contract: two header blocks (one renamed) and a body.</summary>
public class QuoteRequestMessage
{
    [SoapHeader(MustUnderstand = true)]
    public AuthHeader? Auth { get; set; }

    [SoapHeader(Name = "TraceId", Namespace = "urn:trace")]
    public string? TraceId { get; set; }

    [SoapBody]
    public GetQuote? Request { get; set; }
}

/// <summary>A message contract whose body element is renamed and which keeps a header as XML.</summary>
public class RenamedMessage
{
    [SoapHeader(Name = "Security", Namespace = "urn:sec")]
    public XmlElementNode? Security { get; set; }

    [SoapBody(Name = "Quote", Namespace = "urn:renamed")]
    public GetQuote? Request { get; set; }
}

/// <summary>Invalid: a member without [SoapHeader] or [SoapBody].</summary>
public class UnmarkedMessage
{
    [SoapBody]
    public GetQuote? Request { get; set; }

    public string? Stray { get; set; }
}

/// <summary>Contracts for the Native AOT path: no reflection is used when reading or writing through it.</summary>
[XmlSerializable(typeof(GetQuote))]
[XmlSerializable(typeof(GetQuoteResponse))]
[XmlSerializable(typeof(AuthHeader))]
[XmlSerializable(typeof(QuoteError))]
[XmlSerializable(typeof(QuoteRequestMessage))]
[XmlSerializable(typeof(SecuredQuoteMessage))]   // WsSecurityHeader member: a contract with its converter
[XmlSerializable(typeof(AddressedQuoteMessage))] // WsAddressingHeaders + WsSecurityHeader members
internal partial class SoapTestContext : XmlSerializerContext
{
}
