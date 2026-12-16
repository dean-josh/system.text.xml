using System.Buffers;
using System.IO;
using System.IO.Pipelines;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml.Soap;

/// <summary>
/// Reads and writes SOAP 1.1 and 1.2 envelopes. Header and body content is serialized by XmlNext.Text.Xml, with the
/// contracts of <see cref="SoapSerializerOptions.SerializerOptions"/> or the given <see cref="XmlTypeInfo{T}"/> (a
/// source-generated context for Native AOT).
/// </summary>
/// <remarks>
/// <para><b>Envelopes</b> (<see cref="SoapEnvelope{TBody}"/>): header blocks are a collection; types listed in
/// <see cref="SoapSerializerOptions.KnownHeaders"/> are read as typed blocks, others are kept as XML.</para>
/// <para><b>Message contracts</b> (<c>SerializeMessage</c> / <c>DeserializeMessage</c>): a class whose members are marked
/// <see cref="SoapHeaderAttribute"/> and <see cref="SoapBodyAttribute"/> describes the whole envelope. With
/// <see cref="SoapMessageContractAttribute"/>, or WCF's <c>[MessageContract]</c> with <c>[MessageHeader]</c>,
/// <c>[MessageHeaderArray]</c> and <c>[MessageBodyMember]</c>, it has WCF's layout: several ordered body parts, wrapped by
/// default. Service contracts and the actions of their operations: <see cref="SoapServiceContract"/>.</para>
/// <para>Reading a fault where a body was expected throws <see cref="SoapFaultException"/>.</para>
/// </remarks>
public static class SoapSerializer
{
    // ================================================================== envelopes: write

    /// <summary>Writes the envelope as an XML string.</summary>
    public static string Serialize<TBody>(SoapEnvelope<TBody> envelope, SoapSerializerOptions? options = null) =>
        SerializeToString(envelope, null, options);

    /// <summary>Writes the envelope as an XML string; the body uses <paramref name="bodyTypeInfo"/>.</summary>
    public static string Serialize<TBody>(SoapEnvelope<TBody> envelope, XmlTypeInfo<TBody> bodyTypeInfo, SoapSerializerOptions? options = null) =>
        SerializeToString(envelope, bodyTypeInfo ?? throw new ArgumentNullException(nameof(bodyTypeInfo)), options);

    /// <summary>Writes the envelope as UTF-8 bytes.</summary>
    public static byte[] SerializeToUtf8Bytes<TBody>(SoapEnvelope<TBody> envelope, SoapSerializerOptions? options = null) =>
        SerializeToBytes(envelope, null, options);

    /// <summary>Writes the envelope as UTF-8 bytes; the body uses <paramref name="bodyTypeInfo"/>.</summary>
    public static byte[] SerializeToUtf8Bytes<TBody>(SoapEnvelope<TBody> envelope, XmlTypeInfo<TBody> bodyTypeInfo, SoapSerializerOptions? options = null) =>
        SerializeToBytes(envelope, bodyTypeInfo ?? throw new ArgumentNullException(nameof(bodyTypeInfo)), options);

    /// <summary>Writes the envelope to a stream as UTF-8.</summary>
    public static void Serialize<TBody>(Stream utf8Xml, SoapEnvelope<TBody> envelope, SoapSerializerOptions? options = null) =>
        SerializeToStream(utf8Xml, envelope, null, options);

    /// <summary>Writes the envelope to a stream as UTF-8; the body uses <paramref name="bodyTypeInfo"/>.</summary>
    public static void Serialize<TBody>(Stream utf8Xml, SoapEnvelope<TBody> envelope, XmlTypeInfo<TBody> bodyTypeInfo, SoapSerializerOptions? options = null) =>
        SerializeToStream(utf8Xml, envelope, bodyTypeInfo ?? throw new ArgumentNullException(nameof(bodyTypeInfo)), options);

