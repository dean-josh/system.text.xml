using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using SXS = System.Xml.Serialization;
using TX = XmlNext.Text.Xml;

namespace XmlNext.Text.Xml.StartupProbe;

/// <summary>
/// Runs one scenario once and prints <c>runtimeMs,contractMs,firstMs,secondMs</c>:
/// <list type="bullet">
/// <item><c>runtimeMs</c>: from process start to <c>Main</c> (runtime startup, the same for every scenario).</item>
/// <item><c>contractMs</c>: creating the serializer / contract for Order.</item>
/// <item><c>firstMs</c>: the first serialization of a 10-line Order (JIT of the serialization path).</item>
/// <item><c>secondMs</c>: the second one (mostly warm; shows what is left after the first call).</item>
/// </list>
/// Scenarios: <c>systemxml</c>, <c>reflection</c>, <c>generated</c>. With <c>--assemblies</c>, the assemblies loaded at
/// the end are listed on standard error, followed by each assembly loaded after <c>Main</c> started with the stack that
/// caused the load (to see which ones a scenario pulls in, and why). The timings are not meaningful with this option.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        double runtimeMs = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalMilliseconds;
        bool listAssemblies = Array.IndexOf(args, "--assemblies") >= 0;
        List<string>? loads = listAssemblies ? TraceAssemblyLoads() : null;
        string scenario = args.Length > 0 ? args[0] : "generated";
        Order order = Data.CreateOrder(10);

        long t0 = Stopwatch.GetTimestamp();
        Func<int> serialize;
        switch (scenario)
        {
            case "systemxml":
                serialize = CreateSystemXml(order); // a method of its own, so Main does not load System.Private.Xml
                break;
            case "reflection":
                TX.XmlSerializerOptions.Default.GetTypeInfo(typeof(Order));
                serialize = () => TX.XmlSerializer.SerializeToUtf8Bytes(order).Length;
                break;
            case "generated":
                TX.Serialization.Metadata.XmlTypeInfo<Order> typeInfo = ProbeXmlContext.Default.Order;
                serialize = () => TX.XmlSerializer.SerializeToUtf8Bytes(order, typeInfo).Length;
                break;
            default:
                Console.Error.WriteLine("Scenarios: systemxml, reflection, generated");
                return 1;
        }

        long t1 = Stopwatch.GetTimestamp();
        int length = serialize();
        long t2 = Stopwatch.GetTimestamp();
        length += serialize();
        long t3 = Stopwatch.GetTimestamp();

        if (loads is not null)
        {
            var names = new List<string>();
            foreach (System.Reflection.Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                names.Add(assembly.GetName().Name ?? "?");
            }

            names.Sort(StringComparer.Ordinal);
            Console.Error.WriteLine("Loaded assemblies:");
            Console.Error.WriteLine(string.Join(Environment.NewLine, names));
            Console.Error.WriteLine();
            Console.Error.WriteLine("Loaded after Main started (with the code that caused the load):");
            Console.Error.WriteLine(string.Join(Environment.NewLine, loads));
        }

        Console.WriteLine(string.Join(",",
            Format(runtimeMs),
            Format(Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds),
            Format(Stopwatch.GetElapsedTime(t1, t2).TotalMilliseconds),
            Format(Stopwatch.GetElapsedTime(t2, t3).TotalMilliseconds)));
        return length > 0 ? 0 : 2;
    }

    // Records every assembly loaded from now on, with the frames of the stack that caused it. When the JIT loads an
    // assembly to compile a method, the top frame is the caller of the method being compiled.
    private static List<string> TraceAssemblyLoads()
    {
        var loads = new List<string>();
        AppDomain.CurrentDomain.AssemblyLoad += (_, e) =>
        {
            var text = new StringBuilder();
            text.Append("== ").Append(e.LoadedAssembly.GetName().Name).AppendLine();
            StackFrame[] frames = new StackTrace(1, false).GetFrames();
            int shown = 0;
            foreach (StackFrame frame in frames)
            {
                System.Reflection.MethodBase? method = frame.GetMethod();
                if (method is null)
                {
                    continue;
                }

                text.Append("     at ").Append(method.DeclaringType?.FullName).Append('.').Append(method.Name).AppendLine();
                if (++shown == 25)
                {
                    break;
                }
            }

            lock (loads)
            {
                loads.Add(text.ToString());
            }
        };

        return loads;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static Func<int> CreateSystemXml(Order order)
    {
        var serializer = new SXS.XmlSerializer(typeof(Order));
        return () =>
        {
            var stream = new MemoryStream();
            serializer.Serialize(stream, order);
            return (int)stream.Length;
        };
    }

    private static string Format(double ms) => ms.ToString("0.000", CultureInfo.InvariantCulture);
}

// The same model as the benchmarks (root "Order", wrapper "Lines", items "Line").
public class Order
{
    public int Id { get; set; }
    public string Customer { get; set; } = "";
    public DateTime Placed { get; set; }
    public List<Line> Lines { get; set; } = new();
}

public class Line
{
    public string Sku { get; set; } = "";
    public int Quantity { get; set; }
    public decimal Price { get; set; }
}

internal static class Data
{
    public static Order CreateOrder(int lines)
    {
        var order = new Order { Id = 42, Customer = "Contoso & Sons", Placed = new DateTime(2026, 10, 4, 9, 30, 0, DateTimeKind.Utc) };
        for (int i = 0; i < lines; i++)
        {
            order.Lines.Add(new Line { Sku = "SKU-" + i, Quantity = i % 7 + 1, Price = 9.99m + i });
        }

        return order;
    }
}

[TX.Serialization.XmlSerializable(typeof(Order))]
internal partial class ProbeXmlContext : TX.Serialization.XmlSerializerContext
{
}
