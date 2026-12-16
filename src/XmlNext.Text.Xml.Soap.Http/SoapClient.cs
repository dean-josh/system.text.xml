using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Xml;
using XmlNext.Text.Xml.Soap.Addressing;
using XmlNext.Text.Xml.Soap.Security;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml.Soap.Http;

/// <summary>
/// Calls the operations of a service contract over HTTP with an <see cref="HttpClient"/>: the counterpart of WCF's
/// <c>ClientBase&lt;TChannel&gt;</c> for SOAP 1.1 and 1.2 over HTTP(S).
/// </summary>
/// <remarks>
/// <para><b>Messages</b> are the ones <see cref="SoapSerializer"/> writes and reads for the operation (message contracts, or
/// the parameters in the operation's wrapper element, as WCF's formatters), written as they are produced and read as they
/// arrive.</para>
/// <para><b>HTTP:</b> requests are POSTed to <see cref="SoapClientOptions.Endpoint"/>. SOAP 1.1 sends
/// <c>Content-Type: text/xml; charset=utf-8</c> and a quoted <c>SOAPAction</c> header; SOAP 1.2 sends
/// <c>Content-Type: application/soap+xml; charset=utf-8; action="…"</c>. <see cref="HttpClient.Timeout"/> covers reading
/// the reply, and replies over <see cref="HttpClient.MaxResponseContentBufferSize"/> are rejected.</para>
/// <para><b>Faults</b> throw <see cref="SoapFaultException"/>, or <see cref="SoapFaultException{TDetail}"/> for a fault the
/// operation declares. An error status without a SOAP envelope throws <see cref="HttpRequestException"/>.</para>
/// <para><b>One-way</b> operations complete when the service accepts the request (any success status; the body is not read).</para>
/// <para>The client is thread-safe as long as its options are not changed while calls are running.</para>
/// </remarks>
public class SoapClient
{
    /// <summary>Creates a client for <paramref name="contract"/> (for example a source-generated context's contract property).</summary>
    /// <param name="httpClient">The HTTP client (from <c>IHttpClientFactory</c>, or shared); not disposed by this client.</param>
    /// <param name="contract">The service contract whose operations are called.</param>
    /// <param name="options">The settings; null uses the defaults (SOAP 1.1, no WS-Addressing, the client's base address).</param>
    public SoapClient(HttpClient httpClient, SoapServiceContract contract, SoapClientOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(contract);

        HttpClient = httpClient;
        Contract = contract;
        Options = options ?? new SoapClientOptions();
    }

    /// <summary>Gets the HTTP client.</summary>
    public HttpClient HttpClient { get; }

    /// <summary>Gets the service contract.</summary>
    public SoapServiceContract Contract { get; }

    /// <summary>Gets the settings.</summary>
    public SoapClientOptions Options { get; }

    /// <summary>Calls the operation named <paramref name="operationName"/>; see <see cref="InvokeAsync(SoapOperation, object[], CancellationToken)"/>.</summary>
    /// <exception cref="ArgumentException">The contract has no operation of that name.</exception>
    public Task<object?> InvokeAsync(string operationName, object?[] parameters, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operationName);

