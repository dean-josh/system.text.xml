using System.Collections.Generic;

namespace XmlNext.Text.Xml.Serialization.Metadata;

/// <summary>
/// Helpers for composing contract resolvers. Counterpart of <c>System.Text.Json.Serialization.Metadata.JsonTypeInfoResolver</c>.
/// </summary>
public static class XmlTypeInfoResolver
{
    /// <summary>
    /// Combines several resolvers: for each type, the first resolver that returns a contract wins. Null entries are ignored.
    /// </summary>
    public static IXmlTypeInfoResolver Combine(params IXmlTypeInfoResolver?[] resolvers)
    {
        ArgumentNullException.ThrowIfNull(resolvers);

        var sources = new List<IXmlTypeInfoResolver>(resolvers.Length);
        foreach (IXmlTypeInfoResolver? resolver in resolvers)
        {
            AddFlattened(sources, resolver);
        }

        return sources.Count == 1 ? sources[0] : new CombiningResolver(sources.ToArray());
    }

    /// <summary>
    /// Returns a resolver that runs <paramref name="modifier"/> on every contract that <paramref name="resolver"/> returns.
    /// Counterpart of <c>JsonTypeInfoResolver.WithAddedModifier</c>.
    /// </summary>
    public static IXmlTypeInfoResolver WithAddedModifier(this IXmlTypeInfoResolver resolver, Action<XmlTypeInfo> modifier)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(modifier);

        return resolver is ModifyingResolver modifying
            ? new ModifyingResolver(modifying.Source, [.. modifying.Modifiers, modifier])
            : new ModifyingResolver(resolver, [modifier]);
    }

    /// <summary>Adds <paramref name="resolver"/>, or the resolvers it combines, to <paramref name="sources"/>.</summary>
    internal static void AddFlattened(List<IXmlTypeInfoResolver> sources, IXmlTypeInfoResolver? resolver)
    {
        switch (resolver)
        {
            case null:
                break;
            case CombiningResolver combining:
                sources.AddRange(combining.Sources);
                break;
            case XmlTypeInfoResolverChain chain:
                sources.AddRange(chain);
                break;
            default:
                sources.Add(resolver);
                break;
        }
    }

    /// <summary>The first converter that a source-generated resolver among <paramref name="sources"/> supplies, or null.</summary>
    internal static XmlConverter? GetFirstConverter(IReadOnlyList<IXmlTypeInfoResolver> sources, Type type, XmlSerializerOptions options)
    {
        for (int i = 0; i < sources.Count; i++)
        {
            if (sources[i] is IXmlConverterProvider provider && provider.GetConverter(type, options) is { } converter)
            {
                return converter;
            }
        }

        return null;
    }

    internal static XmlTypeInfo? GetFirst(IReadOnlyList<IXmlTypeInfoResolver> sources, Type type, XmlSerializerOptions options)
    {
        for (int i = 0; i < sources.Count; i++)
        {
            if (sources[i].GetTypeInfo(type, options) is { } typeInfo)
            {
                return typeInfo;
            }
        }

        return null;
    }

    private sealed class CombiningResolver(IXmlTypeInfoResolver[] sources) : IXmlTypeInfoResolver, IXmlConverterProvider
    {
        public IXmlTypeInfoResolver[] Sources { get; } = sources;

        public XmlTypeInfo? GetTypeInfo(Type type, XmlSerializerOptions options) => GetFirst(Sources, type, options);

        public XmlConverter? GetConverter(Type type, XmlSerializerOptions options) => GetFirstConverter(Sources, type, options);
    }

    private sealed class ModifyingResolver(IXmlTypeInfoResolver source, Action<XmlTypeInfo>[] modifiers) : IXmlTypeInfoResolver, IXmlConverterProvider
    {
        public IXmlTypeInfoResolver Source { get; } = source;

        public Action<XmlTypeInfo>[] Modifiers { get; } = modifiers;

        public XmlConverter? GetConverter(Type type, XmlSerializerOptions options) =>
            (Source as IXmlConverterProvider)?.GetConverter(type, options);

        public XmlTypeInfo? GetTypeInfo(Type type, XmlSerializerOptions options)
        {
            XmlTypeInfo? typeInfo = Source.GetTypeInfo(type, options);
            if (typeInfo is not null)
            {
                foreach (Action<XmlTypeInfo> modifier in Modifiers)
                {
                    modifier(typeInfo);
                }
            }

            return typeInfo;
        }
    }
}

/// <summary>
/// The list behind <see cref="XmlSerializerOptions.TypeInfoResolverChain"/>; kept in sync with
/// <see cref="XmlSerializerOptions.TypeInfoResolver"/>. The resolvers are consulted in order.
/// </summary>
internal sealed class XmlTypeInfoResolverChain : System.Collections.ObjectModel.Collection<IXmlTypeInfoResolver>, IXmlTypeInfoResolver, IXmlConverterProvider
{
    private readonly XmlSerializerOptions _owner;
    private bool _resetting;

    public XmlTypeInfoResolverChain(XmlSerializerOptions owner) => _owner = owner;

    public XmlTypeInfo? GetTypeInfo(Type type, XmlSerializerOptions options) =>
        XmlTypeInfoResolver.GetFirst((List<IXmlTypeInfoResolver>)Items, type, options);

    public XmlConverter? GetConverter(Type type, XmlSerializerOptions options) =>
        XmlTypeInfoResolver.GetFirstConverter((List<IXmlTypeInfoResolver>)Items, type, options);

    /// <summary>Replaces the contents after <see cref="XmlSerializerOptions.TypeInfoResolver"/> was set.</summary>
    internal void Reset(IXmlTypeInfoResolver? resolver)
    {
        if (ReferenceEquals(resolver, this))
        {
            return;
        }

        var sources = new List<IXmlTypeInfoResolver>();
        XmlTypeInfoResolver.AddFlattened(sources, resolver);
        _resetting = true;
        try
        {
            Clear();
            foreach (IXmlTypeInfoResolver source in sources)
            {
                Add(source);
            }
        }
        finally
        {
            _resetting = false;
        }
    }

    protected override void InsertItem(int index, IXmlTypeInfoResolver item)
    {
        ArgumentNullException.ThrowIfNull(item);
        BeforeChange();
        base.InsertItem(index, item);
        AfterChange();
    }

    protected override void SetItem(int index, IXmlTypeInfoResolver item)
    {
        ArgumentNullException.ThrowIfNull(item);
        BeforeChange();
        base.SetItem(index, item);
        AfterChange();
    }

    protected override void RemoveItem(int index)
    {
        BeforeChange();
        base.RemoveItem(index);
        AfterChange();
    }

    protected override void ClearItems()
    {
        BeforeChange();
        base.ClearItems();
        AfterChange();
    }

    private void BeforeChange()
    {
        if (!_resetting)
        {
            _owner.VerifyMutable();
        }
    }

    private void AfterChange()
    {
        if (!_resetting)
        {
            _owner.OnResolverChainChanged();
        }
    }
}

/// <summary>
/// Implemented by resolvers that can supply statically created converters (source-generated contexts), so converters are
/// resolved without <c>MakeGenericType</c>. Combined and modified resolvers forward to their sources.
/// </summary>
internal interface IXmlConverterProvider
{
    /// <summary>The converter for <paramref name="type"/>, or null when this resolver does not know the type.</summary>
    XmlConverter? GetConverter(Type type, XmlSerializerOptions options);
}
