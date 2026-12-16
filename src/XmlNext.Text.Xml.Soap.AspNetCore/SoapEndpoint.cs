using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using XmlNext.Text.Xml.Soap.Addressing;
using XmlNext.Text.Xml.Soap.Security;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Net.Http.Headers;

namespace XmlNext.Text.Xml.Soap.AspNetCore;

/// <summary>
/// Handles the requests of one SOAP endpoint: finds the operation by its action, reads the request, runs the service and
/// writes the reply or the fault, as WCF's <c>BasicHttpBinding</c> and <c>WSHttpBinding</c> (without message security) do.
/// </summary>
internal sealed class SoapEndpoint
{
    private const string Soap11MediaType = "text/xml";
    private const string Soap12MediaType = "application/soap+xml";

    private readonly SoapServiceContract _contract;
    private readonly Func<HttpContext, ISoapService> _service;
    private readonly SoapServiceOptions _options;
    private readonly SoapSerializerOptions _soap11;
    private readonly SoapSerializerOptions _soap12;

    public SoapEndpoint(SoapServiceContract contract, Func<HttpContext, ISoapService> service, SoapServiceOptions options)
    {
        _contract = contract;
        _service = service;
        _options = options;
        _soap11 = CreateOptions(options, SoapVersion.Soap11);
        _soap12 = CreateOptions(options, SoapVersion.Soap12);
    }

    /// <summary>The options of one version, reading WS-Security headers as typed blocks when they are checked.</summary>
    private static SoapSerializerOptions CreateOptions(SoapServiceOptions options, SoapVersion version)
    {
        var soap = new SoapSerializerOptions(options.SerializerOptions ?? SoapSerializerOptions.Default) { Version = version };
        if (options.Security is not null || options.ValidateUsernameToken is not null || options.SignatureVerification is not null)
        {
            soap.KnownHeaders.AddWsSecurity();
        }

        soap.MakeReadOnly();
        return soap;
    }

