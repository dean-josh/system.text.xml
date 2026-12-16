using System.Collections.Generic;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.XPath3;

/// <summary>The map: and array: functions (Functions and Operators 3.1 sections 17.1 and 17.3).</summary>
internal static partial class FunctionLibrary
{
    internal static readonly SequenceType Map1 = new(new MapItemType(), Occurrence.One);
    internal static readonly SequenceType MapAny = new(new MapItemType(), Occurrence.ZeroOrMore);
    internal static readonly SequenceType MapOpt = new(new MapItemType(), Occurrence.ZeroOrOne);
    internal static readonly SequenceType Array1 = new(new ArrayItemType(), Occurrence.One);
    internal static readonly SequenceType ArrayAny = new(new ArrayItemType(), Occurrence.ZeroOrMore);

    private static void MapFn(string local, SequenceType[] parameters, SequenceType result, FunctionBody body) =>
        Register(StaticContext.MapNamespace, local, parameters, result, body);

    private static void ArrayFn(string local, SequenceType[] parameters, SequenceType result, FunctionBody body) =>
        Register(StaticContext.ArrayNamespace, local, parameters, result, body);

    private static MapItem MapArg(Sequence value) => (MapItem)value[0];

    private static ArrayItem ArrayArg(Sequence value) => (ArrayItem)value[0];

    /// <summary>Calls a function item, checking its arity (XPTY0004).</summary>
    internal static Sequence CallFunction(FunctionItem function, DynamicContext context, string caller, params Sequence[] arguments)
    {
        if (function.Arity != arguments.Length)
        {
            throw XPath3Errors.Type($"{caller}: the function takes {function.Arity} argument(s), not {arguments.Length}");
        }

        return function.Invoke(arguments, context);
    }

    /// <summary>An option of an options map: the value's single item, or null when absent (XPTY0004 for the wrong type).</summary>
    internal static T? Option<T>(MapItem? options, string name, string function) where T : Item
    {
        if (options is null || !options.TryGet(new StringValue(name), out Sequence value))
        {
            return null;
        }

        return value.Count == 1 && value[0] is T item
            ? item
            : throw XPath3Errors.Type($"{function}(): the option '{name}' has the wrong type");
    }

    private static void RegisterMaps()
    {
        MapFn("merge", [MapAny], Map1, (a, _) => Merge(a[0], null));
        MapFn("merge", [MapAny, Map1], Map1, (a, _) => Merge(a[0], MapArg(a[1])));
        MapFn("size", [Map1], Int1, (a, _) => I(MapArg(a[0]).EntryCount));
        MapFn("keys", [Map1], AtomAny, (a, _) =>
        {
            var keys = new List<Item>();
            foreach (var entry in MapArg(a[0]).Entries)
            {
                keys.Add(entry.Key);
            }

            return Sequence.From(keys);
        });
        MapFn("contains", [Map1, Atom1], Bool1, (a, c) => B(MapArg(a[0]).TryGet((AtomicValue)a[1][0], out Sequence _)));
        MapFn("get", [Map1, Atom1], Any, (a, _) => MapArg(a[0]).TryGet((AtomicValue)a[1][0], out Sequence value) ? value : Sequence.Empty);
        MapFn("find", [Any, Atom1], Array1, (a, _) =>
        {
            var found = new List<Sequence>();
            Find(a[0], (AtomicValue)a[1][0], found, 0);
            return new ArrayItem(found);
        });
        MapFn("put", [Map1, Atom1, Any], Map1, (a, _) => MapArg(a[0]).Put((AtomicValue)a[1][0], a[2]));
        MapFn("entry", [Atom1, Any], Map1, (a, _) => MapItem.From([((AtomicValue)a[0][0], a[1])], duplicatesAreErrors: false));
        MapFn("remove", [Map1, AtomAny], Map1, (a, _) =>
        {
            var keys = new List<AtomicValue>();
            foreach (Item key in a[1])
            {
                keys.Add((AtomicValue)key);
            }

            return MapArg(a[0]).Remove(keys);
        });
        MapFn("for-each", [Map1, Function1], Any, (a, c) =>
        {
            var function = (FunctionItem)a[1][0];
            var results = new List<Item>();
            foreach (var entry in MapArg(a[0]).Entries)
            {
                results.AddRange(CallFunction(function, c, "map:for-each", entry.Key, entry.Value));
            }

            return Sequence.From(results);
        });
    }

    private static MapItem Merge(Sequence maps, MapItem? options)
    {
        string duplicates = Option<StringValue>(options, "duplicates", "map:merge")?.Value ?? "use-first";
        if (duplicates is not ("reject" or "use-first" or "use-last" or "use-any" or "combine"))
        {
            throw XPath3Errors.Error("FOJS0005", $"map:merge(): '{duplicates}' is not a valid value of the option 'duplicates'");
        }

        var merged = new Dictionary<object, (AtomicValue Key, Sequence Value)>();
        foreach (Item item in maps)
        {
            foreach (var entry in ((MapItem)item).Entries)
            {
                object key = MapItem.KeyOf(entry.Key);
                if (!merged.TryGetValue(key, out var existing))
                {
                    merged[key] = entry;
                    continue;
                }

                switch (duplicates)
                {
                    case "reject":
                        throw XPath3Errors.Error("FOJS0003", $"map:merge(): the key '{entry.Key.Lexical}' is in more than one map");
                    case "use-last":
                        merged[key] = entry;
                        break;
                    case "combine":
                        var combined = new List<Item>(existing.Value);
                        combined.AddRange(entry.Value);
                        merged[key] = (existing.Key, Sequence.From(combined));
                        break;
                }
            }
        }

        return new MapItem(merged);
    }

