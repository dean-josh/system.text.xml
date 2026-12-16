using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Runtime.CompilerServices;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading;

namespace XmlNext.Text.Xml;

public static partial class XmlSerializer
{
    /// <summary>
    /// Reads the child elements of the root element one at a time and returns each as a <typeparamref name="TValue"/>, as soon
    /// as it has been read completely. Counterpart of <c>JsonSerializer.DeserializeAsyncEnumerable</c>.
    /// </summary>
    /// <remarks>
    /// <para>The stream is read in chunks and the document is never held in memory as a whole: memory use is bounded by the
    /// largest single item, which makes this suitable for very large files such as
    /// <c>&lt;Orders&gt;&lt;Order&gt;…&lt;/Order&gt;&lt;Order&gt;…&lt;/Order&gt;…&lt;/Orders&gt;</c>.</para>
    /// <para>The root element may have any name. Child elements named after <typeparamref name="TValue"/> (its XML type name or
    /// root element name) are deserialized; other child elements are skipped, or rejected with
    /// <see cref="XmlUnmappedMemberHandling.Disallow"/>. Text, comments and processing instructions between items are ignored.</para>
    /// <para>Input in another encoding than UTF-8 (UTF-16, UTF-32 or a declared code page) is converted chunk by chunk, so it
    /// streams too.</para>
    /// <para>With <see cref="XmlSerializerOptions.ReferenceHandler"/> set to <see cref="XmlReferenceHandler.Preserve"/>,
    /// references are resolved across items.</para>
    /// </remarks>
    public static IAsyncEnumerable<TValue?> DeserializeAsyncEnumerable<TValue>(
        Stream utf8Xml,
        XmlSerializerOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        return DeserializeAsyncEnumerableCore<TValue>(new StreamRawInput(utf8Xml), options ?? XmlSerializerOptions.Default, cancellationToken);
    }

    /// <summary>
    /// Reads items from the stream one at a time. With <paramref name="topLevelValues"/> true the input is a sequence of
    /// top-level elements, one per item (a fragment: a log file, a stream of messages), as System.Text.Json's overload reads
    /// JSON Lines; each element must be named as <typeparamref name="TValue"/>'s root element, as
    /// <c>Deserialize</c> requires, and text between them is ignored (rejected with
    /// <see cref="XmlUnmappedMemberHandling.Disallow"/>). An empty stream has no items. With false, this is the
    /// <see cref="DeserializeAsyncEnumerable{TValue}(Stream, XmlSerializerOptions?, CancellationToken)"/> overload: the
    /// children of one root element.
    /// </summary>
    public static IAsyncEnumerable<TValue?> DeserializeAsyncEnumerable<TValue>(
        Stream utf8Xml,
        bool topLevelValues,
        XmlSerializerOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        return DeserializeAsyncEnumerableCore<TValue>(new StreamRawInput(utf8Xml), options ?? XmlSerializerOptions.Default, cancellationToken, topLevelValues);
    }

    /// <summary>
    /// Reads items from a <see cref="PipeReader"/> one at a time; see
    /// <see cref="DeserializeAsyncEnumerable{TValue}(Stream, bool, XmlSerializerOptions?, CancellationToken)"/>. The reader is
    /// read to completion but not completed.
    /// </summary>
    public static IAsyncEnumerable<TValue?> DeserializeAsyncEnumerable<TValue>(
        PipeReader utf8Xml,
        bool topLevelValues,
        XmlSerializerOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        return DeserializeAsyncEnumerableCore<TValue>(new PipeRawInput(utf8Xml), options ?? XmlSerializerOptions.Default, cancellationToken, topLevelValues);
    }

    /// <summary>Reads the items of a stream one at a time using the contract <paramref name="typeInfo"/> (see the overload with options).</summary>
    public static IAsyncEnumerable<TValue?> DeserializeAsyncEnumerable<TValue>(Stream utf8Xml, XmlTypeInfo<TValue> typeInfo, bool topLevelValues, CancellationToken cancellationToken = default) =>
        DeserializeAsyncEnumerable<TValue>(utf8Xml, topLevelValues, OptionsOf(typeInfo), cancellationToken);

    /// <summary>Reads the items of a <see cref="PipeReader"/> one at a time using the contract <paramref name="typeInfo"/> (see the overload with options).</summary>
    public static IAsyncEnumerable<TValue?> DeserializeAsyncEnumerable<TValue>(PipeReader utf8Xml, XmlTypeInfo<TValue> typeInfo, bool topLevelValues, CancellationToken cancellationToken = default) =>
        DeserializeAsyncEnumerable<TValue>(utf8Xml, topLevelValues, OptionsOf(typeInfo), cancellationToken);

