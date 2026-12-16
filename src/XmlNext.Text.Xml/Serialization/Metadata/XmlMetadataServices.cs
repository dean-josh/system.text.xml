using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using XmlNext.Text.Xml.Serialization.Converters;

namespace XmlNext.Text.Xml.Serialization.Metadata;

/// <summary>
/// Describes a property or field of a type for contract creation: its name, type, attributes and accessors.
/// Produced by the source generator (<see cref="XmlMemberMetadata{TValue}"/>) or by reflection, and turned into an
/// <see cref="XmlPropertyInfo"/> by the same rules in both cases. Counterpart of <c>JsonPropertyInfoValues&lt;T&gt;</c>.
/// </summary>
/// <remarks>This type supports the source generator and is not intended to be used directly.</remarks>
public abstract class XmlMemberMetadata
{
    private protected XmlMemberMetadata()
    {
    }

    /// <summary>Gets or sets the CLR member name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets the type of the member.</summary>
    public abstract Type MemberType { get; }

    /// <summary>Gets or sets whether the member is a field (otherwise a property).</summary>
    public bool IsField { get; set; }

    /// <summary>Gets or sets the inheritance level that declares the member: 0 for the type itself, 1 for its base type, ...</summary>
    public int Level { get; set; }

    /// <summary>Gets or sets whether the member can be read (a field, or a property with a getter).</summary>
    public bool HasGetter { get; set; }

    /// <summary>Gets or sets whether the getter (or the field) is public.</summary>
    public bool IsGetterPublic { get; set; }

    /// <summary>Gets or sets whether the member can be written (a non-readonly field, or a property with a setter).</summary>
    public bool HasSetter { get; set; }

    /// <summary>Gets or sets whether the setter (or the field) is public.</summary>
    public bool IsSetterPublic { get; set; }

    /// <summary>Gets or sets whether the member is a C# <c>required</c> member.</summary>
    public bool IsRequired { get; set; }

    /// <summary>Gets or sets whether the getter may return null (from nullable annotations; true when unknown).</summary>
    public bool IsGetNullable { get; set; } = true;

    /// <summary>Whether a field is <c>[NonSerialized]</c> (left out of a <c>[Serializable]</c> type's data contract).</summary>
    internal bool IsNotSerialized { get; set; }

    /// <summary>Gets or sets whether the member accepts null (from nullable annotations; true when unknown).</summary>
    public bool IsSetNullable { get; set; } = true;

    /// <summary>
    /// Gets or sets the attributes of the member, including inherited ones. System.Xml.Serialization attributes are read as
    /// the XmlNext.Text.Xml attributes of the same names.
    /// </summary>
    public Attribute[] Attributes
    {
        get;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            field = DataContractAttributes.Translate(SystemXmlAttributes.Translate(value, out bool found));
            HasSystemXmlAttributes = found;
        }
    } = [];

    /// <summary>Whether <see cref="Attributes"/> had System.Xml.Serialization attributes.</summary>
    internal bool HasSystemXmlAttributes { get; private set; }

    /// <summary>Gets the object-typed getter, or null.</summary>
    public abstract Func<object, object?>? Getter { get; }

    /// <summary>Gets the object-typed setter, or null.</summary>
    public abstract Action<object, object?>? Setter { get; }

    /// <summary>The reflection member, when the metadata was created by reflection.</summary>
    internal virtual MemberInfo? ReflectionMember => null;

    /// <summary>Creates the typed (non-boxing) accessor for a configured property, or null.</summary>
    internal virtual XmlMemberAccessor? CreateAccessor(XmlPropertyInfo property, XmlConverter converter) => null;

    internal T? GetAttribute<T>() where T : Attribute
    {
        foreach (Attribute attribute in Attributes)
        {
            if (attribute is T match)
            {
                return match;
            }
        }

        return null;
    }

    internal T[] GetAttributes<T>() where T : Attribute
    {
        List<T>? result = null;
        foreach (Attribute attribute in Attributes)
        {
            if (attribute is T match)
            {
                (result ??= new List<T>()).Add(match);
            }
        }

        return result?.ToArray() ?? [];
    }
}

