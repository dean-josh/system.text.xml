using System.Collections.Generic;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.XPath3;

/// <summary>The body of a built-in or host function: the arguments (already converted) and the caller's context.</summary>
internal delegate Sequence FunctionBody(Sequence[] arguments, DynamicContext context);

/// <summary>A function known statically: a built-in, or one a host provides.</summary>
internal sealed class FunctionDefinition(XName3 name, SequenceType[] parameters, SequenceType result, FunctionBody body, bool usesFocus = false)
{
    public XName3 Name => name;

    public int Arity => parameters.Length;

    public SequenceType[] Parameters => parameters;

    public SequenceType Result => result;

    public FunctionBody Body => body;

    /// <summary>Whether it reads the focus (position(), last(), the context item as default argument...).</summary>
    public bool UsesFocus => usesFocus;

    public Sequence Call(Sequence[] arguments, DynamicContext context)
    {
        for (int i = 0; i < arguments.Length; i++)
        {
            arguments[i] = Values.Coerce(arguments[i], parameters[i], context.Model, $"argument {i + 1} of {name}()");
        }

        return body(arguments, context);
    }
}

/// <summary>A reference to a known function (name#arity, or a built-in passed as an argument).</summary>
internal sealed class DefinitionFunctionItem(FunctionDefinition definition, DynamicContext? focus) : FunctionItem
{
    public override int Arity => definition.Arity;

    public override XName3? Name => definition.Name;

    public override Sequence Invoke(Sequence[] arguments, DynamicContext context) =>
        definition.Call(arguments, definition.UsesFocus && focus is not null ? focus : context);
}

/// <summary>A function made by an inline function expression: its body, parameters and captured variables.</summary>
internal sealed class InlineFunctionItem(InlineFunctionExpr function, Sequence[] captured) : FunctionItem
{
    public override int Arity => function.Parameters.Length;

    public override Sequence Invoke(Sequence[] arguments, DynamicContext context)
    {
        DynamicContext inner = context.ForFunction(function.FrameSize);
        for (int i = 0; i < arguments.Length; i++)
        {
            inner.Frame[function.Parameters[i].Slot] = function.Parameters[i].Type is { } type
                ? Values.Coerce(arguments[i], type, context.Model, $"argument {i + 1} of an inline function")
                : arguments[i];
        }

        for (int i = 0; i < captured.Length; i++)
        {
            inner.Frame[function.CaptureSlots[i]] = captured[i];
        }

        Sequence result = function.Body.Evaluate(inner);
        return function.ReturnType is { } returnType ? Values.Coerce(result, returnType, context.Model, "the result of an inline function") : result;
    }
}

/// <summary>A partial application: a function with some arguments fixed (f(?, 2)).</summary>
internal sealed class PartialFunctionItem(FunctionItem target, Sequence?[] fixedArguments) : FunctionItem
{
    public override int Arity
    {
        get
        {
            int count = 0;
            foreach (Sequence? argument in fixedArguments)
            {
                if (argument is null)
                {
                    count++;
                }
            }

            return count;
        }
    }

    public override Sequence Invoke(Sequence[] arguments, DynamicContext context)
    {
        var all = new Sequence[fixedArguments.Length];
        int next = 0;
        for (int i = 0; i < all.Length; i++)
        {
            all[i] = fixedArguments[i] ?? arguments[next++];
        }

        return target.Invoke(all, context);
    }
}

/// <summary>A map (XPath 3.1 section 3.11.1): keys compared with op:same-key. A map is a function of its key.</summary>
internal sealed class MapItem : FunctionItem
{
    private readonly Dictionary<object, (AtomicValue Key, Sequence Value)> _entries;

    public static readonly MapItem EmptyMap = new(new Dictionary<object, (AtomicValue, Sequence)>());

    public MapItem(Dictionary<object, (AtomicValue Key, Sequence Value)> entries) => _entries = entries;

    public override int Arity => 1;

    /// <summary>The number of entries (<see cref="Item.Count"/> is 1: a map is one item).</summary>
    public int EntryCount => _entries.Count;

    public IEnumerable<(AtomicValue Key, Sequence Value)> Entries => _entries.Values;

    public bool TryGet(AtomicValue key, out Sequence value)
    {
        if (_entries.TryGetValue(KeyOf(key), out var entry))
        {
            value = entry.Value;
            return true;
        }

        value = Sequence.Empty;
        return false;
    }

    public MapItem Put(AtomicValue key, Sequence value)
    {
        var entries = new Dictionary<object, (AtomicValue, Sequence)>(_entries) { [KeyOf(key)] = (key, value) };
        return new MapItem(entries);
    }

    public MapItem Remove(IEnumerable<AtomicValue> keys)
    {
        var entries = new Dictionary<object, (AtomicValue, Sequence)>(_entries);
        foreach (AtomicValue key in keys)
        {
            entries.Remove(KeyOf(key));
        }

        return new MapItem(entries);
    }

    public override Sequence Invoke(Sequence[] arguments, DynamicContext context)
    {
        AtomicValue key = (AtomicValue)Values.Atomize(arguments[0], context.Model).ExactlyOne("a map lookup");
        return TryGet(key, out Sequence value) ? value : Sequence.Empty;
    }

    /// <summary>A dictionary key with op:same-key equality: numbers by value, strings by code points, NaN equal to NaN.</summary>
    public static object KeyOf(AtomicValue key)
    {
        switch (key)
        {
            case DecimalValue d:
                return d.Value; // decimal equality ignores the scale: 1.0 and 1 are one key
            case DoubleValue d:
                if (double.IsNaN(d.Value))
                {
                    return "NaN";
                }

                // A double that is exactly a decimal value is the same key as that decimal.
                if (!double.IsInfinity(d.Value) && Math.Abs(d.Value) < 7.9e27)
                {
                    decimal m = (decimal)d.Value;
                    if ((double)m == d.Value)
                    {
                        return m;
                    }
                }

                return d.Value;
            case StringValue s:
                return "s:" + s.Value;
            case BooleanValue b:
                return b.Value;
            case QNameValue q:
                return q.Name;
            default:
                return key.Type.Primitive.LocalName + ":" + key.Lexical;
        }
    }

    public static MapItem From(List<(AtomicValue Key, Sequence Value)> entries, bool duplicatesAreErrors)
    {
        var dictionary = new Dictionary<object, (AtomicValue, Sequence)>(entries.Count);
        foreach ((AtomicValue key, Sequence value) in entries)
        {
            object k = KeyOf(key);
            if (duplicatesAreErrors && dictionary.ContainsKey(k))
            {
                throw XPath3Errors.Error("XQDY0137", $"the key '{key.Lexical}' appears twice in a map constructor");
            }

            dictionary[k] = (key, value);
        }

        return new MapItem(dictionary);
    }
}

/// <summary>An array (XPath 3.1 section 3.11.2): members are sequences. An array is a function of the position (from 1).</summary>
internal sealed class ArrayItem(IReadOnlyList<Sequence> members) : FunctionItem
{
    public static readonly ArrayItem EmptyArray = new(Array.Empty<Sequence>());

    public IReadOnlyList<Sequence> Members => members;

    public override int Arity => 1;

    public Sequence Get(long position) =>
        position >= 1 && position <= members.Count
            ? members[(int)position - 1]
            : throw XPath3Errors.Error("FOAY0001", $"the array index {position} is out of bounds (the array has {members.Count} members)");

    public override Sequence Invoke(Sequence[] arguments, DynamicContext context) =>
        Get(Values.Integer(arguments[0], context.Model, "an array lookup"));
}
