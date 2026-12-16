using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml.Serialization.Converters;

/// <summary>Resolves the built-in converter for a type.</summary>
internal static class DefaultConverters
{
    private static readonly Dictionary<Type, XmlConverter> s_simpleConverters = new Dictionary<Type, XmlConverter>
    {
        [typeof(bool)] = new BooleanConverter(),
        [typeof(byte)] = new ByteConverter(),
        [typeof(sbyte)] = new SByteConverter(),
        [typeof(short)] = new Int16Converter(),
        [typeof(ushort)] = new UInt16Converter(),
        [typeof(int)] = new Int32Converter(),
        [typeof(uint)] = new UInt32Converter(),
        [typeof(long)] = new Int64Converter(),
        [typeof(ulong)] = new UInt64Converter(),
        [typeof(float)] = new SingleConverter(),
        [typeof(double)] = new DoubleConverter(),
        [typeof(decimal)] = new DecimalConverter(),
        [typeof(char)] = new CharConverter(),
        [typeof(string)] = new StringConverter(),
        [typeof(Guid)] = new GuidConverter(),
        [typeof(DateTime)] = new DateTimeConverter(),
        [typeof(DateTimeOffset)] = new DateTimeOffsetConverter(),
        [typeof(TimeSpan)] = new TimeSpanConverter(),
        [typeof(byte[])] = new ByteArrayConverter(),
        [typeof(Memory<byte>)] = new ByteMemoryConverter(),
        [typeof(ReadOnlyMemory<byte>)] = new ByteReadOnlyMemoryConverter(),
        [typeof(Version)] = new VersionConverter(),
        [typeof(object)] = new ObjectConverter(),
        [typeof(XmlElement)] = new XmlElementConverter(),
        [typeof(XmlElementNode)] = new XmlElementNodeConverter(),
        [typeof(XmlNode)] = new XmlNodeConverter(),
#if NET
        [typeof(DateOnly)] = new DateOnlyConverter(),
        [typeof(TimeOnly)] = new TimeOnlyConverter(),
        [typeof(Half)] = new HalfConverter(),
        [typeof(Int128)] = new Int128Converter(),
        [typeof(UInt128)] = new UInt128Converter(),
#endif
    };

    // Checked by name, so System.Private.Xml is only loaded for types that implement System.Xml's IXmlSerializable.
    [UnconditionalSuppressMessage("Trimming", "IL2070", Justification = "The interfaces a kept type implements are kept with it; only IXmlSerializable is looked for.")]
    private static bool ImplementsXmlSerializable(Type type)
    {
        foreach (Type implemented in type.GetInterfaces())
        {
            if (implemented.Name == "IXmlSerializable" && implemented.Namespace == "System.Xml.Serialization")
            {
                return true;
            }
        }

        return false;
    }

    [RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(XmlSerializer.SerializationRequiresDynamicCodeMessage)]
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static XmlConverter CreateXmlSerializable(Type type) => Create(typeof(XmlSerializableConverter<>).MakeGenericType(type));

    /// <summary>The converter of a built-in simple type (no generic instantiation needed), or null.</summary>
    public static XmlConverter? TryGetSimple(Type type) =>
        s_simpleConverters.TryGetValue(type, out XmlConverter? simple) ? simple : OptionalTypes.TryGetConverter(type);

