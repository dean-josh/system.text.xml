using System;
using System.Threading;
using System.Threading.Tasks;
using XmlNext.Text.Xml.Soap.Addressing;
using XmlNext.Text.Xml.Soap.Security;
using Microsoft.AspNetCore.Http;

namespace XmlNext.Text.Xml.Soap.AspNetCore;

/// <summary>The settings of a SOAP endpoint (<c>MapSoapService</c>).</summary>
public sealed class SoapServiceOptions
{
    /// <summary>
    /// Gets or sets the SOAP options: known header types and content options. The version of each reply is the request's
    /// (from its content type), whatever these options say. Null uses <see cref="SoapSerializerOptions.Default"/>.
    /// </summary>
    public SoapSerializerOptions? SerializerOptions { get; set; }

    /// <summary>
    /// Gets or sets whether an unexpected exception's message is sent in the fault (WCF's <c>IncludeExceptionDetailInFaults</c>).
    /// Default false: the fault says only that the server could not process the request, and the exception is logged.
    /// </summary>
    public bool IncludeExceptionDetailInFaults { get; set; }

    /// <summary>
    /// Gets or sets how a request's WS-Security header is checked (<see cref="WsSecurityHeader.Validate"/>): its timestamp
    /// and the age of its username token, and whether they are required. Null checks nothing unless
    /// <see cref="ValidateUsernameToken"/> is set (then a username token is required).
    /// </summary>
    public WsSecurityValidationOptions? Security { get; set; }

    /// <summary>
    /// Gets or sets the check of a request's username token (for example, <c>token.VerifyPassword(storedPassword)</c>):
    /// false fails the request with a <c>wsse:FailedAuthentication</c> fault before the operation runs.
    /// </summary>
    public Func<WsUsernameToken, HttpContext, ValueTask<bool>>? ValidateUsernameToken { get; set; }

    /// <summary>
    /// Gets or sets a hook called after a request is read and before its operation runs: it can check or read the header
    /// blocks, and fail the request by throwing <see cref="SoapFaultException"/>.
    /// </summary>
    public Func<SoapServiceRequest, CancellationToken, ValueTask>? OnRequest { get; set; }

    /// <summary>
    /// Gets or sets how requests' signatures are checked (WS-Security X.509; see <see cref="WsSecuritySignature"/>), or null
    /// not to check them. With it, every request must be signed by a trusted certificate (the Body and a Timestamp by
    /// default), or it gets a <c>wsse:FailedCheck</c> fault before the operation runs; requests are read whole first
    /// (up to <see cref="MaxBufferedRequestSize"/>). <see cref="SoapServiceRequest.Signature"/> tells the service who signed.
    /// </summary>
    public WsSignatureVerificationOptions? SignatureVerification { get; set; }

    /// <summary>
    /// Gets or sets the largest request read into memory, in bytes (default 4 MB): requests are buffered when signatures
    /// are checked or messages inspected; a larger one gets a Sender fault.
    /// </summary>
    public int MaxBufferedRequestSize { get; set; } = 4 * 1024 * 1024;

    /// <summary>
    /// Gets or sets a message inspector: it gets each whole request envelope (after its signature is checked, before it is
    /// read; requests are buffered, up to <see cref="MaxBufferedRequestSize"/>) and each reply or fault envelope (after it is
    /// written, before it is signed and sent), with the HTTP context, and may log or replace them (see
    /// <see cref="SoapMessageInspection"/>). An exception it throws for a request is answered with a fault as an exception
    /// of the operation would be.
    /// </summary>
    public Func<SoapMessageInspection, HttpContext, CancellationToken, ValueTask>? InspectMessage { get; set; }

    /// <summary>
    /// Gets or sets the smallest binary value sent as a part of an MTOM reply (default <see cref="SoapMtom.DefaultThreshold"/>,
    /// 1024 bytes). MTOM requests (<c>multipart/related</c>, <see cref="SoapMtom"/>) are always accepted, read whole (up to
    /// <see cref="MaxBufferedRequestSize"/>), and answered with MTOM replies, unless replies are signed (<see cref="ReplySignature"/>:
    /// signed MTOM is not supported, so those replies are plain XML). Faults are always plain XML.
    /// </summary>
    public int MtomThreshold { get; set; } = SoapMtom.DefaultThreshold;

    /// <summary>
    /// Gets or sets how replies and faults are signed, or null to send them unsigned. A signed reply is written to memory
    /// first, then signed, then sent.
    /// </summary>
    public WsSignatureOptions? ReplySignature { get; set; }

    /// <summary>
    /// Gets or sets whether a GET of the endpoint with <c>?wsdl</c> (or <c>?singleWsdl</c>) answers the service's WSDL
    /// description (<see cref="SoapWsdlExporter"/>), whose address is the request's URL without its query (WCF's
    /// <c>HttpGetEnabled</c>). Default true; false maps POST only.
    /// </summary>
    /// <remarks>
    /// The description's schemas are written by System.Xml's <c>XmlSchema.Write</c>, which uses XmlSerializer: in a trimmed or
    /// Native AOT application, check the published description, or turn this off and serve a WSDL file.
    /// </remarks>
    public bool PublishWsdl { get; set; } = true;

    /// <summary>
    /// Gets or sets a hook that changes the settings of the published WSDL (its address, service name, SOAP versions,
    /// <c>UsingAddressing</c>). The description is built once per address.
    /// </summary>
    public Action<SoapWsdlExportOptions>? ConfigureWsdl { get; set; }
}

/// <summary>A request a SOAP endpoint has read (see <see cref="SoapServiceOptions.OnRequest"/>).</summary>
public sealed class SoapServiceRequest
{
    internal SoapServiceRequest(HttpContext httpContext, SoapOperation operation, object?[] parameters, SoapHeaderCollection headers, SoapHeaderCollection replyHeaders, WsAddressingHeaders? addressing, WsSignatureVerificationResult? signature)
    {
        Signature = signature;
        HttpContext = httpContext;
        Operation = operation;
        Parameters = parameters;
        Headers = headers;
        ReplyHeaders = replyHeaders;
        Addressing = addressing;
    }

    /// <summary>Gets the HTTP context.</summary>
    public HttpContext HttpContext { get; }

    /// <summary>Gets the operation called.</summary>
    public SoapOperation Operation { get; }

    /// <summary>Gets the parameters read, in method order (the request message at index 0 for a message contract).</summary>
    public object?[] Parameters { get; }

    /// <summary>Gets the request's header blocks that are not members of its message (typed for known headers, else XML).</summary>
    public SoapHeaderCollection Headers { get; }

    /// <summary>Gets the header blocks the reply carries (besides the WS-Addressing ones the endpoint adds); add to it here.</summary>
    public SoapHeaderCollection ReplyHeaders { get; }

    /// <summary>Gets the request's WS-Addressing headers, or null.</summary>
    public WsAddressingHeaders? Addressing { get; }

    /// <summary>Gets the checked signature of the request (with <see cref="SoapServiceOptions.SignatureVerification"/>): who signed it, and what.</summary>
    public WsSignatureVerificationResult? Signature { get; }
}
