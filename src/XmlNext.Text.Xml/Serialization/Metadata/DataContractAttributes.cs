using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using DCS = System.Runtime.Serialization;

namespace XmlNext.Text.Xml.Serialization.Metadata;

/// <summary>A type's <c>[DataContract]</c> or <c>[CollectionDataContract]</c> (System.Runtime.Serialization).</summary>
internal sealed class DataContractInfo
{
    public string? Name { get; set; }

    public string? Namespace { get; set; }

    public bool IsReference { get; set; }

    /// <summary><c>[CollectionDataContract]</c> (otherwise <c>[DataContract]</c>).</summary>
    public bool IsCollection { get; set; }

    public string? ItemName { get; set; }

    public string? KeyName { get; set; }

    public string? ValueName { get; set; }
}

/// <summary>A member's <c>[DataMember]</c>, translated (so contracts read it without System.Runtime.Serialization's type).</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
internal sealed class DataMemberData : Attribute
{
    public string? Name { get; set; }

    public int Order { get; set; } = -1;

    public bool IsRequired { get; set; }

    public bool EmitDefaultValue { get; set; } = true;
}

/// <summary>A member's <c>[IgnoreDataMember]</c>, translated.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
internal sealed class IgnoreDataMemberData : Attribute
{
}

/// <summary>
/// Reads System.Runtime.Serialization's data contract attributes (<c>[DataContract]</c>, <c>[DataMember]</c>,
/// <c>[CollectionDataContract]</c>, <c>[EnumMember]</c>, <c>[IgnoreDataMember]</c>, <c>[KnownType]</c>,
/// <c>[ContractNamespace]</c>) and computes the names DataContractSerializer gives types.
/// </summary>
/// <remarks>
/// Attributes are found by the namespace of their types first, so System.Runtime.Serialization's types are only touched
/// for types that use them (the methods that refer to them are not inlined).
/// </remarks>
internal static class DataContractAttributes
{
    public const string AttributeNamespace = "System.Runtime.Serialization";

    /// <summary>DataContractSerializer's default namespace prefix: <c>http://schemas.datacontract.org/2004/07/{CLR namespace}</c>.</summary>
    public const string DefaultNamespacePrefix = "http://schemas.datacontract.org/2004/07/";

    /// <summary>The namespace of primitive types (<c>int</c>, <c>string</c>, <c>guid</c>, <c>char</c>, ...).</summary>
    public const string SerializationNamespace = "http://schemas.microsoft.com/2003/10/Serialization/";

    /// <summary>The namespace of collections of primitive items (<c>ArrayOfstring</c>, <c>KeyValueOfstringint</c>).</summary>
    public const string ArraysNamespace = "http://schemas.microsoft.com/2003/10/Serialization/Arrays";

    /// <summary>The namespace of <see cref="DateTimeOffset"/>'s data contract.</summary>
    public const string SystemNamespace = DefaultNamespacePrefix + "System";

    private static readonly ConcurrentDictionary<Type, DataContractInfo?> s_contracts = new();

    // ------------------------------------------------------------------ type attributes

    /// <summary>The type's own <c>[DataContract]</c> / <c>[CollectionDataContract]</c> (not inherited), or null. Cached.</summary>
    public static DataContractInfo? GetContract(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return SystemXmlAttributes.HasOwnDataContractAttributes(type) ? s_contracts.GetOrAdd(type, static t => ReadContract(t)) : null;
    }

    /// <summary>Whether the type is marked <c>[DataContract]</c> (a class, struct or enum; not a collection).</summary>
    public static bool IsDataContract(Type type) => GetContract(type) is { IsCollection: false };

