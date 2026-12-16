using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using XmlNext.Text.Xml.Serialization.Converters;

namespace XmlNext.Text.Xml.Serialization.Metadata;

/// <summary>Resolves <see cref="XmlTypeInfo"/> contracts for types. Counterpart of <c>IJsonTypeInfoResolver</c>.</summary>
public interface IXmlTypeInfoResolver
{
    /// <summary>Resolves a contract for <paramref name="type"/>, or returns null if the resolver does not handle it.</summary>
    XmlTypeInfo? GetTypeInfo(Type type, XmlSerializerOptions options);
}

/// <summary>
/// The reflection-based default contract resolver. Counterpart of <c>DefaultJsonTypeInfoResolver</c>.
/// Use <see cref="Modifiers"/> to customize the generated contracts.
/// </summary>
/// <remarks>
/// Reflection only collects <see cref="XmlObjectMetadata"/>; the contract is built from it by the same code that builds
/// source-generated contracts (<see cref="XmlMetadataServices"/>), so both produce identical contracts.
/// </remarks>
public class DefaultXmlTypeInfoResolver : IXmlTypeInfoResolver
{
    private static DefaultXmlTypeInfoResolver? s_instance;
    private readonly ModifierList _modifiers;

    /// <summary>Creates a reflection-based resolver.</summary>
    [RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(XmlSerializer.SerializationRequiresDynamicCodeMessage)]
    public DefaultXmlTypeInfoResolver()
    {
        _modifiers = new ModifierList();
    }

    /// <summary>The resolver used by options without a <see cref="XmlSerializerOptions.TypeInfoResolver"/>.</summary>
    internal static DefaultXmlTypeInfoResolver Instance
    {
        [RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
        [RequiresDynamicCode(XmlSerializer.SerializationRequiresDynamicCodeMessage)]
        get => s_instance ??= new DefaultXmlTypeInfoResolver();
    }

    /// <summary>Gets the list of user-defined callbacks that modify each contract after it is created.</summary>
    public IList<Action<XmlTypeInfo>> Modifiers => _modifiers;

    /// <inheritdoc />
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The constructor is annotated with RequiresUnreferencedCode.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "The constructor is annotated with RequiresDynamicCode.")]
    public virtual XmlTypeInfo GetTypeInfo(Type type, XmlSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(type);

        ArgumentNullException.ThrowIfNull(options);

        _modifiers.IsReadOnly = true;
        XmlTypeInfo typeInfo = XmlTypeInfo.CreateXmlTypeInfo(type, options);

        if (typeInfo.Kind == XmlTypeInfoKind.Object)
        {
            ObjectContractBuilder.Populate(typeInfo, ReflectionMetadata.Create(type, options), options);
        }

        foreach (Action<XmlTypeInfo> modifier in _modifiers)
        {
            modifier(typeInfo);
        }

        return typeInfo;
    }

    XmlTypeInfo? IXmlTypeInfoResolver.GetTypeInfo(Type type, XmlSerializerOptions options) => GetTypeInfo(type, options);

    private sealed class ModifierList : System.Collections.ObjectModel.Collection<Action<XmlTypeInfo>>
    {
        public bool IsReadOnly { get; set; }

        private void Verify()
        {
            if (IsReadOnly)
            {
                throw new InvalidOperationException("Modifiers cannot be changed after the resolver has been used.");
            }
        }

        protected override void InsertItem(int index, Action<XmlTypeInfo> item)
        {
            Verify();
            base.InsertItem(index, item ?? throw new ArgumentNullException(nameof(item)));
        }

        protected override void SetItem(int index, Action<XmlTypeInfo> item)
        {
            Verify();
            base.SetItem(index, item ?? throw new ArgumentNullException(nameof(item)));
        }

        protected override void RemoveItem(int index)
        {
            Verify();
            base.RemoveItem(index);
        }

        protected override void ClearItems()
        {
            Verify();
            base.ClearItems();
        }
    }
}

/// <summary>
/// Builds object contracts from <see cref="XmlObjectMetadata"/>: member selection, the System.Xml.Serialization
/// attribute mapping, construction, polymorphism and callbacks. Shared by reflection and source generation.
/// </summary>
internal static class ObjectContractBuilder
{
    // Message contract members (XmlNext.Text.Xml.Soap's, or WCF's as written or as the generator translates them): public
    // fields count without IncludeFields, as WCF message contracts (and the WCF documentation's) declare their parts as fields.
    internal static readonly HashSet<string> s_messageMemberAttributes = new(StringComparer.Ordinal)
    {
        "XmlNext.Text.Xml.Soap.SoapHeaderAttribute",
        "XmlNext.Text.Xml.Soap.SoapHeaderArrayAttribute",
        "XmlNext.Text.Xml.Soap.SoapBodyAttribute",
        "System.ServiceModel.MessageHeaderAttribute",
        "System.ServiceModel.MessageHeaderArrayAttribute",
        "System.ServiceModel.MessageBodyMemberAttribute",
    };

    // Message contract types (XmlNext.Text.Xml.Soap's, or WCF's), by name: XmlNext.Text.Xml does not reference them.
    private static readonly HashSet<string> s_messageContractAttributes = new(StringComparer.Ordinal)
    {
        "XmlNext.Text.Xml.Soap.SoapMessageContractAttribute",
        "System.ServiceModel.MessageContractAttribute",
    };