    public async Task HandleAsync(HttpContext context)
    {
        HttpRequest request = context.Request;
        CancellationToken cancellationToken = context.RequestAborted;
        if (HttpMethods.IsGet(request.Method))
        {
            await WriteWsdlAsync(context).ConfigureAwait(false);
            return;
        }

        if (!TryGetVersion(request, out SoapVersion version, out string? action))
        {
            context.Response.StatusCode = StatusCodes.Status415UnsupportedMediaType;
            return;
        }

        SoapSerializerOptions soap = version == SoapVersion.Soap12 ? _soap12 : _soap11;
        bool mtomRequest = SoapMtom.IsMtomContentType(request.ContentType);
        var headers = new SoapHeaderCollection();
        var replyHeaders = new SoapHeaderCollection();
        WsAddressingHeaders? addressing = null;
        SoapOperation? operation = null;
        Dictionary<string, object?>? properties = _options.InspectMessage is null ? null : new Dictionary<string, object?>(StringComparer.Ordinal);
        try
        {
            // The operation of the action, else a catch-all one (Action = "*").
            operation = (action is null ? null : _contract.FindOperationByAction(action)) ?? _contract.Operations.FirstOrDefault(o => o.Action == "*");
            if (operation is null)
            {
                throw new SoapFaultException(
                    new SoapFault(SoapFaultCode.Sender, $"The message with action '{action}' cannot be processed at the receiver: the contract '{_contract}' has no operation with that action (ActionNotSupported)."),
                    version);
            }

            Stream body = request.Body;
            WsSignatureVerificationResult? signature = null;
            if (mtomRequest || _options.SignatureVerification is not null || _options.InspectMessage is not null)
            {
                byte[] message = mtomRequest
                    ? await ReadMtomRequestAsync(request, version, cancellationToken).ConfigureAwait(false)
                    : await ReadBufferedRequestAsync(request, version, cancellationToken).ConfigureAwait(false);
                ReadOnlyMemory<byte> envelope = message;
                if (_options.SignatureVerification is { } verification)
                {
                    signature = WsSecuritySignature.Verify(message, verification);
                }

                if (signature is { IsValid: false })
                {
                    Logger(context)?.LogWarning("A SOAP request to {Path} failed its signature check: {Error}", context.Request.Path, signature.Error);
                    throw new SoapFaultException(
                        new WsSecurityException(
                            WsSecurityFaultCodes.FailedCheck,
                            _options.IncludeExceptionDetailInFaults ? "The signature is not valid: " + signature.Error : "The signature or decryption was invalid.").ToFault(version),
                        version);
                }

                if (_options.InspectMessage is { } inspect)
                {
                    var inspection = new SoapMessageInspection(SoapMessageDirection.Request, operation, version, envelope, isFault: false, properties);
                    await inspect(inspection, context, cancellationToken).ConfigureAwait(false);
                    envelope = inspection.Envelope;
                }

                body = System.Runtime.InteropServices.MemoryMarshal.TryGetArray(envelope, out ArraySegment<byte> segment)
                    ? new MemoryStream(segment.Array!, segment.Offset, segment.Count, writable: false)
                    : new MemoryStream(envelope.ToArray(), writable: false);
            }

            object?[] parameters;
            try
            {
                parameters = await SoapSerializer.DeserializeRequestAsync(body, operation, headers, soap, cancellationToken).ConfigureAwait(false);
            }
            catch (XmlException ex)
            {
                throw new SoapFaultException(new SoapFault(SoapFaultCode.Sender, $"The request could not be read: {ex.Message}"), version);
            }
            catch (WsSecurityException ex)
            {
                throw new SoapFaultException(ex.ToFault(version), version); // a malformed Security header
            }
            catch (SoapFaultException ex) when (ex.Fault.Code.Name != SoapFaultCode.MustUnderstand.Name)
            {
                // The request's body is a fault: not echoed back as the server's.
                throw new SoapFaultException(new SoapFault(SoapFaultCode.Sender, "The request is a fault, not a request of the operation."), version);
            }

            addressing = ReadAddressing(headers);
            await ValidateSecurityAsync(context, headers, version).ConfigureAwait(false);
            if (_options.OnRequest is { } onRequest)
            {
                await onRequest(new SoapServiceRequest(context, operation, parameters, headers, replyHeaders, addressing, signature), cancellationToken).ConfigureAwait(false);
            }

            object? result = await _service(context).InvokeAsync(operation, parameters, cancellationToken).ConfigureAwait(false);
            if (operation.IsOneWay)
            {
                context.Response.StatusCode = StatusCodes.Status202Accepted;
                return;
            }

            if (addressing is not null)
            {
                ReplyAddressing(addressing, operation)?.ApplyTo(replyHeaders);
            }

            context.Response.StatusCode = StatusCodes.Status200OK;
            context.Response.ContentType = MediaType(version);

            // An MTOM request gets an MTOM reply (unless replies are signed: signed MTOM is not supported).
            bool mtomReply = mtomRequest && _options.ReplySignature is null;
            await WriteEnvelopeAsync(context, stream => SoapSerializer.SerializeReplyAsync(stream, operation, result, parameters, replyHeaders, soap, cancellationToken), operation, version, isFault: false, properties, cancellationToken, mtomAction: null, mtom: mtomReply).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            if (context.Response.HasStarted)
            {
                Log(context, ex, "after the reply was started; the connection is aborted");
                context.Abort();
                return;
            }

            await WriteFaultAsync(context, ex, operation, addressing, version, soap, properties).ConfigureAwait(false);
        }
    }

    // ------------------------------------------------------------------ WSDL

    /// <summary>The most descriptions kept (one per address the service is reached at).</summary>
    private const int MaxCachedWsdl = 16;

    private readonly ConcurrentDictionary<string, byte[]> _wsdl = new(StringComparer.Ordinal);

