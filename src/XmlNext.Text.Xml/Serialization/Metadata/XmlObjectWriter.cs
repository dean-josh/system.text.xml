using System.ComponentModel;
using XmlNext.Text.Xml.Serialization.Converters;
using System.Threading;

namespace XmlNext.Text.Xml.Serialization.Metadata;

/// <summary>
/// The run-time side of a source-generated serialization fast path (<see cref="XmlSourceGenerationMode.Serialization"/>):
/// the object's attribute and element members, in the contract's order, bound to the generated code's member cases.
/// </summary>
/// <remarks>
/// <para>This type supports the source generator and is not intended to be used directly.</para>
/// <para>
/// The generated handler (<see cref="XmlObjectMetadata.SerializeHandler"/>) reads each member directly and passes its value
/// to <see cref="WriteMember{TValue}"/>. The element names, namespaces, converters and value rules come from the contract
/// built at run time (after contract modifiers), so the mapping rules stay in one place. A member the generated code does
/// not handle (choices, inline collections, any-elements, default values, ShouldSerialize, members whose accessor a
/// modifier replaced, members added by a modifier) has no case and is written by <see cref="WriteMember(Utf8XmlWriter, object, int)"/>,
/// the general path. The output is therefore the same with or without the fast path.
/// </para>
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class XmlObjectWriter
{
    private readonly Action<Utf8XmlWriter, object, XmlObjectWriter> _handler;
    private readonly XmlTypeInfo _typeInfo;
    private readonly XmlSerializerOptions _options;
    private readonly XmlPropertyInfo[] _members; // attributes, then elements
    private readonly int[] _cases;               // generated case per member (its index in XmlObjectMetadata.Members), or -1
    private readonly bool _hasNamespaceDeclarations;
    private readonly bool _hasAnyAttributesOrText;

    private XmlObjectWriter(Action<Utf8XmlWriter, object, XmlObjectWriter> handler, XmlTypeInfo typeInfo, XmlPropertyInfo[] members, int[] cases)
    {
        _handler = handler;
        _typeInfo = typeInfo;
        _options = typeInfo.Options;
        _members = members;
        _cases = cases;
        AttributeCount = typeInfo.AttributeProperties.Length;
        _hasNamespaceDeclarations = typeInfo.NamespaceDeclarationsProperty is not null;
        _hasAnyAttributesOrText = typeInfo.AnyAttributeProperty is not null || typeInfo.TextProperty is not null;
    }

    /// <summary>Gets the number of attribute members: members <c>0</c> to <c>AttributeCount - 1</c>.</summary>
    public int AttributeCount { get; }

    /// <summary>Gets the number of members: the element members follow the attributes.</summary>
    public int MemberCount => _members.Length;

    /// <summary>
    /// Gets the generated case of the member at <paramref name="index"/>: the index of its metadata in
    /// <see cref="XmlObjectMetadata.Members"/>, or -1 when the general path writes it.
    /// </summary>
    public int GetCase(int index) => _cases[index];

    /// <summary>Writes the namespace declarations of an <c>[XmlNamespaceDeclarations]</c> member (first, before the attributes).</summary>
    public void WriteNamespaceDeclarations(Utf8XmlWriter writer, object value)
    {
        if (_hasNamespaceDeclarations)
        {
            ObjectMemberWriter.WriteNamespaceDeclarations(writer, value, _typeInfo);
        }
    }

    /// <summary>Writes the captured any-attributes and the text (after the attributes, before the elements).</summary>
    public void WriteAnyAttributesAndText(Utf8XmlWriter writer, object value)
    {
        if (_hasAnyAttributesOrText)
        {
            ObjectMemberWriter.WriteAnyAttributesAndText(writer, value, _typeInfo, _options);
        }
    }

    /// <summary>
    /// Writes the member at <paramref name="index"/>, which has a generated case, from its <paramref name="value"/> (read by
    /// the generated code): as an attribute or an element, with the contract's name, converter and value rules.
    /// </summary>
    public void WriteMember<TValue>(Utf8XmlWriter writer, int index, TValue value)
    {
        XmlPropertyInfo property = _members[index];
        var accessor = (XmlMemberAccessor<TValue>)property.Accessor!;
        if (index < AttributeCount)
        {
            accessor.WriteAttributeValue(writer, value, property, _options);
        }
        else
        {
            accessor.WriteElementValue(writer, value, property, _options);
        }
    }

    /// <summary>Writes the member at <paramref name="index"/>, which has no generated case, through the general path.</summary>
    public void WriteMember(Utf8XmlWriter writer, object value, int index)
    {
        XmlPropertyInfo property = _members[index];
        if (index < AttributeCount)
        {
            ObjectMemberWriter.WriteAttributeProperty(writer, value, property, _options);
        }
        else
        {
            ObjectMemberWriter.WriteElementProperty(writer, value, property, _options);
        }
    }

    /// <summary>
    /// Whether an exception from the member at <paramref name="index"/> is given the member's path (<see cref="Wrap"/>): for
    /// members with a generated case, as the general path does; the general path wraps its own.
    /// </summary>
    public bool ShouldWrap(Exception exception, int index) => _cases[index] >= 0 && XmlSerializer.IsWrappable(exception);

    /// <summary>The exception to throw for <paramref name="exception"/>, with the member's path segment.</summary>
    public Exception Wrap(Exception exception, int index)
    {
        XmlPropertyInfo property = _members[index];
        return XmlSerializer.WrapException(exception, property.PropertyType, index < AttributeCount ? "@" + property.Name : property.Name);
    }

    /// <summary>Writes the object's members (everything between its start and end tags) through the generated handler.</summary>
    internal void Write(Utf8XmlWriter writer, object value) => _handler(writer, value, this);

    /// <summary>
    /// Binds the generated handler to <paramref name="typeInfo"/>'s configured members, or returns null when there is no handler
    /// or no member it can write (the general path is then used as is).
    /// </summary>
    internal static XmlObjectWriter? TryCreate(XmlTypeInfo typeInfo)
    {
        if (typeInfo.SerializeHandler is not { } handler || typeInfo.SourceMembers is not { } sources)
        {
            return null;
        }

        XmlPropertyInfo[] attributes = typeInfo.AttributeProperties;
        XmlPropertyInfo[] elements = typeInfo.ElementProperties;
        var members = new XmlPropertyInfo[attributes.Length + elements.Length];
        attributes.CopyTo(members, 0);
        elements.CopyTo(members, attributes.Length);

        var cases = new int[members.Length];
        int generated = 0;
        for (int i = 0; i < members.Length; i++)
        {
            cases[i] = GetCase(members[i], sources);
            if (cases[i] >= 0)
            {
                generated++;
            }
        }

        return generated == 0 ? null : new XmlObjectWriter(handler, typeInfo, members, cases);
    }

    /// <summary>
    /// The generated case of a member: exactly the members the general path writes through their typed accessor (see
    /// <c>ObjectMemberWriter.WriteElementProperty</c>), whose metadata the generated code has, and that are not ignored always
    /// (the generated code reads the value before the condition could be checked).
    /// </summary>
    private static int GetCase(XmlPropertyInfo property, XmlMemberMetadata[] sources)
    {
        if (property.SourceMetadata is not { } metadata || property.IgnoreCondition == XmlIgnoreCondition.Always ||
            property.HasDefaultValue || property.ShouldSerialize is not null || property.Accessor is not { CanGet: true })
        {
            return -1;
        }

        return Array.IndexOf(sources, metadata);
    }
}

/// <summary>Lazily binds an object contract's generated fast path (see <see cref="XmlObjectWriter"/>).</summary>
internal struct XmlObjectWriterSlot
{
    private XmlObjectWriter? _writer;
    private int _state; // 0 = not bound, 1 = bound (the writer may be null)

    public XmlObjectWriter? Get(XmlTypeInfo typeInfo)
    {
        if (Volatile.Read(ref _state) == 0)
        {
            _writer = XmlObjectWriter.TryCreate(typeInfo);
            Volatile.Write(ref _state, 1);
        }

        return _writer;
    }
}
