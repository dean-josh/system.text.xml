using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.XPath;
using XmlNext.Text.Xml.XPath3;
using XmlNext.Text.Xml.Xsl.Runtime;

namespace XmlNext.Text.Xml.Xsl.V3;

/// <summary>
/// Extension functions in 2.0+ stylesheets: a call of a function in a namespace that is not reserved and has no
/// stylesheet function of that name and arity is a call of a public method of the object
/// <see cref="XsltArguments.AddExtensionObject"/> added for the namespace. Its absence is a dynamic error (XPST0017 when
/// the call is evaluated), so <c>function-available()</c> and <c>use-when</c> can guard it (XSLT 3.0 section 24.1).
/// </summary>
internal static class Extensions3
{
    private static readonly HashSet<string> s_reserved = new(StringComparer.Ordinal)
    {
        StaticContext.FnNamespace, StaticContext.MathNamespace, StaticContext.MapNamespace, StaticContext.ArrayNamespace,
        StaticContext.ErrNamespace, XsType.XsNamespace, "http://www.w3.org/1999/XSL/Transform", "http://www.w3.org/2001/XMLSchema-instance",
        XmlConstants.XmlNamespace, "http://www.w3.org/2005/xpath-functions/collation/codepoint", "http://www.w3.org/2010/xslt-xquery-serialization",
    };

    /// <summary>A function definition that calls the extension object at run time (null for reserved namespaces).</summary>
    public static FunctionDefinition? Find(XName3 name, int arity)
    {
        if (name.NamespaceUri.Length == 0 || s_reserved.Contains(name.NamespaceUri))
        {
            return null;
        }

        var parameters = new SequenceType[arity];
        for (int i = 0; i < arity; i++)
        {
            parameters[i] = SequenceType.AnySequence;
        }

        XName3 target = name;
        return new FunctionDefinition(name, parameters, SequenceType.AnySequence, (arguments, context) =>
            context.Environment.HostState is Runtime3 runtime
                ? Call(runtime, target, arguments)
                : throw XPath3Errors.Error("XPST0017", $"the extension function Q{{{target.NamespaceUri}}}{target.LocalName} cannot be called here (no transformation is running)"));
    }

