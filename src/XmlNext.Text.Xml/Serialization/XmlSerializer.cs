using System.Buffers;
using System.IO;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml;

/// <summary>
/// Provides functionality to serialize objects or value types to XML and to deserialize XML into objects or value types.
/// Counterpart of <c>System.Text.Json.JsonSerializer</c>.
/// </summary>
/// <remarks>
/// <para>The root element is named after the type (see <see cref="XmlRootAttribute"/>), members become child
/// elements by default (see <see cref="XmlAttributeAttribute"/> and <see cref="XmlTextAttribute"/>), and
/// collections are written as a wrapper element containing one element per item.</para>
/// <para>When deserializing, elements and attributes are matched on namespace and local name, like
/// <c>System.Xml.Serialization.XmlSerializer</c>; members without an explicit namespace inherit the namespace of the
/// element that contains them, so documents without namespaces need no configuration. The root element must match
/// the type's root name and namespace, and names are case-sensitive.</para>
/// </remarks>
public static partial class XmlSerializer
{
    // ================================================================== Serialize

    /// <summary>Converts the provided value into an XML string.</summary>
    /// <remarks>When <see cref="XmlSerializerOptions.WriteXmlDeclaration"/> is set, the declaration says <c>utf-16</c> because the result is a .NET string.</remarks>
    public static string Serialize<TValue>(TValue value, XmlSerializerOptions? options = null)
    {
        using var buffer = new PooledByteBufferWriter();
        WriteDocument(buffer, value, GetRuntimeType(value, typeof(TValue)), options ?? XmlSerializerOptions.Default, "utf-16");
        return Utf8Util.GetString(buffer.WrittenSpan);
    }

    /// <summary>Converts the provided value into an XML string.</summary>
    public static string Serialize(object? value, Type inputType, XmlSerializerOptions? options = null)
    {
        ValidateInputType(value, inputType);
        using var buffer = new PooledByteBufferWriter();
        WriteDocument(buffer, value, inputType, options ?? XmlSerializerOptions.Default, "utf-16");
        return Utf8Util.GetString(buffer.WrittenSpan);
    }

    /// <summary>Converts the provided value into UTF-8 encoded XML bytes.</summary>
    public static byte[] SerializeToUtf8Bytes<TValue>(TValue value, XmlSerializerOptions? options = null)
    {
        using var buffer = new PooledByteBufferWriter();
        WriteDocument(buffer, value, GetRuntimeType(value, typeof(TValue)), options ?? XmlSerializerOptions.Default);
        return buffer.ToArray();
    }

    /// <summary>Converts the provided value into UTF-8 encoded XML bytes.</summary>
    public static byte[] SerializeToUtf8Bytes(object? value, Type inputType, XmlSerializerOptions? options = null)
    {
        ValidateInputType(value, inputType);
        using var buffer = new PooledByteBufferWriter();
        WriteDocument(buffer, value, inputType, options ?? XmlSerializerOptions.Default);
        return buffer.ToArray();
    }

    /// <summary>
    /// Writes the UTF-8 XML representation of the value to the stream. The output is written as it is produced, whenever
    /// <see cref="XmlSerializerOptions.DefaultBufferSize"/> is nearly filled, so memory use does not grow with the document.
    /// </summary>
    public static void Serialize<TValue>(Stream utf8Xml, TValue value, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        WriteDocumentStreaming(utf8Xml, value, GetRuntimeType(value, typeof(TValue)), options ?? XmlSerializerOptions.Default);
    }

    /// <summary>Writes the UTF-8 XML representation of the value to the stream, as it is produced.</summary>
    public static void Serialize(Stream utf8Xml, object? value, Type inputType, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        ValidateInputType(value, inputType);
        WriteDocumentStreaming(utf8Xml, value, inputType, options ?? XmlSerializerOptions.Default);
    }

    /// <summary>
    /// Writes the XML representation of the value to a <see cref="TextWriter"/>. The declaration (when enabled) names the
    /// writer's encoding.
    /// </summary>
    public static void Serialize<TValue>(TextWriter writer, TValue value, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(writer);

        using var buffer = new PooledByteBufferWriter();
        WriteDocument(buffer, value, GetRuntimeType(value, typeof(TValue)), options ?? XmlSerializerOptions.Default, writer.Encoding?.WebName ?? "utf-16");
        writer.Write(Utf8Util.GetString(buffer.WrittenSpan));
        writer.Flush();
    }

