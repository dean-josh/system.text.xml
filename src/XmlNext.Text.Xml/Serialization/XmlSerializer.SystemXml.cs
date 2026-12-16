using System.Collections.Generic;
using System.Runtime.CompilerServices;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml;

/// <summary>
/// Serialization over System.Xml's <see cref="System.Xml.XmlReader"/> and <see cref="System.Xml.XmlWriter"/>, for
/// applications that move to XmlNext.Text.Xml one component at a time.
/// </summary>
/// <remarks>
/// <para>Both directions stream: the value is written to the <c>XmlWriter</c> as it is produced, and read from the
/// <c>XmlReader</c> as it is parsed, through the serializer's UTF-8 core, so memory use does not grow with the
/// document.</para>
/// <para>The code that names System.Xml types is in methods of its own (not inlined), so applications that never call these
/// overloads do not load System.Private.Xml.</para>
/// </remarks>
public static partial class XmlSerializer
{
    // ------------------------------------------------------------------ System.Xml.XmlWriter

    /// <summary>
    /// Writes the value as an element at the writer's current position, as System.Xml's
    /// <c>XmlSerializer.Serialize(XmlWriter, object)</c> does: a writer that has written nothing yet first gets
    /// <c>WriteStartDocument</c> (its settings decide whether the declaration is written), and the writer is flushed at the end.
    /// </summary>
    /// <remarks>
    /// The writer's settings decide the layout (indentation, new lines) and namespace handling; the options'
    /// <see cref="XmlSerializerOptions.WriteXmlDeclaration"/> and <see cref="XmlSerializerOptions.WriteIndented"/> do not
    /// apply. The writer is not closed.
    /// </remarks>
    public static void Serialize<TValue>(System.Xml.XmlWriter writer, TValue value, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(writer);

        WriteToSystemXml(writer, value, GetRuntimeType(value, typeof(TValue)), options ?? XmlSerializerOptions.Default);
    }

    /// <summary>Writes the value as an element at the writer's current position (see <see cref="Serialize{TValue}(System.Xml.XmlWriter, TValue, XmlSerializerOptions?)"/>).</summary>
    public static void Serialize(System.Xml.XmlWriter writer, object? value, Type inputType, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(writer);

        ValidateInputType(value, inputType);
        WriteToSystemXml(writer, value, inputType, options ?? XmlSerializerOptions.Default);
    }

    /// <summary>Writes the value to System.Xml's writer using the contract <paramref name="typeInfo"/>.</summary>
    public static void Serialize<TValue>(System.Xml.XmlWriter writer, TValue value, XmlTypeInfo<TValue> typeInfo) => Serialize(writer, value, OptionsOf(typeInfo));

    /// <summary>Writes the value to System.Xml's writer using the contract <paramref name="typeInfo"/>.</summary>
    public static void Serialize(System.Xml.XmlWriter writer, object? value, XmlTypeInfo typeInfo) => Serialize(writer, value, TypeOf(typeInfo), typeInfo.Options);

    /// <summary>Writes the value to System.Xml's writer using the contract of <paramref name="inputType"/> in <paramref name="context"/>.</summary>
    public static void Serialize(System.Xml.XmlWriter writer, object? value, Type inputType, XmlSerializerContext context) => Serialize(writer, value, ContractOf(inputType, context));

    /// <summary>
    /// Asynchronously writes the value as an element at the writer's current position (see
    /// <see cref="Serialize{TValue}(System.Xml.XmlWriter, TValue, XmlSerializerOptions?)"/>). The writer's asynchronous methods
    /// are used when it was created with <c>XmlWriterSettings.Async</c>; otherwise its synchronous ones.
    /// </summary>
    public static Task SerializeAsync<TValue>(System.Xml.XmlWriter writer, TValue value, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(writer);

        return WriteToSystemXmlAsync(writer, value, GetRuntimeType(value, typeof(TValue)), options ?? XmlSerializerOptions.Default, cancellationToken);
    }

    /// <summary>Asynchronously writes the value to System.Xml's writer.</summary>
    public static Task SerializeAsync(System.Xml.XmlWriter writer, object? value, Type inputType, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(writer);

        ValidateInputType(value, inputType);
        return WriteToSystemXmlAsync(writer, value, inputType, options ?? XmlSerializerOptions.Default, cancellationToken);
    }

    /// <summary>Asynchronously writes the value to System.Xml's writer using the contract <paramref name="typeInfo"/>.</summary>
    public static Task SerializeAsync<TValue>(System.Xml.XmlWriter writer, TValue value, XmlTypeInfo<TValue> typeInfo, CancellationToken cancellationToken = default) =>
        SerializeAsync(writer, value, OptionsOf(typeInfo), cancellationToken);

    /// <summary>Asynchronously writes the value to System.Xml's writer using the contract <paramref name="typeInfo"/>.</summary>
    public static Task SerializeAsync(System.Xml.XmlWriter writer, object? value, XmlTypeInfo typeInfo, CancellationToken cancellationToken = default) =>
        SerializeAsync(writer, value, TypeOf(typeInfo), typeInfo.Options, cancellationToken);