    /// <summary>
    /// Reads the child elements of the root element from a <see cref="PipeReader"/> one at a time; see
    /// <see cref="DeserializeAsyncEnumerable{TValue}(Stream, XmlSerializerOptions?, CancellationToken)"/>. The reader is read
    /// to completion but not completed.
    /// </summary>
    public static IAsyncEnumerable<TValue?> DeserializeAsyncEnumerable<TValue>(
        PipeReader utf8Xml,
        XmlSerializerOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        return DeserializeAsyncEnumerableCore<TValue>(new PipeRawInput(utf8Xml), options ?? XmlSerializerOptions.Default, cancellationToken);
    }

    /// <summary>Reads the items of a stream one at a time using the contract <paramref name="typeInfo"/>.</summary>
    public static IAsyncEnumerable<TValue?> DeserializeAsyncEnumerable<TValue>(Stream utf8Xml, XmlTypeInfo<TValue> typeInfo, CancellationToken cancellationToken = default) =>
        DeserializeAsyncEnumerable<TValue>(utf8Xml, OptionsOf(typeInfo), cancellationToken);

    /// <summary>Reads the items of a <see cref="PipeReader"/> one at a time using the contract <paramref name="typeInfo"/>.</summary>
    public static IAsyncEnumerable<TValue?> DeserializeAsyncEnumerable<TValue>(PipeReader utf8Xml, XmlTypeInfo<TValue> typeInfo, CancellationToken cancellationToken = default) =>
        DeserializeAsyncEnumerable<TValue>(utf8Xml, OptionsOf(typeInfo), cancellationToken);