        SoapOperation operation = Contract.FindOperation(operationName)
            ?? throw new ArgumentException($"The service contract '{Contract}' has no operation '{operationName}'.", nameof(operationName));
        return InvokeAsync(operation, parameters, cancellationToken);
    }

    /// <summary>
    /// Calls <paramref name="operation"/> and returns its result: the return value (the reply message for a message
    /// contract), or null for a <c>void</c> or one-way operation. <c>ref</c> and <c>out</c> parameters are set in
    /// <paramref name="parameters"/>.
    /// </summary>
    /// <param name="operation">An operation of <see cref="Contract"/>.</param>
    /// <param name="parameters">The values of all the operation's parameters, in method order (the request message at index 0 for a message contract).</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <exception cref="SoapFaultException">The service replied with a fault.</exception>
    /// <exception cref="HttpRequestException">The service replied with an error status and no SOAP envelope, or the reply is too large.</exception>
    public async Task<object?> InvokeAsync(SoapOperation operation, object?[] parameters, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(parameters);
        if (!ReferenceEquals(operation.Contract, Contract))
        {
            throw new ArgumentException($"The operation '{operation.Name}' is not an operation of the service contract '{Contract}'.", nameof(operation));
        }

        if (Options.UseMtom && Options.Signature is not null)
        {
            throw new NotSupportedException("MTOM requests cannot be signed: set UseMtom or Signature, not both.");
        }

        SoapSerializerOptions soap = ReadOptions(Options.SerializerOptions ?? SoapSerializerOptions.Default);
        Uri? endpoint = Options.Endpoint;
        var headers = new SoapHeaderCollection();
        WsAddressingHeaders? addressing = null;
        if (Options.Addressing is { } version)
        {
            addressing = WsAddressingHeaders.CreateRequest(operation, ResolveEndpoint(endpoint), version);
            addressing.ApplyTo(headers);
        }

        foreach (SoapHeaderBlock block in Options.Headers)
        {
            headers.Add(block);
        }

        Dictionary<string, object?>? properties = Options.InspectMessage is null ? null : new Dictionary<string, object?>(StringComparer.Ordinal);
        string? boundary = Options.UseMtom ? SoapMtom.CreateBoundary() : null;
        var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new SoapRequestContent(operation, parameters, headers, soap, Options.Signature, Options.InspectMessage, properties, boundary, Options.MtomThreshold),
        };
        SoapHttp.SetAction(request, soap.Version, operation.Action);
        if (boundary is not null)
        {
            SoapHttp.SetMtomContentType(request, soap.Version, operation.Action, boundary);
        }

        using (request)
        {
            if (Options.OnRequest is { } onRequest)
            {
                await onRequest(new SoapClientRequest(operation, parameters, headers, request, addressing), cancellationToken).ConfigureAwait(false);
            }

            return await XmlHttpHelpers.WithTimeoutAsync(
                HttpClient,
                token => SendAsync(operation, parameters, request, soap, properties, token),
                cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Calls <paramref name="operation"/> and returns its result as <typeparamref name="TResult"/>; see <see cref="InvokeAsync(SoapOperation, object[], CancellationToken)"/>.</summary>
    public async Task<TResult> InvokeAsync<TResult>(SoapOperation operation, object?[] parameters, CancellationToken cancellationToken = default)
    {
        object? result = await InvokeAsync(operation, parameters, cancellationToken).ConfigureAwait(false);
        return result is null ? default! : (TResult)result;
    }

    private async Task<object?> SendAsync(SoapOperation operation, object?[] parameters, HttpRequestMessage request, SoapSerializerOptions soap, Dictionary<string, object?>? properties, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await HttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        var replyHeaders = new SoapHeaderCollection();
        string? contentType = response.Content.Headers.ContentType?.ToString();
        bool mtom = SoapMtom.IsMtomContentType(contentType);
        bool envelope = mtom || SoapHttp.IsXmlMediaType(response.Content.Headers.ContentType?.MediaType);

        if (operation.IsOneWay)
        {
            if (response.IsSuccessStatusCode || !envelope)
            {
                await NotifyAsync(operation, response, replyHeaders, null, cancellationToken).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                return null; // accepted: a one-way operation has no reply to read
            }

            SoapEnvelope<SoapFault> reply = await ReadErrorAsync(response, () => ReadEnvelopeAsync(response, operation, soap, properties, cancellationToken)).ConfigureAwait(false);
            SoapFaultException? exception = reply.Body is { } body ? new SoapFaultException(body, reply.Version ?? soap.Version) : null;
            await NotifyAsync(operation, response, reply.Headers, exception, cancellationToken).ConfigureAwait(false);
            if (exception is not null)
            {
                throw exception;
            }

            throw new HttpRequestException(
                $"The service answered the one-way operation '{operation.Name}' with {(int)response.StatusCode} ({response.ReasonPhrase}) and no fault.",
                inner: null,
                response.StatusCode);
        }

        if (!response.IsSuccessStatusCode && !envelope)
        {
            response.EnsureSuccessStatusCode(); // an error page, not a SOAP reply
        }

        object? result;
        WsSignatureVerificationResult? signature = null;
        WsSignatureVerificationOptions? verification = response.IsSuccessStatusCode ? Options.ReplySignatureVerification : null;
        Stream stream;
        if (mtom || verification is not null || Options.InspectMessage is not null)
        {
            // The reply is checked (and inspected) whole before any of it is read (the size limit of the stream applies);
            // an MTOM reply is read with its binary parts put back into the envelope.
            byte[] reply = mtom
                ? await ReadMtomAsync(response, contentType!, cancellationToken).ConfigureAwait(false)
                : await ReadAllAsync(await HttpContentXmlExtensions.OpenXmlStreamAsync(response.Content, HttpClient, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
            if (verification is not null)
            {
                signature = WsSecuritySignature.Verify(reply.AsMemory(), verification);
                if (!signature.IsValid)
                {
                    throw new WsSecurityException(WsSecurityFaultCodes.FailedCheck, $"The reply to operation '{operation.Name}' is not signed as required: {signature.Error}");
                }
            }

            stream = await InspectReplyAsync(reply, operation, soap.Version, !response.IsSuccessStatusCode, properties, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            stream = await HttpContentXmlExtensions.OpenXmlStreamAsync(response.Content, HttpClient, cancellationToken).ConfigureAwait(false);
        }

        await using (stream.ConfigureAwait(false))
        {
            try
            {
                result = await SoapSerializer.DeserializeReplyAsync(stream, operation, parameters, replyHeaders, soap, cancellationToken).ConfigureAwait(false);
            }
            catch (SoapFaultException fault)
            {
                await NotifyAsync(operation, response, replyHeaders, fault, cancellationToken, signature).ConfigureAwait(false);
                throw;
            }
            catch (XmlException ex) when (!response.IsSuccessStatusCode)
            {
                throw ErrorStatus(response, ex); // an XML error document that is not a SOAP reply
            }
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"The service answered operation '{operation.Name}' with {(int)response.StatusCode} ({response.ReasonPhrase}) and a reply that is not a fault.",
                inner: null,
                response.StatusCode);
        }

        await NotifyAsync(operation, response, replyHeaders, null, cancellationToken, signature).ConfigureAwait(false);
        return result;
    }

    /// <summary>Reads the reply to an error status; XML that is not a SOAP envelope with a fault is an HTTP error.</summary>
    private static async Task<SoapEnvelope<SoapFault>> ReadErrorAsync(HttpResponseMessage response, Func<Task<SoapEnvelope<SoapFault>>> read)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (XmlException ex)
        {
            throw ErrorStatus(response, ex);
        }
    }

    private static HttpRequestException ErrorStatus(HttpResponseMessage response, Exception inner) =>
        new($"Response status code does not indicate success: {(int)response.StatusCode} ({response.ReasonPhrase}), and the body is not a SOAP fault.", inner, response.StatusCode);

    private async Task<SoapEnvelope<SoapFault>> ReadEnvelopeAsync(HttpResponseMessage response, SoapOperation operation, SoapSerializerOptions soap, Dictionary<string, object?>? properties, CancellationToken cancellationToken)
    {
        string? contentType = response.Content.Headers.ContentType?.ToString();
        Stream stream;
        if (SoapMtom.IsMtomContentType(contentType))
        {
            byte[] reply = await ReadMtomAsync(response, contentType!, cancellationToken).ConfigureAwait(false);
            stream = await InspectReplyAsync(reply, operation, soap.Version, isFault: true, properties, cancellationToken).ConfigureAwait(false);
        }
        else if (Options.InspectMessage is not null)
        {
            Stream body = await HttpContentXmlExtensions.OpenXmlStreamAsync(response.Content, HttpClient, cancellationToken).ConfigureAwait(false);
            byte[] reply = await ReadAllAsync(body, cancellationToken).ConfigureAwait(false);
            stream = await InspectReplyAsync(reply, operation, soap.Version, isFault: true, properties, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            stream = await HttpContentXmlExtensions.OpenXmlStreamAsync(response.Content, HttpClient, cancellationToken).ConfigureAwait(false);
        }

        await using (stream.ConfigureAwait(false))
        {
            return await SoapSerializer.DeserializeAsync<SoapFault>(stream, soap, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>An MTOM reply's envelope, with its parts put back as base64 (limited by the client's MaxResponseContentBufferSize).</summary>
    private async Task<byte[]> ReadMtomAsync(HttpResponseMessage response, string contentType, CancellationToken cancellationToken)
    {
        Stream raw = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (raw.ConfigureAwait(false))
        {
            Stream limited = XmlHttpHelpers.LimitLength(HttpClient, response.Content, raw);
            try
            {
                return await SoapMtom.ReadAsync(limited, contentType, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidDataException ex)
            {
                throw new HttpRequestException($"The reply is not a valid MTOM message: {ex.Message}", ex, response.StatusCode);
            }
        }
    }

    /// <summary>Reads (and disposes) a reply stream to its end.</summary>
    private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken cancellationToken)
    {
        await using (stream.ConfigureAwait(false))
        {
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            return buffer.ToArray();
        }
    }

    /// <summary>The reply after <see cref="SoapClientOptions.InspectMessage"/> (when set) saw it, as a stream to read.</summary>
    private async Task<Stream> InspectReplyAsync(byte[] reply, SoapOperation operation, SoapVersion version, bool isFault, Dictionary<string, object?>? properties, CancellationToken cancellationToken)
    {
        if (Options.InspectMessage is not { } inspect)
        {
            return new MemoryStream(reply, writable: false);
        }

        var inspection = new SoapMessageInspection(SoapMessageDirection.Reply, operation, version, reply, isFault, properties);
        await inspect(inspection, cancellationToken).ConfigureAwait(false);
        return SoapHttp.AsStream(inspection.Envelope);
    }

    private ValueTask NotifyAsync(SoapOperation operation, HttpResponseMessage response, SoapHeaderCollection headers, SoapFaultException? fault, CancellationToken cancellationToken, WsSignatureVerificationResult? signature = null) =>
        Options.OnResponse is { } onResponse
            ? onResponse(new SoapClientResponse(operation, response, headers, fault, signature), cancellationToken)
            : default;

    private sealed record ReadOptionsCache(SoapSerializerOptions Source, SoapSerializerOptions Read);

    private ReadOptionsCache? _readOptions;

    /// <summary>
    /// The options messages are written and read with: with signatures, the <c>wsse:Security</c> header (marked
    /// mustUnderstand) is a known header, so a signed reply is understood.
    /// </summary>
    private SoapSerializerOptions ReadOptions(SoapSerializerOptions options)
    {
        if (Options.Signature is null && Options.ReplySignatureVerification is null)
        {
            return options;
        }

        if (_readOptions is { } cached && ReferenceEquals(cached.Source, options))
        {
            return cached.Read;
        }

        var read = new SoapSerializerOptions(options);
        read.KnownHeaders.AddWsSecurity();
        read.MakeReadOnly();
        _readOptions = new ReadOptionsCache(options, read);
        return read;
    }

    /// <summary>The absolute endpoint for WS-Addressing's <c>To</c> header, when it can be known.</summary>
    private Uri? ResolveEndpoint(Uri? endpoint) => endpoint switch
    {
        { IsAbsoluteUri: true } => endpoint,
        null => HttpClient.BaseAddress,
        _ when HttpClient.BaseAddress is { } baseAddress => new Uri(baseAddress, endpoint),
        _ => null,
    };
}

/// <summary>A request envelope written to the request stream as it is produced.</summary>
internal sealed class SoapRequestContent(
    SoapOperation operation,
    object?[] parameters,
    SoapHeaderCollection headers,
    SoapSerializerOptions options,
    WsSignatureOptions? signature = null,
    Func<SoapMessageInspection, CancellationToken, ValueTask>? inspect = null,
    IDictionary<string, object?>? properties = null,
    string? mtomBoundary = null,
    int mtomThreshold = SoapMtom.DefaultThreshold) : HttpContent
{
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        if (mtomBoundary is not null)
        {
            // MTOM: the root part is written to memory (binaries go to parts), inspected, then the package is sent.
            SoapMtomMessage message = await SoapMtom.CreateAsync(
                (buffer, token) => SoapSerializer.SerializeRequestAsync(buffer, operation, parameters, headers, options, token),
                mtomThreshold,
                cancellationToken).ConfigureAwait(false);
            message.Boundary = mtomBoundary;
            if (inspect is not null)
            {
                var inspection = new SoapMessageInspection(SoapMessageDirection.Request, operation, options.Version, message.Envelope, isFault: false, properties);
                await inspect(inspection, cancellationToken).ConfigureAwait(false);
                message.Envelope = inspection.Envelope;
            }

            await message.WriteToAsync(stream, options.Version, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (signature is null && inspect is null)
        {
            await SoapSerializer.SerializeRequestAsync(stream, operation, parameters, headers, options, cancellationToken).ConfigureAwait(false);
            return;
        }

        // Signed or inspected: the whole envelope is needed first.
        using var buffer = new MemoryStream();
        await SoapSerializer.SerializeRequestAsync(buffer, operation, parameters, headers, options, cancellationToken).ConfigureAwait(false);
        ReadOnlyMemory<byte> envelope = buffer.GetBuffer().AsMemory(0, (int)buffer.Length);
        if (inspect is not null)
        {
            var inspection = new SoapMessageInspection(SoapMessageDirection.Request, operation, options.Version, envelope, isFault: false, properties);
            await inspect(inspection, cancellationToken).ConfigureAwait(false);
            envelope = inspection.Envelope;
        }

        if (signature is not null)
        {
            envelope = WsSecuritySignature.Sign(envelope.Span, signature);
        }

        await stream.WriteAsync(envelope, cancellationToken).ConfigureAwait(false);
    }

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }
}

/// <summary>SOAP's HTTP binding: content types and actions.</summary>
internal static class SoapHttp
{
    public const string Soap11MediaType = "text/xml";

    public const string Soap12MediaType = "application/soap+xml";

    /// <summary>
    /// Sets the content type and action of a request: SOAP 1.1's <c>SOAPAction</c> header (quoted), or SOAP 1.2's
    /// <c>action</c> parameter of the content type; and an <c>Accept</c> header for the version's media type.
    /// </summary>
    public static void SetAction(HttpRequestMessage request, SoapVersion version, string? action)
    {
        string quoted = Quote(action ?? string.Empty);
        var contentType = new MediaTypeHeaderValue(version == SoapVersion.Soap12 ? Soap12MediaType : Soap11MediaType) { CharSet = "utf-8" };
        if (version == SoapVersion.Soap12)
        {
            if (!string.IsNullOrEmpty(action))
            {
                contentType.Parameters.Add(new NameValueHeaderValue("action", quoted));
            }
        }
        else
        {
            request.Headers.TryAddWithoutValidation("SOAPAction", quoted);
        }

        request.Content!.Headers.ContentType = contentType;
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(contentType.MediaType!));
    }

    /// <summary>Replaces the content type by an MTOM package's (SOAPAction stays for SOAP 1.1) and accepts MTOM replies.</summary>
    public static void SetMtomContentType(HttpRequestMessage request, SoapVersion version, string? action, string boundary)
    {
        HttpContent content = request.Content!;
        content.Headers.Remove("Content-Type");
        content.Headers.TryAddWithoutValidation("Content-Type", SoapMtom.GetContentType(version, boundary, action));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("multipart/related"));
    }

    /// <summary>A read-only stream over an envelope (no copy when it is an array).</summary>
    public static Stream AsStream(ReadOnlyMemory<byte> envelope) =>
        System.Runtime.InteropServices.MemoryMarshal.TryGetArray(envelope, out ArraySegment<byte> segment)
            ? new MemoryStream(segment.Array!, segment.Offset, segment.Count, writable: false)
            : new MemoryStream(envelope.ToArray(), writable: false);

    /// <summary>Whether a response's media type is XML (<c>text/xml</c>, <c>application/xml</c>, <c>application/soap+xml</c>, any <c>+xml</c>).</summary>
    public static bool IsXmlMediaType(string? mediaType) =>
        mediaType is not null &&
        (mediaType.EndsWith("/xml", StringComparison.OrdinalIgnoreCase) || mediaType.EndsWith("+xml", StringComparison.OrdinalIgnoreCase));

    private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