    /// <summary>Whether an extension object with a public method of that name (and arity, unless negative) was added.</summary>
    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Extension objects are added with XsltArguments.AddExtensionObject, which requires unreferenced code.")]
    public static bool IsAvailable(Runtime3 runtime, string namespaceUri, string name, int arity)
    {
        if (runtime.Arguments is null || !runtime.Arguments.ExtensionObjects.TryGetValue(namespaceUri, out object? extension))
        {
            return false;
        }

        foreach (MethodInfo method in extension.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        {
            if (method.Name == name && !method.ContainsGenericParameters && (arity < 0 || method.GetParameters().Length == arity))
            {
                return true;
            }
        }

        return false;
    }

    [UnconditionalSuppressMessage("Trimming", "IL2075", Justification = "Extension objects are added with XsltArguments.AddExtensionObject, which requires unreferenced code.")]
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Extension objects are added with XsltArguments.AddExtensionObject, which requires unreferenced code.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Extension objects are added with XsltArguments.AddExtensionObject, which requires unreferenced code.")]
    private static Sequence Call(Runtime3 runtime, XName3 name, Sequence[] arguments)
    {
        string display = $"Q{{{name.NamespaceUri}}}{name.LocalName}#{arguments.Length}";
        if (runtime.Arguments is null || !runtime.Arguments.ExtensionObjects.TryGetValue(name.NamespaceUri, out object? extension))
        {
            throw Runtime3.Error("XPST0017", $"there is no function {display}: no stylesheet function, and no extension object was added for '{name.NamespaceUri}'");
        }

        MethodInfo? method = null;
        foreach (MethodInfo candidate in extension.GetType().GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        {
            if (candidate.Name == name.LocalName && candidate.GetParameters().Length == arguments.Length && !candidate.ContainsGenericParameters)
            {
                if (method is not null)
                {
                    throw Runtime3.Error("XTDE1420", $"the extension object for '{name.NamespaceUri}' has several methods '{name.LocalName}' with {arguments.Length} parameters");
                }

                method = candidate;
            }
        }

        if (method is null)
        {
            throw Runtime3.Error("XPST0017", $"there is no function {display}: the extension object for '{name.NamespaceUri}' has no public method '{name.LocalName}' with {arguments.Length} parameters");
        }

        ParameterInfo[] parameters = method.GetParameters();
        var values = new object?[arguments.Length];
        for (int i = 0; i < arguments.Length; i++)
        {
            values[i] = ToClr(arguments[i], parameters[i].ParameterType, runtime, display, i + 1);
        }

        object? result;
        try
        {
            result = method.Invoke(method.IsStatic ? null : extension, values);
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            if (e.InnerException is XsltException inner)
            {
                throw inner;
            }

            throw new XsltException($"XTDE1420: the extension function {display} failed: {e.InnerException.Message}", e.InnerException) { ErrorCode = "XTDE1420" };
        }

        if (method.ReturnType == typeof(void))
        {
            return Sequence.Empty;
        }

        try
        {
            return XPathItem.FromClr(result, runtime.Model);
        }
        catch (ArgumentException e)
        {
            throw Runtime3.Error("XTDE1420", $"the result of {display} cannot be an XPath value: {e.Message}");
        }
    }

    private static object? ToClr(Sequence value, Type type, Runtime3 runtime, string display, int position)
    {
        XsltException Mismatch(string why) => Runtime3.Error("XTDE1420", $"argument {position} of {display} cannot be passed as {type.Name}: {why}");

        if (type == typeof(XPathSequence))
        {
            return new XPathSequence(value, runtime.Model);
        }

        if (type == typeof(XPathItem))
        {
            return value.Count == 1 ? new XPathItem(value[0], runtime.Model) : throw Mismatch($"it has {value.Count} items");
        }

        if (type == typeof(string))
        {
            Sequence atomized = Values.Atomize(value, runtime.Model);
            var builder = new StringBuilder();
            foreach (Item item in atomized)
            {
                if (builder.Length > 0)
                {
                    builder.Append(' ');
                }

                builder.Append(((AtomicValue)item).Lexical);
            }

            return builder.ToString();
        }

        if (type == typeof(bool))
        {
            return Values.EffectiveBoolean(value);
        }

        if (typeof(XmlNode).IsAssignableFrom(type))
        {
            if (value.Count == 0)
            {
                return null;
            }

            XmlNode copy = value.Count == 1 && value[0] is NodeItem node ? Copy(node, runtime) ?? throw Mismatch("only elements and documents can be copied") : throw Mismatch("it is not one node");
            return type.IsInstanceOfType(copy) ? copy : throw Mismatch($"the node is a {copy.GetType().Name}");
        }

        if (type == typeof(XmlNode[]) || (type.IsGenericType && type.GetGenericArguments()[0] == typeof(XmlNode) && type.IsAssignableFrom(typeof(List<XmlNode>))))
        {
            var copies = new List<XmlNode>(value.Count);
            foreach (Item item in value)
            {
                copies.Add(item is NodeItem node ? Copy(node, runtime) ?? throw Mismatch("only elements and documents can be copied") : throw Mismatch("an item is not a node"));
            }

            return type == typeof(XmlNode[]) ? copies.ToArray() : copies;
        }

        if (type == typeof(object))
        {
            return value.Count == 1 && value[0] is AtomicValue ? new XPathItem(value[0], runtime.Model).Value : new XPathSequence(value, runtime.Model);
        }

        // Atomic parameters: one value (an empty sequence is null for reference and nullable types).
        Type target = Nullable.GetUnderlyingType(type) ?? type;
        Sequence values = Values.Atomize(value, runtime.Model);
        if (values.Count == 0)
        {
            return !type.IsValueType || target != type ? (object?)null : throw Mismatch("it is empty");
        }

        if (values.Count > 1)
        {
            throw Mismatch($"it has {values.Count} items");
        }

        object? clr = new XPathItem(values[0], runtime.Model).Value;
        if (clr is not null && target.IsInstanceOfType(clr))
        {
            return clr;
        }

        try
        {
            if (target == typeof(double) || target == typeof(float) || target == typeof(decimal) || target == typeof(int) || target == typeof(long) ||
                target == typeof(short) || target == typeof(byte) || target == typeof(uint) || target == typeof(ulong) || target == typeof(ushort) || target == typeof(sbyte))
            {
                object number = clr is string text
                    ? target == typeof(decimal) ? (object)decimal.Parse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture) : (object)double.Parse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture)
                    : clr!;
                return Convert.ChangeType(number, target, CultureInfo.InvariantCulture);
            }

            if (target == typeof(DateTime) && clr is DateTimeOffset offset)
            {
                return offset.UtcDateTime;
            }

            if (target == typeof(DateTimeOffset) && clr is DateTime dateTime)
            {
                return new DateTimeOffset(dateTime);
            }
        }
        catch (Exception e) when (e is FormatException or OverflowException or InvalidCastException)
        {
            throw Mismatch(e.Message);
        }

        throw Mismatch($"the value is {values[0] switch { AtomicValue a => a.Type.ToString(), _ => "not atomic" }}");
    }

    /// <summary>A mutable copy of an element or document (null for other nodes).</summary>
    private static XmlNode? Copy(NodeItem item, Runtime3 runtime)
    {
        if (item.Node.Type is not (XPathNodeType.Element or XPathNodeType.Root))
        {
            return null;
        }

        var builder = new TreeBuilder(new HashSet<XmlTextNode>());
        new TreeReceiver3(builder, runtime).Append(item);
        XmlDocumentNode document = builder.Document;
        return item.Node.Type == XPathNodeType.Root || document.ChildNodes.Count != 1 ? document : document.ChildNodes[0];
    }
}
