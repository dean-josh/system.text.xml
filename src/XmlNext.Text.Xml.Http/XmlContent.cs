using System.IO;
using System.Net.Http.Headers;
using System.Text;
using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Http.Xml;

/// <summary>
/// HTTP content that serializes a value as XML with XmlNext.Text.Xml when it is sent, the counterpart of
/// <c>System.Net.Http.Json.JsonContent</c>. The body is written to the request stream as it is produced.
/// </summary>
/// <remarks>
/// <para>The default content type is <c>application/xml; charset=utf-8</c>. Another media type (for example <c>text/xml</c>,
/// or <c>application/soap+xml</c>) can be given; its charset, when there is one, must be UTF-8, because the output is always
/// UTF-8 (the XML declaration, when enabled, says so).</para>
/// <para>The length is not known in advance, so the body is sent with chunked transfer encoding (HTTP/1.1) or as data frames
/// (HTTP/2 and later).</para>
/// </remarks>
public sealed class XmlContent : HttpContent
{
    private readonly XmlSerializerOptions? _options;
    private readonly XmlTypeInfo? _typeInfo;

    private XmlContent(object? value, Type objectType, XmlSerializerOptions? options, XmlTypeInfo? typeInfo, MediaTypeHeaderValue? mediaType)
    {
        ArgumentNullException.ThrowIfNull(objectType);
        if (value is not null && !objectType.IsInstanceOfType(value))
        {
            throw new ArgumentException($"The type '{value.GetType()}' of the value is not compatible with the input type '{objectType}'.", nameof(objectType));
        }

        Value = value;
        ObjectType = objectType;
        _options = options;
        _typeInfo = typeInfo;
        Headers.ContentType = ValidateMediaType(mediaType) ?? XmlHttpHelpers.CreateDefaultMediaType();
    }

    /// <summary>Gets the value that is serialized when the content is sent.</summary>
    public object? Value { get; }

    /// <summary>Gets the type the value is serialized as.</summary>
    public Type ObjectType { get; }

    /// <summary>Creates content that serializes <paramref name="inputValue"/> as <typeparamref name="T"/>.</summary>
    /// <param name="inputValue">The value to serialize.</param>
    /// <param name="mediaType">The content type; <c>application/xml; charset=utf-8</c> when null.</param>
    /// <param name="options">The serializer options; <see cref="XmlSerializerOptions.Default"/> when null.</param>
    public static XmlContent Create<T>(T inputValue, MediaTypeHeaderValue? mediaType = null, XmlSerializerOptions? options = null) =>
        new(inputValue, typeof(T), options, typeInfo: null, mediaType);

    /// <summary>Creates content that serializes <paramref name="inputValue"/> as <paramref name="inputType"/>.</summary>
    public static XmlContent Create(object? inputValue, Type inputType, MediaTypeHeaderValue? mediaType = null, XmlSerializerOptions? options = null) =>
        new(inputValue, inputType, options, typeInfo: null, mediaType);

    /// <summary>Creates content that serializes <paramref name="inputValue"/> with the contract <paramref name="xmlTypeInfo"/> (for example from a source-generated context).</summary>
    public static XmlContent Create<T>(T inputValue, XmlTypeInfo<T> xmlTypeInfo, MediaTypeHeaderValue? mediaType = null)
    {
        ArgumentNullException.ThrowIfNull(xmlTypeInfo);

        return new(inputValue, xmlTypeInfo.Type, options: null, xmlTypeInfo, mediaType);
    }

    /// <summary>Creates content that serializes <paramref name="inputValue"/> with the non-generic contract <paramref name="xmlTypeInfo"/>.</summary>
    public static XmlContent Create(object? inputValue, XmlTypeInfo xmlTypeInfo, MediaTypeHeaderValue? mediaType = null)
    {
        ArgumentNullException.ThrowIfNull(xmlTypeInfo);

        return new(inputValue, xmlTypeInfo.Type, options: null, xmlTypeInfo, mediaType);
    }

    /// <inheritdoc/>
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
        SerializeToStreamAsync(stream, context, CancellationToken.None);

    /// <inheritdoc/>
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken) =>
        _typeInfo is not null
            ? XmlSerializer.SerializeAsync(stream, Value, _typeInfo, cancellationToken)
            : XmlSerializer.SerializeAsync(stream, Value, RuntimeType, _options, cancellationToken);

    /// <inheritdoc/>
    protected override void SerializeToStream(Stream stream, TransportContext? context, CancellationToken cancellationToken)
    {
        if (_typeInfo is not null)
        {
            XmlSerializer.Serialize(stream, Value, _typeInfo);
        }
        else
        {
            XmlSerializer.Serialize(stream, Value, RuntimeType, _options);
        }
    }

    /// <inheritdoc/>
    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }

    /// <summary><see cref="ObjectType"/>, or the value's own type when that is <see cref="object"/> (as the generic serializer methods do).</summary>
    private Type RuntimeType => ObjectType == typeof(object) && Value is not null ? Value.GetType() : ObjectType;

    private static MediaTypeHeaderValue? ValidateMediaType(MediaTypeHeaderValue? mediaType)
    {
        if (mediaType?.CharSet is { } charset && !XmlHttpHelpers.IsUtf8(charset))
        {
            throw new ArgumentException($"The charset '{charset}' is not supported: XML content is written as UTF-8.", nameof(mediaType));
        }

        return mediaType;
    }
}