    private static void CheckDepth(int depth, string function)
    {
        if (depth > Json.MaxDepth)
        {
            throw XPath3Errors.Error("FOAY0001", $"{function}(): maps and arrays are nested more than {Json.MaxDepth} levels deep");
        }
    }

    private static void Find(Sequence input, AtomicValue key, List<Sequence> found, int depth)
    {
        CheckDepth(depth, "map:find");
        foreach (Item item in input)
        {
            if (item is MapItem map)
            {
                if (map.TryGet(key, out Sequence value))
                {
                    found.Add(value);
                }

                foreach (var entry in map.Entries)
                {
                    Find(entry.Value, key, found, depth + 1);
                }
            }
            else if (item is ArrayItem array)
            {
                foreach (Sequence member in array.Members)
                {
                    Find(member, key, found, depth + 1);
                }
            }
        }
    }

    private static void RegisterArrays()
    {
        ArrayFn("size", [Array1], Int1, (a, _) => I(ArrayArg(a[0]).Members.Count));
        ArrayFn("get", [Array1, Int1], Any, (a, _) => ArrayArg(a[0]).Get(Int(a[1])));
        ArrayFn("put", [Array1, Int1, Any], Array1, (a, _) =>
        {
            ArrayItem array = ArrayArg(a[0]);
            long position = Int(a[1]);
            array.Get(position); // bounds check
            var members = new List<Sequence>(array.Members) { [(int)position - 1] = a[2] };
            return new ArrayItem(members);
        });
        ArrayFn("append", [Array1, Any], Array1, (a, _) => new ArrayItem(new List<Sequence>(ArrayArg(a[0]).Members) { a[1] }));
        ArrayFn("subarray", [Array1, Int1], Array1, (a, _) =>
        {
            ArrayItem array = ArrayArg(a[0]);
            return Subarray(array, Int(a[1]), array.Members.Count - Int(a[1]) + 1);
        });
        ArrayFn("subarray", [Array1, Int1, Int1], Array1, (a, _) => Subarray(ArrayArg(a[0]), Int(a[1]), Int(a[2])));
        ArrayFn("remove", [Array1, IntAny], Array1, (a, _) =>
        {
            ArrayItem array = ArrayArg(a[0]);
            var removed = new HashSet<long>();
            foreach (Item position in a[1])
            {
                long p = (long)((DecimalValue)position).Value;
                array.Get(p); // bounds check
                removed.Add(p);
            }

            var members = new List<Sequence>();
            for (int i = 0; i < array.Members.Count; i++)
            {
                if (!removed.Contains(i + 1))
                {
                    members.Add(array.Members[i]);
                }
            }

            return new ArrayItem(members);
        });
        ArrayFn("insert-before", [Array1, Int1, Any], Array1, (a, _) =>
        {
            ArrayItem array = ArrayArg(a[0]);
            long position = Int(a[1]);
            if (position < 1 || position > array.Members.Count + 1)
            {
                throw XPath3Errors.Error("FOAY0001", $"array:insert-before(): the position {position} is out of bounds");
            }

            var members = new List<Sequence>(array.Members);
            members.Insert((int)position - 1, a[2]);
            return new ArrayItem(members);
        });
        ArrayFn("head", [Array1], Any, (a, _) =>
        {
            ArrayItem array = ArrayArg(a[0]);
            return array.Members.Count == 0 ? throw XPath3Errors.Error("FOAY0001", "array:head() of an empty array") : array.Members[0];
        });
        ArrayFn("tail", [Array1], Array1, (a, _) =>
        {
            ArrayItem array = ArrayArg(a[0]);
            return array.Members.Count == 0 ? throw XPath3Errors.Error("FOAY0001", "array:tail() of an empty array") : Subarray(array, 2, array.Members.Count - 1);
        });
        ArrayFn("reverse", [Array1], Array1, (a, _) =>
        {
            var members = new List<Sequence>(ArrayArg(a[0]).Members);
            members.Reverse();
            return new ArrayItem(members);
        });
        ArrayFn("join", [ArrayAny], Array1, (a, _) =>
        {
            var members = new List<Sequence>();
            foreach (Item array in a[0])
            {
                members.AddRange(((ArrayItem)array).Members);
            }

            return new ArrayItem(members);
        });
        ArrayFn("for-each", [Array1, Function1], Array1, (a, c) =>
        {
            var function = (FunctionItem)a[1][0];
            var members = new List<Sequence>();
            foreach (Sequence member in ArrayArg(a[0]).Members)
            {
                members.Add(CallFunction(function, c, "array:for-each", member));
            }

            return new ArrayItem(members);
        });
        ArrayFn("filter", [Array1, Function1], Array1, (a, c) =>
        {
            var function = (FunctionItem)a[1][0];
            var members = new List<Sequence>();
            foreach (Sequence member in ArrayArg(a[0]).Members)
            {
                Sequence keep = CallFunction(function, c, "array:filter", member);
                if (keep.Count != 1 || keep[0] is not BooleanValue b)
                {
                    throw XPath3Errors.Type("the function of array:filter() must return one xs:boolean");
                }

                if (b.Value)
                {
                    members.Add(member);
                }
            }

            return new ArrayItem(members);
        });
        ArrayFn("fold-left", [Array1, Any, Function1], Any, (a, c) =>
        {
            var function = (FunctionItem)a[2][0];
            Sequence accumulator = a[1];
            foreach (Sequence member in ArrayArg(a[0]).Members)
            {
                accumulator = CallFunction(function, c, "array:fold-left", accumulator, member);
            }

            return accumulator;
        });
        ArrayFn("fold-right", [Array1, Any, Function1], Any, (a, c) =>
        {
            var function = (FunctionItem)a[2][0];
            Sequence accumulator = a[1];
            IReadOnlyList<Sequence> members = ArrayArg(a[0]).Members;
            for (int i = members.Count - 1; i >= 0; i--)
            {
                accumulator = CallFunction(function, c, "array:fold-right", members[i], accumulator);
            }

            return accumulator;
        });
        ArrayFn("for-each-pair", [Array1, Array1, Function1], Array1, (a, c) =>
        {
            var function = (FunctionItem)a[2][0];
            IReadOnlyList<Sequence> x = ArrayArg(a[0]).Members, y = ArrayArg(a[1]).Members;
            var members = new List<Sequence>();
            for (int i = 0; i < Math.Min(x.Count, y.Count); i++)
            {
                members.Add(CallFunction(function, c, "array:for-each-pair", x[i], y[i]));
            }

            return new ArrayItem(members);
        });
        ArrayFn("sort", [Array1], Array1, (a, c) => SortArray(ArrayArg(a[0]), null, c));
        ArrayFn("sort", [Array1, StrOpt], Array1, (a, c) =>
        {
            if (a[1].Count > 0)
            {
                CheckCollation(a[1]);
            }

            return SortArray(ArrayArg(a[0]), null, c);
        });
        ArrayFn("sort", [Array1, StrOpt, Function1], Array1, (a, c) =>
        {
            if (a[1].Count > 0)
            {
                CheckCollation(a[1]);
            }

            return SortArray(ArrayArg(a[0]), (FunctionItem)a[2][0], c);
        });
        ArrayFn("flatten", [Any], Any, (a, _) =>
        {
            var items = new List<Item>();
            Flatten(a[0], items, 0);
            return Sequence.From(items);
        });
    }

