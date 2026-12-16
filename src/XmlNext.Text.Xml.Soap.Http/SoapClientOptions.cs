using System.Net.Http;
using XmlNext.Text.Xml.Soap.Addressing;
using XmlNext.Text.Xml.Soap.Security;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml.Soap.Http;

/// <summary>The settings of a <see cref="SoapClient"/>: the endpoint, the SOAP options, WS-Addressing, header blocks and hooks.</summary>
public sealed class SoapClientOptions
{
    /// <summary>
    /// Gets or sets the address the requests are posted to: absolute, or relative to <see cref="HttpClient.BaseAddress"/>.
    /// Null posts to <see cref="HttpClient.BaseAddress"/> itself.
    /// </summary>
    public Uri? Endpoint { get; set; }

    /// <summary>
    /// Gets or sets the SOAP options: the version (SOAP 1.1 by default, as WCF's <c>BasicHttpBinding</c>), known header types
    /// and content options. Null uses <see cref="SoapSerializerOptions.Default"/>.
    /// </summary>
    public SoapSerializerOptions? SerializerOptions { get; set; }

    /// <summary>
    /// Gets or sets the WS-Addressing version whose headers each request carries (<c>Action</c>, <c>To</c>, <c>MessageID</c>,
    /// <c>ReplyTo</c>; as WCF's <c>WSHttpBinding</c>), or null for none (as <c>BasicHttpBinding</c>).
    /// </summary>
    public WsAddressingVersion? Addressing { get; set; }

    /// <summary>
    /// Gets the header blocks every request carries (for example a <c>WsSecurityHeader</c>), after the WS-Addressing blocks
    /// and before the header members of a request message contract. Blocks that must change per request are added in
    /// <see cref="OnRequest"/>.
    /// </summary>
    public SoapHeaderCollection Headers { get; } = new SoapHeaderCollection();

    /// <summary>
    /// Gets or sets a hook called before each request is sent: it may change the request's header blocks (per-request
    /// security tokens, logging) and the HTTP request (headers, options). The body is written after it returns.
    /// </summary>
    public Func<SoapClientRequest, CancellationToken, ValueTask>? OnRequest { get; set; }

    /// <summary>
    /// Gets or sets how requests are signed (WS-Security X.509: the Body and a Timestamp; see <see cref="WsSecuritySignature"/>),
    /// or null to send them unsigned. A signed request is written to memory first, then signed, then sent.
    /// </summary>
    public WsSignatureOptions? Signature { get; set; }

    /// <summary>
    /// Gets or sets how replies' signatures are checked, or null not to check them. With it, a reply (success status) must
    /// be signed by a trusted certificate, or the call throws <see cref="WsSecurityException"/> (<see cref="WsSecurityFaultCodes.FailedCheck"/>);
    /// the reply is read whole before it is checked. Faults are not checked: their content is the service's word only.
    /// </summary>
    public WsSignatureVerificationOptions? ReplySignatureVerification { get; set; }

    /// <summary>
    /// Gets or sets a hook called after each SOAP reply is read, with its header blocks; for a fault (including a
    /// mustUnderstand fault raised while reading the reply) it is called before the exception is thrown. One-way operations
    /// call it with the HTTP response only. It is not called for an error status without a SOAP envelope.
    /// </summary>
    public Func<SoapClientResponse, CancellationToken, ValueTask>? OnResponse { get; set; }

    /// <summary>
    /// Gets or sets a message inspector: it gets each whole request envelope (after it is written, before it is signed and
    /// sent) and each reply envelope (after its signature is checked, before it is read), and may log or replace them
    /// (see <see cref="SoapMessageInspection"/>). With it, messages are buffered rather than streamed; replies are limited by
    /// <see cref="HttpClient.MaxResponseContentBufferSize"/>.
    /// </summary>
    public Func<SoapMessageInspection, CancellationToken, ValueTask>? InspectMessage { get; set; }

    /// <summary>
    /// Gets or sets whether requests are sent as MTOM packages (<see cref="SoapMtom"/>, WCF's <c>WSMessageEncoding.Mtom</c>):
    /// binary values of at least <see cref="MtomThreshold"/> bytes travel as MIME parts. MTOM replies are read whether or
    /// not this is set. Signing (<see cref="Signature"/>) MTOM requests is not supported.
    /// </summary>
    public bool UseMtom { get; set; }

    /// <summary>Gets or sets the smallest binary value sent as an MTOM part (default <see cref="SoapMtom.DefaultThreshold"/>, 1024 bytes).</summary>
    public int MtomThreshold { get; set; } = SoapMtom.DefaultThreshold;
}

/// <summary>A request about to be sent by a <see cref="SoapClient"/> (see <see cref="SoapClientOptions.OnRequest"/>).</summary>
public sealed class SoapClientRequest
{
    internal SoapClientRequest(SoapOperation operation, object?[] parameters, SoapHeaderCollection headers, HttpRequestMessage httpRequest, WsAddressingHeaders? addressing)
    {
        Operation = operation;
        Parameters = parameters;
        Headers = headers;
        HttpRequest = httpRequest;
        Addressing = addressing;
    }

    /// <summary>Gets the operation called.</summary>
    public SoapOperation Operation { get; }

    /// <summary>Gets the values of the operation's parameters, in method order (the request message at index 0 for a message contract).</summary>
    public object?[] Parameters { get; }

    /// <summary>Gets the header blocks the envelope will carry (besides the header members of a request message contract).</summary>
    public SoapHeaderCollection Headers { get; }

    /// <summary>Gets the HTTP request (POST, with the SOAP content type and action already set).</summary>
    public HttpRequestMessage HttpRequest { get; }

    /// <summary>Gets the WS-Addressing headers written (already in <see cref="Headers"/>), or null when <see cref="SoapClientOptions.Addressing"/> is not set.</summary>
    public WsAddressingHeaders? Addressing { get; }
}

/// <summary>A reply received by a <see cref="SoapClient"/> (see <see cref="SoapClientOptions.OnResponse"/>).</summary>
public sealed class SoapClientResponse
{
    internal SoapClientResponse(SoapOperation operation, HttpResponseMessage httpResponse, SoapHeaderCollection headers, SoapFaultException? fault, WsSignatureVerificationResult? signature)
    {
        Operation = operation;
        HttpResponse = httpResponse;
        Headers = headers;
        Fault = fault;
        Signature = signature;
    }

    /// <summary>Gets the checked signature of the reply (with <see cref="SoapClientOptions.ReplySignatureVerification"/>), or null.</summary>
    public WsSignatureVerificationResult? Signature { get; }

    /// <summary>Gets the operation called.</summary>
    public SoapOperation Operation { get; }

    /// <summary>Gets the HTTP response (its body has been read).</summary>
    public HttpResponseMessage HttpResponse { get; }

    /// <summary>
    /// Gets the header blocks of the reply that are not members of a reply message contract (typed for
    /// <see cref="SoapSerializerOptions.KnownHeaders"/>, otherwise as XML). Empty for a one-way operation.
    /// </summary>
    public SoapHeaderCollection Headers { get; }

    /// <summary>Gets the fault the reply carries (thrown after the hook returns), or null.</summary>
    public SoapFaultException? Fault { get; }
}