/// <summary>Member metadata with typed accessors, as emitted by the source generator (no reflection, no boxing).</summary>
/// <typeparam name="TValue">The member type.</typeparam>
public sealed class XmlMemberMetadata<TValue> : XmlMemberMetadata
{
    private Func<object, object?>? _boxedGetter;
    private Action<object, object?>? _boxedSetter;

    /// <inheritdoc />
    public override Type MemberType => typeof(TValue);

    /// <summary>Gets or sets the typed getter.</summary>
    public Func<object, TValue>? Get { get; set; }

    /// <summary>Gets or sets the typed setter.</summary>
    public Action<object, TValue>? Set { get; set; }

    /// <inheritdoc />
    public override Func<object, object?>? Getter
    {
        get
        {
            if (_boxedGetter is null && Get is { } get)
            {
                _boxedGetter = obj => get(obj);
            }

            return _boxedGetter;
        }
    }

    /// <inheritdoc />
    public override Action<object, object?>? Setter
    {
        get
        {
            if (_boxedSetter is null && Set is { } set)
            {
                _boxedSetter = (obj, value) => set(obj, value is null ? default! : (TValue)value);
            }

            return _boxedSetter;
        }
    }

    internal override XmlMemberAccessor? CreateAccessor(XmlPropertyInfo property, XmlConverter converter)
    {
        // A contract modifier that replaced Get/Set disables the typed path for that direction.
        Func<object, TValue>? get = property.Get is not null && ReferenceEquals(property.Get, property.ResolverGet) ? Get : null;
        Action<object, TValue>? set = property.Set is not null && ReferenceEquals(property.Set, property.ResolverSet) ? Set : null;
        return get is null && set is null ? null : new XmlMemberAccessor<TValue>(property, converter, get, set);
    }
}

/// <summary>Describes a constructor parameter for contract creation.</summary>
/// <remarks>This type supports the source generator and is not intended to be used directly.</remarks>
public sealed class XmlConstructorParameterMetadata
{
    /// <summary>Gets or sets the parameter name (matched to members ignoring case).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the parameter type.</summary>
    public Type ParameterType { get; set; } = typeof(object);

    /// <summary>Gets or sets whether the parameter has a default value (and so is not required).</summary>
    public bool IsOptional { get; set; }

    /// <summary>Gets or sets the value passed when the XML has no value: the declared default, or the type's default.</summary>
    public object? DefaultValue { get; set; }

    /// <summary>Gets or sets whether the parameter accepts null (from nullable annotations; true when unknown).</summary>
    public bool IsNullable { get; set; } = true;

    /// <summary>Gets or sets the parameter's attributes (its <see cref="ParameterInfo"/> by reflection; null from generated code).</summary>
    public ICustomAttributeProvider? AttributeProvider { get; set; }
}

/// <summary>
/// Describes an object type for contract creation: construction, members, polymorphism. Counterpart of
/// <c>JsonObjectInfoValues&lt;T&gt;</c>.
/// </summary>
/// <remarks>This type supports the source generator and is not intended to be used directly.</remarks>
public sealed class XmlObjectMetadata
{
    /// <summary>Gets or sets the parameterless constructor (null when the type is built through <see cref="ConstructorInvoker"/>).</summary>
    public Func<object>? CreateObject { get; set; }

    /// <summary>Gets or sets the parameterized constructor: receives one argument per <see cref="ConstructorParameters"/> entry.</summary>
    public Func<object?[], object>? ConstructorInvoker { get; set; }

    /// <summary>Gets or sets the parameters of <see cref="ConstructorInvoker"/>.</summary>
    public XmlConstructorParameterMetadata[]? ConstructorParameters { get; set; }

    /// <summary>Gets or sets the constructor's attributes (its <see cref="ConstructorInfo"/> by reflection; null from generated code).</summary>
    public ICustomAttributeProvider? ConstructorAttributeProvider { get; set; }

    /// <summary>
    /// Gets or sets every candidate member (the type's own and inherited instance properties and fields, public or not).
    /// Which ones become contract members is decided with the options, exactly as for reflection.
    /// </summary>
    public XmlMemberMetadata[] Members { get; set; } = [];

