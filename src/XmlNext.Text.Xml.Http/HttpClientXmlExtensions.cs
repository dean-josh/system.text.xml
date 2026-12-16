using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Http.Xml;

/// <summary>
/// Sends and receives XML with <see cref="HttpClient"/> and XmlNext.Text.Xml, the counterpart of
/// <c>System.Net.Http.Json.HttpClientJsonExtensions</c>.
/// </summary>
/// <remarks>
/// <para>Request bodies are serialized as they are sent (<see cref="XmlContent"/>, <c>application/xml; charset=utf-8</c>);
/// response bodies are deserialized as they arrive. A response that does not indicate success throws
/// <see cref="HttpRequestException"/> (<see cref="HttpResponseMessage.EnsureSuccessStatusCode"/>).</para>
/// <para>Unlike System.Net.Http.Json, every request asks for XML with an <c>Accept: application/xml, text/xml;q=0.9</c>
/// header, unless the client's <see cref="HttpClient.DefaultRequestHeaders"/> set an <c>Accept</c> header of their own: XML
/// APIs commonly negotiate the format, and ASP.NET Core answers JSON unless asked for XML.</para>
/// <para>As in System.Net.Http.Json, <see cref="HttpClient.Timeout"/> covers reading the response body too (except for the
/// async enumerable methods), and a body larger than <see cref="HttpClient.MaxResponseContentBufferSize"/> is rejected.</para>
/// </remarks>
public static partial class HttpClientXmlExtensions
{
    // ================================================================== GET

    /// <summary>Sends a GET request and deserializes the XML response body to <typeparamref name="TValue"/>.</summary>
    /// <exception cref="HttpRequestException">The response status code does not indicate success.</exception>
    public static Task<TValue?> GetFromXmlAsync<TValue>(this HttpClient client, string? requestUri, XmlSerializerOptions? options, CancellationToken cancellationToken = default) =>
        FromXmlAsync(client, HttpMethod.Get, XmlHttpHelpers.CreateUri(requestUri), (stream, ct) => XmlSerializer.DeserializeAsync<TValue>(stream, options, ct), cancellationToken);

    /// <summary>Sends a GET request and deserializes the XML response body to <typeparamref name="TValue"/> with the default options.</summary>
    public static Task<TValue?> GetFromXmlAsync<TValue>(this HttpClient client, string? requestUri, CancellationToken cancellationToken = default) =>
        client.GetFromXmlAsync<TValue>(requestUri, options: null, cancellationToken);

    /// <summary>Sends a GET request and deserializes the XML response body with the contract <paramref name="xmlTypeInfo"/>.</summary>
    public static Task<TValue?> GetFromXmlAsync<TValue>(this HttpClient client, string? requestUri, XmlTypeInfo<TValue> xmlTypeInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(xmlTypeInfo);

        return FromXmlAsync(client, HttpMethod.Get, XmlHttpHelpers.CreateUri(requestUri), (stream, ct) => XmlSerializer.DeserializeAsync(stream, xmlTypeInfo, ct), cancellationToken);
    }

    /// <summary>Sends a GET request and deserializes the XML response body to <paramref name="type"/>.</summary>
    public static Task<object?> GetFromXmlAsync(this HttpClient client, string? requestUri, Type type, XmlSerializerOptions? options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(type);

        return FromXmlAsync(client, HttpMethod.Get, XmlHttpHelpers.CreateUri(requestUri), (stream, ct) => XmlSerializer.DeserializeAsync(stream, type, options, ct), cancellationToken);
    }

    /// <summary>Sends a GET request and deserializes the XML response body to <paramref name="type"/> with the default options.</summary>
    public static Task<object?> GetFromXmlAsync(this HttpClient client, string? requestUri, Type type, CancellationToken cancellationToken = default) =>
        client.GetFromXmlAsync(requestUri, type, options: null, cancellationToken);

    /// <summary>Sends a GET request and deserializes the XML response body to <paramref name="type"/> with the contract a source-generated context has for it.</summary>
    public static Task<object?> GetFromXmlAsync(this HttpClient client, string? requestUri, Type type, XmlSerializerContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(context);

        return FromXmlAsync(client, HttpMethod.Get, XmlHttpHelpers.CreateUri(requestUri), (stream, ct) => XmlSerializer.DeserializeAsync(stream, type, context, ct), cancellationToken);
    }