    /// <summary>Writes the XML representation of the value to a <see cref="TextWriter"/>.</summary>
    public static void Serialize(TextWriter writer, object? value, Type inputType, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(writer);

        ValidateInputType(value, inputType);
        using var buffer = new PooledByteBufferWriter();
        WriteDocument(buffer, value, inputType, options ?? XmlSerializerOptions.Default, writer.Encoding?.WebName ?? "utf-16");
        writer.Write(Utf8Util.GetString(buffer.WrittenSpan));
        writer.Flush();
    }

    /// <summary>
    /// Asynchronously writes the UTF-8 XML representation of the value to the stream. The output is written as it is
    /// produced, whenever <see cref="XmlSerializerOptions.DefaultBufferSize"/> is nearly filled: objects and collections
    /// stop between child elements while the data is written, then continue.
    /// </summary>
    public static async Task SerializeAsync<TValue>(Stream utf8Xml, TValue value, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        options ??= XmlSerializerOptions.Default;
        using var output = new XmlStreamingOutput(utf8Xml, options.DefaultBufferSize);
        await WriteDocumentStreamingAsync(output, value, GetRuntimeType(value, typeof(TValue)), options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Asynchronously writes the UTF-8 XML representation of the value to the stream, as it is produced.</summary>
    public static async Task SerializeAsync(Stream utf8Xml, object? value, Type inputType, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        ValidateInputType(value, inputType);
        options ??= XmlSerializerOptions.Default;
        using var output = new XmlStreamingOutput(utf8Xml, options.DefaultBufferSize);
        await WriteDocumentStreamingAsync(output, value, inputType, options, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes the value as an element (named after the type) to the provided writer.</summary>
    public static void Serialize<TValue>(Utf8XmlWriter writer, TValue value, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(writer);

        WriteElement(writer, value, GetRuntimeType(value, typeof(TValue)), options ?? XmlSerializerOptions.Default);
    }

    /// <summary>Writes the value as an element (named after the type) to the provided writer.</summary>
    public static void Serialize(Utf8XmlWriter writer, object? value, Type inputType, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(writer);

        ValidateInputType(value, inputType);
        WriteElement(writer, value, inputType, options ?? XmlSerializerOptions.Default);
    }

    /// <summary>Converts the value into an <see cref="XmlDocument"/>.</summary>
    public static XmlDocument SerializeToDocument<TValue>(TValue value, XmlSerializerOptions? options = null) =>
        XmlDocument.Parse(SerializeToUtf8Bytes(value, options));

    /// <summary>Converts the value into a mutable <see cref="XmlElementNode"/>.</summary>
    public static XmlElementNode SerializeToNode<TValue>(TValue value, XmlSerializerOptions? options = null) =>
        XmlNode.Parse(SerializeToUtf8Bytes(value, options));

    private static Type GetRuntimeType<TValue>(TValue value, Type declaredType) =>
        declaredType == typeof(object) && value is not null ? value.GetType() : declaredType;

    private static void ValidateInputType(object? value, Type inputType)
    {
        ArgumentNullException.ThrowIfNull(inputType);

        if (value is not null && !inputType.IsInstanceOfType(value))
        {
            throw new ArgumentException($"The type '{value.GetType()}' of the value is not compatible with the input type '{inputType}'.", nameof(inputType));
        }
    }

    private static void WriteDocument(IBufferWriter<byte> output, object? value, Type inputType, XmlSerializerOptions options, string declarationEncoding = "utf-8")
    {
        using var writer = new Utf8XmlWriter(output, options.GetWriterOptions());
        if (options.WriteXmlDeclaration)
        {
            writer.WriteXmlDeclaration(declarationEncoding, options.XmlDeclarationStandalone);
        }

        WriteElement(writer, value, inputType, options);
    }

    /// <summary>Writes a document to a stream in passes, writing the pending output each time the converters stop for a flush.</summary>
    private static void WriteDocumentStreaming(Stream stream, object? value, Type inputType, XmlSerializerOptions options)
    {
        using var output = new XmlStreamingOutput(stream, options.DefaultBufferSize);
        var state = new XmlWriteStack(output, options.DefaultBufferSize);
        using var writer = new Utf8XmlWriter(output, options.GetWriterOptions());
        while (!TryWriteDocument(writer, value, inputType, options, state))
        {
            output.Flush(final: false);
        }

        output.Flush(final: true);
    }

    /// <summary>Writes a document in passes, flushing asynchronously each time the converters stop for a flush.</summary>
    internal static async Task WriteDocumentStreamingAsync(
        XmlStreamingOutput output,
        object? value,
        Type inputType,
        XmlSerializerOptions options,
        CancellationToken cancellationToken,
        bool intoSystemXml = false)
    {
        var state = new XmlWriteStack(output, options.DefaultBufferSize) { IsAsync = true, CancellationToken = cancellationToken, OmitDeclaration = intoSystemXml };
        using var writer = new Utf8XmlWriter(output, intoSystemXml ? GetSystemXmlWriterOptions(options) : options.GetWriterOptions());
        try
        {
            while (!TryWriteDocument(writer, value, inputType, options, state))
            {
                // Stopped for a flush, or because an IAsyncEnumerable<T> has not produced its next item: the output so far is
                // written first, so readers get the items produced before the wait.
                await output.FlushAsync(final: false, cancellationToken).ConfigureAwait(false);
                if (state.PendingTask is Task pending)
                {
                    state.PendingTask = null;
                    await pending.ConfigureAwait(false);
                }
            }
        }
        catch
        {
            // An IAsyncEnumerator may still be running (the failure happened while it was producing): let it finish before
            // disposing it.
            if (state.PendingTask is Task pending)
            {
                state.PendingTask = null;
                try
                {
                    await pending.ConfigureAwait(false);
                }
                catch
                {
                    // The original failure is the one to report.
                }
            }

            await state.DisposeSourcesAsync().ConfigureAwait(false);
            throw;
        }

        await output.FlushAsync(final: true, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// One pass of a streaming write (see <see cref="XmlWriteStack"/>): the declaration and root start tag the first time,
    /// then the value from where the previous pass stopped. Returns false when it stopped for a flush.
    /// </summary>
    private static bool TryWriteDocument(Utf8XmlWriter writer, object? value, Type inputType, XmlSerializerOptions options, XmlWriteStack state)
    {
        state.BeginPass();
        XmlTypeInfo typeInfo;
        if (!state.RootStarted)
        {
            state.RootStarted = true;
            if (options.WriteXmlDeclaration && !state.OmitDeclaration)
            {
                writer.WriteXmlDeclaration("utf-8", options.XmlDeclarationStandalone);
            }

            writer.ReferenceResolver = options.ReferenceHandler?.CreateResolver();
            typeInfo = options.GetTypeInfoInternal(inputType);
            state.RootTypeInfo = typeInfo;
            writer.ApplyPresetNamespaces(options.Namespaces);
            XmlConverter.WriteStartElement(writer, typeInfo.EncodedElementName, typeInfo.Namespace);
            if (value is null)
            {
                XmlConverter.WriteNil(writer);
                writer.WriteEndElement();
                return true;
            }
        }
        else
        {
            typeInfo = state.RootTypeInfo!;
        }

        try
        {
            if (!typeInfo.Converter.TryWriteAsObject(writer, value, options, state))
            {
                return false;
            }
        }
        catch (Exception ex) when (IsWrappable(ex))
        {
            throw WrapException(ex, inputType, typeInfo.ElementName);
        }

        writer.WriteEndElement();
        return true;
    }

    private static void WriteElement(Utf8XmlWriter writer, object? value, Type inputType, XmlSerializerOptions options)
    {
        // One reference resolver per call (restored afterwards, so a converter may serialize nested values itself).
        XmlReferenceResolver? previousResolver = writer.ReferenceResolver;
        writer.ReferenceResolver = options.ReferenceHandler?.CreateResolver();
        try
        {
            WriteElementCore(writer, value, inputType, options);
        }
        finally
        {
            writer.ReferenceResolver = previousResolver;
        }
    }

    private static void WriteElementCore(Utf8XmlWriter writer, object? value, Type inputType, XmlSerializerOptions options)
    {
        XmlTypeInfo typeInfo = options.GetTypeInfoInternal(inputType);
        // XmlSerializerOptions.Namespaces become the writer's preset prefixes (declared on the root, in order). A writer
        // created by the serializer already has them; a caller-supplied writer without presets adopts them here.
        writer.ApplyPresetNamespaces(options.Namespaces);
        XmlConverter.WriteStartElement(writer, typeInfo.EncodedElementName, typeInfo.Namespace);

        if (value is null)
        {
            XmlConverter.WriteNil(writer);
        }
        else
        {
            try
            {
                typeInfo.Converter.WriteAsObject(writer, value, options);
            }
            catch (Exception ex) when (IsWrappable(ex))
            {
                throw WrapException(ex, inputType, typeInfo.ElementName);
            }
        }

        writer.WriteEndElement();
    }

    // ================================================================== Deserialize

    /// <summary>Parses XML text into an instance of <typeparamref name="TValue"/>.</summary>
    public static TValue? Deserialize<TValue>(string xml, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(xml);

        return Deserialize<TValue>(xml.AsSpan(), options);
    }

    /// <summary>Parses XML text into an instance of <typeparamref name="TValue"/>.</summary>
    public static TValue? Deserialize<TValue>(ReadOnlySpan<char> xml, XmlSerializerOptions? options = null)
    {
        byte[] rented = ArrayPool<byte>.Shared.Rent(Math.Max(1, Utf8Util.MaxByteCount(xml.Length)));
        try
        {
            int length = Utf8Util.GetBytes(xml, rented);
            // Already decoded text: any encoding named in the declaration is irrelevant.
            return DeserializeCore<TValue>(new ReadOnlySpan<byte>(rented, 0, length), options, validateRoot: true, detectEncoding: false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>Parses UTF-8 XML into an instance of <typeparamref name="TValue"/>.</summary>
    /// <remarks>UTF-8 is read in place; other encodings (UTF-16/32, declared code pages) are detected and transcoded.</remarks>
    public static TValue? Deserialize<TValue>(ReadOnlySpan<byte> utf8Xml, XmlSerializerOptions? options = null) =>
        DeserializeCore<TValue>(utf8Xml, options, validateRoot: true, detectEncoding: true);

    /// <summary>Reads the text to the end and parses it into an instance of <typeparamref name="TValue"/>.</summary>
    public static TValue? Deserialize<TValue>(TextReader reader, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return Deserialize<TValue>(reader.ReadToEnd(), options);
    }

    private static TValue? DeserializeCore<TValue>(ReadOnlySpan<byte> utf8Xml, XmlSerializerOptions? options, bool validateRoot, bool detectEncoding = false)
    {
        options ??= XmlSerializerOptions.Default;
        byte[]? rented = null;
        int rentedLength = 0;
        ReadOnlySpan<byte> utf8 = detectEncoding ? XmlEncoding.ToUtf8Pooled(utf8Xml, out rented, out rentedLength) : utf8Xml;
        try
        {
            var reader = new Utf8XmlReader(utf8, options.GetReaderOptions());
            TValue? result = ReadRoot<TValue>(ref reader, options, validateRoot);
            ReadToEnd(ref reader);
            return result;
        }
        finally
        {
            XmlEncoding.ReturnPooled(rented, rentedLength);
        }
    }

    /// <summary>
    /// Parses the stream into an instance of <typeparamref name="TValue"/> as it is read: objects and collections are read
    /// part-way as chunks of <see cref="XmlSerializerOptions.DefaultBufferSize"/> arrive, so memory use does not grow
    /// with the document (a document that fits in one buffer is parsed in one go).
    /// </summary>
    public static TValue? Deserialize<TValue>(Stream utf8Xml, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        return CastResult<TValue>(ReadDocumentStreaming(new StreamRawInput(utf8Xml), typeof(TValue), options ?? XmlSerializerOptions.Default));
    }

    /// <summary>Asynchronously parses the stream into an instance of <typeparamref name="TValue"/> as it is read (see <see cref="Deserialize{TValue}(Stream, XmlSerializerOptions?)"/>).</summary>
    public static async ValueTask<TValue?> DeserializeAsync<TValue>(Stream utf8Xml, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        object? value = await ReadDocumentStreamingAsync(new StreamRawInput(utf8Xml), typeof(TValue), options ?? XmlSerializerOptions.Default, cancellationToken).ConfigureAwait(false);
        return CastResult<TValue>(value);
    }

    /// <summary>
    /// Reads one value from the reader. If the reader is positioned before the first element it advances to it;
    /// otherwise it must be on a StartElement. The reader is left on the value's EndElement.
    /// </summary>
    public static TValue? Deserialize<TValue>(ref Utf8XmlReader reader, XmlSerializerOptions? options = null) =>
        ReadRoot<TValue>(ref reader, options ?? XmlSerializerOptions.Default, validateRoot: true);

    /// <summary>Converts the root element of a document into an instance of <typeparamref name="TValue"/>.</summary>
    public static TValue? Deserialize<TValue>(XmlDocument document, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);

        return Deserialize<TValue>(document.RootElement, options);
    }

    /// <summary>Converts an element into an instance of <typeparamref name="TValue"/>.</summary>
    public static TValue? Deserialize<TValue>(XmlElement element, XmlSerializerOptions? options = null)
    {
        if (element.NodeKind != XmlNodeKind.Element)
        {
            throw new InvalidOperationException("Only element nodes can be deserialized.");
        }

        return Deserialize<TValue>(Utf8Util.GetBytes(StandaloneXml(element)), options);
    }

    /// <summary>Converts a mutable node into an instance of <typeparamref name="TValue"/>. Text nodes are treated as simple content.</summary>
    public static TValue? Deserialize<TValue>(XmlNode node, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (node is XmlElementNode || node is XmlDocumentNode)
        {
            return DeserializeCore<TValue>(node.ToUtf8Bytes(), options, validateRoot: true);
        }

        return ConvertNodeValue<TValue>(node, options);
    }

    /// <summary>Converts the content of a node to a value without checking the element name (used by <see cref="XmlNode.GetValue{T}"/>).</summary>
    internal static TValue? ConvertNodeValue<TValue>(XmlNode node, XmlSerializerOptions? options)
    {
        if (node is XmlDocumentNode document)
        {
            node = document.DocumentElement ?? throw new InvalidOperationException("The document has no document element.");
        }

        if (node is XmlElementNode element)
        {
            return DeserializeCore<TValue>(element.ToUtf8Bytes(), options, validateRoot: false);
        }

        var wrapper = new XmlElementNode("Value", validate: false);
        wrapper.ChildNodes.Add(node.DeepClone());
        return DeserializeCore<TValue>(wrapper.ToUtf8Bytes(), options, validateRoot: false);
    }

    /// <summary>Parses XML text into an instance of <paramref name="returnType"/>.</summary>
    public static object? Deserialize(string xml, Type returnType, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(xml);

        return DeserializeCore(Utf8Util.GetBytes(xml), returnType, options, detectEncoding: false);
    }

    /// <summary>Parses XML text into an instance of <paramref name="returnType"/>.</summary>
    public static object? Deserialize(ReadOnlySpan<char> xml, Type returnType, XmlSerializerOptions? options = null)
    {
        byte[] rented = ArrayPool<byte>.Shared.Rent(Math.Max(1, Utf8Util.MaxByteCount(xml.Length)));
        try
        {
            int length = Utf8Util.GetBytes(xml, rented);
            // Already decoded text: any encoding named in the declaration is irrelevant.
            return DeserializeCore(new ReadOnlySpan<byte>(rented, 0, length), returnType, options, detectEncoding: false);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    /// <summary>Parses UTF-8 XML into an instance of <paramref name="returnType"/>.</summary>
    public static object? Deserialize(ReadOnlySpan<byte> utf8Xml, Type returnType, XmlSerializerOptions? options = null) =>
        DeserializeCore(utf8Xml, returnType, options, detectEncoding: true);

    /// <summary>Reads the text to the end and parses it into an instance of <paramref name="returnType"/>.</summary>
    public static object? Deserialize(TextReader reader, Type returnType, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(reader);

        return Deserialize(reader.ReadToEnd(), returnType, options);
    }

    private static object? DeserializeCore(ReadOnlySpan<byte> utf8Xml, Type returnType, XmlSerializerOptions? options, bool detectEncoding)
    {
        ArgumentNullException.ThrowIfNull(returnType);

        options ??= XmlSerializerOptions.Default;
        byte[]? rented = null;
        int rentedLength = 0;
        ReadOnlySpan<byte> utf8 = detectEncoding ? XmlEncoding.ToUtf8Pooled(utf8Xml, out rented, out rentedLength) : utf8Xml;
        try
        {
            var reader = new Utf8XmlReader(utf8, options.GetReaderOptions());
            object? result = ReadRoot(ref reader, returnType, options, validateRoot: true);
            ReadToEnd(ref reader);
            return result;
        }
        finally
        {
            XmlEncoding.ReturnPooled(rented, rentedLength);
        }
    }

    /// <summary>Parses the stream into an instance of <paramref name="returnType"/> as it is read (see <see cref="Deserialize{TValue}(Stream, XmlSerializerOptions?)"/>).</summary>
    public static object? Deserialize(Stream utf8Xml, Type returnType, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);
        ArgumentNullException.ThrowIfNull(returnType);

        return ReadDocumentStreaming(new StreamRawInput(utf8Xml), returnType, options ?? XmlSerializerOptions.Default);
    }

    /// <summary>Asynchronously parses the stream into an instance of <paramref name="returnType"/> as it is read (see <see cref="Deserialize{TValue}(Stream, XmlSerializerOptions?)"/>).</summary>
    public static async ValueTask<object?> DeserializeAsync(Stream utf8Xml, Type returnType, XmlSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);
        ArgumentNullException.ThrowIfNull(returnType);

        return await ReadDocumentStreamingAsync(new StreamRawInput(utf8Xml), returnType, options ?? XmlSerializerOptions.Default, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads one value of <paramref name="returnType"/> from the reader.</summary>
    public static object? Deserialize(ref Utf8XmlReader reader, Type returnType, XmlSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(returnType);

        return ReadRoot(ref reader, returnType, options ?? XmlSerializerOptions.Default, validateRoot: true);
    }

    // ------------------------------------------------------------------ core

    private static string StandaloneXml(XmlElement element) => element.Clone().GetRawXml();

    private static void MoveToRoot(ref Utf8XmlReader reader)
    {
        if (reader.TokenType == XmlTokenType.StartElement)
        {
            return;
        }

        while (reader.Read())
        {
            if (reader.TokenType == XmlTokenType.StartElement)
            {
                return;
            }
        }

        throw new XmlException("The input does not contain any XML element.");
    }

    private static void ReadToEnd(ref Utf8XmlReader reader)
    {
        // Validates that the remainder of the document is well-formed (comments/whitespace only).
        while (reader.Read())
        {
        }
    }

    private static TValue? ReadRoot<TValue>(ref Utf8XmlReader reader, XmlSerializerOptions options, bool validateRoot)
    {
        XmlReferenceResolver? previousResolver = reader.ReferenceResolver;
        reader.ReferenceResolver = CreateReadResolver(options);
        try
        {
            return ReadRootCore<TValue>(ref reader, options, validateRoot);
        }
        finally
        {
            reader.ReferenceResolver = previousResolver;
        }
    }

    /// <summary>Only <see cref="XmlReferenceHandler.Preserve"/>-style handlers affect reading.</summary>
    private static XmlReferenceResolver? CreateReadResolver(XmlSerializerOptions options) =>
        options.ReferenceHandler is { PreservesReferences: true } handler ? handler.CreateResolver() : null;

    private static TValue? ReadRootCore<TValue>(ref Utf8XmlReader reader, XmlSerializerOptions options, bool validateRoot)
    {
        MoveToRoot(ref reader);
        string rootName = reader.GetName();
        XmlTypeInfo typeInfo = options.GetTypeInfoInternal(typeof(TValue));
        if (validateRoot)
        {
            ValidateRoot(ref reader, typeInfo, options.IgnoreNamespacesOnRead);
        }

        try
        {
            XmlConverter converter = typeInfo.Converter;
            if (converter is XmlConverter<TValue> typed)
            {
                return typed.ReadCore(ref reader, typeof(TValue), options);
            }

            object? value = converter.ReadAsObject(ref reader, typeof(TValue), options);
            return value is null ? default : (TValue)value;
        }
        catch (Exception ex) when (IsWrappable(ex))
        {
            throw AttachLineInfo(WrapException(ex, typeof(TValue), rootName), ref reader);
        }
    }

    private static object? ReadRoot(ref Utf8XmlReader reader, Type returnType, XmlSerializerOptions options, bool validateRoot)
    {
        XmlReferenceResolver? previousResolver = reader.ReferenceResolver;
        reader.ReferenceResolver = CreateReadResolver(options);
        try
        {
            return ReadRootCore(ref reader, returnType, options, validateRoot);
        }
        finally
        {
            reader.ReferenceResolver = previousResolver;
        }
    }

    private static object? ReadRootCore(ref Utf8XmlReader reader, Type returnType, XmlSerializerOptions options, bool validateRoot)
    {
        MoveToRoot(ref reader);
        string rootName = reader.GetName();
        XmlTypeInfo typeInfo = options.GetTypeInfoInternal(returnType);
        if (validateRoot)
        {
            ValidateRoot(ref reader, typeInfo, options.IgnoreNamespacesOnRead);
        }

        try
        {
            return typeInfo.Converter.ReadAsObject(ref reader, returnType, options);
        }
        catch (Exception ex) when (IsWrappable(ex))
        {
            throw AttachLineInfo(WrapException(ex, returnType, rootName), ref reader);
        }
    }

    /// <summary>
    /// Checks the root element against <see cref="XmlTypeInfo.ElementName"/> and <see cref="XmlTypeInfo.Namespace"/>
    /// (<see cref="XmlRootAttribute"/>), as <c>System.Xml.Serialization.XmlSerializer</c> does.
    /// </summary>
    private static void ValidateRoot(ref Utf8XmlReader reader, XmlTypeInfo typeInfo, bool ignoreNamespace)
    {
        string expected = typeInfo.ElementName;
        int colon = expected.IndexOf(':');
        string expectedLocalName = colon < 0 ? expected : expected.Substring(colon + 1);
        string expectedNamespace = typeInfo.Namespace ?? string.Empty;
        string actualNamespace = reader.GetNamespaceUri();
        if (!reader.LocalNameEquals(expectedLocalName) || (!ignoreNamespace && actualNamespace != expectedNamespace))
        {
            var ex = new XmlException(
                $"<{reader.GetLocalName()} xmlns='{actualNamespace}'> was not expected. The root element for type '{typeInfo.Type}' must be <{expectedLocalName} xmlns='{expectedNamespace}'>.");
            throw AttachLineInfo(ex, ref reader);
        }
    }

    /// <summary>
    /// Gives <paramref name="ex"/> the position of the token <paramref name="reader"/> is on (the value that could not be
    /// converted, the element that was not expected), unless it has a position already.
    /// </summary>
    internal static XmlException AttachLineInfo(XmlException ex, ref Utf8XmlReader reader)
    {
        reader.AttachTokenLineInfo(ex);
        return ex;
    }

    // ------------------------------------------------------------------ exception helpers

    /// <summary>Exceptions that are converted to (or augmented as) <see cref="XmlException"/> with path information.</summary>
    internal static bool IsWrappable(Exception ex) =>
        ex is XmlException || ex is FormatException || ex is OverflowException || ex is InvalidCastException;

    /// <summary>Wraps (or augments) an exception with a path segment.</summary>
    internal static XmlException WrapException(Exception ex, Type type, string segment)
    {
        XmlException xmlException = ex as XmlException
            ?? new XmlException($"The XML value could not be converted to {type}. {ex.Message}", ex);
        xmlException.PrependPathSegment(segment);
        return xmlException;
    }
}
