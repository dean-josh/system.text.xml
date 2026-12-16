using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml.Soap;

/// <summary>
/// MTOM (SOAP Message Transmission Optimization Mechanism, with XOP): SOAP messages as <c>multipart/related</c> MIME
/// packages whose binary values (<see cref="byte"/>[], <see cref="Memory{T}"/> of bytes) travel as raw parts instead of
/// base64 text, the counterpart of WCF's <c>WSMessageEncoding.Mtom</c>. <c>SoapClientOptions.UseMtom</c> and the ASP.NET
/// Core endpoint use it; it can also be used directly with <see cref="SoapSerializer"/>'s stream methods.
/// </summary>
/// <remarks>
/// <para><b>Writing</b> (<see cref="CreateAsync"/>): while the envelope is written, each binary value of at least the
/// threshold (1024 bytes by default, as WCF) becomes an <c>xop:Include</c> element and a part; smaller ones stay base64.
/// The root part is kept in memory (it is small: the binaries are not in it) and the package is written after it.</para>
/// <para><b>Reading</b> (<see cref="ReadAsync"/>): the package is read whole (up to a limit), and each <c>xop:Include</c>
/// of the root part is replaced by the base64 text of its part, so the envelope reads as any other. Parts may use the
/// binary, 8bit, 7bit or base64 transfer encodings.</para>
/// </remarks>
public static class SoapMtom
{
    /// <summary>The XOP namespace of <c>xop:Include</c>.</summary>
    public const string XopNamespace = "http://www.w3.org/2004/08/xop/include";

    /// <summary>The smallest binary value sent as a part by default (smaller ones are written as base64 text).</summary>
    public const int DefaultThreshold = 1024;

    private const string RootContentId = "root.message@system.text.xml";

