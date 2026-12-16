using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;

namespace XmlNext.Text.Xml.Soap.Security;

/// <summary>
/// The <c>wsse:Security</c> header (OASIS Web Services Security 1.0) with a <see cref="WsTimestamp"/> and a
/// <see cref="WsUsernameToken"/>, written and read by <see cref="WsSecurityHeaderConverter"/>. Add it to
/// <see cref="SoapEnvelope{TBody}.Headers"/> with <c>Headers.AddWsSecurity(header)</c> (marked <c>mustUnderstand</c>), or use it
/// as a <see cref="SoapHeaderAttribute"/> member of a message contract (<c>[SoapHeader(MustUnderstand = true)]</c>).
/// </summary>
/// <remarks>
/// <para>Written as:</para>
/// <code>
/// &lt;wsse:Security xmlns:wsse="…secext-1.0.xsd" xmlns:wsu="…utility-1.0.xsd" soap:mustUnderstand="1"&gt;
///   &lt;wsu:Timestamp&gt;&lt;wsu:Created&gt;…&lt;/wsu:Created&gt;&lt;wsu:Expires&gt;…&lt;/wsu:Expires&gt;&lt;/wsu:Timestamp&gt;
///   &lt;wsse:UsernameToken&gt;
///     &lt;wsse:Username&gt;…&lt;/wsse:Username&gt;
///     &lt;wsse:Password Type="…#PasswordText"&gt;…&lt;/wsse:Password&gt;
///     &lt;wsse:Nonce EncodingType="…#Base64Binary"&gt;…&lt;/wsse:Nonce&gt;
///     &lt;wsu:Created&gt;…&lt;/wsu:Created&gt;
///   &lt;/wsse:UsernameToken&gt;
/// &lt;/wsse:Security&gt;
/// </code>
/// <para>To read envelope header blocks as this type, register it: <c>options.KnownHeaders.AddWsSecurity()</c>; otherwise use
/// <see cref="TryGet"/> on the headers that were read. Message contract members are read without the registration.</para>
/// </remarks>
[XmlRoot("wsse:Security", Namespace = WsSecurityNamespaces.Wsse)]
[XmlConverter(typeof(WsSecurityHeaderConverter))]
public sealed class WsSecurityHeader
{
    /// <summary>Creates an empty Security header.</summary>
    public WsSecurityHeader()
    {
    }

    /// <summary>Gets or sets the timestamp, or null for none.</summary>
    public WsTimestamp? Timestamp { get; set; }

    /// <summary>Gets or sets the username token, or null for none.</summary>
    public WsUsernameToken? UsernameToken { get; set; }

    /// <summary>Gets other child elements (other tokens, signatures, ...), kept as XML and written after the token.</summary>
    public IList<XmlElementNode> AdditionalElements { get; } = new List<XmlElementNode>();

    /// <summary>
    /// Creates a Security header with a username token and a timestamp that expires after <paramref name="timestampLifetime"/>
    /// (default 5 minutes).
    /// </summary>
    public static WsSecurityHeader Create(string username, string password, WsPasswordType passwordType = WsPasswordType.Text, TimeSpan? timestampLifetime = null) =>
        new WsSecurityHeader
        {
            Timestamp = new WsTimestamp(timestampLifetime ?? TimeSpan.FromMinutes(5)),
            UsernameToken = new WsUsernameToken(username, password, passwordType),
        };

    /// <summary>Parses a <c>wsse:Security</c> element.</summary>
    /// <exception cref="WsSecurityException">The element is not a valid Security header.</exception>
    public static WsSecurityHeader Parse(XmlElementNode element)
    {
        if (element is null)
        {
            throw new ArgumentNullException(nameof(element));
        }

        if (!WsXml.Is(element, "Security", WsSecurityNamespaces.Wsse))
        {
            throw new WsSecurityException(WsSecurityFaultCodes.InvalidSecurity, $"<{element.Name}> is not a WS-Security Security header.");
        }

        var header = new WsSecurityHeader();
        foreach (XmlElementNode child in element.Elements())
        {
            if (header.Timestamp is null && WsXml.Is(child, "Timestamp", WsSecurityNamespaces.Wsu))
            {
                header.Timestamp = WsTimestamp.Parse(child);
            }
            else if (header.UsernameToken is null && WsXml.Is(child, "UsernameToken", WsSecurityNamespaces.Wsse))
            {
                header.UsernameToken = WsUsernameToken.Parse(child);
            }
            else
            {
                header.AdditionalElements.Add(Detach(child, element));
            }
        }

        return header;
    }

