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
/// Reads <see cref="HttpContent"/> as XML with XmlNext.Text.Xml, the counterpart of
/// <c>System.Net.Http.Json.HttpContentJsonExtensions</c>.
/// </summary>
/// <remarks>
/// <para>The body is deserialized as it arrives. Its encoding comes from the XML itself (byte order mark or declaration);
/// a body that does not declare one is read in the charset of the content type. The content type itself is not checked,
/// as System.Net.Http.Json does not check it.</para>
/// </remarks>
public static class HttpContentXmlExtensions
{
    /// <summary>Reads the content as XML and deserializes it to <typeparamref name="T"/>.</summary>
    public static Task<T?> ReadFromXmlAsync<T>(this HttpContent content, XmlSerializerOptions? options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        return ReadAsync(content, null, (stream, ct) => XmlSerializer.DeserializeAsync<T>(stream, options, ct), cancellationToken);
    }

    /// <summary>Reads the content as XML and deserializes it to <typeparamref name="T"/> with the default options.</summary>
    public static Task<T?> ReadFromXmlAsync<T>(this HttpContent content, CancellationToken cancellationToken = default) =>
        content.ReadFromXmlAsync<T>(options: null, cancellationToken);

    /// <summary>Reads the content as XML and deserializes it with the contract <paramref name="xmlTypeInfo"/>.</summary>
    public static Task<T?> ReadFromXmlAsync<T>(this HttpContent content, XmlTypeInfo<T> xmlTypeInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(xmlTypeInfo);

        return ReadAsync(content, null, (stream, ct) => XmlSerializer.DeserializeAsync(stream, xmlTypeInfo, ct), cancellationToken);
    }

    /// <summary>Reads the content as XML and deserializes it to <paramref name="type"/>.</summary>
    public static Task<object?> ReadFromXmlAsync(this HttpContent content, Type type, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(type);

        return ReadAsync(content, null, (stream, ct) => XmlSerializer.DeserializeAsync(stream, type, options, ct), cancellationToken);
    }

    /// <summary>Reads the content as XML and deserializes it to <paramref name="type"/> with the default options.</summary>
    public static Task<object?> ReadFromXmlAsync(this HttpContent content, Type type, CancellationToken cancellationToken) =>
        content.ReadFromXmlAsync(type, options: null, cancellationToken);

    /// <summary>Reads the content as XML and deserializes it to <paramref name="type"/> with the contract a source-generated context has for it.</summary>
    public static Task<object?> ReadFromXmlAsync(this HttpContent content, Type type, XmlSerializerContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(context);

        return ReadAsync(content, null, (stream, ct) => XmlSerializer.DeserializeAsync(stream, type, context, ct), cancellationToken);
    }

    /// <summary>
    /// Reads the child elements of the root element one at a time, as they arrive (see
    /// <see cref="XmlSerializer.DeserializeAsyncEnumerable{TValue}(Stream, XmlSerializerOptions?, CancellationToken)"/>).
    /// </summary>
    public static IAsyncEnumerable<T?> ReadFromXmlAsAsyncEnumerable<T>(this HttpContent content, XmlSerializerOptions? options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        return ReadAsAsyncEnumerable(content, null, stream => XmlSerializer.DeserializeAsyncEnumerable<T>(stream, options, cancellationToken), cancellationToken);
    }

    /// <summary>Reads the child elements of the root element one at a time with the default options.</summary>
    public static IAsyncEnumerable<T?> ReadFromXmlAsAsyncEnumerable<T>(this HttpContent content, CancellationToken cancellationToken = default) =>
        content.ReadFromXmlAsAsyncEnumerable<T>(options: null, cancellationToken);

    /// <summary>Reads the child elements of the root element one at a time with the contract <paramref name="xmlTypeInfo"/>.</summary>
    public static IAsyncEnumerable<T?> ReadFromXmlAsAsyncEnumerable<T>(this HttpContent content, XmlTypeInfo<T> xmlTypeInfo, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(xmlTypeInfo);

        return ReadAsAsyncEnumerable(content, null, stream => XmlSerializer.DeserializeAsyncEnumerable(stream, xmlTypeInfo, cancellationToken), cancellationToken);
    }

    // ------------------------------------------------------------------ core (also used by HttpClientXmlExtensions)

    /// <summary>Opens the body (limited to the client's buffer size when <paramref name="client"/> is set) and deserializes it.</summary>
    internal static async Task<T> ReadAsync<T>(HttpContent content, HttpClient? client, Func<Stream, CancellationToken, ValueTask<T>> deserialize, CancellationToken cancellationToken)
    {
        Stream stream = await OpenXmlStreamAsync(content, client, cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            return await deserialize(stream, cancellationToken).ConfigureAwait(false);
        }
    }

    internal static async IAsyncEnumerable<T> ReadAsAsyncEnumerable<T>(
        HttpContent content,
        HttpClient? client,
        Func<Stream, IAsyncEnumerable<T>> deserialize,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Stream stream = await OpenXmlStreamAsync(content, client, cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            await foreach (T item in deserialize(stream).WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                yield return item;
            }
        }
    }

    /// <summary>
    /// Opens a body as XML: limited to the client's <see cref="HttpClient.MaxResponseContentBufferSize"/> when
    /// <paramref name="client"/> is set, and converted from the content type's charset when the XML names no encoding.
    /// </summary>
    internal static async ValueTask<Stream> OpenXmlStreamAsync(HttpContent content, HttpClient? client, CancellationToken cancellationToken)
    {
        Stream stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        if (client is not null)
        {
            stream = XmlHttpHelpers.LimitLength(client, content, stream);
        }

        return await XmlHttpHelpers.GetXmlStreamAsync(content, stream, cancellationToken).ConfigureAwait(false);
    }
}
