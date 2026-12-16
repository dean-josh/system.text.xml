namespace XmlNext.Text.Xml.Serialization;

/// <summary>Called before the object is serialized. Counterpart of <c>IJsonOnSerializing</c>.</summary>
public interface IXmlOnSerializing
{
    void OnSerializing();
}

/// <summary>Called after the object has been serialized. Counterpart of <c>IJsonOnSerialized</c>.</summary>
public interface IXmlOnSerialized
{
    void OnSerialized();
}

/// <summary>
/// Called on the new instance before its members are assigned (for types with constructor parameters: right after
/// construction). Counterpart of <c>IJsonOnDeserializing</c>.
/// </summary>
public interface IXmlOnDeserializing
{
    void OnDeserializing();
}

/// <summary>Called after all members of the object have been assigned. Counterpart of <c>IJsonOnDeserialized</c>.</summary>
public interface IXmlOnDeserialized
{
    void OnDeserialized();
}
