using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace XmlNext.Text.Xml.Serialization;

/// <summary>
/// Controls how object references are handled. Counterpart of <c>System.Text.Json.Serialization.ReferenceHandler</c>.
/// Set it with <see cref="XmlSerializerOptions.ReferenceHandler"/>.
/// </summary>
/// <remarks>
/// <para><see cref="Preserve"/> writes each object (and collection) once with <c>z:Id="i1"</c>; later occurrences become
/// an empty element with <c>z:Ref="i1"</c>. This is the same convention as <c>DataContractSerializer</c>
/// (namespace <c>http://schemas.microsoft.com/2003/10/Serialization/</c>), so shared references and cycles round-trip.</para>
/// <para><see cref="IgnoreCycles"/> writes a reference that would create a cycle as <c>xsi:nil="true"</c> (null) instead of
/// failing; shared references that are not cycles are written in full each time.</para>
/// </remarks>
public abstract class XmlReferenceHandler
{
    /// <summary>The namespace of the <c>Id</c> / <c>Ref</c> attributes (shared with <c>DataContractSerializer</c>).</summary>
    public const string Namespace = "http://schemas.microsoft.com/2003/10/Serialization/";

    internal static ReadOnlySpan<byte> NamespaceUtf8 => "http://schemas.microsoft.com/2003/10/Serialization/"u8;

    /// <summary>Preserves references: objects and collections are written once and referenced by id afterwards.</summary>
    public static XmlReferenceHandler Preserve { get; } = new XmlReferenceHandler<PreserveReferenceResolver>();

    /// <summary>Breaks cycles by writing the repeated reference as null (<c>xsi:nil</c>). Has no effect when reading.</summary>
    public static XmlReferenceHandler IgnoreCycles { get; } = new IgnoreCyclesReferenceHandler();

    /// <summary>Creates the resolver used for one serialization or deserialization call.</summary>
    public abstract XmlReferenceResolver CreateResolver();

    internal virtual bool PreservesReferences => true;

    private sealed class IgnoreCyclesReferenceHandler : XmlReferenceHandler
    {
        internal override bool PreservesReferences => false;

        public override XmlReferenceResolver CreateResolver() => new CycleDetectingResolver();
    }
}

/// <summary>A reference handler that preserves references using a custom <typeparamref name="TResolver"/>.</summary>
public sealed class XmlReferenceHandler<TResolver> : XmlReferenceHandler
    where TResolver : XmlReferenceResolver, new()
{
    public override XmlReferenceResolver CreateResolver() => new TResolver();
}

/// <summary>
/// Assigns and resolves reference ids for <see cref="XmlReferenceHandler.Preserve"/>-style handling.
/// Counterpart of <c>System.Text.Json.Serialization.ReferenceResolver</c>. A new resolver is created per call.
/// </summary>
public abstract class XmlReferenceResolver
{
    /// <summary>
    /// Returns the id for <paramref name="value"/> when writing. <paramref name="alreadyExists"/> is true when the object
    /// was written before (it is then written as a reference).
    /// </summary>
    public abstract string GetReference(object value, out bool alreadyExists);

    /// <summary>Records the object read for <paramref name="referenceId"/>.</summary>
    public abstract void AddReference(string referenceId, object value);

    /// <summary>Returns the object previously recorded for <paramref name="referenceId"/>.</summary>
    public abstract object ResolveReference(string referenceId);

    /// <summary>For <see cref="XmlReferenceHandler.IgnoreCycles"/>: marks the object as being written; false when it already is (a cycle).</summary>
    internal virtual bool PushReferenceForCycleDetection(object value) => true;

    internal virtual void PopReferenceForCycleDetection(object value)
    {
    }

    internal virtual bool DetectsCyclesOnly => false;

    /// <summary>
    /// Only for the types marked <c>[DataContract(IsReference = true)]</c> (DataContractSerializer): created on the first such
    /// object when no <see cref="XmlSerializerOptions.ReferenceHandler"/> is set.
    /// </summary>
    internal virtual bool MarkedTypesOnly => false;
}

/// <summary>References for <c>[DataContract(IsReference = true)]</c> types only, as DataContractSerializer writes them.</summary>
internal sealed class DataContractReferenceResolver : XmlReferenceResolver
{
    private readonly PreserveReferenceResolver _inner = new();

    public override string GetReference(object value, out bool alreadyExists) => _inner.GetReference(value, out alreadyExists);

    public override void AddReference(string referenceId, object value) => _inner.AddReference(referenceId, value);

    public override object ResolveReference(string referenceId) => _inner.ResolveReference(referenceId);

    internal override bool MarkedTypesOnly => true;
}

/// <summary>The default resolver of <see cref="XmlReferenceHandler.Preserve"/>: ids <c>i1</c>, <c>i2</c>, … by object identity.</summary>
internal sealed class PreserveReferenceResolver : XmlReferenceResolver
{
    private Dictionary<object, string>? _ids;
    private Dictionary<string, object>? _objects;
    private int _next;

    public override string GetReference(object value, out bool alreadyExists)
    {
        _ids ??= new Dictionary<object, string>(ReferenceComparer.Instance);
        if (_ids.TryGetValue(value, out string? id))
        {
            alreadyExists = true;
            return id;
        }

        id = "i" + (++_next).ToString(System.Globalization.CultureInfo.InvariantCulture);
        _ids.Add(value, id);
        alreadyExists = false;
        return id;
    }

    public override void AddReference(string referenceId, object value)
    {
        _objects ??= new Dictionary<string, object>(StringComparer.Ordinal);
        if (_objects.ContainsKey(referenceId))
        {
            throw new XmlException($"The reference id '{referenceId}' is defined more than once.");
        }

        _objects.Add(referenceId, value);
    }

    public override object ResolveReference(string referenceId)
    {
        if (_objects is null || !_objects.TryGetValue(referenceId, out object? value))
        {
            throw new XmlException(
                $"The reference '{referenceId}' was not found. References must point to an element written earlier; an object with constructor parameters cannot be referenced from inside its own content.");
        }

        return value;
    }
}

/// <summary>The resolver of <see cref="XmlReferenceHandler.IgnoreCycles"/>: tracks the objects currently being written.</summary>
internal sealed class CycleDetectingResolver : XmlReferenceResolver
{
    private readonly HashSet<object> _inProgress = new(ReferenceComparer.Instance);

    internal override bool DetectsCyclesOnly => true;

    internal override bool PushReferenceForCycleDetection(object value) => _inProgress.Add(value);

    internal override void PopReferenceForCycleDetection(object value) => _inProgress.Remove(value);

    public override string GetReference(object value, out bool alreadyExists) => throw new NotSupportedException();

    public override void AddReference(string referenceId, object value) => throw new NotSupportedException();

    public override object ResolveReference(string referenceId) => throw new NotSupportedException();
}

/// <summary>Reference equality (netstandard2.0 has no <c>ReferenceEqualityComparer</c>).</summary>
internal sealed class ReferenceComparer : IEqualityComparer<object>
{
    public static readonly ReferenceComparer Instance = new();

    public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);

    public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
}