    /// <summary>Sends a GET request and deserializes the XML response body to <typeparamref name="TValue"/>.</summary>
    /// <exception cref="HttpRequestException">The response status code does not indicate success.</exception>
    public static Task<TValue?> GetFromXmlAsync<TValue>(this HttpClient client, Uri? requestUri, XmlSerializerOptions? options, CancellationToken cancellationToken = default) =>
        FromXmlAsync(client, HttpMethod.Get, requestUri, (stream, ct) => XmlSerializer.DeserializeAsync<TValue>(stream, options, ct), cancellationToken);

    /// <summary>Sends a GET request and deserializes the XML response body to <typeparamref name="TValue"/> with the default options.</summary>
    public static Task<TValue?> GetFromXmlAsync<TValue>(this HttpClient client, Uri? requestUri, CancellationToken cancellationToken = default) =>
        client.GetFromXmlAsync<TValue>(requestUri, options: null, cancellationToken);

    /// <summary>Sends a GET request and deserializes the XML response body with the contract <paramref name="xmlTypeInfo"/>.</summary>
    public static Task<TValue?> GetFromXmlAsync<TValue>(this HttpClient client, Uri? requestUri, XmlTypeInfo<TValue> xmlTypeInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(xmlTypeInfo);

        return FromXmlAsync(client, HttpMethod.Get, requestUri, (stream, ct) => XmlSerializer.DeserializeAsync(stream, xmlTypeInfo, ct), cancellationToken);
    }

    /// <summary>Sends a GET request and deserializes the XML response body to <paramref name="type"/>.</summary>
    public static Task<object?> GetFromXmlAsync(this HttpClient client, Uri? requestUri, Type type, XmlSerializerOptions? options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(type);

        return FromXmlAsync(client, HttpMethod.Get, requestUri, (stream, ct) => XmlSerializer.DeserializeAsync(stream, type, options, ct), cancellationToken);
    }

    /// <summary>Sends a GET request and deserializes the XML response body to <paramref name="type"/> with the default options.</summary>
    public static Task<object?> GetFromXmlAsync(this HttpClient client, Uri? requestUri, Type type, CancellationToken cancellationToken = default) =>
        client.GetFromXmlAsync(requestUri, type, options: null, cancellationToken);

    /// <summary>Sends a GET request and deserializes the XML response body to <paramref name="type"/> with the contract a source-generated context has for it.</summary>
    public static Task<object?> GetFromXmlAsync(this HttpClient client, Uri? requestUri, Type type, XmlSerializerContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(context);

        return FromXmlAsync(client, HttpMethod.Get, requestUri, (stream, ct) => XmlSerializer.DeserializeAsync(stream, type, context, ct), cancellationToken);
    }

    // ================================================================== DELETE

    /// <summary>Sends a DELETE request and deserializes the XML response body to <typeparamref name="TValue"/>.</summary>
    /// <exception cref="HttpRequestException">The response status code does not indicate success.</exception>
    public static Task<TValue?> DeleteFromXmlAsync<TValue>(this HttpClient client, string? requestUri, XmlSerializerOptions? options, CancellationToken cancellationToken = default) =>
        FromXmlAsync(client, HttpMethod.Delete, XmlHttpHelpers.CreateUri(requestUri), (stream, ct) => XmlSerializer.DeserializeAsync<TValue>(stream, options, ct), cancellationToken);

    /// <summary>Sends a DELETE request and deserializes the XML response body to <typeparamref name="TValue"/> with the default options.</summary>
    public static Task<TValue?> DeleteFromXmlAsync<TValue>(this HttpClient client, string? requestUri, CancellationToken cancellationToken = default) =>
        client.DeleteFromXmlAsync<TValue>(requestUri, options: null, cancellationToken);

    /// <summary>Sends a DELETE request and deserializes the XML response body with the contract <paramref name="xmlTypeInfo"/>.</summary>
    public static Task<TValue?> DeleteFromXmlAsync<TValue>(this HttpClient client, string? requestUri, XmlTypeInfo<TValue> xmlTypeInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(xmlTypeInfo);

        return FromXmlAsync(client, HttpMethod.Delete, XmlHttpHelpers.CreateUri(requestUri), (stream, ct) => XmlSerializer.DeserializeAsync(stream, xmlTypeInfo, ct), cancellationToken);
    }