    private static ArrayItem Subarray(ArrayItem array, long start, long length)
    {
        int size = array.Members.Count;
        if (start < 1 || start > size + 1)
        {
            throw XPath3Errors.Error("FOAY0001", $"array:subarray(): the start {start} is out of bounds");
        }

        if (length < 0)
        {
            throw XPath3Errors.Error("FOAY0002", "array:subarray(): the length is negative");
        }

        if (length > size + 1 - start)
        {
            throw XPath3Errors.Error("FOAY0001", $"array:subarray(): the range from {start} ({length} members) is out of bounds");
        }

        var members = new List<Sequence>((int)length);
        for (long i = start; i < start + length; i++)
        {
            members.Add(array.Members[(int)i - 1]);
        }

        return new ArrayItem(members);
    }

    private static ArrayItem SortArray(ArrayItem array, FunctionItem? key, DynamicContext context)
    {
        IReadOnlyList<Sequence> members = array.Members;
        var keys = new Sequence[members.Count];
        for (int i = 0; i < members.Count; i++)
        {
            keys[i] = Values.Atomize(key is null ? members[i] : CallFunction(key, context, "array:sort", members[i]), context.Model);
        }

        var order = new int[members.Count];
        for (int i = 0; i < order.Length; i++)
        {
            order[i] = i;
        }

        try
        {
            Array.Sort(order, (x, y) =>
            {
                int c = CompareKeys(keys[x], keys[y]);
                return c != 0 ? c : x.CompareTo(y);
            });
        }
        catch (InvalidOperationException e) when (e.InnerException is XPathException error)
        {
            throw error;
        }

        var sorted = new List<Sequence>(members.Count);
        foreach (int i in order)
        {
            sorted.Add(members[i]);
        }

        return new ArrayItem(sorted);
    }

    internal static void Flatten(Sequence input, List<Item> items, int depth)
    {
        CheckDepth(depth, "array:flatten");
        foreach (Item item in input)
        {
            if (item is ArrayItem array)
            {
                foreach (Sequence member in array.Members)
                {
                    Flatten(member, items, depth + 1);
                }
            }
            else
            {
                items.Add(item);
            }
        }
    }
}
