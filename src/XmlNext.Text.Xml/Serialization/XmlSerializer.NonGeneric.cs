using System.IO;
using System.IO.Pipelines;
using XmlNext.Text.Xml.Serialization;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml;

/// <summary>
/// Overloads that take a non-generic contract (<see cref="XmlTypeInfo"/>) or a <see cref="Type"/> and a source-generated
/// <see cref="XmlSerializerContext"/>, as System.Text.Json has. Frameworks that resolve the type at run time (HTTP content,
/// ASP.NET Core formatters) use them.
/// </summary>
public static partial class XmlSerializer
{
    // ------------------------------------------------------------------ XmlTypeInfo

    /// <summary>Serializes <paramref name="value"/> to a string using the contract <paramref name="typeInfo"/>.</summary>
    public static string Serialize(object? value, XmlTypeInfo typeInfo) => Serialize(value, TypeOf(typeInfo), typeInfo.Options);

    /// <summary>Serializes <paramref name="value"/> to UTF-8 bytes using the contract <paramref name="typeInfo"/>.</summary>
    public static byte[] SerializeToUtf8Bytes(object? value, XmlTypeInfo typeInfo) => SerializeToUtf8Bytes(value, TypeOf(typeInfo), typeInfo.Options);

    /// <summary>Serializes <paramref name="value"/> to a UTF-8 stream using the contract <paramref name="typeInfo"/>.</summary>
    public static void Serialize(Stream utf8Xml, object? value, XmlTypeInfo typeInfo) => Serialize(utf8Xml, value, TypeOf(typeInfo), typeInfo.Options);

    /// <summary>Serializes <paramref name="value"/> to a writer using the contract <paramref name="typeInfo"/>.</summary>
    public static void Serialize(Utf8XmlWriter writer, object? value, XmlTypeInfo typeInfo) => Serialize(writer, value, TypeOf(typeInfo), typeInfo.Options);

    /// <summary>Serializes <paramref name="value"/> to a UTF-8 stream asynchronously using the contract <paramref name="typeInfo"/>.</summary>
    public static Task SerializeAsync(Stream utf8Xml, object? value, XmlTypeInfo typeInfo, CancellationToken cancellationToken = default) =>
        SerializeAsync(utf8Xml, value, TypeOf(typeInfo), typeInfo.Options, cancellationToken);

    /// <summary>Serializes <paramref name="value"/> to a <see cref="PipeWriter"/> using the contract <paramref name="typeInfo"/>, and flushes it.</summary>
    public static Task SerializeAsync(PipeWriter utf8Xml, object? value, XmlTypeInfo typeInfo, CancellationToken cancellationToken = default) =>
        SerializeAsync(utf8Xml, value, TypeOf(typeInfo), typeInfo.Options, cancellationToken);

    /// <summary>Deserializes a string using the contract <paramref name="typeInfo"/>.</summary>
    public static object? Deserialize(string xml, XmlTypeInfo typeInfo) => Deserialize(xml, TypeOf(typeInfo), typeInfo.Options);

    /// <summary>Deserializes text using the contract <paramref name="typeInfo"/>.</summary>
    public static object? Deserialize(ReadOnlySpan<char> xml, XmlTypeInfo typeInfo) => Deserialize(xml, TypeOf(typeInfo), typeInfo.Options);

    /// <summary>Deserializes XML bytes using the contract <paramref name="typeInfo"/>.</summary>
    public static object? Deserialize(ReadOnlySpan<byte> utf8Xml, XmlTypeInfo typeInfo) => Deserialize(utf8Xml, TypeOf(typeInfo), typeInfo.Options);

    /// <summary>Deserializes a stream using the contract <paramref name="typeInfo"/>.</summary>
    public static object? Deserialize(Stream utf8Xml, XmlTypeInfo typeInfo) => Deserialize(utf8Xml, TypeOf(typeInfo), typeInfo.Options);

    /// <summary>Deserializes from a reader using the contract <paramref name="typeInfo"/>.</summary>
    public static object? Deserialize(ref Utf8XmlReader reader, XmlTypeInfo typeInfo) => Deserialize(ref reader, TypeOf(typeInfo), typeInfo.Options);

    /// <summary>Deserializes a stream asynchronously using the contract <paramref name="typeInfo"/>.</summary>
    public static ValueTask<object?> DeserializeAsync(Stream utf8Xml, XmlTypeInfo typeInfo, CancellationToken cancellationToken = default) =>
        DeserializeAsync(utf8Xml, TypeOf(typeInfo), typeInfo.Options, cancellationToken);

    /// <summary>Deserializes a <see cref="PipeReader"/> as data arrives using the contract <paramref name="typeInfo"/>.</summary>
    public static ValueTask<object?> DeserializeAsync(PipeReader utf8Xml, XmlTypeInfo typeInfo, CancellationToken cancellationToken = default) =>
        DeserializeAsync(utf8Xml, TypeOf(typeInfo), typeInfo.Options, cancellationToken);

