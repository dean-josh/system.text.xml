using System.Collections.Generic;
using System.Runtime.CompilerServices;
using XmlNext.Text.Xml.Nodes;

namespace XmlNext.Text.Xml.Serialization.Metadata;

/// <summary>
/// The unknown elements of <c>IExtensibleDataObject</c> data contracts, kept per object (a weak table: they live as long
/// as the object), since <c>ExtensionDataObject</c> cannot be created outside .NET's own serializer.
/// </summary>
internal static class ExtensionData
{
    private static readonly ConditionalWeakTable<object, List<XmlElementNode>> s_elements = new();

    public static object? Get(object owner) => s_elements.TryGetValue(owner, out List<XmlElementNode>? elements) ? elements : new List<XmlElementNode>();

    public static void Set(object owner, object? value)
    {
        lock (s_elements)
        {
            s_elements.Remove(owner);
            if (value is List<XmlElementNode> { Count: > 0 } elements)
            {
                s_elements.Add(owner, elements);
            }
        }
    }
}
