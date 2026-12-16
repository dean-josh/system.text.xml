using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using System.Reflection;
using XmlNext.Text.Xml.Serialization.Converters;

namespace XmlNext.Text.Xml.Serialization.Metadata;

/// <summary>
/// Typed fast path for a simple element or attribute member (counterpart of STJ's <c>JsonPropertyInfo&lt;T&gt;</c>):
/// typed getter/setter delegates plus the typed converter, so values are read and written without boxing.
/// </summary>
/// <remarks>
/// Used only when the member is a plain element (no choices, inline collection or choice identifier) or an attribute
/// without a namespace, its declaring type is a class, its converter is an <see cref="XmlConverter{T}"/> of the member
/// type, and <see cref="XmlPropertyInfo.Get"/> / <see cref="XmlPropertyInfo.Set"/> are still the resolver's delegates.
/// If a contract modifier replaces them, the member falls back to the object-based path, so modifiers keep working.
/// </remarks>
internal abstract class XmlMemberAccessor
{
    /// <summary>True when values can be read through the typed getter.</summary>
    public abstract bool CanGet { get; }

    /// <summary>True when values can be assigned through the typed setter.</summary>
    public abstract bool CanSet { get; }

    /// <summary>Writes the member as an element (or skips / writes nil, as <see cref="XmlPropertyInfo.ShouldSkip"/> would).</summary>
    public abstract void WriteElement(Utf8XmlWriter writer, object owner, XmlPropertyInfo property, XmlSerializerOptions options);

    /// <summary>Writes the member as an attribute of the current start tag (null values are omitted).</summary>
    public abstract void WriteAttribute(Utf8XmlWriter writer, object owner, XmlPropertyInfo property, XmlSerializerOptions options);

    /// <summary>Reads the element the reader is positioned on and assigns it to the member.</summary>
    public abstract void ReadElement(ref Utf8XmlReader reader, object owner, XmlPropertyInfo property, XmlSerializerOptions options);

    /// <summary>Reads the current attribute token and assigns it to the member.</summary>
    public abstract void ReadAttribute(ref Utf8XmlReader reader, object owner, XmlPropertyInfo property, XmlSerializerOptions options);

    /// <summary>Creates the typed accessor for <paramref name="property"/>, or returns null when it is not eligible.</summary>
    public static XmlMemberAccessor? TryCreate(XmlPropertyInfo property)
    {
        MemberInfo? member = property.ReflectionMember;
        XmlMemberMetadata? metadata = property.SourceMetadata;
        if (property.DeclaringType.IsValueType || (member is null && metadata is null) || member?.DeclaringType?.IsValueType == true)
        {
            return null;
        }

        switch (property.Kind)
        {
            case XmlPropertyKind.Element when property.ElementChoices is null && !property.IsInlineCollection && property.ChoiceIdentifier is null:
            case XmlPropertyKind.Attribute when string.IsNullOrEmpty(property.Namespace):
                break;
            default:
                return null;
        }

        try
        {
            // An invalid member (e.g. a complex type as an attribute) reports its error on the object-based path,
            // at the same point as before.
            XmlConverter converter = property.EffectiveConverter;
            if (converter.Type != property.PropertyType)
            {
                return null;
            }

            // Source-generated metadata carries typed delegates (no reflection, no MakeGenericType); reflection metadata
            // compiles them. A property created by hand (no metadata) keeps the object-based path.
            XmlMemberAccessor? accessor = metadata?.CreateAccessor(property, converter);
            return accessor is { CanGet: true } or { CanSet: true } ? accessor : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or InvalidOperationException or TargetInvocationException)
        {
            return null; // e.g. pointer or by-ref-like member types: keep the object-based path
        }
    }
}

internal sealed class XmlMemberAccessor<TValue> : XmlMemberAccessor
{
    private readonly XmlConverter<TValue> _converter;
    private readonly bool _builtIn; // the library's own converter of a common simple type: written with the writer's methods
    private readonly Func<object, TValue>? _get;
    private readonly Action<object, TValue>? _set;

