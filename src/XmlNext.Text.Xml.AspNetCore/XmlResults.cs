using System.Reflection;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;

namespace XmlNext.Text.Xml.AspNetCore;

/// <summary>
/// Minimal API results that write XML, the counterpart of <c>Results.Json</c> / <c>TypedResults.Json</c>:
/// <c>app.MapGet("/orders/{id}", (int id) =&gt; XmlResults.Xml(orders.Find(id)))</c>.
/// </summary>
public static class XmlResults
{
    /// <summary>A result that writes <paramref name="data"/> as XML.</summary>
    /// <param name="data">The value.</param>
    /// <param name="options">The serializer options; null uses the application's <see cref="XmlOptions"/>.</param>
    /// <param name="contentType">The content type (default <c>application/xml; charset=utf-8</c>).</param>
    /// <param name="statusCode">The status code (default 200).</param>
    public static XmlHttpResult<TValue> Xml<TValue>(TValue? data, XmlSerializerOptions? options = null, string? contentType = null, int? statusCode = null) =>
        new(data, options, typeInfo: null, contentType, statusCode);

    /// <summary>A result that writes <paramref name="data"/> as XML with the contract <paramref name="xmlTypeInfo"/> (a source-generated context's).</summary>
    public static XmlHttpResult<TValue> Xml<TValue>(TValue? data, XmlTypeInfo<TValue> xmlTypeInfo, string? contentType = null, int? statusCode = null)
    {
        ArgumentNullException.ThrowIfNull(xmlTypeInfo);

        return new(data, options: null, xmlTypeInfo, contentType, statusCode);
    }

    /// <summary>
    /// A result that writes problem details (RFC 7807) as XML (<c>application/problem+xml</c>), as ASP.NET Core's XML
    /// formatters write them; the status code is the problem's.
    /// </summary>
    public static XmlHttpResult<ProblemDetails> Problem(ProblemDetails problem)
    {
        ArgumentNullException.ThrowIfNull(problem);

        return new(problem, options: null, typeInfo: null, XmlMediaTypes.Problem, problem.Status);
    }
}

/// <summary>A result that writes its value as XML (see <see cref="XmlResults"/>).</summary>
/// <typeparam name="TValue">The type of the value.</typeparam>
public sealed class XmlHttpResult<TValue> : IResult, IStatusCodeHttpResult, IValueHttpResult, IValueHttpResult<TValue>, IContentTypeHttpResult, IEndpointMetadataProvider
{
    private readonly XmlSerializerOptions? _options;
    private readonly XmlTypeInfo<TValue>? _typeInfo;

    internal XmlHttpResult(TValue? value, XmlSerializerOptions? options, XmlTypeInfo<TValue>? typeInfo, string? contentType, int? statusCode)
    {
        Value = value;
        _options = options;
        _typeInfo = typeInfo;
        ContentType = contentType ?? (value is ProblemDetails ? XmlMediaTypes.Problem : XmlMediaTypes.Default);
        StatusCode = statusCode ?? (value is ProblemDetails { Status: { } status } ? status : null);
    }

    /// <summary>Gets the value written.</summary>
    public TValue? Value { get; }

    object? IValueHttpResult.Value => Value;

    /// <summary>Gets the content type.</summary>
    public string ContentType { get; }

    /// <summary>Gets the status code, or null for 200.</summary>
    public int? StatusCode { get; }

    /// <inheritdoc/>
    public Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);

        if (StatusCode is { } status)
        {
            httpContext.Response.StatusCode = status;
        }

        if (Value is ProblemDetails problem)
        {
            httpContext.Response.ContentType = ContentType;
            return ProblemDetailsXml.WriteAsync(httpContext.Response.BodyWriter, problem, httpContext.RequestAborted);
        }

        return _typeInfo is not null
            ? httpContext.Response.WriteAsXmlAsync(Value!, _typeInfo, ContentType, httpContext.RequestAborted)
            : httpContext.Response.WriteAsXmlAsync(Value, _options, ContentType, httpContext.RequestAborted);
    }

    /// <summary>Describes the response (200, <typeparamref name="TValue"/>, XML) for OpenAPI.</summary>
    static void IEndpointMetadataProvider.PopulateMetadata(MethodInfo method, EndpointBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (!typeof(ProblemDetails).IsAssignableFrom(typeof(TValue))) // a problem's status is only known when it is written
        {
            builder.Metadata.Add(new ProducesResponseTypeMetadata(StatusCodes.Status200OK, typeof(TValue), ["application/xml"]));
        }
    }
}