    /// <summary>A copy of <paramref name="child"/> that also declares the namespaces in scope on <paramref name="parent"/>, so it can be written on its own.</summary>
    private static XmlElementNode Detach(XmlElementNode child, XmlElementNode parent)
    {
        var copy = (XmlElementNode)child.DeepClone();
        foreach (KeyValuePair<string, string> attribute in parent.Attributes)
        {
            if ((attribute.Key != "xmlns" && !attribute.Key.StartsWith("xmlns:", StringComparison.Ordinal)) || copy.Attributes.ContainsKey(attribute.Key))
            {
                continue;
            }

            // The envelope's declaration (kept on Security for soap:mustUnderstand) is not needed by the child unless it uses
            // the prefix; other declarations are kept, since signatures may use prefixes in their content.
            bool envelope = attribute.Value is SoapNamespaces.Soap11Envelope or SoapNamespaces.Soap12Envelope;
            if (envelope && attribute.Key.Length > "xmlns:".Length && !WsXml.UsesPrefix(copy, attribute.Key.Substring("xmlns:".Length)))
            {
                continue;
            }

            copy.Attributes.Add(attribute.Key, attribute.Value);
        }

        return copy;
    }

    /// <summary>
    /// Gets the Security header from headers that were read: a <see cref="SoapHeaderBlock{T}"/> of this type (registered with
    /// <c>AddWsSecurity</c>), or a raw <c>wsse:Security</c> block, which is parsed. The block's
    /// <see cref="SoapHeaderBlock.MustUnderstand"/> tells whether it was marked <c>mustUnderstand</c>.
    /// </summary>
    /// <exception cref="WsSecurityException">The Security header is not valid.</exception>
    public static bool TryGet(SoapHeaderCollection headers, [NotNullWhen(true)] out WsSecurityHeader? header)
    {
        if (headers is null)
        {
            throw new ArgumentNullException(nameof(headers));
        }

        // The header for the ultimate receiver (no actor/role), as WsSecuritySignature checks it; else the first.
        SoapHeaderBlock? first = null;
        foreach (SoapHeaderBlock block in headers)
        {
            if (block is SoapHeaderBlock<WsSecurityHeader> { Value: not null } || (block is SoapRawHeaderBlock raw && WsXml.Is(raw.Element, "Security", WsSecurityNamespaces.Wsse)))
            {
                first ??= block;
                if (block.Actor is null)
                {
                    first = block;
                    break;
                }
            }
        }

        header = first switch
        {
            SoapHeaderBlock<WsSecurityHeader> typed => typed.Value,
            SoapRawHeaderBlock raw => Parse(raw.Element),
            _ => null,
        };
        return header is not null;
    }

    /// <summary>
    /// Checks the timestamp and the creation time of the username token against the current time (see
    /// <see cref="WsSecurityValidationOptions"/>). Passwords are checked with <see cref="WsUsernameToken.VerifyPassword"/>.
    /// </summary>
    /// <remarks>
    /// With <see cref="WsSecurityValidationOptions.NonceCache"/>, a UsernameToken must have a nonce and a creation time,
    /// and a nonce seen before within the token's lifetime is a replay (<see cref="WsSecurityFaultCodes.InvalidSecurity"/>).
    /// The cache needs <see cref="WsSecurityValidationOptions.UsernameTokenLifetime"/> (an <see cref="InvalidOperationException"/> otherwise).
    /// </remarks>
    /// <exception cref="WsSecurityException">The header is missing a required part, or the message has expired.</exception>
    public void Validate(WsSecurityValidationOptions? options = null)
    {
        options ??= new WsSecurityValidationOptions();
        DateTime now = WsTime.ToUtc(options.UtcNow?.Invoke() ?? DateTime.UtcNow);
        TimeSpan skew = options.ClockSkew;

        if (Timestamp is null)
        {
            if (options.RequireTimestamp)
            {
                throw new WsSecurityException(WsSecurityFaultCodes.InvalidSecurity, "The Security header has no Timestamp.");
            }
        }
        else
        {
            DateTime created = WsTime.ToUtc(Timestamp.Created);
            if (Timestamp.Expires is { } end && WsTime.ToUtc(end) < created)
            {
                throw new WsSecurityException(WsSecurityFaultCodes.InvalidSecurity, "The Timestamp expires before it was created.");
            }

            if (created > now + skew)
            {
                throw new WsSecurityException(WsSecurityFaultCodes.MessageExpired, "The Timestamp was created in the future.");
            }

            if (Timestamp.Expires is { } expires && WsTime.ToUtc(expires) < now - skew)
            {
                throw new WsSecurityException(WsSecurityFaultCodes.MessageExpired, "The message has expired.");
            }
        }

        if (UsernameToken is null)
        {
            if (options.RequireUsernameToken)
            {
                throw new WsSecurityException(WsSecurityFaultCodes.InvalidSecurity, "The Security header has no UsernameToken.");
            }
        }
        else if (UsernameToken.Created is { } tokenCreated)
        {
            DateTime created = WsTime.ToUtc(tokenCreated);
            if (created > now + skew)
            {
                throw new WsSecurityException(WsSecurityFaultCodes.MessageExpired, "The UsernameToken was created in the future.");
            }

            if (options.UsernameTokenLifetime is { } lifetime && created + lifetime < now - skew)
            {
                throw new WsSecurityException(WsSecurityFaultCodes.MessageExpired, "The UsernameToken has expired.");
            }
        }

        if (UsernameToken is { } token && options.NonceCache is { } cache)
        {
            if (token.Nonce is not { Length: > 0 } nonce)
            {
                throw new WsSecurityException(WsSecurityFaultCodes.InvalidSecurity, "The UsernameToken has no Nonce (replay detection needs one).");
            }

            if (options.UsernameTokenLifetime is not { } lifetime)
            {
                throw new InvalidOperationException("A NonceCache needs a UsernameTokenLifetime: a token without one never expires, so its nonce could not be forgotten.");
            }

            if (token.Created is not { } at)
            {
                throw new WsSecurityException(WsSecurityFaultCodes.InvalidSecurity, "The UsernameToken has no Created time (replay detection needs one).");
            }

            // Kept while the token could be accepted: its creation plus its lifetime and the clock skew both ways.
            DateTime expires = WsTime.ToUtc(at) + lifetime + skew + skew;
            if (!cache.TryAdd(token.Username + "\n" + Convert.ToBase64String(nonce), now, expires))
            {
                throw new WsSecurityException(WsSecurityFaultCodes.InvalidSecurity, "The UsernameToken was seen before (replay).");
            }
        }
    }
}