    /// <summary>Gets or sets members that are only needed as <see cref="XmlChoiceIdentifierAttribute"/> targets.</summary>
    public XmlMemberMetadata[]? AdditionalMembers { get; set; }

    /// <summary>Gets or sets the attributes of the type, including inherited ones (System.Xml.Serialization ones are translated).</summary>
    public Attribute[] TypeAttributes
    {
        get;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            field = SystemXmlAttributes.Translate(value, out bool found);
            HasSystemXmlAttributes = found;
        }
    } = [];

    /// <summary>Whether <see cref="TypeAttributes"/> had System.Xml.Serialization attributes.</summary>
    internal bool HasSystemXmlAttributes { get; private set; }

    /// <summary>
    /// Gets or sets the type's public <c>bool ShouldSerialize{Member}()</c> methods, by member name. They are honored (with
    /// <c>{Member}Specified</c> members) on types that use System.Xml.Serialization attributes, as XmlSerializer does.
    /// </summary>
    public KeyValuePair<string, Func<object, bool>>[]? ShouldSerializeMethods { get; set; }

    /// <summary>Finds a <c>ShouldSerialize{Member}</c> method by member name (reflection path; used when <see cref="ShouldSerializeMethods"/> is null).</summary>
    internal Func<string, Func<object, bool>?>? FindShouldSerialize { get; set; }

    /// <summary>Gets or sets the derived types registered with <see cref="XmlIncludeAttribute"/> (transitively).</summary>
    public Type[]? DerivedTypes { get; set; }

    /// <summary>
    /// Gets or sets the generated serialization code (<see cref="XmlSourceGenerationMode.Serialization"/>): writes the
    /// object's members (between its start and end tags) through an <see cref="XmlObjectWriter"/>. Counterpart of
    /// <c>JsonObjectInfoValues&lt;T&gt;.SerializeHandler</c>.
    /// </summary>
    public Action<Utf8XmlWriter, object, XmlObjectWriter>? SerializeHandler { get; set; }
}

/// <summary>
/// Creates contracts and converters from metadata. Used by source-generated <see cref="XmlSerializerContext"/> classes.
/// Counterpart of <c>JsonMetadataServices</c>.
/// </summary>
/// <remarks>
/// This type supports the source generator and is not intended to be used directly. Every converter is created through a
/// generic method instantiated by the generated code, so nothing is created with <c>MakeGenericType</c> (which Native AOT
/// does not support), and the <c>DynamicallyAccessedMembers</c> annotations keep exactly the members the converters use.
/// </remarks>
public static class XmlMetadataServices
{
    private const DynamicallyAccessedMemberTypes AccessedMembers =
        DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties |
        DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields;

    private const DynamicallyAccessedMemberTypes AccessedConstructors =
        DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors;

    // ------------------------------------------------------------------ contracts

    /// <summary>Creates the contract of an object type from metadata.</summary>
    public static XmlTypeInfo<T> CreateObjectInfo<T>(XmlSerializerOptions options, XmlObjectMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(metadata);

        XmlTypeInfo<T> typeInfo = XmlTypeInfo.CreateXmlTypeInfo<T>(options);
        if (typeInfo.Kind == XmlTypeInfoKind.Object)
        {
            ObjectContractBuilder.Populate(typeInfo, metadata, options);
        }

        return typeInfo;
    }

    /// <summary>
    /// Creates the contract of a type that needs no member metadata (primitives, enums, collections, dictionaries, types with
    /// a converter), or returns null for object types.
    /// </summary>
    public static XmlTypeInfo<T>? CreateValueInfo<T>(XmlSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        XmlTypeInfo<T> typeInfo = XmlTypeInfo.CreateXmlTypeInfo<T>(options);
        return typeInfo.Kind == XmlTypeInfoKind.Object ? null : typeInfo;
    }

