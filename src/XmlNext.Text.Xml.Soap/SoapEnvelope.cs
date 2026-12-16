using XmlNext.Text.Xml.Serialization;

namespace XmlNext.Text.Xml.Soap;

/// <summary>A SOAP envelope: header blocks and a body.</summary>
/// <typeparam name="TBody">
/// The body type, serialized by XmlNext.Text.Xml as the single child of <c>Body</c>. Use <see cref="SoapFault"/> to read or
/// write a fault, or <see cref="Nodes.XmlElementNode"/> to keep the body as XML.
/// </typeparam>
/// <remarks>
/// Reading an envelope whose body is a fault throws <see cref="SoapFaultException"/>, unless <typeparamref name="TBody"/> is
/// <see cref="SoapFault"/>. An envelope can also be a member of another type (<see cref="SoapEnvelopeConverter{TBody}"/>).
/// </remarks>
[XmlConverter(typeof(SoapConverterFactory))]
public sealed class SoapEnvelope<TBody>
{
    /// <summary>Creates an empty envelope.</summary>
    public SoapEnvelope()
    {
    }

    /// <summary>Creates an envelope with a body.</summary>
    public SoapEnvelope(TBody? body, SoapVersion? version = null)
    {
        Body = body;
        Version = version;
    }

    /// <summary>
    /// Gets or sets the SOAP version. When writing, null uses <see cref="SoapSerializerOptions.Version"/>; when reading, it is
    /// the version of the envelope that was read.
    /// </summary>
    public SoapVersion? Version { get; set; }

    /// <summary>Gets the header blocks.</summary>
    public SoapHeaderCollection Headers { get; } = new SoapHeaderCollection();

    /// <summary>Gets or sets the body; null writes an empty <c>Body</c>.</summary>
    public TBody? Body { get; set; }
}
