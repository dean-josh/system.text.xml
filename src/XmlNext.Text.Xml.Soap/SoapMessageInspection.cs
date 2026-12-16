using System.Collections.Generic;

namespace XmlNext.Text.Xml.Soap;

/// <summary>Whether an inspected message is a request or a reply.</summary>
public enum SoapMessageDirection
{
    /// <summary>A request: written by the client, or received by the service.</summary>
    Request,

    /// <summary>A reply or a fault: received by the client, or written by the service.</summary>
    Reply,
}

/// <summary>
/// A whole SOAP message given to a message inspector (the counterpart of WCF's <c>IClientMessageInspector</c> and
/// <c>IDispatchMessageInspector</c> with a buffered copy): the envelope as UTF-8 bytes, which the inspector may read,
/// log or replace.
/// </summary>
/// <remarks>
/// Outgoing messages are inspected after they are written and before they are signed; incoming ones after their
/// signature is checked and before they are read. Setting <see cref="Envelope"/> replaces the message (a replaced
/// incoming message is not checked again). A request and its reply share <see cref="Properties"/>, to carry state from
/// one inspection to the other (WCF's correlation state).
/// </remarks>
public sealed class SoapMessageInspection
{
    /// <summary>Creates an inspection (the client and the service endpoint create them; tests of inspectors may too).</summary>
    public SoapMessageInspection(SoapMessageDirection direction, SoapOperation? operation, SoapVersion version, ReadOnlyMemory<byte> envelope, bool isFault, IDictionary<string, object?>? properties = null)
    {
        Direction = direction;
        Operation = operation;
        Version = version;
        Envelope = envelope;
        IsFault = isFault;
        Properties = properties ?? new Dictionary<string, object?>(StringComparer.Ordinal);
    }

    /// <summary>Gets whether the message is a request or a reply.</summary>
    public SoapMessageDirection Direction { get; }

    /// <summary>Gets the operation (null for a fault sent before the request's operation was known).</summary>
    public SoapOperation? Operation { get; }

    /// <summary>Gets the SOAP version of the message.</summary>
    public SoapVersion Version { get; }

    /// <summary>
    /// Gets whether the message is a fault: for a written reply, the service's fault; for a received reply, a reply with an
    /// HTTP error status (where SOAP faults travel).
    /// </summary>
    public bool IsFault { get; }

    /// <summary>
    /// Gets or sets the whole envelope as bytes: UTF-8 for messages written here; a received message as it arrived
    /// (UTF-8 unless its XML declaration names another encoding). Set it to change the message.
    /// </summary>
    public ReadOnlyMemory<byte> Envelope { get; set; }

    /// <summary>Gets values shared by the inspections of one request and its reply.</summary>
    public IDictionary<string, object?> Properties { get; }

    /// <summary>The envelope as text (for logging).</summary>
    public override string ToString() => Encoding.UTF8.GetString(Envelope.ToArray());
}