    /// <summary>Sends a DELETE request and deserializes the XML response body to <paramref name="type"/>.</summary>
    public static Task<object?> DeleteFromXmlAsync(this HttpClient client, string? requestUri, Type type, XmlSerializerOptions? options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(type);

        return FromXmlAsync(client, HttpMethod.Delete, XmlHttpHelpers.CreateUri(requestUri), (stream, ct) => XmlSerializer.DeserializeAsync(stream, type, options, ct), cancellationToken);
    }

    /// <summary>Sends a DELETE request and deserializes the XML response body to <paramref name="type"/> with the default options.</summary>
    public static Task<object?> DeleteFromXmlAsync(this HttpClient client, string? requestUri, Type type, CancellationToken cancellationToken = default) =>
        client.DeleteFromXmlAsync(requestUri, type, options: null, cancellationToken);

    /// <summary>Sends a DELETE request and deserializes the XML response body to <paramref name="type"/> with the contract a source-generated context has for it.</summary>
    public static Task<object?> DeleteFromXmlAsync(this HttpClient client, string? requestUri, Type type, XmlSerializerContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(context);

        return FromXmlAsync(client, HttpMethod.Delete, XmlHttpHelpers.CreateUri(requestUri), (stream, ct) => XmlSerializer.DeserializeAsync(stream, type, context, ct), cancellationToken);
    }

    /// <summary>Sends a DELETE request and deserializes the XML response body to <typeparamref name="TValue"/>.</summary>
    /// <exception cref="HttpRequestException">The response status code does not indicate success.</exception>
    public static Task<TValue?> DeleteFromXmlAsync<TValue>(this HttpClient client, Uri? requestUri, XmlSerializerOptions? options, CancellationToken cancellationToken = default) =>
        FromXmlAsync(client, HttpMethod.Delete, requestUri, (stream, ct) => XmlSerializer.DeserializeAsync<TValue>(stream, options, ct), cancellationToken);

    /// <summary>Sends a DELETE request and deserializes the XML response body to <typeparamref name="TValue"/> with the default options.</summary>
    public static Task<TValue?> DeleteFromXmlAsync<TValue>(this HttpClient client, Uri? requestUri, CancellationToken cancellationToken = default) =>
        client.DeleteFromXmlAsync<TValue>(requestUri, options: null, cancellationToken);

    /// <summary>Sends a DELETE request and deserializes the XML response body with the contract <paramref name="xmlTypeInfo"/>.</summary>
    public static Task<TValue?> DeleteFromXmlAsync<TValue>(this HttpClient client, Uri? requestUri, XmlTypeInfo<TValue> xmlTypeInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(xmlTypeInfo);

        return FromXmlAsync(client, HttpMethod.Delete, requestUri, (stream, ct) => XmlSerializer.DeserializeAsync(stream, xmlTypeInfo, ct), cancellationToken);
    }

    /// <summary>Sends a DELETE request and deserializes the XML response body to <paramref name="type"/>.</summary>
    public static Task<object?> DeleteFromXmlAsync(this HttpClient client, Uri? requestUri, Type type, XmlSerializerOptions? options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(type);

        return FromXmlAsync(client, HttpMethod.Delete, requestUri, (stream, ct) => XmlSerializer.DeserializeAsync(stream, type, options, ct), cancellationToken);
    }

    /// <summary>Sends a DELETE request and deserializes the XML response body to <paramref name="type"/> with the default options.</summary>
    public static Task<object?> DeleteFromXmlAsync(this HttpClient client, Uri? requestUri, Type type, CancellationToken cancellationToken = default) =>
        client.DeleteFromXmlAsync(requestUri, type, options: null, cancellationToken);

    /// <summary>Sends a DELETE request and deserializes the XML response body to <paramref name="type"/> with the contract a source-generated context has for it.</summary>
    public static Task<object?> DeleteFromXmlAsync(this HttpClient client, Uri? requestUri, Type type, XmlSerializerContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(context);

        return FromXmlAsync(client, HttpMethod.Delete, requestUri, (stream, ct) => XmlSerializer.DeserializeAsync(stream, type, context, ct), cancellationToken);
    }

    // ================================================================== POST / PUT / PATCH