    /// <summary>Asynchronously writes the value to System.Xml's writer using the contract of <paramref name="inputType"/> in <paramref name="context"/>.</summary>
    public static Task SerializeAsync(System.Xml.XmlWriter writer, object? value, Type inputType, XmlSerializerContext context, CancellationToken cancellationToken = default) =>
        SerializeAsync(writer, value, ContractOf(inputType, context), cancellationToken);

    // ------------------------------------------------------------------ System.Xml.XmlReader

    /// <summary>
    /// Reads a value from the element the reader is on (or the next one, as <c>MoveToContent</c> finds it), as System.Xml's
    /// <c>XmlSerializer.Deserialize(XmlReader)</c> does, and leaves the reader on the node after the element's end tag.
    /// </summary>
    /// <remarks>
    /// <para>Namespaces declared on the element's ancestors apply as usual (for example in <c>xsi:type</c> values).</para>
    /// <para>The reader's settings decide DTD processing and entity expansion: its nodes are what is read. Comments,
    /// processing instructions and whitespace follow <paramref name="options"/>, as for any other input.</para>
    /// <para>An <see cref="XmlException"/> carries the <see cref="XmlException.Path"/> of the failing value, but no line
    /// number (the line information of System.Xml's reader is in the message of errors it reports itself, which are
    /// wrapped).</para>
    /// </remarks>
    public static TValue? Deserialize<TValue>(System.Xml.XmlReader reader, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return CastResult<TValue>(ReadFromSystemXml(reader, typeof(TValue), options ?? XmlSerializerOptions.Default));
    }

    /// <summary>Reads a value of <paramref name="returnType"/> from System.Xml's reader (see <see cref="Deserialize{TValue}(System.Xml.XmlReader, XmlSerializerOptions?)"/>).</summary>
    public static object? Deserialize(System.Xml.XmlReader reader, Type returnType, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(returnType);

        return ReadFromSystemXml(reader, returnType, options ?? XmlSerializerOptions.Default);
    }

    /// <summary>Reads a value from System.Xml's reader using the contract <paramref name="typeInfo"/>.</summary>
    public static TValue? Deserialize<TValue>(System.Xml.XmlReader reader, XmlTypeInfo<TValue> typeInfo) => Deserialize<TValue>(reader, OptionsOf(typeInfo));

    /// <summary>Reads a value from System.Xml's reader using the contract <paramref name="typeInfo"/>.</summary>
    public static object? Deserialize(System.Xml.XmlReader reader, XmlTypeInfo typeInfo) => Deserialize(reader, TypeOf(typeInfo), typeInfo.Options);

    /// <summary>Reads a value from System.Xml's reader using the contract of <paramref name="returnType"/> in <paramref name="context"/>.</summary>
    public static object? Deserialize(System.Xml.XmlReader reader, Type returnType, XmlSerializerContext context) => Deserialize(reader, ContractOf(returnType, context));

    /// <summary>
    /// Asynchronously reads a value from System.Xml's reader (see <see cref="Deserialize{TValue}(System.Xml.XmlReader, XmlSerializerOptions?)"/>).
    /// The reader's asynchronous methods are used when it was created with <c>XmlReaderSettings.Async</c>; otherwise its
    /// synchronous ones.
    /// </summary>
    public static async ValueTask<TValue?> DeserializeAsync<TValue>(System.Xml.XmlReader reader, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);