    private static async IAsyncEnumerable<TValue?> DeserializeAsyncEnumerableCore<TValue>(
        XmlRawInput input,
        XmlSerializerOptions options,
        [EnumeratorCancellation] CancellationToken cancellationToken,
        bool topLevelValues = false)
    {
        var session = new StreamingSession<TValue>(options, topLevelValues);
        using XmlInputBuffer buffer = await XmlInputBuffer.CreateAsync(input, options, cancellationToken).ConfigureAwait(false);
        var ready = new List<TValue?>();
        while (true)
        {
            int consumed = session.Process(buffer.Data, buffer.IsFinalBlock, ready);
            buffer.Consume(consumed);

            foreach (TValue? item in ready)
            {
                yield return item;
            }

            ready.Clear();
            cancellationToken.ThrowIfCancellationRequested();
            if (buffer.IsFinalBlock || session.IsComplete)
            {
                break;
            }

            // Keeps the unconsumed tail (a partial item or token) and appends more input. Without progress the data is at
            // least doubled, so an item is rescanned a logarithmic number of times, not once per chunk.
            if (consumed == 0)
            {
                await buffer.ReadAsync(Math.Max(buffer.Length * 2, 1), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await buffer.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// The synchronous part of <see cref="DeserializeAsyncEnumerable{TValue}(Stream, XmlSerializerOptions?, CancellationToken)"/>: parses as many complete items as the current
    /// chunk holds. Reader state (element stack, line numbers, reference resolver) is carried between chunks.
    /// </summary>
    private sealed class StreamingSession<TValue>
    {
        private enum Phase
        {
            BeforeRoot,
            InRoot,
            AfterRoot,
        }

        private readonly XmlSerializerOptions _options;
        private readonly XmlTypeInfo _typeInfo;
        private readonly XmlReferenceResolver? _references;
        private readonly bool _topLevelValues;
        private XmlReaderState _state;
        private Phase _phase;
        private int _index;

        public StreamingSession(XmlSerializerOptions options, bool topLevelValues)
        {
            _options = options;
            _typeInfo = options.GetTypeInfoInternal(typeof(TValue));
            _references = CreateReadResolver(options);
            _topLevelValues = topLevelValues;
            XmlReaderOptions readerOptions = options.GetReaderOptions();
            readerOptions.AllowMultipleValues = topLevelValues; // a fragment: the items are the top-level elements
            _state = new XmlReaderState(readerOptions);
            if (topLevelValues)
            {
                _phase = Phase.InRoot; // the input itself is the list
            }
        }

        public bool IsComplete { get; private set; }

        /// <summary>
        /// Parses tokens from <paramref name="data"/>, adding every complete item to <paramref name="items"/>.
        /// Returns the number of bytes consumed; an incomplete token or item is left for the next chunk.
        /// </summary>
        public int Process(ReadOnlySpan<byte> data, bool isFinalBlock, List<TValue?> items)
        {
            int position = 0;
            while (!IsComplete)
            {
                var reader = new Utf8XmlReader(data.Slice(position), isFinalBlock, _state);
                if (!reader.Read())
                {
                    if (isFinalBlock)
                    {
                        if (!_topLevelValues && _phase != Phase.AfterRoot)
                        {
                            throw new XmlException(_phase == Phase.BeforeRoot
                                ? "The data contains no root element."
                                : "Unexpected end of data: the root element is not closed.");
                        }

                        IsComplete = true;
                    }

                    break;
                }

                if (_phase == Phase.InRoot && reader.TokenType == XmlTokenType.StartElement)
                {
                    // Match the name first: skipping moves on and may reuse the element's frame. A top-level item is a
                    // document root: its name must be the type's root name, as Deserialize requires.
                    if (_topLevelValues)
                    {
                        ValidateRoot(ref reader, _typeInfo, _options.IgnoreNamespacesOnRead);
                    }

                    bool isItem = _topLevelValues || IsItem(ref reader);
                    if (!isItem && _options.UnmappedMemberHandling == XmlUnmappedMemberHandling.Disallow)
                    {
                        throw new XmlException($"The element '{reader.GetName()}' is not an item of type '{typeof(TValue)}'.");
                    }

                    // An item is only read once all of it is available, so converters always see complete data.
                    Utf8XmlReader probe = reader;
                    if (!probe.TrySkip())
                    {
                        if (isFinalBlock)
                        {
                            throw new XmlException("Unexpected end of data: an item element is not closed.");
                        }

                        break;
                    }

                    int itemLength = (int)probe.BytesConsumed;
                    if (isItem)
                    {
                        items.Add(ReadItem(data.Slice(position, itemLength)));
                    }

                    position += itemLength;
                    _state = probe.CurrentState;
                    continue;
                }

                switch (reader.TokenType)
                {
                    case XmlTokenType.StartElement when _phase == Phase.BeforeRoot:
                        _phase = Phase.InRoot;
                        break;
                    case XmlTokenType.EndElement when _phase == Phase.InRoot:
                        _phase = Phase.AfterRoot;
                        break;
                    case XmlTokenType.Text or XmlTokenType.CData when _phase == Phase.InRoot &&
                                                                     _options.UnmappedMemberHandling == XmlUnmappedMemberHandling.Disallow:
                        throw new XmlException($"Unexpected text content between items of type '{typeof(TValue)}'.");
                }

                position += (int)reader.BytesConsumed;
                _state = reader.CurrentState;
            }

            return position;
        }

        /// <summary>
        /// An item is named after the root element name or the XML type name of <typeparamref name="TValue"/>, in the matching
        /// namespace (any namespace with <see cref="XmlSerializerOptions.IgnoreNamespacesOnRead"/>).
        /// </summary>
        private bool IsItem(ref Utf8XmlReader reader)
        {
            bool ignoreNamespace = _options.IgnoreNamespacesOnRead;
            string elementName = _typeInfo.ElementName;
            int colon = elementName.IndexOf(':');
            if (reader.LocalNameEquals(colon < 0 ? elementName : elementName.Substring(colon + 1)) &&
                (ignoreNamespace || reader.GetNamespaceUri() == (_typeInfo.Namespace ?? string.Empty)))
            {
                return true;
            }

            return reader.LocalNameEquals(_typeInfo.TypeName) &&
                   (ignoreNamespace || reader.GetNamespaceUri() == (_typeInfo.TypeNamespace ?? string.Empty));
        }

        /// <summary>Reads one complete item with a final-block reader over exactly its bytes (so converters may Skip).</summary>
        private TValue? ReadItem(ReadOnlySpan<byte> itemData)
        {
            var reader = new Utf8XmlReader(itemData, isFinalBlock: true, _state)
            {
                ReferenceResolver = _references,
            };

            reader.Read();
            string itemName = reader.GetName(); // interned by the reader; the path segment is only built on failure
            int index = _index++;
            try
            {
                XmlConverter converter = _typeInfo.Converter;
                if (converter is XmlConverter<TValue> typed)
                {
                    return typed.ReadCore(ref reader, typeof(TValue), _options);
                }

                object? value = converter.ReadAsObject(ref reader, typeof(TValue), _options);
                return value is null ? default : (TValue)value;
            }
            catch (Exception ex) when (IsWrappable(ex))
            {
                throw AttachLineInfo(WrapException(ex, typeof(TValue), $"{itemName}[{index}]"), ref reader);
            }
        }
    }
}
