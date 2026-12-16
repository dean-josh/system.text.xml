using System.IO.Pipelines;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml;

/// <summary>
/// <see cref="PipeWriter"/> / <see cref="PipeReader"/> overloads (System.IO.Pipelines, as used by ASP.NET Core), counterparts
/// of System.Text.Json's. Pipes are neither completed nor disposed: the caller owns them.
/// </summary>
public static partial class XmlSerializer
{
    /// <summary>
    /// Writes the UTF-8 XML representation of the value to the <see cref="PipeWriter"/>, flushing whenever
    /// <see cref="XmlSerializerOptions.DefaultBufferSize"/> is nearly filled, and at the end.
    /// </summary>
    /// <exception cref="OperationCanceledException">A flush was canceled.</exception>
    public static async Task SerializeAsync<TValue>(PipeWriter utf8Xml, TValue value, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        var output = new XmlStreamingOutput(utf8Xml);
        await WriteDocumentStreamingAsync(output, value, GetRuntimeType(value, typeof(TValue)), options ?? XmlSerializerOptions.Default, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes the UTF-8 XML representation of the value to the <see cref="PipeWriter"/>, flushing as it goes.</summary>
    /// <exception cref="OperationCanceledException">A flush was canceled.</exception>
    public static async Task SerializeAsync(PipeWriter utf8Xml, object? value, Type inputType, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        ValidateInputType(value, inputType);
        var output = new XmlStreamingOutput(utf8Xml);
        await WriteDocumentStreamingAsync(output, value, inputType, options ?? XmlSerializerOptions.Default, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes the value to the <see cref="PipeWriter"/> using the contract <paramref name="typeInfo"/>, and flushes it.</summary>
    public static Task SerializeAsync<TValue>(PipeWriter utf8Xml, TValue value, XmlTypeInfo<TValue> typeInfo, CancellationToken cancellationToken = default) =>
        SerializeAsync(utf8Xml, value, OptionsOf(typeInfo), cancellationToken);

    /// <summary>
    /// Parses the <see cref="PipeReader"/> into an instance of <typeparamref name="TValue"/> as data arrives (see
    /// <see cref="Deserialize{TValue}(System.IO.Stream, XmlSerializerOptions?)"/>). The reader is read to completion but not
    /// completed.
    /// </summary>
    public static async ValueTask<TValue?> DeserializeAsync<TValue>(PipeReader utf8Xml, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        object? value = await ReadDocumentStreamingAsync(new PipeRawInput(utf8Xml), typeof(TValue), options ?? XmlSerializerOptions.Default, cancellationToken).ConfigureAwait(false);
        return CastResult<TValue>(value);
    }

    /// <summary>Parses the <see cref="PipeReader"/> into an instance of <paramref name="returnType"/> as data arrives.</summary>
    public static async ValueTask<object?> DeserializeAsync(PipeReader utf8Xml, Type returnType, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);
        ArgumentNullException.ThrowIfNull(returnType);

        return await ReadDocumentStreamingAsync(new PipeRawInput(utf8Xml), returnType, options ?? XmlSerializerOptions.Default, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Parses the <see cref="PipeReader"/> as data arrives using the contract <paramref name="typeInfo"/>.</summary>
    public static ValueTask<TValue?> DeserializeAsync<TValue>(PipeReader utf8Xml, XmlTypeInfo<TValue> typeInfo, CancellationToken cancellationToken = default) =>
        DeserializeAsync<TValue>(utf8Xml, OptionsOf(typeInfo), cancellationToken);
}
