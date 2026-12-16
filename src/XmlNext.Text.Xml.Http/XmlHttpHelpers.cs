using System.IO;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Http.Xml;

/// <summary>Media types, charsets and request plumbing shared by the extensions.</summary>
internal static class XmlHttpHelpers
{
    /// <summary>The default content type of <see cref="XmlContent"/>.</summary>
    public const string DefaultMediaType = "application/xml";

    /// <summary>The number of leading bytes inspected to decide whether a body describes its own encoding.</summary>
    private const int PrefixLength = 512;

    public static MediaTypeHeaderValue CreateDefaultMediaType() => new(DefaultMediaType) { CharSet = "utf-8" };

    public static bool IsUtf8(string charset)
    {
        string name = Unquote(charset);
        return name.Equals("utf-8", StringComparison.OrdinalIgnoreCase) || name.Equals("utf8", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Creates a request with an <c>Accept: application/xml, text/xml;q=0.9</c> header unless the client sets its own: XML
    /// first, so servers that negotiate (ASP.NET Core, for one) answer with XML rather than their default format.
    /// </summary>
    public static HttpRequestMessage CreateRequest(HttpClient client, HttpMethod method, Uri? requestUri, HttpContent? content)
    {
        var request = new HttpRequestMessage(method, requestUri) { Content = content };
        if (!client.DefaultRequestHeaders.NonValidated.Contains("Accept")) // no parsing of the shared headers
        {
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/xml"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/xml", 0.9));
        }

        return request;
    }

    /// <summary>Parses a request URI the way <see cref="HttpClient"/> does (absolute or relative to its base address).</summary>
    public static Uri? CreateUri(string? uri) => string.IsNullOrEmpty(uri) ? null : new Uri(uri, UriKind.RelativeOrAbsolute);

    /// <summary>
    /// Returns a UTF-8 or self-describing view of a response body. XML describes its own encoding (a byte order mark or the
    /// declaration), and when it does, that wins, as System.Xml's readers do. A body that does not (no byte order mark, no
    /// declared encoding) is read in the charset of the content type, converted to UTF-8.
    /// </summary>
    /// <exception cref="InvalidOperationException">The content type names an unknown charset.</exception>
    public static ValueTask<Stream> GetXmlStreamAsync(HttpContent content, Stream stream, CancellationToken cancellationToken) =>
        GetXmlStreamAsync(content.Headers.ContentType?.CharSet, stream, cancellationToken);

    /// <summary>A UTF-8 or self-describing view of a body whose content type has <paramref name="charset"/> (see the other overload).</summary>
    /// <exception cref="InvalidOperationException">The charset is unknown.</exception>
    public static async ValueTask<Stream> GetXmlStreamAsync(string? charset, Stream stream, CancellationToken cancellationToken)
    {
        Encoding? encoding = GetCharsetEncoding(charset);
        if (encoding is null)
        {
            return stream; // no charset, or UTF-8 / ASCII: the reader detects anything else from the bytes
        }

        byte[] prefix = new byte[PrefixLength];
        int count = 0;
        while (count < prefix.Length)
        {
            int read = await stream.ReadAsync(prefix.AsMemory(count), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            count += read;
        }

        Stream replay = new PrefixedReadStream(prefix, count, stream);
        return DescribesOwnEncoding(prefix.AsSpan(0, count))
            ? replay
            : Encoding.CreateTranscodingStream(replay, encoding, Encoding.UTF8, leaveOpen: false);
    }

    /// <summary>The encoding of a charset other than UTF-8 or ASCII; null when there is none or it is UTF-8 compatible.</summary>
    internal static Encoding? GetCharsetEncoding(string? charset)
    {
        if (string.IsNullOrWhiteSpace(charset))
        {
            return null;
        }

        string name = Unquote(charset);
        if (IsUtf8(name) || name.Equals("us-ascii", StringComparison.OrdinalIgnoreCase) || name.Equals("ascii", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (name.Equals("utf-16", StringComparison.OrdinalIgnoreCase))
        {
            return new UnicodeEncoding(bigEndian: true, byteOrderMark: false, throwOnInvalidBytes: true); // RFC 2781: big-endian without a byte order mark
        }

        try
        {
            return Encoding.GetEncoding(name, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException(
                $"The character set '{name}' of the content type is not available. Legacy code pages need Encoding.RegisterProvider(CodePagesEncodingProvider.Instance).",
                ex);
        }
    }

    /// <summary>True when the first bytes carry a byte order mark, are a declaration in a wide encoding, or a declaration with an encoding.</summary>
    internal static bool DescribesOwnEncoding(ReadOnlySpan<byte> data)
    {
        // A byte order mark (UTF-8, UTF-16, UTF-32), or '<?' / '<' in UTF-16 or UTF-32 without one: the reader recognises these.
        if (data is [0xEF, 0xBB, 0xBF, ..] or [0xFE, 0xFF, ..] or [0xFF, 0xFE, ..] or [0x00, 0x00, 0xFE, 0xFF, ..]
            or [0x3C, 0x00, 0x3F, 0x00, ..] or [0x00, 0x3C, 0x00, 0x3F, ..] or [0x3C, 0x00, 0x00, 0x00, ..] or [0x00, 0x00, 0x00, 0x3C, ..])
        {
            return true;
        }

        if (!data.StartsWith("<?xml"u8))
        {
            return false;
        }

        int end = data.IndexOf("?>"u8);
        ReadOnlySpan<byte> declaration = end < 0 ? data : data.Slice(0, end);
        return declaration.IndexOf("encoding"u8) >= 0;
    }

    /// <summary>
    /// Runs <paramref name="operation"/> under the client's <see cref="HttpClient.Timeout"/>, which then covers reading the
    /// body too (as System.Net.Http.Json does); a timeout is reported like <see cref="HttpClient"/> reports it.
    /// </summary>
    public static async Task<TResult> WithTimeoutAsync<TResult>(HttpClient client, Func<CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken)
    {
        TimeSpan timeout = client.Timeout;
        if (timeout == Timeout.InfiniteTimeSpan)
        {
            return await operation(cancellationToken).ConfigureAwait(false);
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(timeout);
        try
        {
            return await operation(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (linked.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TaskCanceledException(
                $"The request was canceled due to the configured HttpClient.Timeout of {timeout.TotalSeconds} seconds elapsing.",
                new TimeoutException(ex.Message, ex));
        }
    }

    /// <summary>Limits a response body to <see cref="HttpClient.MaxResponseContentBufferSize"/>, as System.Net.Http.Json does.</summary>
    public static Stream LimitLength(HttpClient client, HttpContent content, Stream stream)
    {
        long limit = client.MaxResponseContentBufferSize;
        if (content.Headers.ContentLength is long length && length > limit)
        {
            throw LengthLimitReadStream.CreateOverLimitException(limit);
        }

        return limit >= int.MaxValue ? stream : new LengthLimitReadStream(stream, limit);
    }

    private static string Unquote(string value)
    {
        value = value.Trim();
        return value.Length >= 2 && value[0] == '"' && value[^1] == '"' ? value.Substring(1, value.Length - 2) : value;
    }
}
