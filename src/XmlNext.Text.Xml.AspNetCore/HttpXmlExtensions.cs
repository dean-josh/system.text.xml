using System.IO;
using System.Net.Http.Xml;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace XmlNext.Text.Xml.AspNetCore;

/// <summary>
/// Reads XML request bodies with XmlNext.Text.Xml, the counterpart of ASP.NET Core's <c>HttpRequestJsonExtensions</c>.
/// </summary>
/// <remarks>
/// The body is deserialized as it arrives. Its encoding comes from the XML (byte order mark or declaration); a body that
/// declares none is read in the charset of the content type. Without options, the application's <see cref="XmlOptions"/>
/// are used.
/// </remarks>
public static class HttpRequestXmlExtensions
{
    /// <summary>Whether the request's content type is XML (<c>application/xml</c>, <c>text/xml</c>, or any <c>+xml</c> type).</summary>
    public static bool HasXmlContentType(this HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        return XmlMediaTypes.IsXml(request.ContentType, out _);
    }

    /// <summary>Reads the body as XML and deserializes it to <typeparamref name="TValue"/>.</summary>
    /// <exception cref="InvalidOperationException">The content type is not XML.</exception>
    /// <exception cref="XmlException">The body is not valid XML for <typeparamref name="TValue"/>.</exception>
    public static async ValueTask<TValue?> ReadFromXmlAsync<TValue>(this HttpRequest request, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        Stream body = await OpenAsync(request, cancellationToken).ConfigureAwait(false);
        return await XmlSerializer.DeserializeAsync<TValue>(body, options ?? XmlOptions.Resolve(request.HttpContext), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the body as XML and deserializes it with the contract <paramref name="xmlTypeInfo"/>.</summary>
    public static async ValueTask<TValue?> ReadFromXmlAsync<TValue>(this HttpRequest request, XmlTypeInfo<TValue> xmlTypeInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(xmlTypeInfo);

        Stream body = await OpenAsync(request, cancellationToken).ConfigureAwait(false);
        return await XmlSerializer.DeserializeAsync(body, xmlTypeInfo, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the body as XML and deserializes it to <paramref name="type"/>.</summary>
    public static async ValueTask<object?> ReadFromXmlAsync(this HttpRequest request, Type type, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(type);

        Stream body = await OpenAsync(request, cancellationToken).ConfigureAwait(false);
        return await XmlSerializer.DeserializeAsync(body, type, options ?? XmlOptions.Resolve(request.HttpContext), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads the body as XML and deserializes it to <paramref name="type"/> with the contract a source-generated context has for it.</summary>
    public static async ValueTask<object?> ReadFromXmlAsync(this HttpRequest request, Type type, XmlSerializerContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(context);

        Stream body = await OpenAsync(request, cancellationToken).ConfigureAwait(false);
        return await XmlSerializer.DeserializeAsync(body, type, context, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The body as XML: checks the content type, and converts a charset the XML does not override.</summary>
    internal static ValueTask<Stream> OpenAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!XmlMediaTypes.IsXml(request.ContentType, out string? charset))
        {
            throw new InvalidOperationException($"Unable to read the request as XML because the request content type '{request.ContentType}' is not a known XML content type.");
        }

        return XmlHttpHelpers.GetXmlStreamAsync(charset, request.Body, cancellationToken);
    }
}

/// <summary>
/// Writes XML response bodies with XmlNext.Text.Xml, the counterpart of ASP.NET Core's <c>HttpResponseJsonExtensions</c>.
/// The body is written to <see cref="HttpResponse.BodyWriter"/> as it is produced; the content type is
/// <c>application/xml; charset=utf-8</c> unless another is given.
/// </summary>
public static class HttpResponseXmlExtensions
{
    /// <summary>Writes <paramref name="value"/> as XML.</summary>
    public static Task WriteAsXmlAsync<TValue>(this HttpResponse response, TValue value, XmlSerializerOptions? options = null, string? contentType = null, CancellationToken cancellationToken = default)
    {
        Prepare(response, contentType);
        return XmlSerializer.SerializeAsync(response.BodyWriter, value, options ?? XmlOptions.Resolve(response.HttpContext), cancellationToken);
    }

    /// <summary>Writes <paramref name="value"/> as XML with the contract <paramref name="xmlTypeInfo"/>.</summary>
    public static Task WriteAsXmlAsync<TValue>(this HttpResponse response, TValue value, XmlTypeInfo<TValue> xmlTypeInfo, string? contentType = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(xmlTypeInfo);

        Prepare(response, contentType);
        return XmlSerializer.SerializeAsync(response.BodyWriter, value, xmlTypeInfo, cancellationToken);
    }

    /// <summary>Writes <paramref name="value"/> as XML, as <paramref name="type"/>.</summary>
    public static Task WriteAsXmlAsync(this HttpResponse response, object? value, Type type, XmlSerializerOptions? options = null, string? contentType = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(type);

        Prepare(response, contentType);
        return XmlSerializer.SerializeAsync(response.BodyWriter, value, type, options ?? XmlOptions.Resolve(response.HttpContext), cancellationToken);
    }

    /// <summary>Writes <paramref name="value"/> as XML, as <paramref name="type"/>, with the contract a source-generated context has for it.</summary>
    public static Task WriteAsXmlAsync(this HttpResponse response, object? value, Type type, XmlSerializerContext context, string? contentType = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(context);

        Prepare(response, contentType);
        return XmlSerializer.SerializeAsync(response.BodyWriter, value, type, context, cancellationToken);
    }

    private static void Prepare(HttpResponse response, string? contentType)
    {
        ArgumentNullException.ThrowIfNull(response);

        response.ContentType = contentType ?? XmlMediaTypes.Default;
    }
}

/// <summary>XML media types.</summary>
internal static class XmlMediaTypes
{
    public const string Default = "application/xml; charset=utf-8";

    public const string Problem = "application/problem+xml; charset=utf-8";

    /// <summary>Whether a content type is XML (<c>…/xml</c> or <c>…+xml</c>), and its charset.</summary>
    public static bool IsXml(string? contentType, out string? charset)
    {
        charset = null;
        if (!MediaTypeHeaderValue.TryParse(contentType, out MediaTypeHeaderValue? parsed) || parsed.MediaType.Value is not { } mediaType)
        {
            return false;
        }

        charset = parsed.Charset.HasValue ? parsed.Charset.Value : null;
        return mediaType.EndsWith("/xml", StringComparison.OrdinalIgnoreCase) || mediaType.EndsWith("+xml", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether a request charset can be read (none, UTF-8, or an encoding .NET has).</summary>
    public static bool IsKnownCharset(string? charset)
    {
        try
        {
            XmlHttpHelpers.GetCharsetEncoding(charset);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }
}