    // ------------------------------------------------------------------ Type + XmlSerializerContext

    /// <summary>Serializes <paramref name="value"/> to a string using the contract the context has for <paramref name="inputType"/>.</summary>
    /// <exception cref="InvalidOperationException">The context has no contract for <paramref name="inputType"/>.</exception>
    public static string Serialize(object? value, Type inputType, XmlSerializerContext context) => Serialize(value, ContractOf(inputType, context));

    /// <summary>Serializes <paramref name="value"/> to UTF-8 bytes using the contract the context has for <paramref name="inputType"/>.</summary>
    public static byte[] SerializeToUtf8Bytes(object? value, Type inputType, XmlSerializerContext context) => SerializeToUtf8Bytes(value, ContractOf(inputType, context));

    /// <summary>Serializes <paramref name="value"/> to a UTF-8 stream using the contract the context has for <paramref name="inputType"/>.</summary>
    public static void Serialize(Stream utf8Xml, object? value, Type inputType, XmlSerializerContext context) => Serialize(utf8Xml, value, ContractOf(inputType, context));

    /// <summary>Serializes <paramref name="value"/> to a writer using the contract the context has for <paramref name="inputType"/>.</summary>
    public static void Serialize(Utf8XmlWriter writer, object? value, Type inputType, XmlSerializerContext context) => Serialize(writer, value, ContractOf(inputType, context));

    /// <summary>Serializes <paramref name="value"/> to a UTF-8 stream asynchronously using the contract the context has for <paramref name="inputType"/>.</summary>
    public static Task SerializeAsync(Stream utf8Xml, object? value, Type inputType, XmlSerializerContext context, CancellationToken cancellationToken = default) =>
        SerializeAsync(utf8Xml, value, ContractOf(inputType, context), cancellationToken);

    /// <summary>Serializes <paramref name="value"/> to a <see cref="PipeWriter"/> using the contract the context has for <paramref name="inputType"/>.</summary>
    public static Task SerializeAsync(PipeWriter utf8Xml, object? value, Type inputType, XmlSerializerContext context, CancellationToken cancellationToken = default) =>
        SerializeAsync(utf8Xml, value, ContractOf(inputType, context), cancellationToken);

    /// <summary>Deserializes a string using the contract the context has for <paramref name="returnType"/>.</summary>
    public static object? Deserialize(string xml, Type returnType, XmlSerializerContext context) => Deserialize(xml, ContractOf(returnType, context));

    /// <summary>Deserializes text into <paramref name="returnType"/> using the contract that <paramref name="context"/> has for it.</summary>
    public static object? Deserialize(ReadOnlySpan<char> xml, Type returnType, XmlSerializerContext context) => Deserialize(xml, ContractOf(returnType, context));

    /// <summary>Deserializes XML bytes using the contract the context has for <paramref name="returnType"/>.</summary>
    public static object? Deserialize(ReadOnlySpan<byte> utf8Xml, Type returnType, XmlSerializerContext context) => Deserialize(utf8Xml, ContractOf(returnType, context));

    /// <summary>Deserializes a stream using the contract the context has for <paramref name="returnType"/>.</summary>
    public static object? Deserialize(Stream utf8Xml, Type returnType, XmlSerializerContext context) => Deserialize(utf8Xml, ContractOf(returnType, context));

    /// <summary>Deserializes from a reader using the contract the context has for <paramref name="returnType"/>.</summary>
    public static object? Deserialize(ref Utf8XmlReader reader, Type returnType, XmlSerializerContext context) => Deserialize(ref reader, ContractOf(returnType, context));

    /// <summary>Deserializes a stream asynchronously using the contract the context has for <paramref name="returnType"/>.</summary>
    public static ValueTask<object?> DeserializeAsync(Stream utf8Xml, Type returnType, XmlSerializerContext context, CancellationToken cancellationToken = default) =>
        DeserializeAsync(utf8Xml, ContractOf(returnType, context), cancellationToken);

    /// <summary>Deserializes a <see cref="PipeReader"/> using the contract the context has for <paramref name="returnType"/>.</summary>
    public static ValueTask<object?> DeserializeAsync(PipeReader utf8Xml, Type returnType, XmlSerializerContext context, CancellationToken cancellationToken = default) =>
        DeserializeAsync(utf8Xml, ContractOf(returnType, context), cancellationToken);

    // ------------------------------------------------------------------ helpers

    /// <summary>The contract's type; its options resolve that type to the contract itself.</summary>
    private static Type TypeOf(XmlTypeInfo typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);

        return typeInfo.Type;
    }

    /// <summary>The context's contract for <paramref name="type"/>; throws when the context does not list the type.</summary>
    private static XmlTypeInfo ContractOf(Type type, XmlSerializerContext context)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(context);

        return context.GetTypeInfo(type)
            ?? throw new InvalidOperationException($"The serializer context '{context.GetType().FullName}' has no contract for type '{type.FullName}'. Add [XmlSerializable(typeof({type.Name}))] to the context.");
    }
}