    /// <summary>Typed accessor over source-generated delegates.</summary>
    public XmlMemberAccessor(XmlPropertyInfo property, XmlConverter converter, Func<object, TValue>? get, Action<object, TValue>? set)
    {
        _ = property;
        _converter = (XmlConverter<TValue>)converter;
        _builtIn = IsBuiltIn(converter);
        _get = get;
        _set = set;
    }

    /// <summary>Typed accessor over compiled reflection access (the <see cref="DefaultXmlTypeInfoResolver"/> path).</summary>
    [RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(XmlSerializer.SerializationRequiresDynamicCodeMessage)]
    public XmlMemberAccessor(XmlPropertyInfo property, MemberInfo member, XmlConverter converter)
    {
        _converter = (XmlConverter<TValue>)converter;
        _builtIn = IsBuiltIn(converter);
        if (property.Get is not null && ReferenceEquals(property.Get, property.ResolverGet))
        {
            _get = CreateGetter(member);
        }

        if (property.Set is not null && ReferenceEquals(property.Set, property.ResolverSet))
        {
            _set = CreateSetter(member);
        }
    }

    public override bool CanGet => _get is not null;

    public override bool CanSet => _set is not null;

    public override void WriteElement(Utf8XmlWriter writer, object owner, XmlPropertyInfo property, XmlSerializerOptions options)
    {
        if (property.IgnoreCondition == XmlIgnoreCondition.Always)
        {
            return;
        }

        WriteElementValue(writer, _get!(owner), property, options);
    }

    /// <summary>
    /// Writes <paramref name="value"/>, the member's value, as <see cref="WriteElement"/> does (the member is not ignored
    /// always). Generated fast paths read the value themselves and call this.
    /// </summary>
    public void WriteElementValue(Utf8XmlWriter writer, TValue value, XmlPropertyInfo property, XmlSerializerOptions options)
    {
        if (value is null)
        {
            if (property.DisallowsNullOnWrite)
            {
                throw property.NullOnWrite();
            }

            if (property.ShouldSkipNull())
            {
                return;
            }

            XmlConverter.WriteStartElement(writer, property.EncodedName, property.Namespace);
            XmlConverter.WriteNil(writer);
            writer.WriteEndElement();
            return;
        }

        if (property.SkipsTypeDefault && EqualityComparer<TValue>.Default.Equals(value, default!))
        {
            return;
        }

        XmlConverter.WriteStartElement(writer, property.EncodedName, property.Namespace);
        if (!_builtIn || !TryWriteBuiltIn(writer, value, options))
        {
            _converter.WriteCore(writer, value, options);
        }

        writer.WriteEndElement();
    }

    /// <summary>The built-in converters whose output is exactly that of the writer's value methods.</summary>
    private static bool IsBuiltIn(XmlConverter converter) =>
        converter is StringConverter or Int32Converter or Int64Converter or UInt32Converter or UInt64Converter or DecimalConverter or
            DoubleConverter or SingleConverter or BooleanConverter or DateTimeConverter or DateTimeOffsetConverter or GuidConverter;

    /// <summary>
    /// Writes a value of a common simple type straight to the writer, as its built-in converter would (the same formatting,
    /// without the converter's virtual calls). The type tests are constants in each value-type instantiation.
    /// </summary>
    private static bool TryWriteBuiltIn(Utf8XmlWriter writer, TValue value, XmlSerializerOptions options)
    {
        XmlConverter.CheckDepth(writer, options); // as XmlConverter<T>.WriteCore
        if (typeof(TValue) == typeof(int))
        {
            writer.WriteNumberValue((int)(object)value!);
        }
        else if (typeof(TValue) == typeof(long))
        {
            writer.WriteNumberValue((long)(object)value!);
        }
        else if (typeof(TValue) == typeof(decimal))
        {
            writer.WriteNumberValue((decimal)(object)value!);
        }
        else if (typeof(TValue) == typeof(double))
        {
            writer.WriteNumberValue((double)(object)value!);
        }
        else if (typeof(TValue) == typeof(float))
        {
            writer.WriteNumberValue((float)(object)value!);
        }
        else if (typeof(TValue) == typeof(uint))
        {
            writer.WriteNumberValue((uint)(object)value!);
        }
        else if (typeof(TValue) == typeof(ulong))
        {
            writer.WriteNumberValue((ulong)(object)value!);
        }
        else if (typeof(TValue) == typeof(bool))
        {
            writer.WriteBooleanValue((bool)(object)value!);
        }
        else if (typeof(TValue) == typeof(DateTime))
        {
            writer.WriteStringValue((DateTime)(object)value!);
        }
        else if (typeof(TValue) == typeof(DateTimeOffset))
        {
            writer.WriteStringValue((DateTimeOffset)(object)value!);
        }
        else if (typeof(TValue) == typeof(Guid))
        {
            writer.WriteStringValue((Guid)(object)value!);
        }
        else if (typeof(TValue) == typeof(string))
        {
            writer.WriteStringValue(((string)(object)value!).AsSpan());
        }
        else
        {
            return false;
        }

        return true;
    }