    /// <summary>Sends a POST request with <paramref name="value"/> serialized as XML in the body.</summary>
    public static Task<HttpResponseMessage> PostAsXmlAsync<TValue>(this HttpClient client, string? requestUri, TValue value, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        SendXmlAsync(client, HttpMethod.Post, XmlHttpHelpers.CreateUri(requestUri), XmlContent.Create(value, mediaType: null, options), cancellationToken);

    /// <summary>Sends a POST request with <paramref name="value"/> serialized as XML with the default options.</summary>
    public static Task<HttpResponseMessage> PostAsXmlAsync<TValue>(this HttpClient client, string? requestUri, TValue value, CancellationToken cancellationToken) =>
        client.PostAsXmlAsync(requestUri, value, options: null, cancellationToken);

    /// <summary>Sends a POST request with <paramref name="value"/> serialized with the contract <paramref name="xmlTypeInfo"/>.</summary>
    public static Task<HttpResponseMessage> PostAsXmlAsync<TValue>(this HttpClient client, string? requestUri, TValue value, XmlTypeInfo<TValue> xmlTypeInfo, CancellationToken cancellationToken = default) =>
        SendXmlAsync(client, HttpMethod.Post, XmlHttpHelpers.CreateUri(requestUri), XmlContent.Create(value, xmlTypeInfo), cancellationToken);

    /// <summary>Sends a POST request with <paramref name="value"/> serialized as XML in the body.</summary>
    public static Task<HttpResponseMessage> PostAsXmlAsync<TValue>(this HttpClient client, Uri? requestUri, TValue value, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        SendXmlAsync(client, HttpMethod.Post, requestUri, XmlContent.Create(value, mediaType: null, options), cancellationToken);

    /// <summary>Sends a POST request with <paramref name="value"/> serialized as XML with the default options.</summary>
    public static Task<HttpResponseMessage> PostAsXmlAsync<TValue>(this HttpClient client, Uri? requestUri, TValue value, CancellationToken cancellationToken) =>
        client.PostAsXmlAsync(requestUri, value, options: null, cancellationToken);

    /// <summary>Sends a POST request with <paramref name="value"/> serialized with the contract <paramref name="xmlTypeInfo"/>.</summary>
    public static Task<HttpResponseMessage> PostAsXmlAsync<TValue>(this HttpClient client, Uri? requestUri, TValue value, XmlTypeInfo<TValue> xmlTypeInfo, CancellationToken cancellationToken = default) =>
        SendXmlAsync(client, HttpMethod.Post, requestUri, XmlContent.Create(value, xmlTypeInfo), cancellationToken);

    /// <summary>Sends a PUT request with <paramref name="value"/> serialized as XML in the body.</summary>
    public static Task<HttpResponseMessage> PutAsXmlAsync<TValue>(this HttpClient client, string? requestUri, TValue value, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        SendXmlAsync(client, HttpMethod.Put, XmlHttpHelpers.CreateUri(requestUri), XmlContent.Create(value, mediaType: null, options), cancellationToken);

    /// <summary>Sends a PUT request with <paramref name="value"/> serialized as XML with the default options.</summary>
    public static Task<HttpResponseMessage> PutAsXmlAsync<TValue>(this HttpClient client, string? requestUri, TValue value, CancellationToken cancellationToken) =>
        client.PutAsXmlAsync(requestUri, value, options: null, cancellationToken);

    /// <summary>Sends a PUT request with <paramref name="value"/> serialized with the contract <paramref name="xmlTypeInfo"/>.</summary>
    public static Task<HttpResponseMessage> PutAsXmlAsync<TValue>(this HttpClient client, string? requestUri, TValue value, XmlTypeInfo<TValue> xmlTypeInfo, CancellationToken cancellationToken = default) =>
        SendXmlAsync(client, HttpMethod.Put, XmlHttpHelpers.CreateUri(requestUri), XmlContent.Create(value, xmlTypeInfo), cancellationToken);

    /// <summary>Sends a PUT request with <paramref name="value"/> serialized as XML in the body.</summary>
    public static Task<HttpResponseMessage> PutAsXmlAsync<TValue>(this HttpClient client, Uri? requestUri, TValue value, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        SendXmlAsync(client, HttpMethod.Put, requestUri, XmlContent.Create(value, mediaType: null, options), cancellationToken);

    /// <summary>Sends a PUT request with <paramref name="value"/> serialized as XML with the default options.</summary>
    public static Task<HttpResponseMessage> PutAsXmlAsync<TValue>(this HttpClient client, Uri? requestUri, TValue value, CancellationToken cancellationToken) =>
        client.PutAsXmlAsync(requestUri, value, options: null, cancellationToken);

    /// <summary>Sends a PUT request with <paramref name="value"/> serialized with the contract <paramref name="xmlTypeInfo"/>.</summary>
    public static Task<HttpResponseMessage> PutAsXmlAsync<TValue>(this HttpClient client, Uri? requestUri, TValue value, XmlTypeInfo<TValue> xmlTypeInfo, CancellationToken cancellationToken = default) =>
        SendXmlAsync(client, HttpMethod.Put, requestUri, XmlContent.Create(value, xmlTypeInfo), cancellationToken);

    /// <summary>Sends a PATCH request with <paramref name="value"/> serialized as XML in the body.</summary>
    public static Task<HttpResponseMessage> PatchAsXmlAsync<TValue>(this HttpClient client, string? requestUri, TValue value, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        SendXmlAsync(client, HttpMethod.Patch, XmlHttpHelpers.CreateUri(requestUri), XmlContent.Create(value, mediaType: null, options), cancellationToken);

    /// <summary>Sends a PATCH request with <paramref name="value"/> serialized as XML with the default options.</summary>
    public static Task<HttpResponseMessage> PatchAsXmlAsync<TValue>(this HttpClient client, string? requestUri, TValue value, CancellationToken cancellationToken) =>
        client.PatchAsXmlAsync(requestUri, value, options: null, cancellationToken);

    /// <summary>Sends a PATCH request with <paramref name="value"/> serialized with the contract <paramref name="xmlTypeInfo"/>.</summary>
    public static Task<HttpResponseMessage> PatchAsXmlAsync<TValue>(this HttpClient client, string? requestUri, TValue value, XmlTypeInfo<TValue> xmlTypeInfo, CancellationToken cancellationToken = default) =>
        SendXmlAsync(client, HttpMethod.Patch, XmlHttpHelpers.CreateUri(requestUri), XmlContent.Create(value, xmlTypeInfo), cancellationToken);

    /// <summary>Sends a PATCH request with <paramref name="value"/> serialized as XML in the body.</summary>
    public static Task<HttpResponseMessage> PatchAsXmlAsync<TValue>(this HttpClient client, Uri? requestUri, TValue value, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        SendXmlAsync(client, HttpMethod.Patch, requestUri, XmlContent.Create(value, mediaType: null, options), cancellationToken);

    /// <summary>Sends a PATCH request with <paramref name="value"/> serialized as XML with the default options.</summary>
    public static Task<HttpResponseMessage> PatchAsXmlAsync<TValue>(this HttpClient client, Uri? requestUri, TValue value, CancellationToken cancellationToken) =>
        client.PatchAsXmlAsync(requestUri, value, options: null, cancellationToken);

    /// <summary>Sends a PATCH request with <paramref name="value"/> serialized with the contract <paramref name="xmlTypeInfo"/>.</summary>
    public static Task<HttpResponseMessage> PatchAsXmlAsync<TValue>(this HttpClient client, Uri? requestUri, TValue value, XmlTypeInfo<TValue> xmlTypeInfo, CancellationToken cancellationToken = default) =>
        SendXmlAsync(client, HttpMethod.Patch, requestUri, XmlContent.Create(value, xmlTypeInfo), cancellationToken);

    // ================================================================== async enumerable

    /// <summary>
    /// Sends a GET request and reads the child elements of the root element of the XML response one at a time, as they
    /// arrive. <see cref="HttpClient.Timeout"/> covers the response headers only, as the body may be read for long.
    /// </summary>
    public static IAsyncEnumerable<TValue?> GetFromXmlAsAsyncEnumerable<TValue>(this HttpClient client, string? requestUri, XmlSerializerOptions? options, CancellationToken cancellationToken = default) =>
        FromXmlAsAsyncEnumerable(client, XmlHttpHelpers.CreateUri(requestUri), stream => XmlSerializer.DeserializeAsyncEnumerable<TValue>(stream, options, cancellationToken), cancellationToken);

    /// <summary>Sends a GET request and reads the items of the XML response one at a time with the default options.</summary>
    public static IAsyncEnumerable<TValue?> GetFromXmlAsAsyncEnumerable<TValue>(this HttpClient client, string? requestUri, CancellationToken cancellationToken = default) =>
        client.GetFromXmlAsAsyncEnumerable<TValue>(requestUri, options: null, cancellationToken);

    /// <summary>Sends a GET request and reads the items of the XML response one at a time with the contract <paramref name="xmlTypeInfo"/>.</summary>
    public static IAsyncEnumerable<TValue?> GetFromXmlAsAsyncEnumerable<TValue>(this HttpClient client, string? requestUri, XmlTypeInfo<TValue> xmlTypeInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(xmlTypeInfo);

        return FromXmlAsAsyncEnumerable(client, XmlHttpHelpers.CreateUri(requestUri), stream => XmlSerializer.DeserializeAsyncEnumerable(stream, xmlTypeInfo, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// Sends a GET request and reads the child elements of the root element of the XML response one at a time, as they
    /// arrive. <see cref="HttpClient.Timeout"/> covers the response headers only, as the body may be read for long.
    /// </summary>
    public static IAsyncEnumerable<TValue?> GetFromXmlAsAsyncEnumerable<TValue>(this HttpClient client, Uri? requestUri, XmlSerializerOptions? options, CancellationToken cancellationToken = default) =>
        FromXmlAsAsyncEnumerable(client, requestUri, stream => XmlSerializer.DeserializeAsyncEnumerable<TValue>(stream, options, cancellationToken), cancellationToken);

    /// <summary>Sends a GET request and reads the items of the XML response one at a time with the default options.</summary>
    public static IAsyncEnumerable<TValue?> GetFromXmlAsAsyncEnumerable<TValue>(this HttpClient client, Uri? requestUri, CancellationToken cancellationToken = default) =>
        client.GetFromXmlAsAsyncEnumerable<TValue>(requestUri, options: null, cancellationToken);

    /// <summary>Sends a GET request and reads the items of the XML response one at a time with the contract <paramref name="xmlTypeInfo"/>.</summary>
    public static IAsyncEnumerable<TValue?> GetFromXmlAsAsyncEnumerable<TValue>(this HttpClient client, Uri? requestUri, XmlTypeInfo<TValue> xmlTypeInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(xmlTypeInfo);

        return FromXmlAsAsyncEnumerable(client, requestUri, stream => XmlSerializer.DeserializeAsyncEnumerable(stream, xmlTypeInfo, cancellationToken), cancellationToken);
    }

    // ================================================================== core

    private static Task<TResult> FromXmlAsync<TResult>(
        HttpClient client,
        HttpMethod method,
        Uri? requestUri,
        Func<Stream, CancellationToken, ValueTask<TResult>> deserialize,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);

        return XmlHttpHelpers.WithTimeoutAsync(
            client,
            async token =>
            {
                using HttpRequestMessage request = XmlHttpHelpers.CreateRequest(client, method, requestUri, content: null);
                using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                return await HttpContentXmlExtensions.ReadAsync(response.Content, client, deserialize, token).ConfigureAwait(false);
            },
            cancellationToken);
    }

    private static Task<HttpResponseMessage> SendXmlAsync(HttpClient client, HttpMethod method, Uri? requestUri, XmlContent content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);

        // Not disposed here: the response keeps the request (HttpResponseMessage.RequestMessage), as HttpClient.PostAsync does.
        HttpRequestMessage request = XmlHttpHelpers.CreateRequest(client, method, requestUri, content);
        return client.SendAsync(request, cancellationToken);
    }

    private static IAsyncEnumerable<TValue> FromXmlAsAsyncEnumerable<TValue>(
        HttpClient client,
        Uri? requestUri,
        Func<Stream, IAsyncEnumerable<TValue>> deserialize,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);

        return Core(client, requestUri, deserialize, cancellationToken);

        static async IAsyncEnumerable<TValue> Core(
            HttpClient client,
            Uri? requestUri,
            Func<Stream, IAsyncEnumerable<TValue>> deserialize,
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            using HttpRequestMessage request = XmlHttpHelpers.CreateRequest(client, HttpMethod.Get, requestUri, content: null);
            using HttpResponseMessage response = await XmlHttpHelpers.WithTimeoutAsync(
                client,
                token => client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token),
                cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await foreach (TValue item in HttpContentXmlExtensions.ReadAsAsyncEnumerable(response.Content, client, deserialize, cancellationToken).ConfigureAwait(false))
            {
                yield return item;
            }
        }
    }
}
