using System.Collections.Generic;
using XmlNext.Text.Xml.XPath;

namespace XmlNext.Text.Xml.XPath3;

internal static partial class FunctionLibrary
{
    // ------------------------------------------------------------------ higher-order functions (section 16)

    private static void RegisterHigherOrder()
    {
        Fn("for-each", [Any, Function1], Any, (a, c) =>
        {
            var function = (FunctionItem)a[1][0];
            var results = new List<Item>();
            foreach (Item item in a[0])
            {
                results.AddRange(function.Invoke([item], c));
            }

            return Sequence.From(results);
        });
        Fn("filter", [Any, Function1], Any, (a, c) =>
        {
            var function = (FunctionItem)a[1][0];
            var results = new List<Item>();
            foreach (Item item in a[0])
            {
                Sequence keep = function.Invoke([item], c);
                if (keep.Count != 1 || keep[0] is not BooleanValue b)
                {
                    throw XPath3Errors.Type("the function of filter() must return one xs:boolean");
                }

                if (b.Value)
                {
                    results.Add(item);
                }
            }

            return Sequence.From(results);
        });
        Fn("fold-left", [Any, Any, Function1], Any, (a, c) =>
        {
            var function = (FunctionItem)a[2][0];
            Sequence accumulator = a[1];
            foreach (Item item in a[0])
            {
                accumulator = function.Invoke([accumulator, item], c);
            }

            return accumulator;
        });
        Fn("fold-right", [Any, Any, Function1], Any, (a, c) =>
        {
            var function = (FunctionItem)a[2][0];
            Sequence accumulator = a[1];
            for (int i = a[0].Count - 1; i >= 0; i--)
            {
                accumulator = function.Invoke([a[0][i], accumulator], c);
            }

            return accumulator;
        });
        Fn("for-each-pair", [Any, Any, Function1], Any, (a, c) =>
        {
            var function = (FunctionItem)a[2][0];
            var results = new List<Item>();
            int count = Math.Min(a[0].Count, a[1].Count);
            for (int i = 0; i < count; i++)
            {
                results.AddRange(function.Invoke([a[0][i], a[1][i]], c));
            }

            return Sequence.From(results);
        });
        Fn("sort", [Any], Any, (a, c) => Sort(a[0], null, c));
        Fn("sort", [Any, StrOpt], Any, (a, c) =>
        {
            if (a[1].Count > 0)
            {
                CheckCollation(a[1]);
            }

            return Sort(a[0], null, c);
        });
        Fn("sort", [Any, StrOpt, Function1], Any, (a, c) =>
        {
            if (a[1].Count > 0)
            {
                CheckCollation(a[1]);
            }

            return Sort(a[0], (FunctionItem)a[2][0], c);
        });
        Fn("apply", [Function1, new SequenceType(new ArrayItemType(), Occurrence.One)], Any, (a, c) =>
        {
            var function = (FunctionItem)a[0][0];
            var array = (ArrayItem)a[1][0];
            if (array.Members.Count != function.Arity)
            {
                throw XPath3Errors.Error("FOAP0001", $"apply(): the function has {function.Arity} parameter(s) and the array {array.Members.Count} member(s)");
            }

            var arguments = new Sequence[array.Members.Count];
            for (int i = 0; i < arguments.Length; i++)
            {
                arguments[i] = array.Members[i];
            }

            return function.Invoke(arguments, c);
        });
        Fn("function-lookup", [SequenceType.Atomic(XsType.QName), Int1], new SequenceType(new FunctionItemType(null), Occurrence.ZeroOrOne), (a, c) =>
        {
            XName3 name = ((QNameValue)a[0][0]).Name;
            FunctionDefinition? definition = Find(name, (int)Int(a[1]));
            return definition is null ? Sequence.Empty : new DefinitionFunctionItem(definition, FunctionCallExpr.Snapshot(c));
        }, usesFocus: true);
        Fn("function-name", [Function1], QNameOpt, (a, _) => ((FunctionItem)a[0][0]).Name is { } name ? new QNameValue(name) : Sequence.Empty);
        Fn("function-arity", [Function1], Int1, (a, _) => I(((FunctionItem)a[0][0]).Arity));
    }

    /// <summary>fn:sort: stable, by the atomized keys (lt; NaN first; incomparable keys are an error).</summary>
    private static Sequence Sort(Sequence input, FunctionItem? key, DynamicContext context)
    {
        int count = input.Count;
        var keys = new Sequence[count];
        for (int i = 0; i < count; i++)
        {
            keys[i] = Values.Atomize(key is null ? input[i] : key.Invoke([input[i]], context), context.Model);
        }

        var order = new int[count];
        for (int i = 0; i < count; i++)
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
            // Array.Sort wraps the comparer's exceptions (keys that cannot be compared: XPTY0004).
            throw error;
        }

        var sorted = new Item[count];
        for (int i = 0; i < count; i++)
        {
            sorted[i] = input[order[i]];
        }

        return Sequence.From(sorted);
    }

    private static int CompareKeys(Sequence a, Sequence b)
    {
        int length = Math.Min(a.Count, b.Count);
        for (int i = 0; i < length; i++)
        {
            AtomicValue x = Normalized((AtomicValue)a[i]);
            AtomicValue y = Normalized((AtomicValue)b[i]);
            bool nanX = x is DoubleValue dx && double.IsNaN(dx.Value);
            bool nanY = y is DoubleValue dy && double.IsNaN(dy.Value);
            if (nanX || nanY)
            {
                if (nanX && nanY)
                {
                    continue;
                }

                return nanX ? -1 : 1;
            }

            int c = Operations.Compare(x, y, equalityOnly: false) ?? 0;
            if (c != 0)
            {
                return c;
            }
        }

        return a.Count.CompareTo(b.Count);
    }
}