    public override void WriteAttribute(Utf8XmlWriter writer, object owner, XmlPropertyInfo property, XmlSerializerOptions options)
    {
        if (property.IgnoreCondition == XmlIgnoreCondition.Always)
        {
            return;
        }

        WriteAttributeValue(writer, _get!(owner), property, options);
    }

    /// <summary>Writes <paramref name="value"/>, the member's value, as <see cref="WriteAttribute"/> does (the member is not ignored always).</summary>
    public void WriteAttributeValue(Utf8XmlWriter writer, TValue value, XmlPropertyInfo property, XmlSerializerOptions options)
    {
        if (value is null && property.DisallowsNullOnWrite)
        {
            throw property.NullOnWrite();
        }

        if (value is null || (property.SkipsTypeDefault && EqualityComparer<TValue>.Default.Equals(value, default!)))
        {
            return;
        }

        _converter.WriteAsAttribute(writer, property.EncodedName, value, options);
    }

    public override void ReadElement(ref Utf8XmlReader reader, object owner, XmlPropertyInfo property, XmlSerializerOptions options)
    {
        // xsi:nil on a non-nullable value type keeps the member's current value (as the object-based path does).
        if (property.IsNonNullableValueType && !_converter.HandleNull && reader.IsNil())
        {
            reader.Skip();
            return;
        }

        TValue? value = _converter.ReadCore(ref reader, typeof(TValue), options);
        if (value is null && property.DisallowsNullOnRead)
        {
            throw property.NullOnRead();
        }

        _set!(owner, value!);
    }

    public override void ReadAttribute(ref Utf8XmlReader reader, object owner, XmlPropertyInfo property, XmlSerializerOptions options)
    {
        TValue? value = _converter.ReadAsAttribute(ref reader, typeof(TValue), options);
        _set!(owner, value!);
    }

    [RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(XmlSerializer.SerializationRequiresDynamicCodeMessage)]
    private static Func<object, TValue>? CreateGetter(MemberInfo member)
    {
        try
        {
            ParameterExpression obj = Expression.Parameter(typeof(object), "obj");
            Expression typed = Expression.Convert(obj, member.DeclaringType!);
            Expression access = member is PropertyInfo p ? Expression.Property(typed, p) : Expression.Field(typed, (FieldInfo)member);
            return Expression.Lambda<Func<object, TValue>>(access, obj).Compile();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    [RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
    [RequiresDynamicCode(XmlSerializer.SerializationRequiresDynamicCodeMessage)]
    private static Action<object, TValue>? CreateSetter(MemberInfo member)
    {
        try
        {
            ParameterExpression obj = Expression.Parameter(typeof(object), "obj");
            ParameterExpression value = Expression.Parameter(typeof(TValue), "value");
            Expression typed = Expression.Convert(obj, member.DeclaringType!);
            Expression target = member is PropertyInfo p ? Expression.Property(typed, p) : Expression.Field(typed, (FieldInfo)member);
            return Expression.Lambda<Action<object, TValue>>(Expression.Assign(target, value), obj, value).Compile();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }
}