    /// <summary>Asynchronously writes the envelope to a stream as UTF-8.</summary>
    public static Task SerializeAsync<TBody>(Stream utf8Xml, SoapEnvelope<TBody> envelope, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        SerializeToStreamAsync(utf8Xml, envelope, null, options, cancellationToken);

    /// <summary>Asynchronously writes the envelope to a stream as UTF-8; the body uses <paramref name="bodyTypeInfo"/>.</summary>
    public static Task SerializeAsync<TBody>(Stream utf8Xml, SoapEnvelope<TBody> envelope, XmlTypeInfo<TBody> bodyTypeInfo, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        SerializeToStreamAsync(utf8Xml, envelope, bodyTypeInfo ?? throw new ArgumentNullException(nameof(bodyTypeInfo)), options, cancellationToken);

    /// <summary>Writes the envelope element to <paramref name="writer"/> (no XML declaration).</summary>
    public static void Serialize<TBody>(Utf8XmlWriter writer, SoapEnvelope<TBody> envelope, SoapSerializerOptions? options = null) =>
        SerializeToWriter(writer, envelope, null, options);

    /// <summary>Writes the envelope element to <paramref name="writer"/>; the body uses <paramref name="bodyTypeInfo"/>.</summary>
    public static void Serialize<TBody>(Utf8XmlWriter writer, SoapEnvelope<TBody> envelope, XmlTypeInfo<TBody> bodyTypeInfo, SoapSerializerOptions? options = null) =>
        SerializeToWriter(writer, envelope, bodyTypeInfo ?? throw new ArgumentNullException(nameof(bodyTypeInfo)), options);

    // ================================================================== envelopes: read

    /// <summary>Reads an envelope from XML text.</summary>
    /// <exception cref="SoapFaultException">The body is a fault and <typeparamref name="TBody"/> is not <see cref="SoapFault"/>.</exception>
    public static SoapEnvelope<TBody> Deserialize<TBody>(string xml, SoapSerializerOptions? options = null) =>
        DeserializeFromString<TBody>(xml, null, options);

    /// <summary>Reads an envelope from XML text; the body uses <paramref name="bodyTypeInfo"/>.</summary>
    /// <exception cref="SoapFaultException">The body is a fault and <typeparamref name="TBody"/> is not <see cref="SoapFault"/>.</exception>
    public static SoapEnvelope<TBody> Deserialize<TBody>(string xml, XmlTypeInfo<TBody> bodyTypeInfo, SoapSerializerOptions? options = null) =>
        DeserializeFromString<TBody>(xml, bodyTypeInfo ?? throw new ArgumentNullException(nameof(bodyTypeInfo)), options);

    /// <summary>Reads an envelope from UTF-8 (other encodings are detected and transcoded).</summary>
    /// <exception cref="SoapFaultException">The body is a fault and <typeparamref name="TBody"/> is not <see cref="SoapFault"/>.</exception>
    public static SoapEnvelope<TBody> Deserialize<TBody>(ReadOnlySpan<byte> utf8Xml, SoapSerializerOptions? options = null) =>
        DeserializeFromBytes<TBody>(utf8Xml, null, options, detectEncoding: true);

    /// <summary>Reads an envelope from UTF-8; the body uses <paramref name="bodyTypeInfo"/>.</summary>
    /// <exception cref="SoapFaultException">The body is a fault and <typeparamref name="TBody"/> is not <see cref="SoapFault"/>.</exception>
    public static SoapEnvelope<TBody> Deserialize<TBody>(ReadOnlySpan<byte> utf8Xml, XmlTypeInfo<TBody> bodyTypeInfo, SoapSerializerOptions? options = null) =>
        DeserializeFromBytes<TBody>(utf8Xml, bodyTypeInfo ?? throw new ArgumentNullException(nameof(bodyTypeInfo)), options, detectEncoding: true);

    /// <summary>Reads an envelope from a stream (read to the end).</summary>
    /// <exception cref="SoapFaultException">The body is a fault and <typeparamref name="TBody"/> is not <see cref="SoapFault"/>.</exception>
    public static SoapEnvelope<TBody> Deserialize<TBody>(Stream utf8Xml, SoapSerializerOptions? options = null) =>
        DeserializeFromStream<TBody>(utf8Xml, null, options);

    /// <summary>Reads an envelope from a stream (read to the end); the body uses <paramref name="bodyTypeInfo"/>.</summary>
    /// <exception cref="SoapFaultException">The body is a fault and <typeparamref name="TBody"/> is not <see cref="SoapFault"/>.</exception>
    public static SoapEnvelope<TBody> Deserialize<TBody>(Stream utf8Xml, XmlTypeInfo<TBody> bodyTypeInfo, SoapSerializerOptions? options = null) =>
        DeserializeFromStream<TBody>(utf8Xml, bodyTypeInfo ?? throw new ArgumentNullException(nameof(bodyTypeInfo)), options);

    /// <summary>Asynchronously reads an envelope from a stream (read to the end).</summary>
    /// <exception cref="SoapFaultException">The body is a fault and <typeparamref name="TBody"/> is not <see cref="SoapFault"/>.</exception>
    public static ValueTask<SoapEnvelope<TBody>> DeserializeAsync<TBody>(Stream utf8Xml, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        DeserializeFromStreamAsync<TBody>(utf8Xml, null, options, cancellationToken);

    /// <summary>Asynchronously reads an envelope from a stream (read to the end); the body uses <paramref name="bodyTypeInfo"/>.</summary>
    /// <exception cref="SoapFaultException">The body is a fault and <typeparamref name="TBody"/> is not <see cref="SoapFault"/>.</exception>
    public static ValueTask<SoapEnvelope<TBody>> DeserializeAsync<TBody>(Stream utf8Xml, XmlTypeInfo<TBody> bodyTypeInfo, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        DeserializeFromStreamAsync<TBody>(utf8Xml, bodyTypeInfo ?? throw new ArgumentNullException(nameof(bodyTypeInfo)), options, cancellationToken);

    /// <summary>Reads an envelope element from <paramref name="reader"/> (before it or on its start tag; left on its end tag).</summary>
    /// <exception cref="SoapFaultException">The body is a fault and <typeparamref name="TBody"/> is not <see cref="SoapFault"/>.</exception>
    public static SoapEnvelope<TBody> Deserialize<TBody>(ref Utf8XmlReader reader, SoapSerializerOptions? options = null) =>
        ReadEnvelope<TBody>(ref reader, null, options);

    /// <summary>Reads an envelope element from <paramref name="reader"/>; the body uses <paramref name="bodyTypeInfo"/>.</summary>
    /// <exception cref="SoapFaultException">The body is a fault and <typeparamref name="TBody"/> is not <see cref="SoapFault"/>.</exception>
    public static SoapEnvelope<TBody> Deserialize<TBody>(ref Utf8XmlReader reader, XmlTypeInfo<TBody> bodyTypeInfo, SoapSerializerOptions? options = null) =>
        ReadEnvelope<TBody>(ref reader, bodyTypeInfo ?? throw new ArgumentNullException(nameof(bodyTypeInfo)), options);

    // ================================================================== message contracts: write

    /// <summary>Writes a message contract as an envelope (XML string), in <see cref="SoapSerializerOptions.Version"/>.</summary>
    public static string SerializeMessage<TMessage>(TMessage message, SoapSerializerOptions? options = null) =>
        SerializeMessageToString(message, null, options);

    /// <summary>Writes a message contract as an envelope (XML string), with the contract <paramref name="typeInfo"/>.</summary>
    public static string SerializeMessage<TMessage>(TMessage message, XmlTypeInfo<TMessage> typeInfo, SoapSerializerOptions? options = null) =>
        SerializeMessageToString(message, typeInfo ?? throw new ArgumentNullException(nameof(typeInfo)), options);

    /// <summary>Writes a message contract as an envelope (UTF-8 bytes).</summary>
    public static byte[] SerializeMessageToUtf8Bytes<TMessage>(TMessage message, SoapSerializerOptions? options = null) =>
        SerializeMessageToBytes(message, null, options);

    /// <summary>Writes a message contract as an envelope (UTF-8 bytes), with the contract <paramref name="typeInfo"/>.</summary>
    public static byte[] SerializeMessageToUtf8Bytes<TMessage>(TMessage message, XmlTypeInfo<TMessage> typeInfo, SoapSerializerOptions? options = null) =>
        SerializeMessageToBytes(message, typeInfo ?? throw new ArgumentNullException(nameof(typeInfo)), options);

    /// <summary>Writes a message contract as an envelope to a stream (UTF-8).</summary>
    public static void SerializeMessage<TMessage>(Stream utf8Xml, TMessage message, SoapSerializerOptions? options = null) =>
        SerializeMessageToStream(utf8Xml, message, null, options);

    /// <summary>Writes a message contract as an envelope to a stream (UTF-8), with the contract <paramref name="typeInfo"/>.</summary>
    public static void SerializeMessage<TMessage>(Stream utf8Xml, TMessage message, XmlTypeInfo<TMessage> typeInfo, SoapSerializerOptions? options = null) =>
        SerializeMessageToStream(utf8Xml, message, typeInfo ?? throw new ArgumentNullException(nameof(typeInfo)), options);

    /// <summary>Asynchronously writes a message contract as an envelope to a stream (UTF-8).</summary>
    public static Task SerializeMessageAsync<TMessage>(Stream utf8Xml, TMessage message, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        SerializeMessageToStreamAsync(utf8Xml, message, null, options, cancellationToken);

    /// <summary>Asynchronously writes a message contract as an envelope to a stream (UTF-8), with the contract <paramref name="typeInfo"/>.</summary>
    public static Task SerializeMessageAsync<TMessage>(Stream utf8Xml, TMessage message, XmlTypeInfo<TMessage> typeInfo, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        SerializeMessageToStreamAsync(utf8Xml, message, typeInfo ?? throw new ArgumentNullException(nameof(typeInfo)), options, cancellationToken);

    /// <summary>Writes a message contract as an envelope element to <paramref name="writer"/>.</summary>
    public static void SerializeMessage<TMessage>(Utf8XmlWriter writer, TMessage message, SoapSerializerOptions? options = null) =>
        SerializeMessageToWriter(writer, message, null, options);

    /// <summary>Writes a message contract as an envelope element to <paramref name="writer"/>, with the contract <paramref name="typeInfo"/>.</summary>
    public static void SerializeMessage<TMessage>(Utf8XmlWriter writer, TMessage message, XmlTypeInfo<TMessage> typeInfo, SoapSerializerOptions? options = null) =>
        SerializeMessageToWriter(writer, message, typeInfo ?? throw new ArgumentNullException(nameof(typeInfo)), options);

    // ================================================================== message contracts: read

    /// <summary>Reads an envelope into a message contract.</summary>
    /// <exception cref="SoapFaultException">The body is a fault (and the body member is not a <see cref="SoapFault"/>).</exception>
    public static TMessage DeserializeMessage<TMessage>(string xml, SoapSerializerOptions? options = null) =>
        DeserializeMessageFromString<TMessage>(xml, null, options);

    /// <summary>Reads an envelope into a message contract, with the contract <paramref name="typeInfo"/>.</summary>
    /// <exception cref="SoapFaultException">The body is a fault (and the body member is not a <see cref="SoapFault"/>).</exception>
    public static TMessage DeserializeMessage<TMessage>(string xml, XmlTypeInfo<TMessage> typeInfo, SoapSerializerOptions? options = null) =>
        DeserializeMessageFromString<TMessage>(xml, typeInfo ?? throw new ArgumentNullException(nameof(typeInfo)), options);

    /// <summary>Reads an envelope (UTF-8; other encodings are detected) into a message contract.</summary>
    /// <exception cref="SoapFaultException">The body is a fault (and the body member is not a <see cref="SoapFault"/>).</exception>
    public static TMessage DeserializeMessage<TMessage>(ReadOnlySpan<byte> utf8Xml, SoapSerializerOptions? options = null) =>
        DeserializeMessageFromBytes<TMessage>(utf8Xml, null, options, detectEncoding: true);

    /// <summary>Reads an envelope (UTF-8) into a message contract, with the contract <paramref name="typeInfo"/>.</summary>
    /// <exception cref="SoapFaultException">The body is a fault (and the body member is not a <see cref="SoapFault"/>).</exception>
    public static TMessage DeserializeMessage<TMessage>(ReadOnlySpan<byte> utf8Xml, XmlTypeInfo<TMessage> typeInfo, SoapSerializerOptions? options = null) =>
        DeserializeMessageFromBytes<TMessage>(utf8Xml, typeInfo ?? throw new ArgumentNullException(nameof(typeInfo)), options, detectEncoding: true);

    /// <summary>Reads an envelope from a stream into a message contract.</summary>
    /// <exception cref="SoapFaultException">The body is a fault (and the body member is not a <see cref="SoapFault"/>).</exception>
    public static TMessage DeserializeMessage<TMessage>(Stream utf8Xml, SoapSerializerOptions? options = null) =>
        DeserializeMessageFromStream<TMessage>(utf8Xml, null, options);

    /// <summary>Reads an envelope from a stream into a message contract, with the contract <paramref name="typeInfo"/>.</summary>
    /// <exception cref="SoapFaultException">The body is a fault (and the body member is not a <see cref="SoapFault"/>).</exception>
    public static TMessage DeserializeMessage<TMessage>(Stream utf8Xml, XmlTypeInfo<TMessage> typeInfo, SoapSerializerOptions? options = null) =>
        DeserializeMessageFromStream<TMessage>(utf8Xml, typeInfo ?? throw new ArgumentNullException(nameof(typeInfo)), options);

    /// <summary>Asynchronously reads an envelope from a stream into a message contract.</summary>
    /// <exception cref="SoapFaultException">The body is a fault (and the body member is not a <see cref="SoapFault"/>).</exception>
    public static ValueTask<TMessage> DeserializeMessageAsync<TMessage>(Stream utf8Xml, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        DeserializeMessageFromStreamAsync<TMessage>(utf8Xml, null, options, cancellationToken);

    /// <summary>Asynchronously reads an envelope from a stream into a message contract, with the contract <paramref name="typeInfo"/>.</summary>
    /// <exception cref="SoapFaultException">The body is a fault (and the body member is not a <see cref="SoapFault"/>).</exception>
    public static ValueTask<TMessage> DeserializeMessageAsync<TMessage>(Stream utf8Xml, XmlTypeInfo<TMessage> typeInfo, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        DeserializeMessageFromStreamAsync<TMessage>(utf8Xml, typeInfo ?? throw new ArgumentNullException(nameof(typeInfo)), options, cancellationToken);

    /// <summary>Reads an envelope element from <paramref name="reader"/> into a message contract.</summary>
    /// <exception cref="SoapFaultException">The body is a fault (and the body member is not a <see cref="SoapFault"/>).</exception>
    public static TMessage DeserializeMessage<TMessage>(ref Utf8XmlReader reader, SoapSerializerOptions? options = null) =>
        ReadMessage<TMessage>(ref reader, null, options);

    /// <summary>Reads an envelope element from <paramref name="reader"/> into a message contract, with the contract <paramref name="typeInfo"/>.</summary>
    /// <exception cref="SoapFaultException">The body is a fault (and the body member is not a <see cref="SoapFault"/>).</exception>
    public static TMessage DeserializeMessage<TMessage>(ref Utf8XmlReader reader, XmlTypeInfo<TMessage> typeInfo, SoapSerializerOptions? options = null) =>
        ReadMessage<TMessage>(ref reader, typeInfo ?? throw new ArgumentNullException(nameof(typeInfo)), options);


    // ================================================================== pipes

    /// <summary>Writes the envelope to a <see cref="PipeWriter"/> as UTF-8, flushing as it goes (the pipe is not completed).</summary>
    public static Task SerializeAsync<TBody>(PipeWriter utf8Xml, SoapEnvelope<TBody> envelope, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        SerializeToPipeAsync(utf8Xml, envelope, null, options, cancellationToken);

    /// <summary>Writes the envelope to a <see cref="PipeWriter"/> as UTF-8; the body uses <paramref name="bodyTypeInfo"/>.</summary>
    public static Task SerializeAsync<TBody>(PipeWriter utf8Xml, SoapEnvelope<TBody> envelope, XmlTypeInfo<TBody> bodyTypeInfo, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        SerializeToPipeAsync(utf8Xml, envelope, bodyTypeInfo ?? throw new ArgumentNullException(nameof(bodyTypeInfo)), options, cancellationToken);

    /// <summary>Reads an envelope from a <see cref="PipeReader"/> as data arrives (the reader is read to the end but not completed).</summary>
    /// <exception cref="SoapFaultException">The body is a fault and <typeparamref name="TBody"/> is not <see cref="SoapFault"/>.</exception>
    public static ValueTask<SoapEnvelope<TBody>> DeserializeAsync<TBody>(PipeReader utf8Xml, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        DeserializeFromPipeAsync<TBody>(utf8Xml, null, options, cancellationToken);

    /// <summary>Reads an envelope from a <see cref="PipeReader"/> as data arrives; the body uses <paramref name="bodyTypeInfo"/>.</summary>
    /// <exception cref="SoapFaultException">The body is a fault and <typeparamref name="TBody"/> is not <see cref="SoapFault"/>.</exception>
    public static ValueTask<SoapEnvelope<TBody>> DeserializeAsync<TBody>(PipeReader utf8Xml, XmlTypeInfo<TBody> bodyTypeInfo, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        DeserializeFromPipeAsync<TBody>(utf8Xml, bodyTypeInfo ?? throw new ArgumentNullException(nameof(bodyTypeInfo)), options, cancellationToken);

    /// <summary>Writes a message contract as an envelope to a <see cref="PipeWriter"/> (UTF-8), flushing as it goes.</summary>
    public static Task SerializeMessageAsync<TMessage>(PipeWriter utf8Xml, TMessage message, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        SerializeMessageToPipeAsync(utf8Xml, message, null, options, cancellationToken);

    /// <summary>Writes a message contract as an envelope to a <see cref="PipeWriter"/> (UTF-8), with the contract <paramref name="typeInfo"/>.</summary>
    public static Task SerializeMessageAsync<TMessage>(PipeWriter utf8Xml, TMessage message, XmlTypeInfo<TMessage> typeInfo, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        SerializeMessageToPipeAsync(utf8Xml, message, typeInfo ?? throw new ArgumentNullException(nameof(typeInfo)), options, cancellationToken);

    /// <summary>Reads an envelope from a <see cref="PipeReader"/> into a message contract as data arrives.</summary>
    /// <exception cref="SoapFaultException">The body is a fault (and the body member is not a <see cref="SoapFault"/>).</exception>
    public static ValueTask<TMessage> DeserializeMessageAsync<TMessage>(PipeReader utf8Xml, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        DeserializeMessageFromPipeAsync<TMessage>(utf8Xml, null, options, cancellationToken);

    /// <summary>Reads an envelope from a <see cref="PipeReader"/> into a message contract, with the contract <paramref name="typeInfo"/>.</summary>
    /// <exception cref="SoapFaultException">The body is a fault (and the body member is not a <see cref="SoapFault"/>).</exception>
    public static ValueTask<TMessage> DeserializeMessageAsync<TMessage>(PipeReader utf8Xml, XmlTypeInfo<TMessage> typeInfo, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default) =>
        DeserializeMessageFromPipeAsync<TMessage>(utf8Xml, typeInfo ?? throw new ArgumentNullException(nameof(typeInfo)), options, cancellationToken);

    // ================================================================== operations (WCF's messages of an operation's parameters)

    /// <summary>
    /// Writes the request of <paramref name="operation"/> (XML string), as a WCF client sends it: the request message
    /// contract (<paramref name="parameters"/><c>[0]</c>) when the operation takes one, otherwise its In and <c>ref</c>
    /// parameters in the operation's wrapper element.
    /// </summary>
    /// <param name="operation">The operation.</param>
    /// <param name="parameters">The values of all the operation's parameters, in method order (those of <c>out</c> parameters are ignored).</param>
    /// <param name="options">The options; the content options default to the operation's <see cref="SoapOperation.SerializerOptions"/>.</param>
    public static string SerializeRequest(SoapOperation operation, object?[] parameters, SoapSerializerOptions? options = null)
    {
        (SoapRoot root, object value) = RequestRoot(operation, parameters, options);
        return WriteToString(root, value);
    }

    /// <summary>Writes the request of <paramref name="operation"/> (UTF-8 bytes); see <see cref="SerializeRequest(SoapOperation, object[], SoapSerializerOptions?)"/>.</summary>
    public static byte[] SerializeRequestToUtf8Bytes(SoapOperation operation, object?[] parameters, SoapSerializerOptions? options = null)
    {
        (SoapRoot root, object value) = RequestRoot(operation, parameters, options);
        return WriteToBytes(root, value);
    }

    /// <summary>
    /// Reads a request of <paramref name="operation"/>, as a WCF service receives it: the values of all its parameters in
    /// method order (the request message contract at index 0 when it takes one; null for <c>out</c> parameters and parts
    /// that are missing).
    /// </summary>
    /// <exception cref="SoapFaultException">The body is a fault.</exception>
    public static object?[] DeserializeRequest(SoapOperation operation, string xml, SoapSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(xml);

        SoapRoot root = RequestReadRoot(operation, options);
        return RequestValues(operation, ReadFromString(xml, root));
    }

    /// <summary>Reads a request of <paramref name="operation"/> (UTF-8; other encodings are detected); see <see cref="DeserializeRequest(SoapOperation, string, SoapSerializerOptions?)"/>.</summary>
    /// <exception cref="SoapFaultException">The body is a fault.</exception>
    public static object?[] DeserializeRequest(SoapOperation operation, ReadOnlySpan<byte> utf8Xml, SoapSerializerOptions? options = null)
    {
        SoapRoot root = RequestReadRoot(operation, options);
        return RequestValues(operation, ReadFromBytes(utf8Xml, detectEncoding: true, root));
    }

    /// <summary>
    /// Writes the reply of <paramref name="operation"/> (XML string), as a WCF service sends it: the reply message contract
    /// (<paramref name="result"/>) when the operation returns one, otherwise the return value, then the <c>ref</c> and
    /// <c>out</c> parameters, in the operation's <c>{Name}Response</c> wrapper element.
    /// </summary>
    /// <param name="operation">The operation (not one-way).</param>
    /// <param name="result">The return value (ignored for a <c>void</c> operation).</param>
    /// <param name="parameters">The values of all the operation's parameters, in method order (only <c>ref</c> and <c>out</c> ones are written); null when it has none.</param>
    /// <param name="options">The options; the content options default to the operation's <see cref="SoapOperation.SerializerOptions"/>.</param>
    public static string SerializeReply(SoapOperation operation, object? result, object?[]? parameters = null, SoapSerializerOptions? options = null)
    {
        (SoapRoot root, object value) = ReplyRoot(operation, result, parameters, options);
        return WriteToString(root, value);
    }

    /// <summary>Writes the reply of <paramref name="operation"/> (UTF-8 bytes); see <see cref="SerializeReply(SoapOperation, object, object[], SoapSerializerOptions?)"/>.</summary>
    public static byte[] SerializeReplyToUtf8Bytes(SoapOperation operation, object? result, object?[]? parameters = null, SoapSerializerOptions? options = null)
    {
        (SoapRoot root, object value) = ReplyRoot(operation, result, parameters, options);
        return WriteToBytes(root, value);
    }

    /// <summary>
    /// Reads a reply of <paramref name="operation"/>, as a WCF client receives it: returns the return value (the reply
    /// message contract when it returns one) and sets the <c>ref</c> and <c>out</c> parameters in <paramref name="parameters"/>.
    /// </summary>
    /// <param name="operation">The operation (not one-way).</param>
    /// <param name="xml">The reply envelope.</param>
    /// <param name="parameters">Receives the <c>ref</c> and <c>out</c> parameters at their positions (as many items as the operation has parameters), or null.</param>
    /// <param name="options">The options.</param>
    /// <exception cref="SoapFaultException">The body is a fault (a <see cref="SoapFaultException{TDetail}"/> for a fault the operation declares).</exception>
    public static object? DeserializeReply(SoapOperation operation, string xml, object?[]? parameters = null, SoapSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(xml);

        SoapRoot root = ReplyReadRoot(operation, parameters, options);
        byte[] utf8 = Utf8Util.GetBytes(xml);
        return ReplyValues(operation, ReadReply(operation, root, utf8, detectEncoding: false), parameters);
    }

    /// <summary>Reads a reply of <paramref name="operation"/> (UTF-8; other encodings are detected); see <see cref="DeserializeReply(SoapOperation, string, object[], SoapSerializerOptions?)"/>.</summary>
    /// <exception cref="SoapFaultException">The body is a fault.</exception>
    public static object? DeserializeReply(SoapOperation operation, ReadOnlySpan<byte> utf8Xml, object?[]? parameters = null, SoapSerializerOptions? options = null)
    {
        SoapRoot root = ReplyReadRoot(operation, parameters, options);
        return ReplyValues(operation, ReadReply(operation, root, utf8Xml, detectEncoding: true), parameters);
    }

    // ================================================================== core: operations

    private static void CheckParameters(SoapOperation operation, object?[]? parameters, bool required)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (parameters is null)
        {
            if (required && operation.Parameters.Count > 0)
            {
                throw new ArgumentNullException(nameof(parameters));
            }

            return;
        }

        if (parameters.Length != operation.Parameters.Count)
        {
            throw new ArgumentException(
                $"The operation '{operation.Name}' has {operation.Parameters.Count} parameter(s); {parameters.Length} value(s) were given.", nameof(parameters));
        }
    }

    // The content options of operations without [XmlSerializerFormat] (WCF's DataContractSerializer format), per options.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<XmlSerializerOptions, XmlSerializerOptions> s_dataContractOptions = new();

    /// <summary>
    /// The content options of <paramref name="operation"/>: <paramref name="content"/>, or for an operation without
    /// <c>[XmlSerializerFormat]</c> (WCF's DataContractSerializer format) a copy with <see cref="XmlSerializerOptions.DataContractRules"/>;
    /// with <see cref="SoapOperation.KnownTypes"/>, a copy of that whose contracts list them.
    /// </summary>
    private static XmlSerializerOptions OperationContent(SoapOperation operation, XmlSerializerOptions content)
    {
        if (operation.IsXmlSerializerFormat || content.DataContractRules)
        {
            return operation.WithKnownTypes(content);
        }

        return operation.WithKnownTypes(DataContractContent(content));
    }

    private static XmlSerializerOptions DataContractContent(XmlSerializerOptions content)
    {
        return s_dataContractOptions.GetValue(content, static c =>
        {
            var copy = new XmlSerializerOptions(c) { DataContractRules = true };
            copy.MakeReadOnly();
            return copy;
        });
    }

    /// <summary>
    /// The content options of <paramref name="operation"/>'s messages with <paramref name="options"/>: their
    /// <see cref="SoapSerializerOptions.SerializerOptions"/>, else the operation's, with DataContractSerializer's rules for an
    /// operation without <c>[XmlSerializerFormat]</c> (as WCF's default format). A fault detail of the operation is
    /// written with these options.
    /// </summary>
    public static XmlSerializerOptions GetContentOptions(SoapOperation operation, SoapSerializerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(operation);

        return OperationContent(operation, (options ?? SoapSerializerOptions.Default).GetContentOptions(operation.SerializerOptions));
    }

    /// <summary>A message contract envelope of a type known at run time (an operation's request or reply message).</summary>
    private static SoapRoot MessageRoot(SoapOperation operation, Type messageType, SoapSerializerOptions? options, SoapHeaderCollection? headers = null)
    {
        options ??= SoapSerializerOptions.Default;
        XmlSerializerOptions content = OperationContent(operation, options.GetContentOptions(operation.SerializerOptions));
        SoapMessageContract contract = SoapMessageContract.Get(content.GetTypeInfo(messageType));
        return new SoapRoot(new SoapMessageConverter<object>(options, contract, headers), messageType, options.Version, options, content);
    }

    private static SoapRoot OperationRoot(SoapOperation operation, bool reply, SoapSerializerOptions? options, SoapHeaderCollection? headers = null)
    {
        options ??= SoapSerializerOptions.Default;
        XmlSerializerOptions content = OperationContent(operation, options.GetContentOptions(operation.SerializerOptions));
        SoapOperationBody body = operation.GetBody(reply, content);
        return new SoapRoot(new SoapOperationConverter(options, body, headers), typeof(object), options.Version, options, content);
    }

    private static (SoapRoot Root, object Value) RequestRoot(SoapOperation operation, object?[] parameters, SoapSerializerOptions? options, SoapHeaderCollection? headers = null)
    {
        CheckParameters(operation, parameters ?? throw new ArgumentNullException(nameof(parameters)), required: true);
        if (operation.RequestType is { } requestType)
        {
            return (MessageRoot(operation, requestType, options, headers),
                parameters[0] ?? throw new ArgumentException($"The request message of operation '{operation.Name}' is null.", nameof(parameters)));
        }

        return (OperationRoot(operation, reply: false, options, headers), new SoapOperationValues(parameters, null));
    }

    private static SoapRoot RequestReadRoot(SoapOperation operation, SoapSerializerOptions? options, SoapHeaderCollection? headers = null)
    {
        ArgumentNullException.ThrowIfNull(operation);

        return operation.RequestType is { } requestType
            ? MessageRoot(operation, requestType, options, headers)
            : OperationRoot(operation, reply: false, options, headers);
    }

    private static object?[] RequestValues(SoapOperation operation, object value)
    {
        if (operation.RequestType is not null)
        {
            var values = new object?[operation.Parameters.Count];
            values[0] = value;
            return values;
        }

        return ((SoapOperationValues)value).Parameters;
    }

    private static void CheckReply(SoapOperation operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (operation.IsOneWay)
        {
            throw new InvalidOperationException($"The operation '{operation.Name}' is one-way: it has no reply.");
        }
    }

    private static (SoapRoot Root, object Value) ReplyRoot(SoapOperation operation, object? result, object?[]? parameters, SoapSerializerOptions? options, SoapHeaderCollection? headers = null)
    {
        CheckReply(operation);
        CheckParameters(operation, parameters, required: false);
        if (operation.ResponseType is { } responseType)
        {
            return (MessageRoot(operation, responseType, options, headers),
                result ?? throw new ArgumentNullException(nameof(result), $"The reply message of operation '{operation.Name}' is null."));
        }

        return (OperationRoot(operation, reply: true, options, headers), new SoapOperationValues(parameters ?? new object?[operation.Parameters.Count], result));
    }

    private static SoapRoot ReplyReadRoot(SoapOperation operation, object?[]? parameters, SoapSerializerOptions? options, SoapHeaderCollection? headers = null)
    {
        CheckReply(operation);
        CheckParameters(operation, parameters, required: false);
        return operation.ResponseType is { } responseType
            ? MessageRoot(operation, responseType, options, headers)
            : OperationRoot(operation, reply: true, options, headers);
    }

    /// <summary>
    /// A fault in reply to <paramref name="operation"/>: the typed exception (<see cref="SoapFaultException{TDetail}"/>) of
    /// the first declared fault whose detail is in the fault, or <paramref name="fault"/> itself.
    /// </summary>
    private static SoapFaultException WithDeclaredFault(SoapOperation operation, SoapFaultException fault, SoapRoot root)
    {
        if (fault.GetType() != typeof(SoapFaultException))
        {
            return fault;
        }

        foreach (SoapFaultContract declared in operation.Faults)
        {
            if (declared.TryCreateException(fault, root.Content) is { } typed)
            {
                return typed;
            }
        }

        return fault;
    }

    /// <summary>Reads a reply, turning a fault into the exception of a declared fault.</summary>
    private static object ReadReply(SoapOperation operation, SoapRoot root, ReadOnlySpan<byte> utf8Xml, bool detectEncoding)
    {
        try
        {
            return ReadFromBytes(utf8Xml, detectEncoding, root);
        }
        catch (SoapFaultException ex)
        {
            SoapFaultException declared = WithDeclaredFault(operation, ex, root);
            if (ReferenceEquals(declared, ex))
            {
                throw;
            }

            throw declared;
        }
    }

    // ================================================================== operations over streams, with header blocks

    /// <summary>
    /// Writes the request of <paramref name="operation"/> to a stream as it is produced (see
    /// <see cref="SerializeRequest(SoapOperation, object[], SoapSerializerOptions?)"/>), with <paramref name="headers"/> in
    /// its <c>Header</c> element (before the request message contract's own header members).
    /// </summary>
    /// <param name="utf8Xml">The stream (not disposed).</param>
    /// <param name="operation">The operation.</param>
    /// <param name="parameters">The values of all the operation's parameters, in method order.</param>
    /// <param name="headers">Header blocks to write (for example WS-Addressing or WS-Security), or null.</param>
    /// <param name="options">The options; the content options default to the operation's <see cref="SoapOperation.SerializerOptions"/>.</param>
    /// <param name="cancellationToken">Cancels the writes.</param>
    public static Task SerializeRequestAsync(Stream utf8Xml, SoapOperation operation, object?[] parameters, SoapHeaderCollection? headers = null, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        (SoapRoot root, object value) = RequestRoot(operation, parameters, options, headers);
        return WriteToStreamAsync(utf8Xml, root, value, cancellationToken);
    }

    /// <summary>
    /// Reads a request of <paramref name="operation"/> from a stream as it arrives (see
    /// <see cref="DeserializeRequest(SoapOperation, string, SoapSerializerOptions?)"/>). Header blocks that are not members of
    /// the request message are added to <paramref name="headers"/> (typed when they are <see cref="SoapSerializerOptions.KnownHeaders"/>).
    /// </summary>
    /// <exception cref="SoapFaultException">The body is a fault.</exception>
    public static async ValueTask<object?[]> DeserializeRequestAsync(Stream utf8Xml, SoapOperation operation, SoapHeaderCollection? headers = null, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        SoapRoot root = RequestReadRoot(operation, options, headers);
        object value = await ReadStreamingAsync(new StreamRawInput(utf8Xml), root, cancellationToken).ConfigureAwait(false);
        return RequestValues(operation, value);
    }

    /// <summary>
    /// Writes the reply of <paramref name="operation"/> to a stream as it is produced (see
    /// <see cref="SerializeReply(SoapOperation, object, object[], SoapSerializerOptions?)"/>), with <paramref name="headers"/>
    /// in its <c>Header</c> element.
    /// </summary>
    public static Task SerializeReplyAsync(Stream utf8Xml, SoapOperation operation, object? result, object?[]? parameters = null, SoapHeaderCollection? headers = null, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        (SoapRoot root, object value) = ReplyRoot(operation, result, parameters, options, headers);
        return WriteToStreamAsync(utf8Xml, root, value, cancellationToken);
    }

    /// <summary>
    /// Reads a reply of <paramref name="operation"/> from a stream as it arrives (see
    /// <see cref="DeserializeReply(SoapOperation, string, object[], SoapSerializerOptions?)"/>). Header blocks that are not
    /// members of the reply message are added to <paramref name="headers"/>.
    /// </summary>
    /// <exception cref="SoapFaultException">
    /// The body is a fault: a <see cref="SoapFaultException{TDetail}"/> when its detail is one the operation declares
    /// (<see cref="SoapOperation.Faults"/>).
    /// </exception>
    public static async ValueTask<object?> DeserializeReplyAsync(Stream utf8Xml, SoapOperation operation, object?[]? parameters = null, SoapHeaderCollection? headers = null, SoapSerializerOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        SoapRoot root = ReplyReadRoot(operation, parameters, options, headers);
        object value;
        try
        {
            value = await ReadStreamingAsync(new StreamRawInput(utf8Xml), root, cancellationToken).ConfigureAwait(false);
        }
        catch (SoapFaultException ex)
        {
            SoapFaultException declared = WithDeclaredFault(operation, ex, root);
            if (ReferenceEquals(declared, ex))
            {
                throw;
            }

            throw declared;
        }

        return ReplyValues(operation, value, parameters);
    }

    private static object? ReplyValues(SoapOperation operation, object value, object?[]? parameters)
    {
        if (operation.ResponseType is not null)
        {
            return value;
        }

        var values = (SoapOperationValues)value;
        if (parameters is not null)
        {
            for (int i = 0; i < parameters.Length; i++)
            {
                if (operation.Parameters[i].IsInReply)
                {
                    parameters[i] = values.Parameters[i];
                }
            }
        }

        return values.Result;
    }

    // ================================================================== core: envelopes

    /// <summary>The converter, SOAP options and content options of an envelope call.</summary>
    private static SoapRoot EnvelopeRoot<TBody>(XmlTypeInfo<TBody>? bodyTypeInfo, SoapSerializerOptions? options, SoapVersion? version = null)
    {
        options ??= SoapSerializerOptions.Default;
        XmlSerializerOptions content = options.GetContentOptions(bodyTypeInfo?.Options);
        return new SoapRoot(new SoapEnvelopeConverter<TBody>(options, bodyTypeInfo), typeof(SoapEnvelope<TBody>), version ?? options.Version, options, content);
    }

    private static SoapRoot EnvelopeRoot<TBody>(SoapEnvelope<TBody> envelope, XmlTypeInfo<TBody>? bodyTypeInfo, SoapSerializerOptions? options)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        return EnvelopeRoot(bodyTypeInfo, options, envelope.Version);
    }

    private static string SerializeToString<TBody>(SoapEnvelope<TBody> envelope, XmlTypeInfo<TBody>? bodyTypeInfo, SoapSerializerOptions? options) =>
        WriteToString(EnvelopeRoot(envelope, bodyTypeInfo, options), envelope);

    private static byte[] SerializeToBytes<TBody>(SoapEnvelope<TBody> envelope, XmlTypeInfo<TBody>? bodyTypeInfo, SoapSerializerOptions? options) =>
        WriteToBytes(EnvelopeRoot(envelope, bodyTypeInfo, options), envelope);

    private static void SerializeToStream<TBody>(Stream utf8Xml, SoapEnvelope<TBody> envelope, XmlTypeInfo<TBody>? bodyTypeInfo, SoapSerializerOptions? options)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        WriteToStream(utf8Xml, EnvelopeRoot(envelope, bodyTypeInfo, options), envelope);
    }

    private static Task SerializeToStreamAsync<TBody>(Stream utf8Xml, SoapEnvelope<TBody> envelope, XmlTypeInfo<TBody>? bodyTypeInfo, SoapSerializerOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        return WriteToStreamAsync(utf8Xml, EnvelopeRoot(envelope, bodyTypeInfo, options), envelope, cancellationToken);
    }

    private static Task SerializeToPipeAsync<TBody>(PipeWriter utf8Xml, SoapEnvelope<TBody> envelope, XmlTypeInfo<TBody>? bodyTypeInfo, SoapSerializerOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        return WriteStreamingAsync(new XmlStreamingOutput(utf8Xml), EnvelopeRoot(envelope, bodyTypeInfo, options), envelope, cancellationToken);
    }

    private static void SerializeToWriter<TBody>(Utf8XmlWriter writer, SoapEnvelope<TBody> envelope, XmlTypeInfo<TBody>? bodyTypeInfo, SoapSerializerOptions? options)
    {
        ArgumentNullException.ThrowIfNull(writer);

        WriteEnvelopeElement(writer, EnvelopeRoot(envelope, bodyTypeInfo, options), envelope);
    }

    private static SoapEnvelope<TBody> DeserializeFromString<TBody>(string xml, XmlTypeInfo<TBody>? bodyTypeInfo, SoapSerializerOptions? options) =>
        (SoapEnvelope<TBody>)ReadFromString(xml, EnvelopeRoot(bodyTypeInfo, options));

    private static SoapEnvelope<TBody> DeserializeFromBytes<TBody>(ReadOnlySpan<byte> utf8Xml, XmlTypeInfo<TBody>? bodyTypeInfo, SoapSerializerOptions? options, bool detectEncoding) =>
        (SoapEnvelope<TBody>)ReadFromBytes(utf8Xml, detectEncoding, EnvelopeRoot(bodyTypeInfo, options));

    private static SoapEnvelope<TBody> DeserializeFromStream<TBody>(Stream utf8Xml, XmlTypeInfo<TBody>? bodyTypeInfo, SoapSerializerOptions? options)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        return (SoapEnvelope<TBody>)ReadStreaming(new StreamRawInput(utf8Xml), EnvelopeRoot(bodyTypeInfo, options));
    }

    private static async ValueTask<SoapEnvelope<TBody>> DeserializeFromStreamAsync<TBody>(Stream utf8Xml, XmlTypeInfo<TBody>? bodyTypeInfo, SoapSerializerOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        return (SoapEnvelope<TBody>)await ReadStreamingAsync(new StreamRawInput(utf8Xml), EnvelopeRoot(bodyTypeInfo, options), cancellationToken).ConfigureAwait(false);
    }

    private static async ValueTask<SoapEnvelope<TBody>> DeserializeFromPipeAsync<TBody>(PipeReader utf8Xml, XmlTypeInfo<TBody>? bodyTypeInfo, SoapSerializerOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        return (SoapEnvelope<TBody>)await ReadStreamingAsync(new PipeRawInput(utf8Xml), EnvelopeRoot(bodyTypeInfo, options), cancellationToken).ConfigureAwait(false);
    }

    private static SoapEnvelope<TBody> ReadEnvelope<TBody>(ref Utf8XmlReader reader, XmlTypeInfo<TBody>? bodyTypeInfo, SoapSerializerOptions? options) =>
        (SoapEnvelope<TBody>)ReadEnvelopeElement(ref reader, EnvelopeRoot(bodyTypeInfo, options));

    // ================================================================== core: message contracts

    /// <summary>The converter, SOAP options and content options of a message contract call (in <see cref="SoapSerializerOptions.Version"/>).</summary>
    private static SoapRoot MessageRoot<TMessage>(XmlTypeInfo<TMessage>? typeInfo, SoapSerializerOptions? options)
    {
        options ??= SoapSerializerOptions.Default;
        XmlSerializerOptions content = options.GetContentOptions(typeInfo?.Options);
        SoapMessageContract contract = SoapMessageContract.Get(typeInfo ?? SoapContracts.GetTypeInfo<TMessage>(content));
        return new SoapRoot(new SoapMessageConverter<TMessage>(options, contract), typeof(TMessage), options.Version, options, content);
    }

    private static object CheckMessage<TMessage>(TMessage message) => message ?? throw new ArgumentNullException(nameof(message));

    private static string SerializeMessageToString<TMessage>(TMessage message, XmlTypeInfo<TMessage>? typeInfo, SoapSerializerOptions? options)
    {
        object value = CheckMessage(message);
        return WriteToString(MessageRoot(typeInfo, options), value);
    }

    private static byte[] SerializeMessageToBytes<TMessage>(TMessage message, XmlTypeInfo<TMessage>? typeInfo, SoapSerializerOptions? options)
    {
        object value = CheckMessage(message);
        return WriteToBytes(MessageRoot(typeInfo, options), value);
    }

    private static void SerializeMessageToStream<TMessage>(Stream utf8Xml, TMessage message, XmlTypeInfo<TMessage>? typeInfo, SoapSerializerOptions? options)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        object value = CheckMessage(message);
        WriteToStream(utf8Xml, MessageRoot(typeInfo, options), value);
    }

    private static Task SerializeMessageToStreamAsync<TMessage>(Stream utf8Xml, TMessage message, XmlTypeInfo<TMessage>? typeInfo, SoapSerializerOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        object value = CheckMessage(message);
        return WriteToStreamAsync(utf8Xml, MessageRoot(typeInfo, options), value, cancellationToken);
    }

    private static Task SerializeMessageToPipeAsync<TMessage>(PipeWriter utf8Xml, TMessage message, XmlTypeInfo<TMessage>? typeInfo, SoapSerializerOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        object value = CheckMessage(message);
        return WriteStreamingAsync(new XmlStreamingOutput(utf8Xml), MessageRoot(typeInfo, options), value, cancellationToken);
    }

    private static void SerializeMessageToWriter<TMessage>(Utf8XmlWriter writer, TMessage message, XmlTypeInfo<TMessage>? typeInfo, SoapSerializerOptions? options)
    {
        ArgumentNullException.ThrowIfNull(writer);

        object value = CheckMessage(message);
        WriteEnvelopeElement(writer, MessageRoot(typeInfo, options), value);
    }

    private static TMessage DeserializeMessageFromString<TMessage>(string xml, XmlTypeInfo<TMessage>? typeInfo, SoapSerializerOptions? options) =>
        (TMessage)ReadFromString(xml, MessageRoot(typeInfo, options));

    private static TMessage DeserializeMessageFromBytes<TMessage>(ReadOnlySpan<byte> utf8Xml, XmlTypeInfo<TMessage>? typeInfo, SoapSerializerOptions? options, bool detectEncoding) =>
        (TMessage)ReadFromBytes(utf8Xml, detectEncoding, MessageRoot(typeInfo, options));

    private static TMessage DeserializeMessageFromStream<TMessage>(Stream utf8Xml, XmlTypeInfo<TMessage>? typeInfo, SoapSerializerOptions? options)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        return (TMessage)ReadStreaming(new StreamRawInput(utf8Xml), MessageRoot(typeInfo, options));
    }

    private static async ValueTask<TMessage> DeserializeMessageFromStreamAsync<TMessage>(Stream utf8Xml, XmlTypeInfo<TMessage>? typeInfo, SoapSerializerOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        return (TMessage)await ReadStreamingAsync(new StreamRawInput(utf8Xml), MessageRoot(typeInfo, options), cancellationToken).ConfigureAwait(false);
    }

    private static async ValueTask<TMessage> DeserializeMessageFromPipeAsync<TMessage>(PipeReader utf8Xml, XmlTypeInfo<TMessage>? typeInfo, SoapSerializerOptions? options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(utf8Xml);

        return (TMessage)await ReadStreamingAsync(new PipeRawInput(utf8Xml), MessageRoot(typeInfo, options), cancellationToken).ConfigureAwait(false);
    }

    private static TMessage ReadMessage<TMessage>(ref Utf8XmlReader reader, XmlTypeInfo<TMessage>? typeInfo, SoapSerializerOptions? options) =>
        (TMessage)ReadEnvelopeElement(ref reader, MessageRoot(typeInfo, options));

    // ================================================================== shared: write

    private static string WriteToString(SoapRoot root, object value)
    {
        using var buffer = new PooledByteBufferWriter();
        WriteDocument(buffer, root, value, "utf-16");
        return Utf8Util.GetString(buffer.WrittenSpan);
    }

    private static byte[] WriteToBytes(SoapRoot root, object value)
    {
        using var buffer = new PooledByteBufferWriter();
        WriteDocument(buffer, root, value, "utf-8");
        return buffer.ToArray();
    }

    private static void WriteDocument(IBufferWriter<byte> output, SoapRoot root, object value, string declarationEncoding)
    {
        using var writer = new Utf8XmlWriter(output, XmlSerializer.GetWriterOptions(root.Content));
        if (root.Content.WriteXmlDeclaration)
        {
            writer.WriteXmlDeclaration(declarationEncoding, root.Content.XmlDeclarationStandalone);
        }

        WriteEnvelopeElement(writer, root, value);
    }

    /// <summary>Writes the envelope element whole, with one reference resolver for its header blocks and body.</summary>
    private static void WriteEnvelopeElement(Utf8XmlWriter writer, SoapRoot root, object value)
    {
        XmlReferenceResolver? previousResolver = writer.ReferenceResolver;
        writer.ReferenceResolver = root.Content.ReferenceHandler?.CreateResolver();
        try
        {
            WriteEnvelopeStart(writer, root);
            root.Converter.WriteAsObject(writer, value, root.Content);
            writer.WriteEndElement();
        }
        finally
        {
            writer.ReferenceResolver = previousResolver;
        }
    }

    private static void WriteEnvelopeStart(Utf8XmlWriter writer, SoapRoot root)
    {
        // XmlSerializerOptions.Namespaces are declared on the envelope (a writer created here already has them).
        writer.ApplyPresetNamespaces(root.Content.Namespaces);
        writer.WriteStartElement(root.Soap.EnvelopePrefix, "Envelope", SoapNamespaces.GetEnvelopeNamespace(root.Version));
    }

    /// <summary>Writes to a stream in passes, writing the output each time the converters stop for a flush.</summary>
    private static void WriteToStream(Stream stream, SoapRoot root, object value)
    {
        using var output = new XmlStreamingOutput(stream, root.Content.DefaultBufferSize);
        var state = new XmlWriteStack(output, root.Content.DefaultBufferSize);
        using var writer = new Utf8XmlWriter(output, XmlSerializer.GetWriterOptions(root.Content));
        while (!TryWritePass(writer, root, value, state))
        {
            output.Flush(final: false);
        }

        output.Flush(final: true);
    }

    private static async Task WriteToStreamAsync(Stream stream, SoapRoot root, object value, CancellationToken cancellationToken)
    {
        using var output = new XmlStreamingOutput(stream, root.Content.DefaultBufferSize);
        await WriteStreamingAsync(output, root, value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes in passes, flushing asynchronously each time the converters stop for a flush (as XmlSerializer.SerializeAsync).</summary>
    private static async Task WriteStreamingAsync(XmlStreamingOutput output, SoapRoot root, object value, CancellationToken cancellationToken)
    {
        var state = new XmlWriteStack(output, root.Content.DefaultBufferSize) { IsAsync = true, CancellationToken = cancellationToken };
        using var writer = new Utf8XmlWriter(output, XmlSerializer.GetWriterOptions(root.Content));
        try
        {
            while (!TryWritePass(writer, root, value, state))
            {
                // Stopped for a flush, or because an IAsyncEnumerable<T> in the body has not produced its next item.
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

    /// <summary>One pass: the declaration and envelope start tag the first time, then the content from where it stopped.</summary>
    private static bool TryWritePass(Utf8XmlWriter writer, SoapRoot root, object value, XmlWriteStack state)
    {
        state.BeginPass();
        if (!state.RootStarted)
        {
            state.RootStarted = true;
            if (root.Content.WriteXmlDeclaration)
            {
                writer.WriteXmlDeclaration("utf-8", root.Content.XmlDeclarationStandalone);
            }

            writer.ReferenceResolver = root.Content.ReferenceHandler?.CreateResolver();
            WriteEnvelopeStart(writer, root);
        }

        if (!root.Converter.TryWriteAsObject(writer, value, root.Content, state))
        {
            return false;
        }

        writer.WriteEndElement();
        return true;
    }

    // ================================================================== shared: read

    private static object ReadFromString(string xml, SoapRoot root)
    {
        ArgumentNullException.ThrowIfNull(xml);

        byte[] rented = ArrayPool<byte>.Shared.Rent(Math.Max(1, Utf8Util.MaxByteCount(xml.Length)));
        try
        {
            int length = Utf8Util.GetBytes(xml.AsSpan(), rented);
            return ReadFromBytes(new ReadOnlySpan<byte>(rented, 0, length), detectEncoding: false, root);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private static object ReadFromBytes(ReadOnlySpan<byte> utf8Xml, bool detectEncoding, SoapRoot root)
    {
        byte[]? rented = null;
        int rentedLength = 0;
        ReadOnlySpan<byte> utf8 = detectEncoding ? XmlEncoding.ToUtf8Pooled(utf8Xml, out rented, out rentedLength) : utf8Xml;
        try
        {
            var reader = new Utf8XmlReader(utf8, XmlSerializer.GetReaderOptions(root.Content));
            object result = ReadEnvelopeElement(ref reader, root);
            while (reader.Read())
            {
                // the rest of the document must be well-formed (comments and whitespace only)
            }

            return result;
        }
        finally
        {
            XmlEncoding.ReturnPooled(rented, rentedLength);
        }
    }

    /// <summary>Reads the envelope element whole (the reader is before it or on its start tag; left on its end tag).</summary>
    private static object ReadEnvelopeElement(ref Utf8XmlReader reader, SoapRoot root)
    {
        SoapEnvelopeCodec.MoveToEnvelope(ref reader);
        XmlReferenceResolver? previousResolver = reader.ReferenceResolver;
        reader.ReferenceResolver = CreateReadResolver(root.Content);
        try
        {
            return root.Converter.ReadAsObject(ref reader, root.Type, root.Content) ?? throw new XmlException("A SOAP envelope cannot be nil.");
        }
        catch (XmlException ex) when (ex.LineNumber is null)
        {
            throw XmlSerializer.AttachLineInfo(ex, ref reader);
        }
        finally
        {
            reader.ReferenceResolver = previousResolver;
        }
    }

    /// <summary>Only <see cref="XmlReferenceHandler.Preserve"/>-style handlers affect reading.</summary>
    private static XmlReferenceResolver? CreateReadResolver(XmlSerializerOptions options) =>
        options.ReferenceHandler is { PreservesReferences: true } handler ? handler.CreateResolver() : null;

    /// <summary>Reads from <paramref name="input"/> as it arrives; an envelope that fits in one buffer is read in one go.</summary>
    private static object ReadStreaming(XmlRawInput input, SoapRoot root)
    {
        int bufferSize = root.Content.DefaultBufferSize;
        using XmlInputBuffer buffer = XmlInputBuffer.Create(input, root.Content);
        while (!buffer.IsFinalBlock && buffer.Length < bufferSize)
        {
            buffer.Read();
        }

        if (buffer.IsFinalBlock)
        {
            return ReadFromBytes(buffer.Data, detectEncoding: false, root); // transcoded by the buffer
        }

        var session = new StreamingRead(root);
        while (true)
        {
            bool done = session.Process(buffer.Data, buffer.IsFinalBlock, out int consumed);
            buffer.Consume(consumed);
            if (done)
            {
                return session.Result!;
            }

            // Without progress the data is at least doubled, so an element read only once complete is rescanned a
            // logarithmic number of times rather than once per chunk.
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

    private static async ValueTask<object> ReadStreamingAsync(XmlRawInput input, SoapRoot root, CancellationToken cancellationToken)
    {
        int bufferSize = root.Content.DefaultBufferSize;
        using XmlInputBuffer buffer = await XmlInputBuffer.CreateAsync(input, root.Content, cancellationToken).ConfigureAwait(false);
        while (!buffer.IsFinalBlock && buffer.Length < bufferSize)
        {
            await buffer.ReadAsync(cancellationToken).ConfigureAwait(false);
        }

        if (buffer.IsFinalBlock)
        {
            return ReadFromBytes(buffer.Data, detectEncoding: false, root);
        }

        var session = new StreamingRead(root);
        while (true)
        {
            bool done = session.Process(buffer.Data, buffer.IsFinalBlock, out int consumed);
            buffer.Consume(consumed);
            if (done)
            {
                return session.Result!;
            }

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

    /// <summary>The converter, version and options of one call.</summary>
    private sealed class SoapRoot(XmlConverter converter, Type type, SoapVersion version, SoapSerializerOptions soap, XmlSerializerOptions content)
    {
        public XmlConverter Converter { get; } = converter;
        public Type Type { get; } = type;
        public SoapVersion Version { get; } = version;
        public SoapSerializerOptions Soap { get; } = soap;
        public XmlSerializerOptions Content { get; } = content;
    }

    /// <summary>
    /// The synchronous part of a streaming read: parses as much of the document as the current chunk allows. The reader
    /// state, the converters' frames and the reference resolver are carried between chunks.
    /// </summary>
    private sealed class StreamingRead(SoapRoot root)
    {
        private readonly XmlReferenceResolver? _references = CreateReadResolver(root.Content);
        private readonly XmlReadStack _stack = new();
        private XmlReaderState _state = new(XmlSerializer.GetReaderOptions(root.Content));
        private int _phase; // 0: before the envelope, 1: in it, 2: after it

        public object? Result { get; private set; }

        public bool Process(ReadOnlySpan<byte> data, bool isFinalBlock, out int consumed)
        {
            var reader = new Utf8XmlReader(data, isFinalBlock, _state)
            {
                ReferenceResolver = _references,
            };

            bool done;
            try
            {
                done = TryReadDocument(ref reader);
            }
            catch (XmlException ex) when (ex.LineNumber is null)
            {
                throw XmlSerializer.AttachLineInfo(ex, ref reader);
            }

            consumed = (int)reader.BytesConsumed;
            _state = reader.CurrentState;
            if (!done && isFinalBlock)
            {
                throw new XmlException("Unexpected end of data while reading the SOAP envelope.");
            }

            return done;
        }

        private bool TryReadDocument(ref Utf8XmlReader reader)
        {
            if (_phase == 0)
            {
                while (true)
                {
                    Utf8XmlReader.Checkpoint checkpoint = reader.GetCheckpoint();
                    if (!reader.Read())
                    {
                        if (reader.IsFinalBlock)
                        {
                            throw new XmlException("The input does not contain a SOAP envelope.");
                        }

                        return false;
                    }

                    if (reader.TokenType != XmlTokenType.StartElement)
                    {
                        continue;
                    }

                    SoapEnvelopeCodec.CheckEnvelope(ref reader);
                    if (!TryReadEnvelope(ref reader, started: false))
                    {
                        if (_stack.IsEmpty)
                        {
                            reader.Restore(checkpoint); // read once complete
                        }
                        else
                        {
                            _phase = 1;
                        }

                        return false;
                    }

                    _phase = 2;
                    break;
                }
            }
            else if (_phase == 1)
            {
                if (!TryReadEnvelope(ref reader, started: true))
                {
                    return false;
                }

                _phase = 2;
            }

            // After the envelope: comments, processing instructions and whitespace only, to the end of the input.
            while (reader.Read())
            {
            }

            return reader.IsFinalBlock;
        }

        private bool TryReadEnvelope(ref Utf8XmlReader reader, bool started)
        {
            _stack.BeginPass();
            if (!started && reader.TryEnterCompleteElement(out XmlElementScope scope))
            {
                Result = root.Converter.ReadAsObject(ref reader, root.Type, root.Content) ?? throw new XmlException("A SOAP envelope cannot be nil.");
                reader.ExitCompleteElement(scope);
                return true;
            }

            if (!root.Converter.TryReadAsObject(ref reader, root.Type, root.Content, _stack, out object? value))
            {
                return false;
            }

            Result = value ?? throw new XmlException("A SOAP envelope cannot be nil.");
            return true;
        }
    }
}
