using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml;

/// <summary>
/// Streaming deserialization of a single value from a <see cref="System.IO.Stream"/> or
/// <see cref="System.IO.Pipelines.PipeReader"/>: the input is read in chunks and parsed as it arrives, so memory use is
/// bounded by the nesting depth and the largest value that cannot be read part-way, not by the document.
/// </summary>
public static partial class XmlSerializer
{
    /// <summary>Reads a value from <paramref name="input"/> as it arrives.</summary>
    private static async ValueTask<object?> ReadDocumentStreamingAsync(XmlRawInput input, Type returnType, XmlSerializerOptions options, CancellationToken cancellationToken)
    {
        using XmlInputBuffer buffer = await XmlInputBuffer.CreateAsync(input, options, cancellationToken).ConfigureAwait(false);
        return await ReadBufferStreamingAsync(buffer, returnType, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads a value from <paramref name="buffer"/> (encoding detected) as input arrives; the caller disposes the buffer.</summary>
    private static async ValueTask<object?> ReadBufferStreamingAsync(XmlInputBuffer buffer, Type returnType, XmlSerializerOptions options, CancellationToken cancellationToken)
    {
        while (!buffer.IsFinalBlock && buffer.Length < options.DefaultBufferSize)
        {
            await buffer.ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        if (buffer.IsFinalBlock)
        {
            return DeserializeCore(buffer.Data, returnType, options, detectEncoding: false); // fits in one buffer
        }

        return await ContinueStreamingAsync(buffer, new StreamingReadSession(returnType, options), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Feeds <paramref name="buffer"/> to <paramref name="session"/> until the document is complete.</summary>
    private static async ValueTask<object?> ContinueStreamingAsync(XmlInputBuffer buffer, StreamingReadSession session, CancellationToken cancellationToken)
    {
        while (true)
        {
            bool done = session.Process(buffer.Data, buffer.IsFinalBlock, out int consumed);
            buffer.Consume(consumed);
            if (done)
            {
                return session.Result;
            }

            // Without progress the data is at least doubled, so a value read only once complete is rescanned a logarithmic
            // number of times rather than once per chunk.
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

    /// <summary>Reads a value from <paramref name="input"/> as it arrives (synchronous input).</summary>
    private static object? ReadDocumentStreaming(XmlRawInput input, Type returnType, XmlSerializerOptions options)
    {
        using XmlInputBuffer buffer = XmlInputBuffer.Create(input, options);
        while (!buffer.IsFinalBlock && buffer.Length < options.DefaultBufferSize)
        {
            buffer.Read();
        }

        if (buffer.IsFinalBlock)
        {
            return DeserializeCore(buffer.Data, returnType, options, detectEncoding: false); // fits in one buffer
        }

        var session = new StreamingReadSession(returnType, options);
        while (true)
        {
            bool done = session.Process(buffer.Data, buffer.IsFinalBlock, out int consumed);
            buffer.Consume(consumed);
            if (done)
            {
                return session.Result;
            }

            if (consumed == 0)
            {
                buffer.Read(Math.Max(buffer.Length * 2, 1));
            }
            else
            {
                buffer.Read();
            }
        }
    }

    private static TValue? CastResult<TValue>(object? value) => value is null ? default : (TValue)value;

    /// <summary>
    /// The synchronous part of a streaming deserialization: parses as much of the document as the current chunk allows.
    /// The reader state, the converters' frames (<see cref="XmlReadStack"/>) and the reference resolver are carried
    /// between chunks.
    /// </summary>
    private sealed class StreamingReadSession
    {
        private enum Phase
        {
            BeforeRoot,
            InRoot,
            AfterRoot,
        }

        private readonly Type _returnType;
        private readonly XmlSerializerOptions _options;
        private readonly XmlTypeInfo _typeInfo;
        private readonly XmlReferenceResolver? _references;
        private readonly XmlReadStack _stack = new();
        private XmlReaderState _state;
        private Phase _phase;
        private string _rootName = string.Empty;

        public StreamingReadSession(Type returnType, XmlSerializerOptions options)
        {
            _returnType = returnType;
            _options = options;
            _typeInfo = options.GetTypeInfoInternal(returnType);
            _references = CreateReadResolver(options);
            _state = new XmlReaderState(options.GetReaderOptions());
        }

        public object? Result { get; private set; }

        /// <summary>Parses <paramref name="data"/>; returns true once the document is complete.</summary>
        public bool Process(ReadOnlySpan<byte> data, bool isFinalBlock, out int consumed)
        {
            XmlStreamingCounters.Add(ref XmlStreamingCounters.Passes, 1);
            XmlStreamingCounters.Add(ref XmlStreamingCounters.PassBytes, data.Length);
            var reader = new Utf8XmlReader(data, isFinalBlock, _state)
            {
                ReferenceResolver = _references,
            };

            bool done = TryReadDocument(ref reader);
            consumed = (int)reader.BytesConsumed;
            _state = reader.CurrentState;
            if (!done && isFinalBlock)
            {
                throw new XmlException("Unexpected end of data while reading the document.");
            }

            return done;
        }

        private bool TryReadDocument(ref Utf8XmlReader reader)
        {
            if (_phase == Phase.BeforeRoot)
            {
                while (true)
                {
                    Utf8XmlReader.Checkpoint checkpoint = reader.GetCheckpoint();
                    if (!reader.Read())
                    {
                        if (reader.IsFinalBlock)
                        {
                            throw new XmlException("The input does not contain any XML element.");
                        }

                        return false;
                    }

                    if (reader.TokenType != XmlTokenType.StartElement)
                    {
                        continue;
                    }

                    _rootName = reader.GetName();
                    ValidateRoot(ref reader, _typeInfo, _options.IgnoreNamespacesOnRead);
                    if (!TryReadRoot(ref reader, started: false))
                    {
                        if (_stack.IsEmpty)
                        {
                            reader.Restore(checkpoint); // the root is read once it is complete
                        }
                        else
                        {
                            _phase = Phase.InRoot;
                        }

                        return false;
                    }

                    _phase = Phase.AfterRoot;
                    break;
                }
            }
            else if (_phase == Phase.InRoot)
            {
                if (!TryReadRoot(ref reader, started: true))
                {
                    return false;
                }

                _phase = Phase.AfterRoot;
            }

            // After the root: comments, processing instructions and whitespace only, to the end of the input.
            while (reader.Read())
            {
            }

            return reader.IsFinalBlock;
        }

        /// <summary>Reads the root value whole when complete, otherwise part-way; false when the input ended first.</summary>
        private bool TryReadRoot(ref Utf8XmlReader reader, bool started)
        {
            XmlConverter converter = _typeInfo.Converter;
            _stack.BeginPass();
            if (!started)
            {
                if (reader.TryEnterCompleteElement(out XmlElementScope scope))
                {
                    try
                    {
                        Result = converter.ReadAsObject(ref reader, _returnType, _options);
                    }
                    catch (Exception ex) when (IsWrappable(ex))
                    {
                        throw AttachLineInfo(WrapException(ex, _returnType, _rootName), ref reader); // the token the reader is on
                    }

                    reader.ExitCompleteElement(scope);
                    return true;
                }

                if (!converter.CanSuspendFor(_options))
                {
                    return false;
                }
            }

            try
            {
                if (!converter.TryReadAsObject(ref reader, _returnType, _options, _stack, out object? value))
                {
                    return false;
                }

                Result = value;
                return true;
            }
            catch (Exception ex) when (IsWrappable(ex))
            {
                throw AttachLineInfo(WrapException(ex, _returnType, _rootName), ref reader);
            }
        }
    }
}
