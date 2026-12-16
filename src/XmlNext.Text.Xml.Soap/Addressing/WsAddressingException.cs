using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml.Soap.Addressing;

/// <summary>
/// The fault codes of WS-Addressing (SOAP binding). The main codes depend on the version (1.0 renamed the August 2004
/// <c>…MessageInformationHeader…</c> codes); the subcodes exist in WS-Addressing 1.0 only.
/// </summary>
public static class WsAddressingFaultCodes
{
    /// <summary>A header is invalid (1.0 <c>InvalidAddressingHeader</c>, August 2004 <c>InvalidMessageInformationHeader</c>).</summary>
    public static SoapFaultCode InvalidAddressingHeader(WsAddressingVersion version) => Create(version, "InvalidAddressingHeader", "InvalidMessageInformationHeader");

    /// <summary>A required header is missing (1.0 <c>MessageAddressingHeaderRequired</c>, August 2004 <c>MessageInformationHeaderRequired</c>).</summary>
    public static SoapFaultCode MessageAddressingHeaderRequired(WsAddressingVersion version) => Create(version, "MessageAddressingHeaderRequired", "MessageInformationHeaderRequired");

    /// <summary>No endpoint can be found at the <c>To</c> address.</summary>
    public static SoapFaultCode DestinationUnreachable(WsAddressingVersion version) => Create(version, "DestinationUnreachable", "DestinationUnreachable");

    /// <summary>The endpoint does not support the <c>Action</c>.</summary>
    public static SoapFaultCode ActionNotSupported(WsAddressingVersion version) => Create(version, "ActionNotSupported", "ActionNotSupported");

    /// <summary>The endpoint is unable to process the message at this time (a <see cref="SoapFaultCode.Receiver"/> fault).</summary>
    public static SoapFaultCode EndpointUnavailable(WsAddressingVersion version) => Create(version, "EndpointUnavailable", "EndpointUnavailable");

    /// <summary>1.0 subcode of <see cref="InvalidAddressingHeader"/>: an address is not valid.</summary>
    public static SoapFaultCode InvalidAddress { get; } = new SoapFaultCode("InvalidAddress", WsAddressingNamespaces.WsAddressing10);

    /// <summary>1.0 subcode of <see cref="InvalidAddressingHeader"/>: an endpoint reference is not valid.</summary>
    public static SoapFaultCode InvalidEpr { get; } = new SoapFaultCode("InvalidEPR", WsAddressingNamespaces.WsAddressing10);

    /// <summary>1.0 subcode of <see cref="InvalidAddressingHeader"/>: a header occurs more than once.</summary>
    public static SoapFaultCode InvalidCardinality { get; } = new SoapFaultCode("InvalidCardinality", WsAddressingNamespaces.WsAddressing10);

    /// <summary>1.0 subcode of <see cref="InvalidAddressingHeader"/>: an endpoint reference has no <c>Address</c>.</summary>
    public static SoapFaultCode MissingAddressInEpr { get; } = new SoapFaultCode("MissingAddressInEPR", WsAddressingNamespaces.WsAddressing10);

    /// <summary>1.0 subcode of <see cref="InvalidAddressingHeader"/>: the <c>MessageID</c> was already received.</summary>
    public static SoapFaultCode DuplicateMessageId { get; } = new SoapFaultCode("DuplicateMessageID", WsAddressingNamespaces.WsAddressing10);

    /// <summary>1.0 subcode of <see cref="InvalidAddressingHeader"/>: the <c>Action</c> does not match the SOAP action.</summary>
    public static SoapFaultCode ActionMismatch { get; } = new SoapFaultCode("ActionMismatch", WsAddressingNamespaces.WsAddressing10);

    /// <summary>1.0 subcode of <see cref="InvalidAddressingHeader"/>: only anonymous addresses are supported.</summary>
    public static SoapFaultCode OnlyAnonymousAddressSupported { get; } = new SoapFaultCode("OnlyAnonymousAddressSupported", WsAddressingNamespaces.WsAddressing10);

    /// <summary>1.0 subcode of <see cref="InvalidAddressingHeader"/>: anonymous addresses are not supported.</summary>
    public static SoapFaultCode OnlyNonAnonymousAddressSupported { get; } = new SoapFaultCode("OnlyNonAnonymousAddressSupported", WsAddressingNamespaces.WsAddressing10);

    private static SoapFaultCode Create(WsAddressingVersion version, string name10, string name2004) =>
        version == WsAddressingVersion.WsAddressingAugust2004
            ? new SoapFaultCode(name2004, WsAddressingNamespaces.WsAddressingAugust2004)
            : new SoapFaultCode(name10, WsAddressingNamespaces.WsAddressing10);
}

/// <summary>A WS-Addressing processing error, with the fault code to report (<see cref="WsAddressingFaultCodes"/>).</summary>
public class WsAddressingException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="faultCode">The WS-Addressing fault code (for example <see cref="WsAddressingFaultCodes.InvalidAddressingHeader"/>).</param>
    /// <param name="message">The reason.</param>
    /// <param name="subcode">A 1.0 subcode (for example <see cref="WsAddressingFaultCodes.InvalidCardinality"/>), or null.</param>
    /// <param name="problemHeader">The local name of the header at fault (for example <c>To</c>), or null.</param>
    /// <param name="innerException">The cause, or null.</param>
    public WsAddressingException(SoapFaultCode faultCode, string message, SoapFaultCode? subcode = null, string? problemHeader = null, Exception? innerException = null)
        : base(message, innerException)
    {
        ArgumentNullException.ThrowIfNull(faultCode);

        FaultCode = faultCode;
        Subcode = subcode;
        ProblemHeader = problemHeader;
    }

    /// <summary>Gets the WS-Addressing fault code.</summary>
    public SoapFaultCode FaultCode { get; }

    /// <summary>Gets the WS-Addressing 1.0 subcode, or null.</summary>
    public SoapFaultCode? Subcode { get; }

    /// <summary>Gets the local name of the WS-Addressing header at fault (for example <c>To</c>), or null.</summary>
    public string? ProblemHeader { get; }

    /// <summary>
    /// Creates the fault to return: the WS-Addressing code itself in SOAP 1.1, and in SOAP 1.2 a
    /// <see cref="SoapFaultCode.Sender"/> code (<see cref="SoapFaultCode.Receiver"/> for <c>EndpointUnavailable</c>) with the
    /// code and its <see cref="Subcode"/> nested under it. For WS-Addressing 1.0 over SOAP 1.2, <see cref="ProblemHeader"/> is
    /// added as a <c>wsa:ProblemHeaderQName</c> detail.
    /// </summary>
    /// <remarks>Send the fault with the fault action: see <see cref="WsAddressingHeaders.CreateFaultReply"/>.</remarks>
    public SoapFault ToFault(SoapVersion version)
    {
        if (version == SoapVersion.Soap11)
        {
            return new SoapFault(FaultCode, Message);
        }

        SoapFaultCode top = FaultCode.Name == "EndpointUnavailable" ? SoapFaultCode.Receiver : SoapFaultCode.Sender;
        var fault = new SoapFault(top.WithSubcode(FaultCode.WithSubcode(Subcode)), Message);
        if (!string.IsNullOrEmpty(ProblemHeader) && FaultCode.Namespace == WsAddressingNamespaces.WsAddressing10)
        {
            var detail = new XmlElementNode("wsa:ProblemHeaderQName", "wsa:" + ProblemHeader);
            detail.Attributes.Add("xmlns:wsa", WsAddressingNamespaces.WsAddressing10);
            fault.Details.Add(detail);
        }

        return fault;
    }
}