/// <summary>Settings for <see cref="WsSecurityHeader.Validate"/>.</summary>
public sealed class WsSecurityValidationOptions
{
    /// <summary>Gets or sets the allowed difference between the sender's and the receiver's clocks (default 5 minutes).</summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Gets or sets whether a Timestamp is required.</summary>
    public bool RequireTimestamp { get; set; }

    /// <summary>Gets or sets whether a UsernameToken is required.</summary>
    public bool RequireUsernameToken { get; set; }

    /// <summary>Gets or sets how long after its creation time a username token is accepted (default 5 minutes; null for no limit).</summary>
    public TimeSpan? UsernameTokenLifetime { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Gets or sets the clock (default <see cref="DateTime.UtcNow"/>), for tests.</summary>
    public Func<DateTime>? UtcNow { get; set; }

    /// <summary>
    /// Gets or sets where seen UsernameToken nonces are kept to detect replays (a <see cref="WsNonceCache"/>, shared by
    /// every request), or null not to detect them (the default).
    /// </summary>
    public IWsNonceCache? NonceCache { get; set; }
}

/// <summary>A WS-Security processing error, with the fault code to report (<see cref="WsSecurityFaultCodes"/>).</summary>
public class WsSecurityException : Exception
{
    /// <summary>Creates the exception.</summary>
    public WsSecurityException(SoapFaultCode faultCode, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        FaultCode = faultCode ?? throw new ArgumentNullException(nameof(faultCode));
    }

    /// <summary>Gets the WS-Security fault code.</summary>
    public SoapFaultCode FaultCode { get; }

    /// <summary>
    /// Creates the fault to return: the WS-Security code itself in SOAP 1.1, and a <see cref="SoapFaultCode.Sender"/> code with
    /// it as the subcode in SOAP 1.2.
    /// </summary>
    public SoapFault ToFault(SoapVersion version) => version == SoapVersion.Soap11
        ? new SoapFault(FaultCode, Message)
        : new SoapFault(SoapFaultCode.Sender.WithSubcode(FaultCode), Message);
}

/// <summary>Registers <see cref="WsSecurityHeader"/> with <see cref="SoapSerializerOptions.KnownHeaders"/>.</summary>
public static class WsSecurityKnownHeadersExtensions
{
    /// <summary>
    /// Reads <c>wsse:Security</c> header blocks as <see cref="SoapHeaderBlock{T}"/> of <see cref="WsSecurityHeader"/>, with
    /// the converter of the type (<see cref="WsSecurityHeaderConverter"/> unless the serializer options have another one).
    /// </summary>
    public static SoapKnownHeaders AddWsSecurity(this SoapKnownHeaders knownHeaders)
    {
        if (knownHeaders is null)
        {
            throw new ArgumentNullException(nameof(knownHeaders));
        }

        knownHeaders.Add<WsSecurityHeader>("Security", WsSecurityNamespaces.Wsse);
        return knownHeaders;
    }

    /// <summary>
    /// Adds <paramref name="header"/> as a <c>wsse:Security</c> header block (by default marked <c>mustUnderstand</c>, as
    /// the standard asks) and returns the block.
    /// </summary>
    public static SoapHeaderBlock<WsSecurityHeader> AddWsSecurity(this SoapHeaderCollection headers, WsSecurityHeader header, bool mustUnderstand = true)
    {
        if (headers is null)
        {
            throw new ArgumentNullException(nameof(headers));
        }

        if (header is null)
        {
            throw new ArgumentNullException(nameof(header));
        }

        var block = new SoapHeaderBlock<WsSecurityHeader>(header, "Security", WsSecurityNamespaces.Wsse, "wsse") { MustUnderstand = mustUnderstand };
        headers.Add(block);
        return block;
    }
}
