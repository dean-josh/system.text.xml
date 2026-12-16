using System.IO;
using XmlNext.Text.Xml.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;

namespace XmlNext.Text.Xml;

/// <summary>Overloads that take a contract (<see cref="XmlTypeInfo{T}"/>), typically from a source-generated context.</summary>
public static partial class XmlSerializer
{
    /// <summary>Serializes <paramref name="value"/> to a string using the contract <paramref name="typeInfo"/>.</summary>
    public static string Serialize<TValue>(TValue value, XmlTypeInfo<TValue> typeInfo) => Serialize(value, OptionsOf(typeInfo));

    /// <summary>Serializes <paramref name="value"/> to UTF-8 bytes using the contract <paramref name="typeInfo"/>.</summary>
    public static byte[] SerializeToUtf8Bytes<TValue>(TValue value, XmlTypeInfo<TValue> typeInfo) => SerializeToUtf8Bytes(value, OptionsOf(typeInfo));

    /// <summary>Serializes <paramref name="value"/> to a UTF-8 stream using the contract <paramref name="typeInfo"/>.</summary>
    public static void Serialize<TValue>(Stream utf8Xml, TValue value, XmlTypeInfo<TValue> typeInfo) => Serialize(utf8Xml, value, OptionsOf(typeInfo));

    /// <summary>Serializes <paramref name="value"/> to a writer using the contract <paramref name="typeInfo"/>.</summary>
    public static void Serialize<TValue>(Utf8XmlWriter writer, TValue value, XmlTypeInfo<TValue> typeInfo) => Serialize(writer, value, OptionsOf(typeInfo));

    /// <summary>Serializes <paramref name="value"/> to a UTF-8 stream asynchronously using the contract <paramref name="typeInfo"/>.</summary>
    public static Task SerializeAsync<TValue>(Stream utf8Xml, TValue value, XmlTypeInfo<TValue> typeInfo, CancellationToken cancellationToken = default) =>
        SerializeAsync(utf8Xml, value, OptionsOf(typeInfo), cancellationToken);

    /// <summary>Deserializes a string using the contract <paramref name="typeInfo"/>.</summary>
    public static TValue? Deserialize<TValue>(string xml, XmlTypeInfo<TValue> typeInfo) => Deserialize<TValue>(xml, OptionsOf(typeInfo));

    /// <summary>Deserializes text using the contract <paramref name="typeInfo"/>.</summary>
    public static TValue? Deserialize<TValue>(ReadOnlySpan<char> xml, XmlTypeInfo<TValue> typeInfo) => Deserialize<TValue>(xml, OptionsOf(typeInfo));

    /// <summary>Deserializes XML bytes using the contract <paramref name="typeInfo"/>.</summary>
    public static TValue? Deserialize<TValue>(ReadOnlySpan<byte> utf8Xml, XmlTypeInfo<TValue> typeInfo) => Deserialize<TValue>(utf8Xml, OptionsOf(typeInfo));

    /// <summary>Deserializes a stream using the contract <paramref name="typeInfo"/>.</summary>
    public static TValue? Deserialize<TValue>(Stream utf8Xml, XmlTypeInfo<TValue> typeInfo) => Deserialize<TValue>(utf8Xml, OptionsOf(typeInfo));

    /// <summary>Deserializes from a reader using the contract <paramref name="typeInfo"/>.</summary>
    public static TValue? Deserialize<TValue>(ref Utf8XmlReader reader, XmlTypeInfo<TValue> typeInfo) => Deserialize<TValue>(ref reader, OptionsOf(typeInfo));

    /// <summary>Deserializes a stream asynchronously using the contract <paramref name="typeInfo"/>.</summary>
    public static ValueTask<TValue?> DeserializeAsync<TValue>(Stream utf8Xml, XmlTypeInfo<TValue> typeInfo, CancellationToken cancellationToken = default) =>
        DeserializeAsync<TValue>(utf8Xml, OptionsOf(typeInfo), cancellationToken);

    /// <summary>The contract's options; the contract they resolve for <typeparamref name="TValue"/> is <paramref name="typeInfo"/>'s.</summary>
    private static XmlSerializerOptions OptionsOf<TValue>(XmlTypeInfo<TValue> typeInfo)
    {
        ArgumentNullException.ThrowIfNull(typeInfo);

        return typeInfo.Options;
    }
}