    /// <summary>Answers <c>GET ?wsdl</c> (and <c>?singleWsdl</c>) with the description; another GET is not allowed.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Only the WSDL page needs XmlSchema.Write; SoapServiceOptions.PublishWsdl documents it for trimmed applications.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Only the WSDL page needs XmlSchema.Write; SoapServiceOptions.PublishWsdl documents it for Native AOT applications.")]
    private async Task WriteWsdlAsync(HttpContext context)
    {
        HttpRequest request = context.Request;
        if (!request.Query.ContainsKey("wsdl") && !request.Query.ContainsKey("singleWsdl"))
        {
            context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            context.Response.Headers.Allow = "GET, POST";
            return;
        }

        string address = UriHelper.BuildAbsolute(request.Scheme, request.Host, request.PathBase, request.Path);
        if (!_wsdl.TryGetValue(address, out byte[]? wsdl))
        {
            try
            {
                var options = new SoapWsdlExportOptions { Address = address, SerializerOptions = _options.SerializerOptions };
                _options.ConfigureWsdl?.Invoke(options);
                using var stream = new MemoryStream();
                SoapWsdlExporter.WriteWsdl(stream, _contract, options);
                wsdl = stream.ToArray();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log(context, ex, "while describing the service (WSDL)");
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                return;
            }

            if (_wsdl.Count < MaxCachedWsdl)
            {
                _wsdl.TryAdd(address, wsdl);
            }
        }

        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = Soap11MediaType + "; charset=utf-8";
        context.Response.ContentLength = wsdl.Length;
        await context.Response.Body.WriteAsync(wsdl, context.RequestAborted).ConfigureAwait(false);
    }

    // ------------------------------------------------------------------ request