    private static bool HasOwnAttributes(MemberInfo member)
    {
        foreach (object attribute in member.GetCustomAttributes(inherit: false))
        {
            if (attribute.GetType().Namespace == AttributeNamespace)
            {
                return true;
            }
        }

        return false;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static DataContractInfo? ReadContract(Type type)
    {
        if (Attribute.GetCustomAttribute(type, typeof(DCS.DataContractAttribute), inherit: false) is DCS.DataContractAttribute contract)
        {
            return new DataContractInfo
            {
                Name = contract.IsNameSetExplicitly ? contract.Name : null,
                Namespace = contract.IsNamespaceSetExplicitly ? contract.Namespace : null,
                IsReference = contract.IsReference,
            };
        }

        if (Attribute.GetCustomAttribute(type, typeof(DCS.CollectionDataContractAttribute), inherit: false) is DCS.CollectionDataContractAttribute collection)
        {
            return new DataContractInfo
            {
                IsCollection = true,
                Name = collection.IsNameSetExplicitly ? collection.Name : null,
                Namespace = collection.IsNamespaceSetExplicitly ? collection.Namespace : null,
                IsReference = collection.IsReference,
                ItemName = collection.IsItemNameSetExplicitly ? collection.ItemName : null,
                KeyName = collection.IsKeyNameSetExplicitly ? collection.KeyName : null,
                ValueName = collection.IsValueNameSetExplicitly ? collection.ValueName : null,
            };
        }

        return null;
    }

    // ------------------------------------------------------------------ member attributes

    /// <summary>
    /// The attributes with System.Runtime.Serialization's member attributes translated (<see cref="DataMemberData"/>,
    /// <see cref="IgnoreDataMemberData"/>); the same array when there are none.
    /// </summary>
    public static Attribute[] Translate(Attribute[] attributes)
    {
        List<Attribute>? result = null;
        for (int i = 0; i < attributes.Length; i++)
        {
            Attribute attribute = attributes[i];
            Attribute? translated = attribute.GetType().Namespace == AttributeNamespace ? TranslateMember(attribute) : null;
            if (translated is null)
            {
                result?.Add(attribute);
                continue;
            }

            if (result is null)
            {
                result = new List<Attribute>(attributes.Length);
                for (int j = 0; j < i; j++)
                {
                    result.Add(attributes[j]);
                }
            }

            result.Add(translated);
        }

        return result is null ? attributes : result.ToArray();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Attribute? TranslateMember(Attribute attribute) => attribute switch
    {
        DCS.DataMemberAttribute member => new DataMemberData
        {
            Name = member.IsNameSetExplicitly ? member.Name : null,
            Order = member.Order,
            IsRequired = member.IsRequired,
            EmitDefaultValue = member.EmitDefaultValue,
        },
        DCS.IgnoreDataMemberAttribute => new IgnoreDataMemberData(),
        _ => null,
    };

    /// <summary>The value of an enum field in a <c>[DataContract]</c> enum: <c>[EnumMember(Value = ...)]</c>, or the field name; null when it is not a member.</summary>
    public static string? GetEnumMemberName(FieldInfo field) => HasOwnAttributes(field) ? ReadEnumMemberName(field) : null;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string? ReadEnumMemberName(FieldInfo field) =>
        Attribute.GetCustomAttribute(field, typeof(DCS.EnumMemberAttribute)) is DCS.EnumMemberAttribute member
            ? member.IsValueSetExplicitly ? member.Value : field.Name
            : null;

    /// <summary>The types of <c>[KnownType(typeof(...))]</c> on a type.</summary>
    public static IEnumerable<Type> GetKnownTypes(Type type) => HasOwnAttributes(type) ? ReadKnownTypes(type) : Array.Empty<Type>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static List<Type> ReadKnownTypes(Type type)
    {
        var result = new List<Type>();
        foreach (object attribute in type.GetCustomAttributes(typeof(DCS.KnownTypeAttribute), inherit: false))
        {
            if (((DCS.KnownTypeAttribute)attribute).Type is { } known)
            {
                result.Add(known);
            }
        }

        return result;
    }

    // ------------------------------------------------------------------ names

    /// <summary>The data contract name of a type (DataContractSerializer's stable name).</summary>
    public static string GetTypeName(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (GetPrimitiveName(type) is { } primitive)
        {
            return primitive;
        }

        DataContractInfo? contract = GetContract(type);
        if (contract?.Name is { Length: > 0 } name)
        {
            return name;
        }

        if (GetCollectionItemType(type) is { } item && !IsDictionaryType(type))
        {
            return "ArrayOf" + GetTypeName(item);
        }

        if (IsDictionaryType(type) && GetDictionaryTypes(type) is { } kv)
        {
            return "ArrayOfKeyValueOf" + GetTypeName(kv.Key) + GetTypeName(kv.Value);
        }

        return GetDefaultName(type);
    }

    /// <summary>The data contract namespace of a type.</summary>
    public static string GetTypeNamespace(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(DateTimeOffset))
        {
            return SystemNamespace;
        }

        if (GetPrimitiveName(type) is not null)
        {
            return SerializationNamespace;
        }

        DataContractInfo? contract = GetContract(type);
        if (contract?.Namespace is { } ns)
        {
            return ns;
        }

        if (contract is null or { IsCollection: true } && GetCollectionItemType(type) is { } item)
        {
            if (IsDictionaryType(type))
            {
                return ArraysNamespace;
            }

            // A collection is in its items' namespace, or the Arrays namespace for primitive items.
            return GetPrimitiveName(Nullable.GetUnderlyingType(item) ?? item) is not null ? ArraysNamespace : GetTypeNamespace(item);
        }

        return GetDefaultNamespace(type);
    }

    /// <summary>The element name of a collection's items (<c>[CollectionDataContract(ItemName)]</c>, else the item type's name).</summary>
    public static string GetItemName(Type collectionType, Type itemType) =>
        GetContract(collectionType)?.ItemName ?? GetTypeName(itemType);

    /// <summary>The namespace of a collection's items: the collection's namespace.</summary>
    public static string GetItemNamespace(Type collectionType) => GetTypeNamespace(collectionType);

    /// <summary>The name of a primitive type in DataContractSerializer, or null.</summary>
    public static string? GetPrimitiveName(Type type) => type switch
    {
        _ when type == typeof(string) => "string",
        _ when type == typeof(int) => "int",
        _ when type == typeof(bool) => "boolean",
        _ when type == typeof(long) => "long",
        _ when type == typeof(double) => "double",
        _ when type == typeof(decimal) => "decimal",
        _ when type == typeof(DateTime) => "dateTime",
        _ when type == typeof(float) => "float",
        _ when type == typeof(short) => "short",
        _ when type == typeof(byte) => "unsignedByte",
        _ when type == typeof(sbyte) => "byte",
        _ when type == typeof(ushort) => "unsignedShort",
        _ when type == typeof(uint) => "unsignedInt",
        _ when type == typeof(ulong) => "unsignedLong",
        _ when type == typeof(char) => "char",
        _ when type == typeof(Guid) => "guid",
        _ when type == typeof(TimeSpan) => "duration",
        _ when type == typeof(byte[]) => "base64Binary",
        _ when type == typeof(object) => "anyType",
        _ when type.FullName == "System.Uri" => "anyURI",
        _ when type.FullName == "System.Xml.XmlQualifiedName" => "QName",
        _ => null,
    };

    private static string GetDefaultName(Type type)
    {
        if (type == typeof(DateTimeOffset))
        {
            return "DateTimeOffset";
        }

        // Nested types are named Outer.Inner.
        string name = StripArity(type.Name);
        for (Type? outer = type.IsGenericParameter ? null : type.DeclaringType; outer is not null; outer = outer.DeclaringType)
        {
            name = StripArity(outer.Name) + "." + name;
        }

        if (type.IsGenericType && !type.IsGenericTypeDefinition)
        {
            var text = new StringBuilder(name).Append("Of");
            foreach (Type argument in type.GetGenericArguments())
            {
                text.Append(GetTypeName(argument));
            }

            name = text.ToString();
        }

        return name;
    }

    private static string StripArity(string name)
    {
        int tick = name.IndexOf('`');
        return tick > 0 ? name.Substring(0, tick) : name;
    }

    /// <summary><c>http://schemas.datacontract.org/2004/07/{CLR namespace}</c>, or the assembly's <c>[ContractNamespace]</c> for it.</summary>
    private static string GetDefaultNamespace(Type type)
    {
        string clrNamespace = type.Namespace ?? string.Empty;
        foreach (CustomAttributeData data in type.Assembly.GetCustomAttributesData())
        {
            if (data.AttributeType.FullName == AttributeNamespace + ".ContractNamespaceAttribute" &&
                data.ConstructorArguments.Count == 1 && data.ConstructorArguments[0].Value is string contractNamespace)
            {
                foreach (CustomAttributeNamedArgument argument in data.NamedArguments)
                {
                    if (argument.MemberName == "ClrNamespace" && (argument.TypedValue.Value as string ?? string.Empty) == clrNamespace)
                    {
                        return contractNamespace;
                    }
                }
            }
        }

        return DefaultNamespacePrefix + clrNamespace;
    }

    private static Type? GetCollectionItemType(Type type) => type == typeof(string) ? null : XmlTypeNames.GetEnumerableElementType(type);

    private static bool IsDictionaryType(Type type) =>
        typeof(System.Collections.IDictionary).IsAssignableFrom(type) ||
        (type.IsGenericType && type.GetGenericTypeDefinition() is { } definition &&
         (definition == typeof(IDictionary<,>) || definition == typeof(IReadOnlyDictionary<,>) || definition == typeof(Dictionary<,>)));

    private static KeyValuePair<Type, Type>? GetDictionaryTypes(Type type)
    {
        Type? item = GetCollectionItemType(type);
        if (item is { IsGenericType: true } && item.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
        {
            Type[] arguments = item.GetGenericArguments();
            return new KeyValuePair<Type, Type>(arguments[0], arguments[1]);
        }

        return null;
    }
}
