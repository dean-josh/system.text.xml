using System.Collections.Generic;
using System.Reflection;

namespace XmlNext.Text.Xml.Soap;

/// <summary>
/// Reads WCF's message and service contract attributes (System.ServiceModel) by name, as the XmlNext.Text.Xml.Soap
/// attributes of the same meaning. System.ServiceModel is not referenced: <see cref="CustomAttributeData"/> gives the
/// attribute's type name and arguments without the library knowing the type.
/// </summary>
/// <remarks>
/// Used for types and members known through reflection. Source-generated metadata carries the translated attributes
/// already (the generator writes <see cref="SoapHeaderAttribute"/> / <see cref="SoapBodyAttribute"/> instead of WCF's), and
/// the type attributes are read from the <see cref="Type"/>, which is always available. The cost is paid once per
/// message contract or service contract (the results are cached by their callers).
/// </remarks>
internal static class ServiceModelAttributes
{
    public const string AttributeNamespace = "System.ServiceModel";

    /// <summary>WCF's default service contract namespace.</summary>
    public const string DefaultNamespace = "http://tempuri.org/";

    public const string MessageContract = AttributeNamespace + ".MessageContractAttribute";
    public const string MessageHeader = AttributeNamespace + ".MessageHeaderAttribute";
    public const string MessageHeaderArray = AttributeNamespace + ".MessageHeaderArrayAttribute";
    public const string MessageBodyMember = AttributeNamespace + ".MessageBodyMemberAttribute";
    public const string ServiceContract = AttributeNamespace + ".ServiceContractAttribute";
    public const string OperationContract = AttributeNamespace + ".OperationContractAttribute";
    public const string XmlSerializerFormat = AttributeNamespace + ".XmlSerializerFormatAttribute";
    public const string DataContractFormat = AttributeNamespace + ".DataContractFormatAttribute";
    public const string FaultContract = AttributeNamespace + ".FaultContractAttribute";
    public const string MessageParameter = AttributeNamespace + ".MessageParameterAttribute";
    public const string ServiceKnownType = AttributeNamespace + ".ServiceKnownTypeAttribute";

    /// <summary>
    /// The types of WCF's <c>[ServiceKnownType(typeof(T))]</c> or <see cref="SoapServiceKnownTypeAttribute"/> among
    /// <paramref name="attributes"/>, added to <paramref name="types"/> (no duplicates). The method-name forms of WCF's
    /// attribute are not supported.
    /// </summary>
    public static void AddKnownTypes(IList<CustomAttributeData> attributes, List<Type> types)
    {
        string native = Native(ServiceKnownType);
        foreach (CustomAttributeData data in attributes)
        {
            string? name = data.AttributeType.FullName;
            if ((name == ServiceKnownType || name == native) &&
                data.ConstructorArguments.Count == 1 && data.ConstructorArguments[0].Value is Type type && !types.Contains(type))
            {
                types.Add(type);
            }
        }
    }

    /// <summary>
    /// The message contract layout of a type: its <see cref="SoapMessageContractAttribute"/>, or WCF's
    /// <c>MessageContractAttribute</c> translated (on the type or a base type), or null.
    /// </summary>
    public static SoapMessageContractAttribute? GetMessageContract(Type type)
    {
        if (type.GetCustomAttribute<SoapMessageContractAttribute>(inherit: true) is { } own)
        {
            return own;
        }

        for (Type? current = type; current is not null && current != typeof(object) && current != typeof(ValueType); current = current.BaseType)
        {
            if (Find(current.GetCustomAttributesData(), MessageContract) is { } data)
            {
                return new SoapMessageContractAttribute
                {
                    IsWrapped = Named(data, "IsWrapped", true),
                    WrapperName = Named<string?>(data, "WrapperName", null),
                    WrapperNamespace = Named<string?>(data, "WrapperNamespace", null),
                };
            }
        }

        return null;
    }

    /// <summary>Whether the type is a message contract (ours or WCF's attribute).</summary>
    public static bool IsMessageContract(Type type) => GetMessageContract(type) is not null;

    /// <summary>
    /// WCF's <c>MessageHeader</c>, <c>MessageHeaderArray</c> or <c>MessageBodyMember</c> attribute of a member, as
    /// <see cref="SoapHeaderAttribute"/>, <see cref="SoapHeaderArrayAttribute"/> or <see cref="SoapBodyAttribute"/>; or null.
    /// </summary>
    public static Attribute? TranslateMember(MemberInfo member)
    {
        foreach (CustomAttributeData data in member.GetCustomAttributesData())
        {
            switch (data.AttributeType.FullName)
            {
                case MessageHeader:
                    return FillHeader(new SoapHeaderAttribute(), data);
                case MessageHeaderArray:
                    return FillHeader(new SoapHeaderArrayAttribute(), data);
                case MessageBodyMember:
                    return new SoapBodyAttribute
                    {
                        Name = Named<string?>(data, "Name", null),
                        Namespace = Named<string?>(data, "Namespace", null),
                        Order = Named(data, "Order", -1),
                    };
            }
        }

        return null;
    }

    private static SoapHeaderAttribute FillHeader(SoapHeaderAttribute header, CustomAttributeData data)
    {
        header.Name = Named<string?>(data, "Name", null);
        header.Namespace = Named<string?>(data, "Namespace", null);
        header.MustUnderstand = Named(data, "MustUnderstand", false);
        header.Actor = Named<string?>(data, "Actor", null);
        header.Relay = Named(data, "Relay", false);
        return header;
    }

    /// <summary>
    /// The first attribute with the full type name <paramref name="fullName"/> (a WCF attribute), or its XmlNext.Text.Xml.Soap
    /// counterpart (<c>System.ServiceModel.X</c> → <c>XmlNext.Text.Xml.Soap.SoapX</c>, such as
    /// <see cref="SoapServiceContractAttribute"/>), or null.
    /// </summary>
    public static CustomAttributeData? Find(IList<CustomAttributeData> attributes, string fullName)
    {
        string native = Native(fullName);
        foreach (CustomAttributeData data in attributes)
        {
            string? name = data.AttributeType.FullName;
            if (name == fullName || name == native)
            {
                return data;
            }
        }

        return null;
    }

    /// <summary>The XmlNext.Text.Xml.Soap counterpart's full name of a WCF attribute (it need not exist).</summary>
    public static string Native(string fullName) =>
        "XmlNext.Text.Xml.Soap.Soap" + fullName.Substring(AttributeNamespace.Length + 1);

    /// <summary>Whether the attribute is one of XmlNext.Text.Xml.Soap's (rather than WCF's).</summary>
    public static bool IsNative(CustomAttributeData data) =>
        data.AttributeType.Namespace == typeof(ServiceModelAttributes).Namespace;

    /// <summary>The value of a named argument (property set in the attribute usage), or <paramref name="defaultValue"/>.</summary>
    public static T Named<T>(CustomAttributeData data, string name, T defaultValue)
    {
        foreach (CustomAttributeNamedArgument argument in data.NamedArguments)
        {
            if (argument.MemberName == name)
            {
                object? value = argument.TypedValue.Value;
                if (value is null)
                {
                    return defaultValue;
                }

                // Enum values come as their underlying integer.
                return value is T typed ? typed : (T)Convert.ChangeType(value, typeof(T), System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        return defaultValue;
    }
}