    /// <summary>The SOAP version (from the content type) and the action: SOAP 1.1's <c>SOAPAction</c> header, SOAP 1.2's <c>action</c> parameter.</summary>
    private static bool TryGetVersion(HttpRequest request, out SoapVersion version, out string? action)
    {
        version = SoapVersion.Soap11;
        action = null;
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out MediaTypeHeaderValue? contentType))
        {
            return false;
        }

        if (SoapMtom.IsMtomContentType(request.ContentType))
        {
            SoapMtom.TryGetSoapVersion(request.ContentType!, out version, out string? packageAction);
            action = version == SoapVersion.Soap11 && request.Headers.TryGetValue("SOAPAction", out var soapAction) && soapAction.Count > 0
                ? Unquote(soapAction[0] ?? string.Empty)
                : packageAction;
            return true;
        }

        if (contentType.MediaType.Equals(Soap12MediaType, StringComparison.OrdinalIgnoreCase))
        {
            version = SoapVersion.Soap12;
            action = contentType.Parameters.FirstOrDefault(p => p.Name.Equals("action", StringComparison.OrdinalIgnoreCase))?.Value.Value is { } value
                ? Unquote(value)
                : null;
            return true;
        }

        if (contentType.MediaType.Equals(Soap11MediaType, StringComparison.OrdinalIgnoreCase))
        {
            action = request.Headers.TryGetValue("SOAPAction", out var values) && values.Count > 0 ? Unquote(values[0] ?? string.Empty) : null;
            return true;
        }

        return false;
    }

    private static string Unquote(string value)
    {
        value = value.Trim();
        return value.Length >= 2 && value[0] == '"' && value[^1] == '"' ? value.Substring(1, value.Length - 2).Replace("\\\"", "\"").Replace("\\\\", "\\") : value;
    }

    private static WsAddressingHeaders? ReadAddressing(SoapHeaderCollection headers)
    {
        try
        {
            return WsAddressingHeaders.Read(headers);
        }
        catch (WsAddressingException)
        {
            return null; // invalid addressing headers: the reply is sent without them
        }
    }

    /// <summary>The WS-Security checks of <see cref="SoapServiceOptions.Security"/> and <see cref="SoapServiceOptions.ValidateUsernameToken"/>.</summary>
    private async ValueTask ValidateSecurityAsync(HttpContext context, SoapHeaderCollection headers, SoapVersion version)
    {
        if (_options.Security is null && _options.ValidateUsernameToken is null)
        {
            return;
        }

        try
        {
            if (!WsSecurityHeader.TryGet(headers, out WsSecurityHeader? security))
            {
                throw new WsSecurityException(WsSecurityFaultCodes.InvalidSecurity, "The request has no WS-Security header.");
            }

            security.Validate(_options.Security ?? new WsSecurityValidationOptions { RequireUsernameToken = true });
            if (_options.ValidateUsernameToken is { } validate)
            {
                if (security.UsernameToken is not { } token)
                {
                    throw new WsSecurityException(WsSecurityFaultCodes.InvalidSecurity, "The Security header has no UsernameToken.");
                }

                if (!await validate(token, context).ConfigureAwait(false))
                {
                    throw new WsSecurityException(WsSecurityFaultCodes.FailedAuthentication, "The security token could not be authenticated or authorized.");
                }
            }
        }
        catch (WsSecurityException ex)
        {
            throw new SoapFaultException(ex.ToFault(version), version);
        }
    }

    // ------------------------------------------------------------------ reply

    private static WsAddressingHeaders? ReplyAddressing(WsAddressingHeaders request, SoapOperation operation)
    {
        try
        {
            return request.CreateReply(operation);
        }
        catch (InvalidOperationException)
        {
            return null; // no reply is wanted (ReplyTo none)
        }
    }

    private static string MediaType(SoapVersion version) =>
        (version == SoapVersion.Soap12 ? Soap12MediaType : Soap11MediaType) + "; charset=utf-8";

    /// <summary>
    /// Writes the fault for <paramref name="exception"/>: a <see cref="SoapFaultException"/>'s own fault (with the detail of a
    /// declared fault), or a generic receiver fault. SOAP 1.1 answers 500; SOAP 1.2 answers 400 for sender faults, else 500.
    /// </summary>
    private async Task WriteFaultAsync(HttpContext context, Exception exception, SoapOperation? operation, WsAddressingHeaders? addressing, SoapVersion version, SoapSerializerOptions soap, Dictionary<string, object?>? properties)
    {
        SoapFault fault;
        string? faultAction = null;
        if (exception is SoapFaultException soapFault)
        {
            try
            {
                // The detail is written with the options of the operation's messages (DataContractSerializer's rules too).
                XmlSerializerOptions content = operation is null ? soap.SerializerOptions ?? XmlSerializerOptions.Default : SoapSerializer.GetContentOptions(operation, soap);
                fault = soapFault.GetFault(content);
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException || ex is XmlException)
            {
                Log(context, ex, "while writing the detail of its fault (the fault is sent without it)");
                fault = soapFault.Fault;
            }

            if (soapFault.DetailType is { } detailType && operation?.FindFault(detailType) is { } declared)
            {
                faultAction = declared.Action;
            }
        }
        else
        {
            Log(context, exception, "while processing the request");
            fault = new SoapFault(
                SoapFaultCode.Receiver,
                _options.IncludeExceptionDetailInFaults
                    ? exception.Message
                    : "The server was unable to process the request due to an internal error.");
        }

        var envelope = new SoapEnvelope<SoapFault>(fault, version);
        if (addressing is not null)
        {
            try
            {
                addressing.CreateFaultReply(faultAction).ApplyTo(envelope.Headers);
            }
            catch (InvalidOperationException)
            {
                // no reply is wanted
            }
        }

        context.Response.StatusCode = version == SoapVersion.Soap12 && IsSender(fault.Code)
            ? StatusCodes.Status400BadRequest
            : StatusCodes.Status500InternalServerError;
        context.Response.ContentType = MediaType(version);
        try
        {
            await WriteEnvelopeAsync(context, stream => SoapSerializer.SerializeAsync(stream, envelope, soap, context.RequestAborted), operation, version, isFault: true, properties, context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log(context, ex, "while writing its fault");
            if (context.Response.HasStarted)
            {
                context.Abort();
            }
            else
            {
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                context.Response.ContentType = null;
            }
        }
    }

    /// <summary>Writes an envelope to the response: as it is produced, or signed (<see cref="SoapServiceOptions.ReplySignature"/>).</summary>
    private async Task WriteEnvelopeAsync(
        HttpContext context,
        Func<Stream, Task> write,
        SoapOperation? operation,
        SoapVersion version,
        bool isFault,
        Dictionary<string, object?>? properties,
        CancellationToken cancellationToken,
        string? mtomAction = null,
        bool mtom = false)
    {
        if (mtom)
        {
            SoapMtomMessage message = await SoapMtom.CreateAsync((buffer, _) => write(buffer), _options.MtomThreshold, cancellationToken).ConfigureAwait(false);
            if (_options.InspectMessage is { } inspectMtom)
            {
                var inspection = new SoapMessageInspection(SoapMessageDirection.Reply, operation, version, message.Envelope, isFault, properties);
                await inspectMtom(inspection, context, cancellationToken).ConfigureAwait(false);
                message.Envelope = inspection.Envelope;
            }

            context.Response.ContentType = message.GetContentType(version, mtomAction);
            await message.WriteToAsync(context.Response.Body, version, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (_options.ReplySignature is null && _options.InspectMessage is null)
        {
            await write(context.Response.Body).ConfigureAwait(false);
            return;
        }

        using var buffer = new MemoryStream();
        await write(buffer).ConfigureAwait(false);
        ReadOnlyMemory<byte> envelope = buffer.GetBuffer().AsMemory(0, (int)buffer.Length);
        if (_options.InspectMessage is { } inspect)
        {
            var inspection = new SoapMessageInspection(SoapMessageDirection.Reply, operation, version, envelope, isFault, properties);
            await inspect(inspection, context, cancellationToken).ConfigureAwait(false);
            envelope = inspection.Envelope;
        }

        if (_options.ReplySignature is { } signing)
        {
            envelope = WsSecuritySignature.Sign(envelope.Span, signing);
        }

        context.Response.ContentLength = envelope.Length;
        await context.Response.Body.WriteAsync(envelope, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The whole request, for its signature check or inspection: at most <see cref="SoapServiceOptions.MaxBufferedRequestSize"/> bytes.</summary>
    private async Task<byte[]> ReadBufferedRequestAsync(HttpRequest request, SoapVersion version, CancellationToken cancellationToken)
    {
        int limit = _options.MaxBufferedRequestSize;
        if (request.ContentLength > limit)
        {
            throw TooLarge(version, limit);
        }

        using var buffer = new MemoryStream();
        byte[] chunk = new byte[16 * 1024];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > limit)
            {
                throw TooLarge(version, limit);
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    /// <summary>An MTOM request's envelope with its parts put back (at most <see cref="SoapServiceOptions.MaxBufferedRequestSize"/> bytes).</summary>
    private async Task<byte[]> ReadMtomRequestAsync(HttpRequest request, SoapVersion version, CancellationToken cancellationToken)
    {
        byte[] package = await ReadBufferedRequestAsync(request, version, cancellationToken).ConfigureAwait(false); // the size limit
        try
        {
            return await SoapMtom.ReadAsync(new MemoryStream(package, writable: false), request.ContentType!, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidDataException or XmlException)
        {
            throw new SoapFaultException(new SoapFault(SoapFaultCode.Sender, $"The MTOM request could not be read: {ex.Message}"), version);
        }
    }

    private static SoapFaultException TooLarge(SoapVersion version, int limit) =>
        new(new SoapFault(SoapFaultCode.Sender, $"The request is larger than the {limit} bytes read into memory (MaxBufferedRequestSize)."), version);

    private static bool IsSender(SoapFaultCode code) => code.Namespace is null && code.Name is "Sender" or "Client";

    private static ILogger? Logger(HttpContext context) =>
        (context.RequestServices?.GetService(typeof(ILoggerFactory)) as ILoggerFactory)?.CreateLogger("XmlNext.Text.Xml.Soap.AspNetCore.SoapEndpoint");

    private static void Log(HttpContext context, Exception exception, string when) =>
        Logger(context)?.LogError(exception, "A SOAP request to {Path} failed {When}.", context.Request.Path, when);
}