    /// <summary>Whether a content type is an MTOM package (<c>multipart/related</c> with <c>type="application/xop+xml"</c>).</summary>
    public static bool IsMtomContentType(string? contentType) =>
        contentType is not null && TryParseContentType(contentType, out string mediaType, out Dictionary<string, string> parameters)
        && mediaType.Equals("multipart/related", StringComparison.OrdinalIgnoreCase)
        && parameters.TryGetValue("type", out string? type) && type.Equals("application/xop+xml", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The SOAP version and action an MTOM content type names: the <c>start-info</c> parameter (<c>text/xml</c> is SOAP 1.1,
    /// <c>application/soap+xml</c> SOAP 1.2) and the <c>action</c> parameter (on the package or inside <c>start-info</c>).
    /// </summary>
    public static bool TryGetSoapVersion(string contentType, out SoapVersion version, out string? action)
    {
        ArgumentNullException.ThrowIfNull(contentType);
        version = SoapVersion.Soap11;
        action = null;
        if (!IsMtomContentType(contentType) || !TryParseContentType(contentType, out _, out Dictionary<string, string> parameters))
        {
            return false;
        }

        parameters.TryGetValue("action", out action);
        if (!parameters.TryGetValue("start-info", out string? startInfo))
        {
            return true; // SOAP 1.1 unless said otherwise
        }

        if (TryParseContentType(startInfo, out string inner, out Dictionary<string, string> innerParameters))
        {
            version = inner.Equals("application/soap+xml", StringComparison.OrdinalIgnoreCase) ? SoapVersion.Soap12 : SoapVersion.Soap11;
            if (action is null && innerParameters.TryGetValue("action", out string? innerAction))
            {
                action = innerAction;
            }
        }

        return true;
    }

    /// <summary>
    /// Writes an envelope as an MTOM message: <paramref name="writeEnvelope"/> writes the envelope (for example with
    /// <see cref="SoapSerializer.SerializeRequestAsync(Stream, SoapOperation, object[], SoapHeaderCollection, SoapSerializerOptions, CancellationToken)"/>),
    /// and its binary values of at least <paramref name="threshold"/> bytes become parts.
    /// </summary>
    public static async Task<SoapMtomMessage> CreateAsync(Func<Stream, CancellationToken, Task> writeEnvelope, int threshold = DefaultThreshold, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(writeEnvelope);
        if (threshold < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(threshold), threshold, "The threshold must be at least one byte.");
        }

        var sink = new XopSink(threshold);
        using var buffer = new MemoryStream();
        XopSink? saved = XopSink.Current;
        XopSink.Current = sink;
        try
        {
            await writeEnvelope(buffer, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            XopSink.Current = saved;
        }

        var parts = new List<SoapMtomPart>(sink.Parts.Count);
        foreach ((string id, byte[] data) in sink.Parts)
        {
            parts.Add(new SoapMtomPart(id, "application/octet-stream", data));
        }

        return new SoapMtomMessage(buffer.ToArray(), parts);
    }

    /// <summary>
    /// Reads an MTOM message whole (at most <paramref name="maxLength"/> bytes, else <see cref="InvalidDataException"/>)
    /// and returns its envelope with the binary parts put back as base64 text.
    /// </summary>
    /// <exception cref="InvalidDataException">The package is malformed, too large, or refers to a part it does not have.</exception>
    public static async Task<byte[]> ReadAsync(Stream input, string contentType, long maxLength = long.MaxValue, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(contentType);
        if (!TryParseContentType(contentType, out _, out Dictionary<string, string> parameters) || !parameters.TryGetValue("boundary", out string? boundary) || boundary.Length == 0)
        {
            throw new InvalidDataException("The MTOM message's content type has no boundary.");
        }

        byte[] package;
        using (var buffer = new MemoryStream())
        {
            byte[] chunk = new byte[16 * 1024];
            int read;
            while ((read = await input.ReadAsync(chunk, 0, chunk.Length, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (buffer.Length + read > maxLength)
                {
                    throw new InvalidDataException($"The MTOM message is larger than {maxLength} bytes.");
                }

                buffer.Write(chunk, 0, read);
            }

            package = buffer.ToArray();
        }

        parameters.TryGetValue("start", out string? start);
        return Inline(package, boundary, start is null ? null : TrimAngles(start));
    }

    // ------------------------------------------------------------------ reading

    private static byte[] Inline(byte[] package, string boundary, string? start)
    {
        List<SoapMtomPart> parts = SplitParts(package, boundary);
        if (parts.Count == 0)
        {
            throw new InvalidDataException("The MTOM message has no parts.");
        }

        SoapMtomPart root = parts[0];
        var byId = new Dictionary<string, SoapMtomPart>(StringComparer.Ordinal);
        foreach (SoapMtomPart part in parts)
        {
            if (part.ContentId.Length > 0)
            {
                byId[part.ContentId] = part;
            }

            if (start is not null && part.ContentId == start)
            {
                root = part;
            }
        }

        ReadOnlySpan<byte> xml = root.Data.Span;
        var output = new MemoryStream(xml.Length + 1024);
        var reader = new Utf8XmlReader(xml);
        int copied = 0;
        while (reader.Read())
        {
            if (reader.TokenType != XmlTokenType.StartElement || !reader.LocalName.SequenceEqual("Include"u8) || reader.GetNamespaceUri() != XopNamespace)
            {
                continue;
            }

            int begin = (int)reader.TokenStartIndex;
            int depth = reader.CurrentDepth;
            string? href = null;
            while (reader.Read() && !(reader.TokenType == XmlTokenType.EndElement && reader.CurrentDepth == depth))
            {
                if (reader.TokenType == XmlTokenType.Attribute && reader.LocalName.SequenceEqual("href"u8) && reader.GetNamespaceUri().Length == 0)
                {
                    href = reader.GetString();
                }
            }

            int end = (int)reader.BytesConsumed; // after the end tag (or "/>": a self-closing element's EndElement)

            if (href is null || !href.StartsWith("cid:", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("An xop:Include of the MTOM message has no cid: reference.");
            }

            string id = Uri.UnescapeDataString(href.Substring(4));
            if (!byId.TryGetValue(id, out SoapMtomPart? part))
            {
                throw new InvalidDataException($"The MTOM message has no part '{id}'.");
            }

            Write(output, xml.Slice(copied, begin - copied));
            Write(output, Encoding.ASCII.GetBytes(Convert.ToBase64String(part.Data.ToArray())));
            copied = end;
        }

        Write(output, xml.Slice(copied));
        return output.ToArray();
    }

    private static void Write(MemoryStream output, ReadOnlySpan<byte> bytes)
    {
        byte[] array = bytes.ToArray();
        output.Write(array, 0, array.Length);
    }

    /// <summary>The parts between the boundaries (RFC 2046 section 5.1), with their decoded content.</summary>
    private static List<SoapMtomPart> SplitParts(byte[] package, string boundary)
    {
        byte[] delimiter = Encoding.ASCII.GetBytes("--" + boundary);
        var parts = new List<SoapMtomPart>();
        int position = FindDelimiter(package, delimiter, 0);
        if (position < 0)
        {
            throw new InvalidDataException("The MTOM message does not contain its boundary.");
        }

        while (true)
        {
            int after = position + delimiter.Length;
            if (after + 1 < package.Length && package[after] == (byte)'-' && package[after + 1] == (byte)'-')
            {
                return parts; // the close delimiter
            }

            int headersStart = SkipLine(package, after);
            int next = FindDelimiter(package, delimiter, headersStart);
            if (next < 0)
            {
                throw new InvalidDataException("The MTOM message ends inside a part (no closing boundary).");
            }

            // The CRLF before a delimiter belongs to the delimiter.
            int contentEnd = next;
            if (contentEnd > headersStart && package[contentEnd - 1] == (byte)'\n')
            {
                contentEnd--;
                if (contentEnd > headersStart && package[contentEnd - 1] == (byte)'\r')
                {
                    contentEnd--;
                }
            }

            parts.Add(ReadPart(package, headersStart, contentEnd));
            position = next;
        }
    }

    /// <summary>The next delimiter at the start of a line (or of the package) from <paramref name="from"/>.</summary>
    private static int FindDelimiter(byte[] package, byte[] delimiter, int from)
    {
        ReadOnlySpan<byte> span = package;
        ReadOnlySpan<byte> needle = delimiter;
        while (from <= package.Length - delimiter.Length)
        {
            int index = span.Slice(from).IndexOf(needle);
            if (index < 0)
            {
                return -1;
            }

            int at = from + index;
            if (at == 0 || package[at - 1] == (byte)'\n')
            {
                return at;
            }

            from = at + 1;
        }

        return -1;
    }

    private static int SkipLine(byte[] package, int from)
    {
        int newline = Array.IndexOf(package, (byte)'\n', from);
        return newline < 0 ? package.Length : newline + 1;
    }

    private static SoapMtomPart ReadPart(byte[] package, int start, int end)
    {
        string contentId = string.Empty, contentType = "application/octet-stream", encoding = "binary";
        int position = start;
        while (position < end)
        {
            int newline = Array.IndexOf(package, (byte)'\n', position, end - position);
            int lineEnd = newline < 0 ? end : newline;
            string line = Encoding.ASCII.GetString(package, position, lineEnd - position).TrimEnd('\r');
            position = newline < 0 ? end : newline + 1;
            if (line.Length == 0)
            {
                break; // the end of the headers
            }

            int colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            string name = line.Substring(0, colon).Trim(), value = line.Substring(colon + 1).Trim();
            if (name.Equals("Content-ID", StringComparison.OrdinalIgnoreCase))
            {
                contentId = TrimAngles(value);
            }
            else if (name.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
            {
                contentType = value;
            }
            else if (name.Equals("Content-Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
            {
                encoding = value.ToLowerInvariant();
            }
        }

        byte[] data = new byte[end - position];
        Array.Copy(package, position, data, 0, data.Length);
        data = encoding switch
        {
            "binary" or "8bit" or "7bit" => data,
            "base64" => DecodeBase64(data),
            _ => throw new InvalidDataException($"The MTOM part '{contentId}' uses the unsupported transfer encoding '{encoding}'."),
        };
        return new SoapMtomPart(contentId, contentType, data);
    }

    private static byte[] DecodeBase64(byte[] data)
    {
        try
        {
            return Convert.FromBase64String(Encoding.ASCII.GetString(data));
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("An MTOM part is not valid base64.", ex);
        }
    }

    private static string TrimAngles(string value)
    {
        value = value.Trim();
        return value.Length >= 2 && value[0] == '<' && value[value.Length - 1] == '>' ? value.Substring(1, value.Length - 2) : value;
    }

    // ------------------------------------------------------------------ content types

    internal static string RootId => RootContentId;

    /// <summary>A new MIME boundary.</summary>
    public static string CreateBoundary() => "MIMEBoundary_" + Guid.NewGuid().ToString("N");

    /// <summary>
    /// The content type of an MTOM package (WCF's form): <c>multipart/related; type="application/xop+xml"; start="&lt;…&gt;";
    /// start-info="text/xml"</c> (or <c>application/soap+xml</c>, with an <c>action</c> parameter, for SOAP 1.2) and the boundary.
    /// </summary>
    public static string GetContentType(SoapVersion version, string boundary, string? action = null)
    {
        ArgumentNullException.ThrowIfNull(boundary);
        var text = new StringBuilder("multipart/related; type=\"application/xop+xml\"; start=\"<").Append(RootContentId).Append(">\"; start-info=\"")
            .Append(version == SoapVersion.Soap12 ? "application/soap+xml" : "text/xml").Append('"');
        if (version == SoapVersion.Soap12 && !string.IsNullOrEmpty(action))
        {
            text.Append("; action=").Append(Quote(action!));
        }

        return text.Append("; boundary=").Append(Quote(boundary)).ToString();
    }

    internal static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    /// <summary>Parses <c>type/subtype; name=value; name="quoted value"</c> (names lower-cased).</summary>
    internal static bool TryParseContentType(string text, out string mediaType, out Dictionary<string, string> parameters)
    {
        parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int semicolon = text.IndexOf(';');
        mediaType = (semicolon < 0 ? text : text.Substring(0, semicolon)).Trim();
        if (mediaType.Length == 0 || mediaType.IndexOf('/') < 0)
        {
            return false;
        }

        int i = semicolon < 0 ? text.Length : semicolon + 1;
        while (i < text.Length)
        {
            while (i < text.Length && (text[i] == ' ' || text[i] == '\t' || text[i] == ';'))
            {
                i++;
            }

            int nameStart = i;
            while (i < text.Length && text[i] != '=' && text[i] != ';')
            {
                i++;
            }

            string name = text.Substring(nameStart, i - nameStart).Trim();
            if (i >= text.Length || text[i] != '=')
            {
                continue;
            }

            i++; // '='
            var value = new StringBuilder();
            if (i < text.Length && text[i] == '"')
            {
                for (i++; i < text.Length && text[i] != '"'; i++)
                {
                    if (text[i] == '\\' && i + 1 < text.Length)
                    {
                        i++;
                    }

                    value.Append(text[i]);
                }

                i++; // the closing quote
            }
            else
            {
                while (i < text.Length && text[i] != ';')
                {
                    value.Append(text[i++]);
                }
            }

            if (name.Length > 0)
            {
                parameters[name] = value.ToString().Trim();
            }
        }

        return true;
    }
}

/// <summary>A binary part of an MTOM message.</summary>
public sealed class SoapMtomPart
{
    /// <summary>Creates a part.</summary>
    public SoapMtomPart(string contentId, string contentType, ReadOnlyMemory<byte> data)
    {
        ContentId = contentId ?? throw new ArgumentNullException(nameof(contentId));
        ContentType = contentType ?? throw new ArgumentNullException(nameof(contentType));
        Data = data;
    }

    /// <summary>Gets the Content-ID, without angle brackets (what <c>cid:</c> references name).</summary>
    public string ContentId { get; }

    /// <summary>Gets the part's media type.</summary>
    public string ContentType { get; }

    /// <summary>Gets the content.</summary>
    public ReadOnlyMemory<byte> Data { get; }
}

/// <summary>An MTOM message being sent: the root part (the envelope with <c>xop:Include</c> elements) and the binary parts.</summary>
public sealed class SoapMtomMessage
{
    internal SoapMtomMessage(ReadOnlyMemory<byte> envelope, IReadOnlyList<SoapMtomPart> parts)
    {
        Envelope = envelope;
        Parts = parts;
        Boundary = SoapMtom.CreateBoundary();
    }

    /// <summary>Gets or sets the root part: the envelope, UTF-8, with an <c>xop:Include</c> for each binary part.</summary>
    public ReadOnlyMemory<byte> Envelope { get; set; }

    /// <summary>Gets the binary parts.</summary>
    public IReadOnlyList<SoapMtomPart> Parts { get; }

    /// <summary>Gets or sets the MIME boundary (a new one by default; set it when the content type was sent first).</summary>
    public string Boundary
    {
        get;
        set => field = string.IsNullOrEmpty(value) ? throw new ArgumentException("The boundary cannot be empty.", nameof(value)) : value;
    }

    /// <summary>
    /// Gets the package's content type (WCF's form): <c>multipart/related; type="application/xop+xml"; start="&lt;…&gt;";
    /// start-info="text/xml"</c> (or <c>application/soap+xml</c> with an <c>action</c> parameter for SOAP 1.2) and the boundary.
    /// </summary>
    public string GetContentType(SoapVersion version, string? action = null) => SoapMtom.GetContentType(version, Boundary, action);

    /// <summary>Writes the package (the body of an HTTP message with <see cref="GetContentType"/> as its content type).</summary>
    public async Task WriteToAsync(Stream output, SoapVersion version, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(output);
        string type = version == SoapVersion.Soap12 ? "application/soap+xml" : "text/xml";
        await WriteAsciiAsync(output,
            $"--{Boundary}\r\nContent-ID: <{SoapMtom.RootId}>\r\nContent-Type: application/xop+xml; charset=utf-8; type=\"{type}\"\r\nContent-Transfer-Encoding: binary\r\n\r\n",
            cancellationToken).ConfigureAwait(false);
        await WriteBytesAsync(output, Envelope, cancellationToken).ConfigureAwait(false);
        foreach (SoapMtomPart part in Parts)
        {
            await WriteAsciiAsync(output,
                $"\r\n--{Boundary}\r\nContent-ID: <{part.ContentId}>\r\nContent-Type: {part.ContentType}\r\nContent-Transfer-Encoding: binary\r\n\r\n",
                cancellationToken).ConfigureAwait(false);
            await WriteBytesAsync(output, part.Data, cancellationToken).ConfigureAwait(false);
        }

        await WriteAsciiAsync(output, $"\r\n--{Boundary}--\r\n", cancellationToken).ConfigureAwait(false);
    }

    private static Task WriteAsciiAsync(Stream output, string text, CancellationToken cancellationToken)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text);
        return output.WriteAsync(bytes, 0, bytes.Length, cancellationToken);
    }

    private static Task WriteBytesAsync(Stream output, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken)
    {
        if (System.Runtime.InteropServices.MemoryMarshal.TryGetArray(bytes, out ArraySegment<byte> segment))
        {
            return output.WriteAsync(segment.Array!, segment.Offset, segment.Count, cancellationToken);
        }

        byte[] copy = bytes.ToArray();
        return output.WriteAsync(copy, 0, copy.Length, cancellationToken);
    }
}