    /// <summary>
    /// Creates the contract of a type the context does not list, when it needs no member metadata; null for object types,
    /// and null when reflection-based serialization is disabled (<see cref="XmlSerializer.IsReflectionEnabledByDefault"/>).
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = XmlSerializer.ReflectionGuardJustification)]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = XmlSerializer.ReflectionGuardJustification)]
    public static XmlTypeInfo? CreateValueInfo(Type type, XmlSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(options);

        if (!XmlSerializer.IsReflectionEnabledByDefault)
        {
            return null;
        }

        XmlTypeInfo typeInfo = XmlTypeInfo.CreateXmlTypeInfo(type, options);
        return typeInfo.Kind == XmlTypeInfoKind.Object ? null : typeInfo;
    }

    /// <summary>
    /// Records that <paramref name="collectionType"/> is serialized as a collection of <paramref name="elementType"/>, so contract
    /// creation does not need to inspect its interfaces through reflection.
    /// </summary>
    public static void RegisterCollectionElementType(Type collectionType, Type elementType)
    {
        ArgumentNullException.ThrowIfNull(collectionType);
        ArgumentNullException.ThrowIfNull(elementType);

        XmlTypeNames.RegisterElementType(collectionType, elementType);
    }

    /// <summary>
    /// Records which kinds of attributes source-generated types carry (their own, found at compile time), so contract
    /// creation does not read them through reflection: for each type, the bits 1 (System.Xml.Serialization attributes),
    /// 2 (System.Runtime.Serialization attributes) and 4 (<see cref="XmlTypeAttribute"/> or <see cref="XmlRootAttribute"/>).
    /// </summary>
    public static void RegisterTypeAttributes(Type[] types, byte[] kinds)
    {
        ArgumentNullException.ThrowIfNull(types);
        ArgumentNullException.ThrowIfNull(kinds);
        if (types.Length != kinds.Length)
        {
            throw new ArgumentException("There must be as many kinds as types.", nameof(kinds));
        }

        SystemXmlAttributes.RegisterTypeAttributeKinds(types, kinds);
    }

    // ------------------------------------------------------------------ converters

    /// <summary>The converter of an object type (members from its contract).</summary>
    public static XmlConverter GetObjectConverter<T>() => new ObjectDefaultConverter<T>();

    /// <summary>The converter of an enum (member names, <c>[XmlEnum]</c>, <c>[Flags]</c> lists).</summary>
    public static XmlConverter GetEnumConverter<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields)] T>()
        where T : struct, Enum => new EnumConverter<T>();

    /// <summary>The converter of <see cref="Nullable{T}"/>, over the converter of <typeparamref name="T"/> from <paramref name="options"/>.</summary>
    public static XmlConverter GetNullableConverter<T>(XmlSerializerOptions options) where T : struct
    {
        ArgumentNullException.ThrowIfNull(options);

        return new NullableConverter<T>((XmlConverter<T>)options.GetConverterInternal(typeof(T)));
    }

    /// <summary>The converter of an array or generic collection (one element per item).</summary>
    public static XmlConverter GetEnumerableConverter<[DynamicallyAccessedMembers(EnumerableConverter.CollectionMembers)] TCollection, TElement>() =>
        new EnumerableConverter<TCollection, TElement>();

    /// <summary>The converter of a dictionary (<c>&lt;Item&gt;&lt;Key/&gt;&lt;Value/&gt;&lt;/Item&gt;</c> entries).</summary>
    public static XmlConverter GetDictionaryConverter<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TDictionary, TKey, TValue>()
        where TKey : notnull => new DictionaryConverter<TDictionary, TKey, TValue>();

    /// <summary>The converter of an <see cref="IAsyncEnumerable{T}"/> (written item by item by the asynchronous methods; read buffered).</summary>
    public static XmlConverter GetAsyncEnumerableConverter<TAsyncEnumerable, TElement>()
        where TAsyncEnumerable : IAsyncEnumerable<TElement> => new AsyncEnumerableConverter<TAsyncEnumerable, TElement>();

    /// <summary>The converter of a non-generic collection (<c>ArrayList</c>, <c>IList</c>, <c>Queue</c>, ...; the items are objects).</summary>
    public static XmlConverter GetNonGenericCollectionConverter<[DynamicallyAccessedMembers(EnumerableConverter.CollectionMembers)] TCollection>()
        where TCollection : System.Collections.IEnumerable => new NonGenericCollectionConverter<TCollection>();

    /// <summary>The converter of a non-generic dictionary (<c>Hashtable</c>, <c>IDictionary</c>, ...; keys and values are objects).</summary>
    public static XmlConverter GetNonGenericDictionaryConverter<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TDictionary>()
        where TDictionary : System.Collections.IDictionary => new NonGenericDictionaryConverter<TDictionary>();

    /// <summary>The converter of <see cref="Memory{T}"/> (an array of <typeparamref name="T"/>; <c>Memory&lt;byte&gt;</c> needs none: base64).</summary>
    public static XmlConverter GetMemoryConverter<T>() => new MemoryConverter<T>();

    /// <summary>The converter of <see cref="ReadOnlyMemory{T}"/> (an array of <typeparamref name="T"/>).</summary>
    public static XmlConverter GetReadOnlyMemoryConverter<T>() => new ReadOnlyMemoryConverter<T>();

    /// <summary>The converter of <see cref="KeyValuePair{TKey, TValue}"/>.</summary>
    public static XmlConverter GetKeyValuePairConverter<TKey, TValue>() => new KeyValuePairConverter<TKey, TValue>();

    /// <summary>The bridge converter of a <see cref="System.Xml.Serialization.IXmlSerializable"/> type.</summary>
    /// <typeparam name="T">A type that implements <see cref="System.Xml.Serialization.IXmlSerializable"/>.</typeparam>
    /// <remarks>
    /// <typeparamref name="T"/> has no <c>IXmlSerializable</c> constraint, so that loading this class does not load
    /// System.Private.Xml; it is checked when the converter is created.
    /// </remarks>
    /// <exception cref="ArgumentException"><typeparamref name="T"/> does not implement <c>IXmlSerializable</c>.</exception>
    public static XmlConverter GetXmlSerializableConverter<[DynamicallyAccessedMembers(XmlSerializableConverter.Constructors)] T>()
    {
        XmlSerializableConverter.EnsureXmlSerializable(typeof(T));
        return new XmlSerializableConverter<T>();
    }

    // ------------------------------------------------------------------ members the generated code cannot access

    /// <summary>A getter for a member the generated code cannot access directly (non-public, or on a generic type).</summary>
    public static Func<object, TValue> CreateReflectionGetter<TValue>([DynamicallyAccessedMembers(AccessedMembers)] Type declaringType, string memberName)
    {
        ArgumentNullException.ThrowIfNull(declaringType);
        ArgumentNullException.ThrowIfNull(memberName);

        MemberInfo member = FindMember(declaringType, memberName);
        if (UseCompiledAccessors)
        {
            Func<object, object?> compiled = CompileGetter(declaringType, member);
            return obj => (TValue)compiled(obj)!;
        }

        return member is PropertyInfo property
            ? obj => (TValue)property.GetValue(obj, InvokeFlags, null, null, null)!
            : obj => (TValue)((FieldInfo)member).GetValue(obj)!;
    }

    /// <summary>A setter for a member the generated code cannot access directly (non-public, init-only, or on a generic type).</summary>
    public static Action<object, TValue> CreateReflectionSetter<TValue>([DynamicallyAccessedMembers(AccessedMembers)] Type declaringType, string memberName)
    {
        ArgumentNullException.ThrowIfNull(declaringType);
        ArgumentNullException.ThrowIfNull(memberName);

        MemberInfo member = FindMember(declaringType, memberName);
        if (UseCompiledAccessors)
        {
            Action<object, object?> compiled = CompileSetter(declaringType, member);
            return (obj, value) => compiled(obj, value);
        }

        // Reflection mutates boxed structs in place, which is what the object converter relies on.
        return member is PropertyInfo property
            ? (obj, value) => property.SetValue(obj, value, InvokeFlags, null, null, null)
            : (obj, value) => ((FieldInfo)member).SetValue(obj, value);
    }

    /// <summary>A parameterless constructor the generated code cannot call directly (non-public, or required members).</summary>
    public static Func<object> CreateReflectionConstructor([DynamicallyAccessedMembers(AccessedConstructors)] Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        ConstructorInfo? ctor = type.GetConstructor(Flags, null, Type.EmptyTypes, null);
        if (UseCompiledAccessors)
        {
            return CompileConstructor(type, ctor);
        }

        if (ctor is null)
        {
            // A struct without an explicit parameterless constructor.
            return () => Activator.CreateInstance(type)!;
        }

        return () => ctor.Invoke(InvokeFlags, null, null, null);
    }

    /// <summary>A parameterized constructor the generated code cannot call directly.</summary>
    public static Func<object?[], object> CreateReflectionConstructor([DynamicallyAccessedMembers(AccessedConstructors)] Type type, Type[] parameterTypes)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(parameterTypes);

        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        ConstructorInfo ctor = type.GetConstructor(Flags, null, parameterTypes, null)
            ?? throw new InvalidOperationException($"The constructor of '{type}' was not found.");
        return CreateInvoker(ctor);
    }

    /// <summary>Invokes <paramref name="ctor"/>, reporting an exception it throws as an <see cref="XmlException"/>.</summary>
    internal static Func<object?[], object> CreateInvoker(ConstructorInfo ctor) => args =>
    {
        try
        {
            return ctor.Invoke(args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw new XmlException($"The constructor of type '{ctor.DeclaringType}' threw an exception: {ex.InnerException.Message}", ex.InnerException);
        }
    };

    /// <summary>Exceptions thrown by user code propagate as they are (as from compiled or generated accessors), not wrapped.</summary>
    private const BindingFlags InvokeFlags =
#if NET
        BindingFlags.DoNotWrapExceptions;
#else
        BindingFlags.Default;
#endif

    /// <summary>Compiled expressions are faster than reflection calls, but need dynamic code (not available with Native AOT).</summary>
    private static bool UseCompiledAccessors =>
#if NET
        System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeCompiled && XmlSerializer.IsReflectionEnabledByDefault;
#else
        true;
#endif

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The member was found on a type annotated with DynamicallyAccessedMembers; only used when dynamic code is compiled.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Only used when dynamic code is compiled (RuntimeFeature.IsDynamicCodeCompiled).")]
    private static Func<object, object?> CompileGetter(Type declaringType, MemberInfo member) => MemberAccessor.CreateGetter(declaringType, member);

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The member was found on a type annotated with DynamicallyAccessedMembers; only used when dynamic code is compiled.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Only used when dynamic code is compiled (RuntimeFeature.IsDynamicCodeCompiled).")]
    private static Action<object, object?> CompileSetter(Type declaringType, MemberInfo member) => MemberAccessor.CreateSetter(declaringType, member);

    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The constructor was found on a type annotated with DynamicallyAccessedMembers; only used when dynamic code is compiled.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Only used when dynamic code is compiled (RuntimeFeature.IsDynamicCodeCompiled).")]
    private static Func<object> CompileConstructor(Type type, ConstructorInfo? ctor) => MemberAccessor.CreateConstructor(type, ctor);

    /// <summary>The member declared by <paramref name="type"/> itself (the generator passes the declaring type).</summary>
    private static MemberInfo FindMember([DynamicallyAccessedMembers(AccessedMembers)] Type type, string name)
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        return (MemberInfo?)type.GetProperty(name, Flags) ?? type.GetField(name, Flags)
            ?? throw new InvalidOperationException($"The member '{name}' was not found on '{type}'.");
    }
}

/// <summary>Exposes an attribute array as an <see cref="ICustomAttributeProvider"/> (for <see cref="XmlPropertyInfo.AttributeProvider"/>).</summary>
internal sealed class AttributeArrayProvider(Attribute[] attributes) : ICustomAttributeProvider
{
    public object[] GetCustomAttributes(bool inherit) => (object[])attributes.Clone();

    public object[] GetCustomAttributes(Type attributeType, bool inherit)
    {
        var result = new List<object>();
        foreach (Attribute attribute in attributes)
        {
            if (attributeType.IsInstanceOfType(attribute))
            {
                result.Add(attribute);
            }
        }

        return result.ToArray();
    }

    public bool IsDefined(Type attributeType, bool inherit)
    {
        foreach (Attribute attribute in attributes)
        {
            if (attributeType.IsInstanceOfType(attribute))
            {
                return true;
            }
        }

        return false;
    }
}
