using System.Reflection;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;

namespace XmlNext.Text.Xml.AspNetCore;

/// <summary>
/// A minimal API parameter bound from an XML request body (minimal APIs bind <c>[FromBody]</c> as JSON only):
/// <c>app.MapPost("/orders", (XmlBody&lt;Order&gt; order) =&gt; …)</c>.
/// </summary>
/// <remarks>
/// A request whose content type is not XML gets 415 (Unsupported Media Type); a body that is not valid XML for
/// <typeparamref name="T"/>, 400: <see cref="BadHttpRequestException"/>s, which the server (Kestrel, IIS) answers with
/// their status code. The application's <see cref="XmlOptions"/> are used.
/// </remarks>
/// <typeparam name="T">The type of the body.</typeparam>
public sealed class XmlBody<T> : IEndpointParameterMetadataProvider
{
    private XmlBody(T? value) => Value = value;

    /// <summary>Gets the body.</summary>
    public T? Value { get; }

    /// <summary>The body.</summary>
    public static implicit operator T?(XmlBody<T> body) => body is null ? default : body.Value;

    /// <summary>Reads the body (called by minimal APIs).</summary>
    /// <exception cref="BadHttpRequestException">415 for a content type that is not XML, 400 for a body that cannot be read.</exception>
    public static async ValueTask<XmlBody<T>?> BindAsync(HttpContext context, ParameterInfo parameter)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!XmlMediaTypes.IsXml(context.Request.ContentType, out string? charset) || !XmlMediaTypes.IsKnownCharset(charset))
        {
            throw new BadHttpRequestException(
                $"Expected an XML request body (application/xml, text/xml or +xml, in a known charset) for parameter '{parameter?.Name}', not '{context.Request.ContentType}'.",
                StatusCodes.Status415UnsupportedMediaType);
        }

        try
        {
            return new XmlBody<T>(await context.Request.ReadFromXmlAsync<T>(cancellationToken: context.RequestAborted).ConfigureAwait(false));
        }
        catch (XmlException ex)
        {
            throw new BadHttpRequestException($"The request body could not be read as {typeof(T).Name}: {ex.Message}", StatusCodes.Status400BadRequest, ex);
        }
    }

    /// <summary>Describes the request body (XML, <typeparamref name="T"/>) for OpenAPI.</summary>
    static void IEndpointParameterMetadataProvider.PopulateMetadata(ParameterInfo parameter, EndpointBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Metadata.Add(new AcceptsMetadata(["application/xml", "text/xml"], typeof(T)));
    }
}