        object? value = await ReadFromSystemXmlAsync(reader, typeof(TValue), options ?? XmlSerializerOptions.Default, cancellationToken).ConfigureAwait(false);
        return CastResult<TValue>(value);
    }

    /// <summary>Asynchronously reads a value of <paramref name="returnType"/> from System.Xml's reader.</summary>
    public static ValueTask<object?> DeserializeAsync(System.Xml.XmlReader reader, Type returnType, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(returnType);

        return ReadFromSystemXmlAsync(reader, returnType, options ?? XmlSerializerOptions.Default, cancellationToken);
    }

    /// <summary>Asynchronously reads a value from System.Xml's reader using the contract <paramref name="typeInfo"/>.</summary>
    public static ValueTask<TValue?> DeserializeAsync<TValue>(System.Xml.XmlReader reader, XmlTypeInfo<TValue> typeInfo, CancellationToken cancellationToken = default) =>
        DeserializeAsync<TValue>(reader, OptionsOf(typeInfo), cancellationToken);

    /// <summary>Asynchronously reads a value from System.Xml's reader using the contract <paramref name="typeInfo"/>.</summary>
    public static ValueTask<object?> DeserializeAsync(System.Xml.XmlReader reader, XmlTypeInfo typeInfo, CancellationToken cancellationToken = default) =>
        DeserializeAsync(reader, TypeOf(typeInfo), typeInfo.Options, cancellationToken);

    /// <summary>Asynchronously reads a value from System.Xml's reader using the contract of <paramref name="returnType"/> in <paramref name="context"/>.</summary>
    public static ValueTask<object?> DeserializeAsync(System.Xml.XmlReader reader, Type returnType, XmlSerializerContext context, CancellationToken cancellationToken = default) =>
        DeserializeAsync(reader, ContractOf(returnType, context), cancellationToken);

    /// <summary>
    /// Reads the child elements of the element the reader is on (or the next one) one at a time, as
    /// <see cref="DeserializeAsyncEnumerable{TValue}(System.IO.Stream, XmlSerializerOptions?, CancellationToken)"/> does for
    /// a stream. When the enumeration completes, the reader is on the node after the element's end tag.
    /// </summary>
    public static IAsyncEnumerable<TValue?> DeserializeAsyncEnumerable<TValue>(System.Xml.XmlReader reader, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return DeserializeAsyncEnumerableFromSystemXml<TValue>(reader, options ?? XmlSerializerOptions.Default, cancellationToken);
    }

    /// <summary>Reads the items of System.Xml's reader one at a time using the contract <paramref name="typeInfo"/>.</summary>
    public static IAsyncEnumerable<TValue?> DeserializeAsyncEnumerable<TValue>(System.Xml.XmlReader reader, XmlTypeInfo<TValue> typeInfo, CancellationToken cancellationToken = default) =>
        DeserializeAsyncEnumerable<TValue>(reader, OptionsOf(typeInfo), cancellationToken);

    // ------------------------------------------------------------------ implementation

    /// <summary>The writer options for output into System.Xml's writer, whose settings decide the layout.</summary>
    private static XmlWriterOptions GetSystemXmlWriterOptions(XmlSerializerOptions options)
    {
        XmlWriterOptions writerOptions = options.GetWriterOptions();
        writerOptions.Indented = false;
        return writerOptions;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void WriteToSystemXml(System.Xml.XmlWriter xmlWriter, object? value, Type inputType, XmlSerializerOptions options)
    {
        if (xmlWriter.WriteState == System.Xml.WriteState.Start)
        {
            xmlWriter.WriteStartDocument();
        }

        var sink = new SystemXmlWriterOutput(xmlWriter, options);
        using (var output = new XmlStreamingOutput(sink, options.DefaultBufferSize))
        {
            var state = new XmlWriteStack(output, options.DefaultBufferSize) { OmitDeclaration = true };
            using var writer = new Utf8XmlWriter(output, GetSystemXmlWriterOptions(options));
            while (!TryWriteDocument(writer, value, inputType, options, state))
            {
                output.Flush(final: false);
            }

            output.Flush(final: true);
        }

        xmlWriter.Flush();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task WriteToSystemXmlAsync(System.Xml.XmlWriter xmlWriter, object? value, Type inputType, XmlSerializerOptions options, CancellationToken cancellationToken)
    {
        bool async = xmlWriter.Settings?.Async == true;
        if (xmlWriter.WriteState == System.Xml.WriteState.Start)
        {
            if (async)
            {
                await xmlWriter.WriteStartDocumentAsync().ConfigureAwait(false);
            }
            else
            {
                xmlWriter.WriteStartDocument();
            }
        }

        var sink = new SystemXmlWriterOutput(xmlWriter, options);
        using (var output = new XmlStreamingOutput(sink, options.DefaultBufferSize))
        {
            await WriteDocumentStreamingAsync(output, value, inputType, options, cancellationToken, intoSystemXml: true).ConfigureAwait(false);
        }

        if (async)
        {
            await xmlWriter.FlushAsync().ConfigureAwait(false);
        }
        else
        {
            xmlWriter.Flush();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static object? ReadFromSystemXml(System.Xml.XmlReader reader, Type returnType, XmlSerializerOptions options)
    {
        var input = new SystemXmlReaderInput(reader, options);
        try
        {
            return ReadDocumentStreaming(input, returnType, options);
        }
        catch (XmlException ex)
        {
            input.MapLineInfo(ex);
            throw;
        }
        finally
        {
            input.Release();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async ValueTask<object?> ReadFromSystemXmlAsync(System.Xml.XmlReader reader, Type returnType, XmlSerializerOptions options, CancellationToken cancellationToken)
    {
        var input = new SystemXmlReaderInput(reader, options);
        try
        {
            return await ReadDocumentStreamingAsync(input, returnType, options, cancellationToken).ConfigureAwait(false);
        }
        catch (XmlException ex)
        {
            input.MapLineInfo(ex);
            throw;
        }
        finally
        {
            input.Release();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async IAsyncEnumerable<TValue?> DeserializeAsyncEnumerableFromSystemXml<TValue>(
        System.Xml.XmlReader reader,
        XmlSerializerOptions options,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var input = new SystemXmlReaderInput(reader, options);
        try
        {
            IAsyncEnumerator<TValue?> items = DeserializeAsyncEnumerableCore<TValue>(input, options, cancellationToken).GetAsyncEnumerator(cancellationToken);
            try
            {
                while (true)
                {
                    bool more;
                    try
                    {
                        more = await items.MoveNextAsync().ConfigureAwait(false);
                    }
                    catch (XmlException ex)
                    {
                        input.MapLineInfo(ex);
                        throw;
                    }

                    if (!more)
                    {
                        break;
                    }

                    yield return items.Current;
                }
            }
            finally
            {
                await items.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            input.Release();
        }
    }
}
