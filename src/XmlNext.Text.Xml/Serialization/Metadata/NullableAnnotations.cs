using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace XmlNext.Text.Xml.Serialization.Metadata;

/// <summary>
/// Reads C# nullable reference type annotations (<c>NullableAttribute</c> / <c>NullableContextAttribute</c>, emitted by the
/// compiler into each assembly) and the <c>[AllowNull]</c> / <c>[DisallowNull]</c> / <c>[MaybeNull]</c> / <c>[NotNull]</c>
/// attributes. <c>NullabilityInfoContext</c> is not available on netstandard2.0, so the metadata is read directly.
/// </summary>
[RequiresUnreferencedCode(XmlSerializer.SerializationUnreferencedCodeMessage)]
internal static class NullableAnnotations
{
    private const string NullableAttributeName = "System.Runtime.CompilerServices.NullableAttribute";
    private const string NullableContextAttributeName = "System.Runtime.CompilerServices.NullableContextAttribute";
    private const string AllowNullName = "System.Diagnostics.CodeAnalysis.AllowNullAttribute";
    private const string DisallowNullName = "System.Diagnostics.CodeAnalysis.DisallowNullAttribute";
    private const string MaybeNullName = "System.Diagnostics.CodeAnalysis.MaybeNullAttribute";
    private const string NotNullName = "System.Diagnostics.CodeAnalysis.NotNullAttribute";

    private const byte Oblivious = 0;
    private const byte NotAnnotated = 1;

    /// <summary>
    /// Returns whether the getter may return null and whether the setter accepts null for a property or field of a
    /// reference type. Members without annotations (nullable-oblivious code, generic type parameters) allow null.
    /// </summary>
    public static void GetMemberNullability(MemberInfo member, out bool getNullable, out bool setNullable)
    {
        getNullable = setNullable = true;
        if (IsGenericParameterMember(member))
        {
            return;
        }

        IList<CustomAttributeData> attributes = member.GetCustomAttributesData();
        byte state = ReadNullableState(attributes) ?? ReadContext(member.DeclaringType) ?? Oblivious;
        bool annotatedNotNull = state == NotAnnotated;

        getNullable = !annotatedNotNull;
        setNullable = !annotatedNotNull;

        // Flow attributes refine each direction. They may sit on the member itself or on its accessors
        // (the getter's return value, the setter's value parameter), as NullabilityInfoContext also checks.
        IList<CustomAttributeData> getterAttributes = attributes;
        IList<CustomAttributeData> setterAttributes = attributes;
        if (member is PropertyInfo property)
        {
            getterAttributes = Combine(attributes, property.GetMethod?.ReturnParameter?.GetCustomAttributesData());
            ParameterInfo[]? setterParameters = property.SetMethod?.GetParameters();
            setterAttributes = Combine(attributes, setterParameters is { Length: > 0 } ? setterParameters[setterParameters.Length - 1].GetCustomAttributesData() : null);
        }

        if (Has(getterAttributes, MaybeNullName))
        {
            getNullable = true;
        }
        else if (Has(getterAttributes, NotNullName))
        {
            getNullable = false;
        }

        if (Has(setterAttributes, AllowNullName))
        {
            setNullable = true;
        }
        else if (Has(setterAttributes, DisallowNullName))
        {
            setNullable = false;
        }
    }

    private static IList<CustomAttributeData> Combine(IList<CustomAttributeData> first, IList<CustomAttributeData>? second)
    {
        if (second is null || second.Count == 0)
        {
            return first;
        }

        var combined = new List<CustomAttributeData>(first.Count + second.Count);
        combined.AddRange(first);
        combined.AddRange(second);
        return combined;
    }

    /// <summary>Whether a constructor parameter of a reference type accepts null.</summary>
    public static bool IsParameterNullable(ParameterInfo parameter)
    {
        if (parameter.ParameterType.IsValueType)
        {
            return Nullable.GetUnderlyingType(parameter.ParameterType) is not null;
        }

        if (parameter.Member.DeclaringType is { IsGenericType: true })
        {
            return true; // the parameter type may be a type parameter; nullability is not tracked through instantiation
        }

        IList<CustomAttributeData> attributes = parameter.GetCustomAttributesData();
        if (Has(attributes, AllowNullName))
        {
            return true;
        }

        if (Has(attributes, DisallowNullName))
        {
            return false;
        }

        byte state = ReadNullableState(attributes) ?? ReadContext(parameter.Member) ?? Oblivious;
        return state != NotAnnotated;
    }

    private static bool IsGenericParameterMember(MemberInfo member)
    {
        if (member.DeclaringType is not { IsGenericType: true, IsGenericTypeDefinition: false } declaringType)
        {
            return false;
        }

        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        foreach (MemberInfo definition in declaringType.GetGenericTypeDefinition().GetMember(member.Name, Flags))
        {
            Type? type = definition switch
            {
                PropertyInfo property => property.PropertyType,
                FieldInfo field => field.FieldType,
                _ => null,
            };

            if (type is not null && type.IsGenericParameter)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The first byte of <c>[Nullable]</c> (the top-level type), or null when there is none.</summary>
    private static byte? ReadNullableState(IList<CustomAttributeData> attributes)
    {
        foreach (CustomAttributeData attribute in attributes)
        {
            if (attribute.AttributeType.FullName != NullableAttributeName || attribute.ConstructorArguments.Count != 1)
            {
                continue;
            }

            object? value = attribute.ConstructorArguments[0].Value;
            if (value is byte single)
            {
                return single;
            }

            if (value is ReadOnlyCollection<CustomAttributeTypedArgument> { Count: > 0 } flags && flags[0].Value is byte first)
            {
                return first;
            }
        }

        return null;
    }

    /// <summary>The <c>[NullableContext]</c> of the member or the nearest enclosing type.</summary>
    private static byte? ReadContext(MemberInfo? member)
    {
        for (; member is not null; member = member.DeclaringType)
        {
            foreach (CustomAttributeData attribute in member.GetCustomAttributesData())
            {
                if (attribute.AttributeType.FullName == NullableContextAttributeName &&
                    attribute.ConstructorArguments.Count == 1 &&
                    attribute.ConstructorArguments[0].Value is byte context)
                {
                    return context;
                }
            }
        }

        return null;
    }

    private static bool Has(IList<CustomAttributeData> attributes, string fullName)
    {
        foreach (CustomAttributeData attribute in attributes)
        {
            if (attribute.AttributeType.FullName == fullName)
            {
                return true;
            }
        }

        return false;
    }
}