    /// <summary>Whether the type's attributes (inherited ones included) make it a message contract.</summary>
    internal static bool IsMessageContractType(Attribute[] typeAttributes)
    {
        foreach (Attribute attribute in typeAttributes)
        {
            if (attribute.GetType().FullName is { } name && s_messageContractAttributes.Contains(name))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a member of a message contract is a header or body part (non-public ones are parts too, as in WCF).</summary>
    internal static bool HasMessageMemberAttribute(MemberInfo member)
    {
        foreach (CustomAttributeData data in member.GetCustomAttributesData())
        {
            if (data.AttributeType.FullName is { } name && s_messageMemberAttributes.Contains(name))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsMessageContractMember(XmlMemberMetadata member)
    {
        foreach (Attribute attribute in member.Attributes)
        {
            if (attribute.GetType().FullName is { } name && s_messageMemberAttributes.Contains(name))
            {
                return true;
            }
        }

        return false;
    }

    public static void Populate(XmlTypeInfo typeInfo, XmlObjectMetadata metadata, XmlSerializerOptions options)
    {
        Type type = typeInfo.Type;

        typeInfo.CreateObject = metadata.CreateObject;
        typeInfo.SerializeHandler = metadata.SerializeHandler;
        typeInfo.SourceMembers = metadata.SerializeHandler is null ? null : metadata.Members;
        typeInfo.ParameterizedConstructor = metadata.CreateObject is null ? metadata.ConstructorInvoker : null;
        typeInfo.ConstructorParameters = typeInfo.ParameterizedConstructor is null ? null : metadata.ConstructorParameters ?? [];
        typeInfo.ConstructorAttributeProvider = metadata.ConstructorAttributeProvider;

        bool creationHandlingSeen = false;
        bool unmappedHandlingSeen = false;
        foreach (Attribute attribute in metadata.TypeAttributes)
        {
            // The first of each kind: the type's own, then its bases' (reflection lists them in that order; so does the generator).
            if (attribute is XmlObjectCreationHandlingAttribute handling && !creationHandlingSeen)
            {
                typeInfo.PreferredPropertyObjectCreationHandling = handling.Handling;
                creationHandlingSeen = true;
            }
            else if (attribute is XmlUnmappedMemberHandlingAttribute unmapped && !unmappedHandlingSeen)
            {
                typeInfo.UnmappedMemberHandling = unmapped.UnmappedMemberHandling;
                unmappedHandlingSeen = true;
            }
        }

        if (metadata.DerivedTypes is { Length: > 0 } derivedTypes)
        {
            var polymorphism = new XmlPolymorphismOptions();
            foreach (Type derived in derivedTypes)
            {
                // DataContractSerializer's xsi:type is the data contract name, in its namespace.
                polymorphism.DerivedTypes.Add(typeInfo.UsesDataContractRules
                    ? new XmlDerivedType(derived, DataContractAttributes.GetTypeName(derived), DataContractAttributes.GetTypeNamespace(derived))
                    : new XmlDerivedType(derived));
            }

            typeInfo.PolymorphismOptions = polymorphism;
        }

        ConfigureCallbacks(typeInfo, type);

        // (A message contract keeps its own layout: its headers and parts are written by XmlNext.Text.Xml.Soap.)
        if (typeInfo.UsesDataContractRules && !IsMessageContractType(metadata.TypeAttributes))
        {
            PopulateDataContract(typeInfo, metadata, options);
            return;
        }

        // XmlSerializer's rules for System.Xml models (types with System.Xml.Serialization attributes), or every type.
        bool systemXml = options.SystemXmlRules || metadata.HasSystemXmlAttributes || SystemXmlAttributes.HasTypeAttributes(type) ||
                         Array.Exists(metadata.Members, m => m.HasSystemXmlAttributes);

        // Members are selected from the most derived type down (so overrides/hiding win) and then emitted base-first,
        // matching XML Schema type extension where base content precedes derived content.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var levels = new List<List<PendingMember>>();
        foreach (XmlMemberMetadata member in metadata.Members)
        {
            while (levels.Count <= member.Level)
            {
                levels.Add(new List<PendingMember>());
            }
        }

        for (int level = 0; level < levels.Count; level++)
        {
            // System.Text.Json's order lists a level's properties before its fields (as reflection does);
            // XmlSerializer's lists the fields first.
            var properties = new List<PendingMember>();
            var fields = new List<PendingMember>();
            foreach (XmlMemberMetadata member in metadata.Members)
            {
                if (member.Level != level || member.IsField || seen.Contains(member.Name))
                {
                    continue;
                }

                // [XmlIncludeMember], or a message contract member: WCF serializes non-public headers and body parts too.
                bool include = member.GetAttribute<XmlIncludeMemberAttribute>() is not null || IsMessageContractMember(member);
                if (!member.IsGetterPublic && !member.IsSetterPublic && !include)
                {
                    continue; // a non-public member must not hide a public base member
                }

                seen.Add(member.Name);
                if (options.IgnoreReadOnlyProperties && !member.IsSetterPublic && !include)
                {
                    continue;
                }

                // XmlSerializer: a public getter and setter, or a getter only for a collection (filled in place).
                if (systemXml && !include &&
                    !(member.HasGetter && member.IsGetterPublic && ((member.HasSetter && member.IsSetterPublic) || IsFillableCollection(member.MemberType))))
                {
                    continue;
                }

                properties.Add(new PendingMember(member,
                    canRead: member.HasGetter && (member.IsGetterPublic || include),
                    canWrite: member.HasSetter && (member.IsSetterPublic || include)));
            }

            foreach (XmlMemberMetadata member in metadata.Members)
            {
                if (member.Level != level || !member.IsField)
                {
                    continue;
                }

                // [XmlIncludeMember], or a message contract member: WCF serializes non-public headers and body parts too.
                bool include = member.GetAttribute<XmlIncludeMemberAttribute>() is not null || IsMessageContractMember(member);
                if (!(member.IsGetterPublic && (options.IncludeFields || systemXml)) && !include)
                {
                    continue;
                }

                if (!seen.Add(member.Name))
                {
                    continue;
                }

                // XmlSerializer ignores read-only fields, except collections, which it fills in place.
                if ((options.IgnoreReadOnlyFields || (systemXml && !IsFillableCollection(member.MemberType))) &&
                    !member.HasSetter && !include)
                {
                    continue;
                }

                fields.Add(new PendingMember(member, canRead: true, canWrite: member.HasSetter));
            }

            if (systemXml)
            {
                levels[level].AddRange(fields);
                levels[level].AddRange(properties);
            }
            else
            {
                levels[level].AddRange(properties);
                levels[level].AddRange(fields);
            }
        }

        for (int i = levels.Count - 1; i >= 0; i--)
        {
            foreach (PendingMember pending in levels[i])
            {
                AddMember(typeInfo, pending.Member, pending.CanRead, pending.CanWrite, options, systemXml);
            }
        }

        ResolveChoiceIdentifiers(typeInfo, metadata);

        if (systemXml)
        {
            ApplySpecifiedMembers(typeInfo, metadata);
        }
    }

    /// <summary>
    /// DataContractSerializer's members (see <see cref="XmlSerializerOptions.DataContractRules"/>): per class, base first, the
    /// <c>[DataMember]</c>s of a <c>[DataContract]</c> class, or the public fields and read/write properties of another class
    /// (with <see cref="XmlSerializerOptions.DataContractRules"/>); ordered by <c>Order</c>, then by name; each in its class's
    /// namespace.
    /// </summary>
    private static void PopulateDataContract(XmlTypeInfo typeInfo, XmlObjectMetadata metadata, XmlSerializerOptions options)
    {
        var levelTypes = new List<Type>();
        for (Type? current = typeInfo.Type; current is not null && current != typeof(object) && current != typeof(ValueType); current = current.BaseType)
        {
            levelTypes.Add(current);
        }

        for (int level = levelTypes.Count - 1; level >= 0; level--)
        {
            Type levelType = levelTypes[level];
            bool isContract = DataContractAttributes.IsDataContract(levelType);
            if (!isContract && !options.DataContractRules)
            {
                continue; // a base class that is not a data contract has no members (DataContractSerializer)
            }

            bool serializable = !isContract && UsesSerializableFields(levelType, typeInfo.Type, options);

            string ns = DataContractAttributes.GetTypeNamespace(levelType);
            var pending = new List<KeyValuePair<string, KeyValuePair<XmlMemberMetadata, DataMemberData?>>>();
            foreach (XmlMemberMetadata member in metadata.Members)
            {
                if (member.Level != level)
                {
                    continue;
                }

                DataMemberData? data = member.GetAttribute<DataMemberData>();
                if (member.MemberType.FullName == ExtensionDataObjectName)
                {
                    continue; // IExtensibleDataObject's ExtensionData: what it would hold is kept by the serializer (below)
                }

                if (serializable && member.ReflectionMember is not null)
                {
                    if (!member.IsField || member.IsNotSerialized || !member.HasSetter)
                    {
                        continue; // [Serializable]: the instance fields, not [NonSerialized] (read-only fields are left out)
                    }
                }
                else if (isContract)
                {
                    if (data is null)
                    {
                        continue;
                    }
                }
                else if (member.GetAttribute<IgnoreDataMemberData>() is not null ||
                         !member.HasGetter || !member.IsGetterPublic || !member.HasSetter || !member.IsSetterPublic)
                {
                    continue; // DataContractSerializer's POCO rules: public fields (not read-only) and public get/set properties
                }

                // A [Serializable] type's field names are encoded before sorting, as DataContractSerializer does
                // (backing fields, <Name>k__BackingField, become _x003C_Name_x003E_k__BackingField).
                pending.Add(new KeyValuePair<string, KeyValuePair<XmlMemberMetadata, DataMemberData?>>(
                    data?.Name ?? (serializable && member.ReflectionMember is not null ? XmlNext.Text.Xml.XmlConvert.EncodeLocalName(member.Name)! : member.Name), new KeyValuePair<XmlMemberMetadata, DataMemberData?>(member, data)));
            }

            // By Order (members without one, -1, first), then by name (ordinal).
            pending.Sort(static (a, b) =>
            {
                int byOrder = (a.Value.Value?.Order ?? -1).CompareTo(b.Value.Value?.Order ?? -1);
                return byOrder != 0 ? byOrder : string.CompareOrdinal(a.Key, b.Key);
            });

            foreach (KeyValuePair<string, KeyValuePair<XmlMemberMetadata, DataMemberData?>> entry in pending)
            {
                AddDataMember(typeInfo, entry.Value.Key, entry.Value.Value, entry.Key, ns, options);
            }
        }

        if (!typeInfo.Type.IsValueType && Implements(typeInfo.Type, ExtensibleDataObjectName))
        {
            AddExtensionData(typeInfo);
        }
    }

    private const string ExtensionDataObjectName = "System.Runtime.Serialization.ExtensionDataObject";
    private const string ExtensibleDataObjectName = "System.Runtime.Serialization.IExtensibleDataObject";

    /// <summary>
    /// Whether a class level follows DataContractSerializer's rule for <c>[Serializable]</c> types (with
    /// <see cref="XmlSerializerOptions.DataContractRules"/>, no <c>[DataContract]</c>, not <c>ISerializable</c>): every
    /// instance field, public or not, by its name.
    /// </summary>
    // The metadata flags of [Serializable] and [NonSerialized] (TypeAttributes.Serializable and FieldAttributes.NotSerialized,
    // marked obsolete with formatter-based serialization on .NET 8+; their values are part of the ECMA-335 metadata format).
    private const TypeAttributes SerializableFlag = (TypeAttributes)0x00002000;
    internal const FieldAttributes NotSerializedFlag = (FieldAttributes)0x00000080;

    internal static bool UsesSerializableFields(Type level, Type type, XmlSerializerOptions options) =>
        options.DataContractRules && (level.Attributes & SerializableFlag) != 0 && !level.IsEnum &&
        !Implements(type, "System.Runtime.Serialization.ISerializable") && DataContractAttributes.GetContract(type) is null;

    /// <summary>Whether a type implements an interface, by name (System.Runtime.Serialization is not loaded for it).</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "Interfaces a type implements are kept with it; only the names are compared.")]
    private static bool Implements(Type type, string interfaceName)
    {
        foreach (Type implemented in type.GetInterfaces())
        {
            if (implemented.FullName == interfaceName)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// IExtensibleDataObject: the elements of a newer version of the contract that no member maps are kept with the object
    /// (in place of its <c>ExtensionDataObject</c>, which only .NET can create) and written back after its members, so a
    /// read and write round-trips them as DataContractSerializer does.
    /// </summary>
    private static void AddExtensionData(XmlTypeInfo typeInfo)
    {
        foreach (XmlPropertyInfo property in typeInfo.Properties)
        {
            if (property.Kind == XmlPropertyKind.AnyElement)
            {
                return;
            }
        }

        XmlPropertyInfo extension = typeInfo.CreateXmlPropertyInfo(typeof(List<Nodes.XmlElementNode>), "<ExtensionData>");
        extension.Kind = XmlPropertyKind.AnyElement;
        extension.AnyElementFilters = [new KeyValuePair<string?, string?>(null, null)];
        extension.Get = ExtensionData.Get;
        extension.Set = ExtensionData.Set;
        typeInfo.Properties.Add(extension);
    }

    private static void AddDataMember(XmlTypeInfo typeInfo, XmlMemberMetadata member, DataMemberData? data, string name, string ns, XmlSerializerOptions options)
    {
        XmlPropertyInfo? property = CreateMemberProperty(
            typeInfo.Type, typeInfo, member, canRead: member.HasGetter, canWrite: member.HasSetter, options, systemXml: false, name, ns);
        if (property is null || property.Kind != XmlPropertyKind.Element)
        {
            return;
        }

        ApplyDataContractRules(property, member.MemberType, data);
        typeInfo.Properties.Add(property);
    }

    /// <summary>
    /// DataContractSerializer's value rules for an element (a data member, or a WCF operation's part in its default format):
    /// null is <c>xsi:nil</c> (unless <c>EmitDefaultValue = false</c>), <c>char</c> and <see cref="DateTimeOffset"/> as it
    /// writes them, collection items named after their type.
    /// </summary>
    internal static void ApplyDataContractRules(XmlPropertyInfo property, Type memberType, DataMemberData? data)
    {
        property.IsNullable = !memberType.IsValueType || Nullable.GetUnderlyingType(memberType) is not null; // null is xsi:nil
        property.IgnoreCondition = data is { EmitDefaultValue: false } ? XmlIgnoreCondition.WhenWritingDefault : XmlIgnoreCondition.Never;
        if (data is { IsRequired: true })
        {
            property.IsRequired = true;
        }

        if (property.CustomConverter is null)
        {
            property.CustomConverter = DataContractConverters.For(memberType);
        }

        if (property.CustomConverter is null && !property.IsInlineCollection && property.ArrayItems is null &&
            GetCollectionElementType(memberType) is { } itemType)
        {
            property.ArrayItems = DataContractItems(memberType, itemType);
        }
    }

    /// <summary>DataContractSerializer's items of a collection: named after their type, in the collection's namespace.</summary>
    internal static XmlItemMapping DataContractItems(Type collectionType, Type itemType)
    {
        string itemName = itemType.IsGenericType && itemType.GetGenericTypeDefinition() == typeof(KeyValuePair<,>)
            ? DataContractAttributes.GetContract(collectionType)?.ItemName ?? "KeyValueOf" + DataContractAttributes.GetTypeName(itemType.GetGenericArguments()[0]) + DataContractAttributes.GetTypeName(itemType.GetGenericArguments()[1])
            : DataContractAttributes.GetItemName(collectionType, itemType);
        var choice = new XmlElementChoice(itemName, DataContractAttributes.GetItemNamespace(collectionType), itemType, null, isNullable: true)
        {
            CustomConverter = DataContractConverters.For(itemType),
        };
        XmlItemMapping? nested = GetCollectionElementType(itemType) is { } nestedItem && !(itemType.IsGenericType && itemType.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
            ? DataContractItems(itemType, nestedItem)
            : null;
        return new XmlItemMapping(new List<XmlElementChoice> { choice }, nested);
    }

    /// <summary>
    /// XmlSerializer's optional-member pattern, honored on types that use System.Xml.Serialization attributes (xsd.exe /
    /// dotnet-svcutil models): a public <c>bool {Member}Specified</c> field or property and a public
    /// <c>bool ShouldSerialize{Member}()</c> method decide whether the member is written; reading the member sets
    /// <c>{Member}Specified</c> to true. The <c>{Member}Specified</c> member itself is not serialized.
    /// </summary>
    private static void ApplySpecifiedMembers(XmlTypeInfo typeInfo, XmlObjectMetadata metadata)
    {
        HashSet<string>? specifiedMembers = null;
        foreach (XmlPropertyInfo property in typeInfo.Properties)
        {
            string name = property.MemberName;
            XmlMemberMetadata? specified = FindMember(metadata.Members, name + "Specified");
            if (specified is not null && (specified.MemberType != typeof(bool) || specified.Getter is null || !specified.IsGetterPublic))
            {
                specified = null;
            }

            Func<object, bool>? shouldSerialize = FindShouldSerialize(metadata, name);
            if (specified is null && shouldSerialize is null)
            {
                continue;
            }

            Func<object, object?>? getSpecified = specified?.Getter;
            Func<object, object?, bool>? previous = property.ShouldSerialize;
            property.ShouldSerialize = (obj, value) =>
                (getSpecified is null || (bool)getSpecified(obj)!) &&
                (shouldSerialize is null || shouldSerialize(obj)) &&
                (previous is null || previous(obj, value));

            if (specified is not null)
            {
                (specifiedMembers ??= new HashSet<string>(StringComparer.Ordinal)).Add(specified.Name);
                if (specified.IsSetterPublic && specified.Setter is { } setSpecified && property.Set is { } set)
                {
                    // Reading the member marks it as specified (this also keeps the member off the typed fast path).
                    property.Set = (obj, value) =>
                    {
                        set(obj, value);
                        setSpecified(obj, true);
                    };
                }
            }
        }

        if (specifiedMembers is not null)
        {
            for (int i = typeInfo.Properties.Count - 1; i >= 0; i--)
            {
                if (specifiedMembers.Contains(typeInfo.Properties[i].MemberName))
                {
                    typeInfo.Properties.RemoveAt(i);
                }
            }
        }
    }

    private static Func<object, bool>? FindShouldSerialize(XmlObjectMetadata metadata, string memberName)
    {
        if (metadata.ShouldSerializeMethods is { } methods)
        {
            foreach (KeyValuePair<string, Func<object, bool>> method in methods)
            {
                if (method.Key == memberName)
                {
                    return method.Value;
                }
            }

            return null;
        }

        return metadata.FindShouldSerialize?.Invoke(memberName);
    }

    private readonly struct PendingMember
    {
        public PendingMember(XmlMemberMetadata member, bool canRead, bool canWrite)
        {
            Member = member;
            CanRead = canRead;
            CanWrite = canWrite;
        }

        public XmlMemberMetadata Member { get; }
        public bool CanRead { get; }
        public bool CanWrite { get; }
    }

    /// <summary>
    /// A collection XmlSerializer fills in place when its property has no setter: not an array, an interface or a read-only
    /// collection type.
    /// </summary>
    private static bool IsFillableCollection(Type type) =>
        !type.IsArray && !type.IsInterface && !type.IsAbstract && type != typeof(string) &&
        (typeof(System.Collections.IList).IsAssignableFrom(type) || ImplementsGenericCollection(type)) &&
        type.Namespace is not ("System.Collections.Immutable" or "System.Collections.Frozen") &&
        !type.Name.StartsWith("ReadOnly", StringComparison.Ordinal);

    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "The interfaces a kept member type implements are kept with it.")]
    private static bool ImplementsGenericCollection(Type type)
    {
        foreach (Type implemented in type.GetInterfaces())
        {
            if (implemented.IsGenericType && implemented.GetGenericTypeDefinition() == typeof(ICollection<>))
            {
                return true;
            }
        }

        return false;
    }

    private static void AddMember(XmlTypeInfo typeInfo, XmlMemberMetadata member, bool canRead, bool canWrite, XmlSerializerOptions options, bool systemXml)
    {
        string defaultName = options.PropertyNamingPolicy?.ConvertName(member.Name) ?? member.Name;
        if (CreateMemberProperty(typeInfo.Type, typeInfo, member, canRead, canWrite, options, systemXml, defaultName, typeInfo.TypeNamespace) is { } property)
        {
            typeInfo.Properties.Add(property);
        }
    }

    /// <summary>
    /// The property of a member, named <paramref name="defaultName"/> in <paramref name="typeNamespace"/> unless its
    /// attributes say otherwise; null for an ignored member. Also used for a member mapped on its own (a SOAP message
    /// part: <see cref="XmlMemberElementMapping"/>), with the part's name and namespace as the defaults. Without
    /// <paramref name="typeInfo"/> (an operation parameter), <paramref name="declaringType"/> gives the <c>[XmlInclude]</c>s.
    /// </summary>
    internal static XmlPropertyInfo? CreateMemberProperty(
        Type declaringType, XmlTypeInfo? typeInfo, XmlMemberMetadata member, bool canRead, bool canWrite, XmlSerializerOptions options, bool systemXml, string defaultName, string? typeNamespace)
    {
        XmlIgnoreAttribute? ignore = member.GetAttribute<XmlIgnoreAttribute>();
        if (ignore is not null && ignore.Condition == XmlIgnoreCondition.Always)
        {
            return null;
        }

        Type memberType = member.MemberType;
        var property = new XmlPropertyInfo(declaringType, memberType, defaultName, options);
        property.DeclaringTypeInfo = typeInfo;
        property.MemberName = member.Name;
        property.InheritanceLevel = member.Level;
        property.AttributeProvider = member.ReflectionMember ?? (ICustomAttributeProvider)new AttributeArrayProvider(member.Attributes);
        property.IgnoreCondition = ignore?.Condition;
        property.IsRequired = member.GetAttribute<XmlRequiredAttribute>() is not null || member.IsRequired;
        property.ChoiceIdentifierMemberName = member.GetAttribute<XmlChoiceIdentifierAttribute>()?.MemberName;
        property.ObjectCreationHandling = member.GetAttribute<XmlObjectCreationHandlingAttribute>()?.Handling;
        if (options.RespectNullableAnnotations && !memberType.IsValueType)
        {
            property.IsGetNullable = member.IsGetNullable;
            property.IsSetNullable = member.IsSetNullable;
        }

        var defaultValue = member.GetAttribute<System.ComponentModel.DefaultValueAttribute>();
        if (defaultValue is not null)
        {
            property.HasDefaultValue = true;
            property.DefaultValue = ConvertDefaultValue(defaultValue.Value, memberType);
        }

        XmlConverterAttribute? converterAttribute = member.GetAttribute<XmlConverterAttribute>();
        if (converterAttribute is not null)
        {
            property.CustomConverter = XmlSerializerOptions.CreateConverterFromAttribute(converterAttribute, memberType, (object?)member.ReflectionMember ?? member.Name);
        }

        XmlAttributeAttribute? xmlAttribute = member.GetAttribute<XmlAttributeAttribute>();
        XmlTextAttribute? xmlText = member.GetAttribute<XmlTextAttribute>();
        XmlAnyElementAttribute[] anyElements = member.GetAttributes<XmlAnyElementAttribute>();
        XmlElementAttribute[] elements = member.GetAttributes<XmlElementAttribute>();

        if (xmlAttribute is not null)
        {
            property.Kind = XmlPropertyKind.Attribute;
            if (xmlAttribute.AttributeName.Length > 0)
            {
                property.Name = xmlAttribute.AttributeName;
            }

            property.Namespace = xmlAttribute.Namespace
                ?? (xmlAttribute.Form == XmlSchemaForm.Qualified ? (typeNamespace ?? string.Empty) : null);
            property.DataType = NullIfEmpty(xmlAttribute.DataType);
        }
        else if (xmlText is not null && anyElements.Length == 0)
        {
            property.Kind = XmlPropertyKind.Text;
            property.DataType = NullIfEmpty(xmlText.DataType);
        }
        else if (anyElements.Length > 0)
        {
            property.Kind = XmlPropertyKind.AnyElement;
            property.CapturesText = xmlText is not null; // [XmlAnyElement][XmlText] XmlNode[]: mixed content in document order
            property.AnyElementFilters = new List<KeyValuePair<string?, string?>>();
            foreach (XmlAnyElementAttribute any in anyElements)
            {
                property.AnyElementFilters.Add(new KeyValuePair<string?, string?>(NullIfEmpty(any.Name), any.Namespace));
                if (any.Order >= 0)
                {
                    property.Order = any.Order;
                }
            }
        }
        else if (member.GetAttribute<XmlAnyAttributeAttribute>() is not null)
        {
            property.Kind = XmlPropertyKind.AnyAttribute;
        }
        else if (member.GetAttribute<XmlNamespaceDeclarationsAttribute>() is not null)
        {
            property.Kind = XmlPropertyKind.NamespaceDeclarations;
        }
        else
        {
            property.Kind = XmlPropertyKind.Element;
            Type? elementType = converterAttribute is null ? GetCollectionElementType(memberType) : null;

            if (elementType is not null && elements.Length > 0)
            {
                // [XmlElement] on a collection: no wrapper element, items are repeated elements.
                property.IsInlineCollection = true;
                property.ElementChoices = BuildElementChoices(elements, elementType, defaultName, typeNamespace);
                property.Name = property.ElementChoices[0].Name;
                SetOrder(property, elements);
            }
            else if (elementType is not null)
            {
                XmlArrayAttribute? array = member.GetAttribute<XmlArrayAttribute>();
                if (array is not null)
                {
                    if (array.ElementName.Length > 0)
                    {
                        property.Name = array.ElementName;
                    }

                    property.Namespace = array.Namespace ?? (array.Form == XmlSchemaForm.Unqualified ? string.Empty : typeNamespace);
                    property.IsNullable = array.IsNullable;
                    if (array.Order >= 0)
                    {
                        property.Order = array.Order;
                    }
                }
                else
                {
                    property.Namespace = typeNamespace;
                }

                XmlArrayItemAttribute[] items = member.GetAttributes<XmlArrayItemAttribute>();
                if (items.Length > 0)
                {
                    property.ArrayItems = BuildItemMapping(items, elementType, level: 0, typeNamespace);
                }
            }
            else
            {
                if (elements.Length > 1 || (elements.Length == 1 && elements[0].Type is not null && elements[0].Type != memberType))
                {
                    property.ElementChoices = BuildElementChoices(elements, memberType, defaultName, typeNamespace);
                    property.Name = property.ElementChoices[0].Name;
                    property.IsNullable = Array.Exists(elements, e => e.IsNullable); // null is written as xsi:nil on the first choice
                    foreach (XmlElementChoice choice in property.ElementChoices)
                    {
                        choice.CustomConverter = property.CustomConverter;
                    }
                }
                else if (elements.Length == 1)
                {
                    XmlElementAttribute element = elements[0];
                    if (element.ElementName.Length > 0)
                    {
                        property.Name = element.ElementName;
                    }

                    property.Namespace = element.Namespace ?? (element.Form == XmlSchemaForm.Unqualified ? string.Empty : typeNamespace);
                    property.DataType = NullIfEmpty(element.DataType);
                    property.IsNullable = element.IsNullable || (systemXml && !element.IsNullableSpecified && IsNullableValueType(memberType));
                }
                else
                {
                    property.Namespace = typeNamespace;
                    property.IsNullable = systemXml && IsNullableValueType(memberType); // XmlSerializer: a null Nullable<T> is xsi:nil
                }

                SetOrder(property, elements);
            }
        }

        if (systemXml)
        {
            ApplySystemXmlRules(declaringType, typeInfo, property, memberType);
        }

        property.ReflectionMember = member.ReflectionMember;
        property.SourceMetadata = member;
        if (canRead && member.Getter is { } getter)
        {
            property.Get = property.ResolverGet = getter;
        }

        if (canWrite && member.Setter is { } setter)
        {
            property.Set = property.ResolverSet = setter;
        }

        return property;
    }

    private static bool IsNullableValueType(Type type) => Nullable.GetUnderlyingType(type) is not null;

    /// <summary>XmlSerializer's value rules for a member of a System.Xml model (see <see cref="XmlSerializerOptions.SystemXmlRules"/>).</summary>
    private static void ApplySystemXmlRules(Type declaringType, XmlTypeInfo? typeInfo, XmlPropertyInfo property, Type memberType)
    {
        if (property.CustomConverter is null && property.ElementChoices is null && !property.IsInlineCollection &&
            property.Kind is XmlPropertyKind.Element or XmlPropertyKind.Attribute or XmlPropertyKind.Text)
        {
            property.CustomConverter = SystemXmlRuleConverters.ForMember(memberType, declaringType, typeInfo); // char as a number, object as XmlNode[]
        }

        if (property.Kind == XmlPropertyKind.Element && !property.IsInlineCollection && IsFillableCollection(memberType))
        {
            property.DefaultObjectCreationHandling = XmlObjectCreationHandling.Populate; // filled in place, as XmlSerializer does
        }
    }

    private static void SetOrder(XmlPropertyInfo property, XmlElementAttribute[] elements)
    {
        foreach (XmlElementAttribute element in elements)
        {
            if (element.Order >= 0)
            {
                property.Order = element.Order;
                return;
            }
        }
    }

    private static List<XmlElementChoice> BuildElementChoices(XmlElementAttribute[] elements, Type valueType, string memberName, string? typeNamespace)
    {
        var choices = new List<XmlElementChoice>();
        foreach (XmlElementAttribute element in elements)
        {
            Type type = element.Type ?? valueType;
            if (!valueType.IsAssignableFrom(type) && valueType != typeof(object))
            {
                throw new InvalidOperationException($"The type '{type}' in [XmlElement] is not assignable to '{valueType}'.");
            }

            // XmlSerializer rule: an unnamed element is named after the member, or after its type when there are several.
            string name = element.ElementName.Length > 0
                ? element.ElementName
                : (elements.Length > 1 && element.Type is not null ? XmlTypeNames.GetTypeName(type) : memberName);
            string? ns = element.Namespace ?? (element.Form == XmlSchemaForm.Unqualified ? string.Empty : typeNamespace);
            choices.Add(new XmlElementChoice(name, ns, type, element.DataType, element.IsNullable));
        }

        return choices;
    }

    private static XmlItemMapping? BuildItemMapping(XmlArrayItemAttribute[] items, Type elementType, int level, string? typeNamespace)
    {
        var choices = new List<XmlElementChoice>();
        foreach (XmlArrayItemAttribute item in items)
        {
            if (item.NestingLevel != level)
            {
                continue;
            }

            Type type = item.Type ?? elementType;
            if (!elementType.IsAssignableFrom(type) && elementType != typeof(object))
            {
                throw new InvalidOperationException($"The type '{type}' in [XmlArrayItem] is not assignable to the item type '{elementType}'.");
            }

            string name = item.ElementName.Length > 0 ? item.ElementName : XmlTypeNames.GetTypeName(type);
            string? ns = item.Namespace ?? (item.Form == XmlSchemaForm.Unqualified ? string.Empty : typeNamespace);
            choices.Add(new XmlElementChoice(name, ns, type, item.DataType, item.IsNullable));
        }

        Type? nestedElementType = GetCollectionElementType(elementType);
        XmlItemMapping? nested = null;
        if (nestedElementType is not null && Array.Exists(items, i => i.NestingLevel > level))
        {
            nested = BuildItemMapping(items, nestedElementType, level + 1, typeNamespace);
        }

        if (choices.Count == 0)
        {
            if (nested is null)
            {
                return null;
            }

            choices.Add(new XmlElementChoice(XmlTypeNames.GetTypeName(elementType), typeNamespace, elementType, null, isNullable: true));
        }

        foreach (XmlElementChoice choice in choices)
        {
            choice.NestedItems = nested;
        }

        return new XmlItemMapping(choices, nested);
    }

    /// <summary>The item type when <paramref name="type"/> is serialized as a collection (byte[] and string are simple values).</summary>
    private static Type? GetCollectionElementType(Type type)
    {
        if (type == typeof(string) || type == typeof(byte[]) || type == typeof(Memory<byte>) || type == typeof(ReadOnlyMemory<byte>))
        {
            return null;
        }

        return XmlTypeNames.GetEnumerableElementType(type);
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;

    private static object? ConvertDefaultValue(object? value, Type memberType)
    {
        if (value is null)
        {
            return null;
        }

        Type target = Nullable.GetUnderlyingType(memberType) ?? memberType;
        if (target.IsInstanceOfType(value))
        {
            return value;
        }

        try
        {
            if (target.IsEnum)
            {
                return value is string s ? Enum.Parse(target, s) : Enum.ToObject(target, value);
            }

            return Convert.ChangeType(value, target, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is InvalidCastException || ex is FormatException || ex is OverflowException || ex is ArgumentException)
        {
            return value;
        }
    }

    private static void ResolveChoiceIdentifiers(XmlTypeInfo typeInfo, XmlObjectMetadata metadata)
    {
        foreach (XmlPropertyInfo property in typeInfo.Properties)
        {
            string? memberName = property.ChoiceIdentifierMemberName;
            if (string.IsNullOrEmpty(memberName))
            {
                continue;
            }

            XmlMemberMetadata? member = FindMember(metadata.AdditionalMembers, memberName!) ?? FindMember(metadata.Members, memberName!);
            if (member is null || member.Getter is null)
            {
                throw new InvalidOperationException($"The [XmlChoiceIdentifier] member '{memberName}' referenced by '{property.MemberName}' was not found on type '{typeInfo.Type}'.");
            }

            Type memberType = member.MemberType;
            Type? enumType = memberType.IsEnum ? memberType : GetCollectionElementType(memberType);
            if (enumType is null || !enumType.IsEnum)
            {
                throw new InvalidOperationException($"The [XmlChoiceIdentifier] member '{memberName}' on type '{typeInfo.Type}' must be an enum or an array/List of an enum.");
            }

            var identifier = typeInfo.CreateXmlPropertyInfo(memberType, memberName!);
            identifier.MemberName = memberName!;
            identifier.Get = member.Getter;
            if (member.HasSetter)
            {
                identifier.Set = member.Setter;
            }

            property.ChoiceIdentifier = identifier;
        }
    }

    /// <summary>The most derived member with the name (lowest level).</summary>
    private static XmlMemberMetadata? FindMember(XmlMemberMetadata[]? members, string name)
    {
        XmlMemberMetadata? found = null;
        if (members is not null)
        {
            foreach (XmlMemberMetadata member in members)
            {
                if (member.Name == name && (found is null || member.Level < found.Level))
                {
                    found = member;
                }
            }
        }

        return found;
    }

    private static void ConfigureCallbacks(XmlTypeInfo typeInfo, Type type)
    {
        if (typeof(IXmlOnSerializing).IsAssignableFrom(type))
        {
            typeInfo.OnSerializing = static obj => ((IXmlOnSerializing)obj).OnSerializing();
        }

        if (typeof(IXmlOnSerialized).IsAssignableFrom(type))
        {
            typeInfo.OnSerialized = static obj => ((IXmlOnSerialized)obj).OnSerialized();
        }

        if (typeof(IXmlOnDeserializing).IsAssignableFrom(type))
        {
            typeInfo.OnDeserializing = static obj => ((IXmlOnDeserializing)obj).OnDeserializing();
        }

        if (typeof(IXmlOnDeserialized).IsAssignableFrom(type))
        {
            typeInfo.OnDeserialized = static obj => ((IXmlOnDeserialized)obj).OnDeserialized();
        }
    }
}

/// <summary>Collects <see cref="XmlObjectMetadata"/> through reflection (the <see cref="DefaultXmlTypeInfoResolver"/> path).</summary>
[RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
[RequiresDynamicCode(XmlSerializer.SerializationRequiresDynamicCodeMessage)]
internal static class ReflectionMetadata
{
    private const BindingFlags DeclaredInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    public static XmlObjectMetadata Create(Type type, XmlSerializerOptions options)
    {
        var metadata = new XmlObjectMetadata
        {
            TypeAttributes = Attribute.GetCustomAttributes(type, inherit: true),
            DerivedTypes = GetDerivedTypes(type),
        };

        ConfigureConstruction(metadata, type, options);
        metadata.FindShouldSerialize = name => FindShouldSerializeMethod(type, name);

        var members = new List<XmlMemberMetadata>();
        // Only a message contract's non-public members are checked for message attributes (no cost for other types).
        bool messageContract = ObjectContractBuilder.IsMessageContractType(metadata.TypeAttributes);
        var choiceTargets = new HashSet<string>(StringComparer.Ordinal);
        int level = 0;
        for (Type? current = type; current is not null && current != typeof(object) && current != typeof(ValueType); current = current.BaseType, level++)
        {
            // A data contract's [DataMember]s may be non-public (DataContractSerializer serializes them); with
            // DataContractSerializer's rules, so are the fields of a [Serializable] class (backing fields included).
            bool dataContract = DataContractAttributes.IsDataContract(current);
            bool serializableFields = !dataContract && ObjectContractBuilder.UsesSerializableFields(current, type, options);
            foreach (PropertyInfo property in current.GetProperties(DeclaredInstance))
            {
                if (property.GetIndexParameters().Length > 0 || (property.GetMethod ?? property.SetMethod)!.IsStatic)
                {
                    continue;
                }

                // A member without a public accessor and without [XmlIncludeMember] can never be selected: skip it before
                // loading its attributes (choice identifier targets are looked up separately below).
                bool publicAccessor = property.GetMethod?.IsPublic == true || property.SetMethod?.IsPublic == true;
                if (!publicAccessor && !property.IsDefined(typeof(XmlIncludeMemberAttribute), inherit: true) &&
                    !(messageContract && ObjectContractBuilder.HasMessageMemberAttribute(property)) &&
                    !(dataContract && HasDataMemberAttribute(property)))
                {
                    continue;
                }

                members.Add(new ReflectionMemberMetadata(property, level, options));
            }

            foreach (FieldInfo field in current.GetFields(DeclaredInstance))
            {
                if (serializableFields && !field.IsStatic)
                {
                    members.Add(new ReflectionMemberMetadata(field, level, options));
                    continue;
                }

                if (field.IsStatic || field.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), inherit: false))
                {
                    continue;
                }

                if (!field.IsPublic && !field.IsDefined(typeof(XmlIncludeMemberAttribute), inherit: true) &&
                    !(messageContract && ObjectContractBuilder.HasMessageMemberAttribute(field)) &&
                    !(dataContract && HasDataMemberAttribute(field)))
                {
                    continue;
                }

                members.Add(new ReflectionMemberMetadata(field, level, options));
            }
        }

        foreach (XmlMemberMetadata member in members)
        {
            if (member.GetAttribute<XmlChoiceIdentifierAttribute>()?.MemberName is { Length: > 0 } target)
            {
                choiceTargets.Add(target);
            }
        }

        metadata.Members = members.ToArray();
        if (choiceTargets.Count > 0)
        {
            // XmlSerializer looks choice identifiers up by name on the type (public or not).
            var additional = new List<XmlMemberMetadata>();
            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (string name in choiceTargets)
            {
                if (type.GetProperty(name, Flags) is { } property)
                {
                    additional.Add(new ReflectionMemberMetadata(property, 0, options));
                }
                else if (type.GetField(name, Flags) is { } field)
                {
                    additional.Add(new ReflectionMemberMetadata(field, 0, options));
                }
            }

            metadata.AdditionalMembers = additional.ToArray();
        }

        return metadata;
    }

    private static bool HasDataMemberAttribute(MemberInfo member)
    {
        foreach (CustomAttributeData data in member.GetCustomAttributesData())
        {
            if (data.AttributeType.FullName == DataContractAttributes.AttributeNamespace + ".DataMemberAttribute")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>A public <c>bool ShouldSerialize{Member}()</c> method, as a delegate, or null.</summary>
    private static Func<object, bool>? FindShouldSerializeMethod(Type type, string memberName)
    {
        MethodInfo? method = type.GetMethod("ShouldSerialize" + memberName, BindingFlags.Instance | BindingFlags.Public, binder: null, Type.EmptyTypes, modifiers: null);
        if (method is null || method.ReturnType != typeof(bool))
        {
            return null;
        }

        try
        {
            ParameterExpression obj = Expression.Parameter(typeof(object), "obj");
            Expression typed = type.IsValueType ? Expression.Unbox(obj, type) : Expression.Convert(obj, type);
            return Expression.Lambda<Func<object, bool>>(Expression.Call(typed, method), obj).Compile();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return obj => (bool)method.Invoke(obj, null)!;
        }
    }

    private static void ConfigureConstruction(XmlObjectMetadata metadata, Type type, XmlSerializerOptions options)
    {
        if (type.IsAbstract || type.IsInterface)
        {
            return;
        }

        const BindingFlags CtorFlags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        ConstructorInfo[] constructors = type.GetConstructors(CtorFlags);

        ConstructorInfo? marked = null;
        foreach (ConstructorInfo ctor in constructors)
        {
            if (ctor.IsDefined(typeof(XmlConstructorAttribute), inherit: false))
            {
                if (marked is not null)
                {
                    throw new InvalidOperationException($"The type '{type}' has more than one constructor annotated with [XmlConstructor].");
                }

                marked = ctor;
            }
        }

        if (marked is not null)
        {
            if (marked.GetParameters().Length == 0)
            {
                metadata.CreateObject = MemberAccessor.CreateConstructor(type, marked);
                metadata.ConstructorAttributeProvider = marked;
            }
            else
            {
                SetParameterizedConstructor(metadata, marked, options);
            }

            return;
        }

        if (type.IsValueType)
        {
            metadata.CreateObject = MemberAccessor.CreateConstructor(type, null);
            return;
        }

        ConstructorInfo? parameterless = type.GetConstructor(Type.EmptyTypes);
        if (parameterless is not null && parameterless.IsPublic)
        {
            metadata.CreateObject = MemberAccessor.CreateConstructor(type, parameterless);
            metadata.ConstructorAttributeProvider = parameterless;
            return;
        }

        ConstructorInfo? single = null;
        int publicCount = 0;
        foreach (ConstructorInfo ctor in constructors)
        {
            if (ctor.IsPublic)
            {
                single = ctor;
                publicCount++;
            }
        }

        if (publicCount == 1)
        {
            SetParameterizedConstructor(metadata, single!, options);
        }
    }

    private static void SetParameterizedConstructor(XmlObjectMetadata metadata, ConstructorInfo ctor, XmlSerializerOptions options)
    {
        ParameterInfo[] parameters = ctor.GetParameters();
        var result = new XmlConstructorParameterMetadata[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
        {
            ParameterInfo parameter = parameters[i];
            result[i] = new XmlConstructorParameterMetadata
            {
                Name = parameter.Name ?? string.Empty,
                ParameterType = parameter.ParameterType,
                IsOptional = parameter.IsOptional,
                DefaultValue = GetParameterDefault(parameter),
                IsNullable = !options.RespectNullableAnnotations || NullableAnnotations.IsParameterNullable(parameter),
                AttributeProvider = parameter,
            };
        }

        metadata.ConstructorAttributeProvider = ctor;
        metadata.ConstructorInvoker = XmlMetadataServices.CreateInvoker(ctor);
        metadata.ConstructorParameters = result;
    }

    private static object? GetParameterDefault(ParameterInfo parameter)
    {
        Type type = parameter.ParameterType;
        if (parameter.HasDefaultValue)
        {
            object? value = parameter.DefaultValue;
            if (value is null || value is DBNull || value == Missing.Value)
            {
                return type.IsValueType && Nullable.GetUnderlyingType(type) is null ? Activator.CreateInstance(type) : null;
            }

            Type target = Nullable.GetUnderlyingType(type) ?? type;
            if (target.IsEnum && value.GetType() != target)
            {
                return Enum.ToObject(target, value);
            }

            return value;
        }

        return type.IsValueType && Nullable.GetUnderlyingType(type) is null ? Activator.CreateInstance(type) : null;
    }

    /// <summary>[XmlInclude] types, transitively (includes on included types and on base types), as XmlSerializer does.</summary>
    private static Type[]? GetDerivedTypes(Type type)
    {
        var included = new List<Type>();
        var queue = new Queue<Type>();
        var visited = new HashSet<Type>();
        for (Type? t = type; t is not null && t != typeof(object); t = t.BaseType)
        {
            queue.Enqueue(t);
        }

        foreach (Type i in type.GetInterfaces())
        {
            queue.Enqueue(i);
        }

        while (queue.Count > 0)
        {
            Type current = queue.Dequeue();
            if (!visited.Add(current))
            {
                continue;
            }

            var includes = new List<Type>();
            foreach (object attribute in current.GetCustomAttributes(typeof(XmlIncludeAttribute), inherit: false))
            {
                if (((XmlIncludeAttribute)attribute).Type is { } own)
                {
                    includes.Add(own);
                }
            }

            includes.AddRange(SystemXmlAttributes.GetIncludedTypes(current)); // System.Xml.Serialization's [XmlInclude]
            includes.AddRange(DataContractAttributes.GetKnownTypes(current)); // DataContractSerializer's [KnownType]
            foreach (Type derived in includes)
            {

                if (derived != type && type.IsAssignableFrom(derived) && !included.Contains(derived))
                {
                    included.Add(derived);
                }

                queue.Enqueue(derived);
            }
        }

        return included.Count == 0 ? null : included.ToArray();
    }

    /// <summary>Member metadata over a <see cref="PropertyInfo"/> or <see cref="FieldInfo"/>; accessors are compiled on first use.</summary>
    [RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(XmlSerializer.SerializationRequiresDynamicCodeMessage)]
    private sealed class ReflectionMemberMetadata : XmlMemberMetadata
    {
        private readonly MemberInfo _member;
        private readonly Type _memberType;
        private Func<object, object?>? _getter;
        private Action<object, object?>? _setter;

        public ReflectionMemberMetadata(PropertyInfo property, int level, XmlSerializerOptions options)
        {
            _member = property;
            _memberType = property.PropertyType;
            MethodInfo? getter = property.GetMethod;
            MethodInfo? setter = property.SetMethod;
            Name = property.Name;
            Level = level;
            HasGetter = getter is not null;
            IsGetterPublic = getter is not null && getter.IsPublic;
            HasSetter = setter is not null;
            IsSetterPublic = setter is not null && setter.IsPublic;
            Initialize(options);
        }

        public ReflectionMemberMetadata(FieldInfo field, int level, XmlSerializerOptions options)
        {
            _member = field;
            _memberType = field.FieldType;
            Name = field.Name;
            IsField = true;
            Level = level;
            HasGetter = true;
            IsGetterPublic = field.IsPublic;
            HasSetter = !field.IsInitOnly;
            IsSetterPublic = field.IsPublic && !field.IsInitOnly;
            IsNotSerialized = (field.Attributes & ObjectContractBuilder.NotSerializedFlag) != 0;
            Initialize(options);
        }

        private void Initialize(XmlSerializerOptions options)
        {
            Attributes = Attribute.GetCustomAttributes(_member, inherit: true);
            foreach (Attribute attribute in Attributes)
            {
                if (attribute.GetType().FullName == "System.Runtime.CompilerServices.RequiredMemberAttribute")
                {
                    IsRequired = true;
                }
            }

            if (options.RespectNullableAnnotations && !_memberType.IsValueType)
            {
                NullableAnnotations.GetMemberNullability(_member, out bool getNullable, out bool setNullable);
                IsGetNullable = getNullable;
                IsSetNullable = setNullable;
            }
        }

        public override Type MemberType => _memberType;

        public override Func<object, object?>? Getter => HasGetter ? _getter ??= MemberAccessor.CreateGetter(_member.DeclaringType!, _member) : null;

        public override Action<object, object?>? Setter => HasSetter ? _setter ??= MemberAccessor.CreateSetter(_member.DeclaringType!, _member) : null;

        internal override MemberInfo? ReflectionMember => _member;

        /// <summary>The typed accessor, compiled over the reflection member.</summary>
        internal override XmlMemberAccessor? CreateAccessor(XmlPropertyInfo property, XmlConverter converter)
        {
            Type accessorType = typeof(XmlMemberAccessor<>).MakeGenericType(property.PropertyType);
            return (XmlMemberAccessor)Activator.CreateInstance(accessorType, property, _member, converter)!;
        }
    }
}

/// <summary>Creates fast member access delegates (compiled expressions with a reflection fallback).</summary>
[RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
[RequiresDynamicCode(XmlSerializer.SerializationRequiresDynamicCodeMessage)]
internal static class MemberAccessor
{
    public static Func<object, object?> CreateGetter(Type declaringType, MemberInfo member)
    {
        try
        {
            ParameterExpression obj = Expression.Parameter(typeof(object), "obj");
            Type ownerType = member.DeclaringType!;
            Expression typed = ownerType.IsValueType ? Expression.Unbox(obj, ownerType) : Expression.Convert(obj, ownerType);
            Expression access = member is PropertyInfo p ? Expression.Property(typed, p) : Expression.Field(typed, (FieldInfo)member);
            return Expression.Lambda<Func<object, object?>>(Expression.Convert(access, typeof(object)), obj).Compile();
        }
        catch (Exception) when (!IsCritical())
        {
            return member is PropertyInfo p ? (o => p.GetValue(o)) : (o => ((FieldInfo)member).GetValue(o));
        }
    }

    public static Action<object, object?> CreateSetter(Type declaringType, MemberInfo member)
    {
        Type ownerType = member.DeclaringType!;
        if (!ownerType.IsValueType)
        {
            try
            {
                ParameterExpression obj = Expression.Parameter(typeof(object), "obj");
                ParameterExpression value = Expression.Parameter(typeof(object), "value");
                Expression typed = Expression.Convert(obj, ownerType);
                Type memberType = member is PropertyInfo pi ? pi.PropertyType : ((FieldInfo)member).FieldType;
                Expression target = member is PropertyInfo p ? Expression.Property(typed, p) : Expression.Field(typed, (FieldInfo)member);
                Expression assign = Expression.Assign(target, Expression.Convert(value, memberType));
                return Expression.Lambda<Action<object, object?>>(assign, obj, value).Compile();
            }
            catch (Exception) when (!IsCritical())
            {
                // fall through to reflection
            }
        }

        // Reflection mutates boxed structs in place, which is what the object converter relies on.
        return member is PropertyInfo prop ? ((o, v) => prop.SetValue(o, v)) : ((o, v) => ((FieldInfo)member).SetValue(o, v));
    }

    public static Func<object> CreateConstructor(Type type, ConstructorInfo? ctor)
    {
        try
        {
            Expression body = ctor is null ? Expression.New(type) : Expression.New(ctor);
            return Expression.Lambda<Func<object>>(Expression.Convert(body, typeof(object))).Compile();
        }
        catch (Exception) when (!IsCritical())
        {
            if (ctor is null)
            {
                return () => Activator.CreateInstance(type)!;
            }

            return () => ctor.Invoke(Array.Empty<object>());
        }
    }

    private static bool IsCritical() => false;
}