    /// <summary>
    /// The converter for <paramref name="type"/> when neither the options nor a source-generated context supply one. Built-in
    /// simple types always work; other types need reflection (<see cref="XmlSerializer.IsReflectionEnabledByDefault"/>).
    /// </summary>
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = XmlSerializer.ReflectionGuardJustification)]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = XmlSerializer.ReflectionGuardJustification)]
    public static XmlConverter Resolve(Type type, XmlSerializerOptions options)
    {
        if (TryGetSimple(type) is { } simple)
        {
            return simple;
        }

        if (!XmlSerializer.IsReflectionEnabledByDefault)
        {
            throw new NotSupportedException(
                $"No converter is available for type '{type}'. Reflection-based serialization is disabled " +
                "(XmlSerializer.IsReflectionEnabledByDefault is false): add the type to the source-generated XmlSerializerContext " +
                "with [XmlSerializable(typeof(...))], or register a converter in XmlSerializerOptions.Converters. The context must be " +
                "the options' TypeInfoResolver (directly, or through XmlTypeInfoResolver.Combine / WithAddedModifier / " +
                "TypeInfoResolverChain); a custom resolver that wraps a context does not supply its converters.");
        }

        return ResolveDynamic(type, options);
    }

    /// <summary>Creates the generic converter for <paramref name="type"/> with <c>MakeGenericType</c>.</summary>
    [RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(XmlSerializer.SerializationRequiresDynamicCodeMessage)]
    private static XmlConverter ResolveDynamic(Type type, XmlSerializerOptions options)
    {
        if (type.IsPointer || type.IsByRef || type.ContainsGenericParameters)
        {
            throw new NotSupportedException($"The type '{type}' is not supported.");
        }

        Type? nullableUnderlying = Nullable.GetUnderlyingType(type);
        if (nullableUnderlying is not null)
        {
            XmlConverter inner = options.GetConverterInternal(nullableUnderlying);
            return Create(typeof(NullableConverter<>).MakeGenericType(nullableUnderlying), inner);
        }

        if (type.IsEnum)
        {
            return Create(typeof(EnumConverter<>).MakeGenericType(type));
        }

        if (typeof(Delegate).IsAssignableFrom(type) || typeof(Type).IsAssignableFrom(type) ||
            typeof(System.Reflection.MemberInfo).IsAssignableFrom(type) || type == typeof(IntPtr) || type == typeof(UIntPtr))
        {
            throw new NotSupportedException($"Serialization and deserialization of '{type}' instances is not supported.");
        }

        // Existing System.Xml IXmlSerializable implementations take precedence, as in XmlSerializer.
        if (!type.IsAbstract && !type.IsInterface && ImplementsXmlSerializable(type))
        {
            return CreateXmlSerializable(type);
        }

        if (type.IsArray)
        {
            if (type.GetArrayRank() != 1)
            {
                throw new NotSupportedException($"Multi-dimensional arrays ('{type}') are not supported.");
            }

            Type element = type.GetElementType()!;
            return Create(typeof(EnumerableConverter<,>).MakeGenericType(type, element));
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
        {
            return Create(typeof(KeyValuePairConverter<,>).MakeGenericType(type.GetGenericArguments()));
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Memory<>))
        {
            return Create(typeof(MemoryConverter<>).MakeGenericType(type.GetGenericArguments()));
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ReadOnlyMemory<>))
        {
            return Create(typeof(ReadOnlyMemoryConverter<>).MakeGenericType(type.GetGenericArguments()));
        }

        Type? dictionaryInterface = FindGenericInterface(type, typeof(IDictionary<,>)) ?? FindGenericInterface(type, typeof(IReadOnlyDictionary<,>));
        if (dictionaryInterface is not null)
        {
            Type[] args = dictionaryInterface.GetGenericArguments();
            return Create(typeof(DictionaryConverter<,,>).MakeGenericType(type, args[0], args[1]));
        }

        Type? enumerableInterface = FindGenericInterface(type, typeof(IEnumerable<>));
        if (enumerableInterface is not null)
        {
            Type element = enumerableInterface.GetGenericArguments()[0];
            return Create(typeof(EnumerableConverter<,>).MakeGenericType(type, element));
        }

        Type? asyncEnumerableInterface = FindGenericInterface(type, typeof(IAsyncEnumerable<>));
        if (asyncEnumerableInterface is not null)
        {
            Type element = asyncEnumerableInterface.GetGenericArguments()[0];
            return Create(typeof(AsyncEnumerableConverter<,>).MakeGenericType(type, element));
        }

        // Non-generic collections hold objects, as in XmlSerializer.
        if (typeof(System.Collections.IDictionary).IsAssignableFrom(type))
        {
            return Create(typeof(NonGenericDictionaryConverter<>).MakeGenericType(type));
        }

        if (typeof(System.Collections.IEnumerable).IsAssignableFrom(type))
        {
            return Create(typeof(NonGenericCollectionConverter<>).MakeGenericType(type));
        }

        return Create(typeof(ObjectDefaultConverter<>).MakeGenericType(type));
    }

    [RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
    private static Type? FindGenericInterface(Type type, Type genericDefinition)
    {
        if (type.IsGenericType && type.GetGenericTypeDefinition() == genericDefinition)
        {
            return type;
        }

        foreach (Type i in type.GetInterfaces())
        {
            if (i.IsGenericType && i.GetGenericTypeDefinition() == genericDefinition)
            {
                return i;
            }
        }

        return null;
    }

    [RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
    private static XmlConverter Create(Type converterType, params object?[] args) =>
        (XmlConverter)Activator.CreateInstance(converterType, args)!;
}
