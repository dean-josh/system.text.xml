using System.Diagnostics.CodeAnalysis;
using System.IO;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml.Serialization.Converters;

/// <summary>
/// Bridge for types that implement <see cref="System.Xml.Serialization.IXmlSerializable"/>, so existing hand-written
/// <c>ReadXml</c>/<c>WriteXml</c> code keeps working after moving to XmlNext.Text.Xml.
/// </summary>
/// <remarks>
/// <para>The element's XML is handed to a <see cref="System.Xml.XmlReader"/> (positioned on the wrapper element, as
/// <c>System.Xml.Serialization.XmlSerializer</c> does), and <c>WriteXml</c> output is captured from a
/// <see cref="System.Xml.XmlWriter"/> and copied into the <see cref="Utf8XmlWriter"/>. This goes through System.Xml and
/// strings, so it is slower than a native <see cref="XmlConverter{T}"/>; write a converter for hot paths.</para>
/// <para>Namespace declarations in scope are passed to <c>ReadXml</c>. <c>GetSchema</c> is not used.</para>
/// <para>There is no <c>IXmlSerializable</c> constraint on <typeparamref name="T"/>: a constraint makes the runtime load
/// System.Private.Xml as soon as the type (or a method naming it) is loaded, which would cost every application startup
/// time. The value is cast where it is used instead.</para>
/// </remarks>
internal sealed class XmlSerializableConverter<[DynamicallyAccessedMembers(XmlSerializableConverter.Constructors)] T> : XmlConverter<T>
{
    private const string WrapperName = "_";

    public override T? Read(ref Utf8XmlReader reader, Type typeToConvert, XmlSerializerOptions options)
    {
        if (reader.TokenType != XmlTokenType.StartElement)
        {
            throw new XmlException($"Expected an element when reading type '{typeof(T)}', but the reader is positioned on '{reader.TokenType}'.");
        }

        byte[] element = XmlDocument.CopyStandaloneElement(ref reader);
        // As XmlSerializer: any parameterless constructor. Boxed, so ReadXml also fills in a struct.
        object value = Activator.CreateInstance(typeof(T), nonPublic: true)!;

        var settings = new System.Xml.XmlReaderSettings
        {
            DtdProcessing = System.Xml.DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreProcessingInstructions = false,
        };

        try
        {
            using var stream = new MemoryStream(element, writable: false);
            using var xmlReader = System.Xml.XmlReader.Create(stream, settings);
            xmlReader.MoveToContent();
            ((System.Xml.Serialization.IXmlSerializable)value).ReadXml(xmlReader);
        }
        catch (System.Xml.XmlException ex)
        {
            throw new XmlException($"{typeof(T)}.ReadXml failed: {ex.Message}", ex);
        }

        return (T)value;
    }

    public override void Write(Utf8XmlWriter writer, T value, XmlSerializerOptions options)
    {
        var text = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        var settings = new System.Xml.XmlWriterSettings
        {
            OmitXmlDeclaration = true,
            ConformanceLevel = System.Xml.ConformanceLevel.Document,
            NamespaceHandling = System.Xml.NamespaceHandling.OmitDuplicates,
        };

        using (var xmlWriter = System.Xml.XmlWriter.Create(text, settings))
        {
            // WriteXml writes the attributes and content of an element that the caller has started.
            xmlWriter.WriteStartElement(WrapperName);
            ((System.Xml.Serialization.IXmlSerializable)value!).WriteXml(xmlWriter);
            xmlWriter.WriteEndElement();
        }

        // Copy the captured attributes (including namespace declarations) and content into the open element.
        XmlElementNode wrapper = XmlNode.Parse(text.ToString(), new XmlDocumentOptions
        {
            CommentHandling = XmlCommentHandling.Allow,
            PreserveWhitespace = true,
            ReadProcessingInstructions = true,
        });
        wrapper.WriteContentTo(writer);
    }
}

internal static class XmlSerializableConverter
{
    /// <summary>The constructors <c>Activator.CreateInstance(type, nonPublic: true)</c> may call.</summary>
    public const DynamicallyAccessedMemberTypes Constructors =
        DynamicallyAccessedMemberTypes.PublicParameterlessConstructor | DynamicallyAccessedMemberTypes.NonPublicConstructors;

    /// <summary>Throws when <paramref name="type"/> does not implement System.Xml's <c>IXmlSerializable</c>.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    public static void EnsureXmlSerializable(Type type)
    {
        if (!typeof(System.Xml.Serialization.IXmlSerializable).IsAssignableFrom(type))
        {
            throw new ArgumentException($"The type '{type}' does not implement System.Xml.Serialization.IXmlSerializable.", nameof(type));
        }
    }
}
