using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml;

/// <summary>Writing an <see cref="IAsyncEnumerable{T}"/> as it is produced (counterpart of System.Text.Json's <c>SerializeAsyncEnumerable</c>).</summary>
public static partial class XmlSerializer
{
    /// <summary>
    /// Writes the items of <paramref name="value"/> to the stream as the source produces them: one root element named like a
    /// list of the items (<c>ArrayOfOrder</c>) with one child element per item. While the
    /// source has no item ready, the output written so far is flushed, so readers receive items as they are produced.
    /// </summary>
    /// <remarks>
    /// The output is one document. To write a fragment (one top-level element per item), write the items with a
    /// <see cref="Utf8XmlWriter"/> created with <see cref="XmlWriterOptions.SkipValidation"/>; it is read back with
    /// <see cref="DeserializeAsyncEnumerable{TValue}(Stream, bool, XmlSerializerOptions?, CancellationToken)"/>.
    /// </remarks>
    public static Task SerializeAsyncEnumerable<TValue>(Stream utf8Xml, IAsyncEnumerable<TValue> value, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);

        return SerializeAsync<IAsyncEnumerable<TValue>>(utf8Xml, value, options, cancellationToken);
    }

    /// <summary>Writes the items of <paramref name="value"/> to the <see cref="PipeWriter"/> as the source produces them (see the <see cref="Stream"/> overload).</summary>
    public static Task SerializeAsyncEnumerable<TValue>(PipeWriter utf8Xml, IAsyncEnumerable<TValue> value, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(value);

        return SerializeAsync<IAsyncEnumerable<TValue>>(utf8Xml, value, options, cancellationToken);
    }
}
