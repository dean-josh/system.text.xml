using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Serialization;

// Round-trips models that use every kind of generated converter (objects, structs, records, enums, nullable values,
// arrays, lists, dictionaries, polymorphism, attributes, non-public and init-only members): the XML must be stable across
// a round trip and the values must survive it. Run the published Native AOT executable; it prints OK or the failures.

int failures = 0;

var order = new Order
{
    Id = 7,
    Status = OrderStatus.Shipped,
    Placed = new DateTime(2026, 10, 6, 9, 30, 0, DateTimeKind.Utc),
    Discount = 0.1m,
    Lines = [new Line("A-1", 2), new Line("B-2", 1)],
    Tags = ["new", "priority"],
    Totals = new() { ["net"] = 10.5m, ["tax"] = 2.1m },
    Shipping = new Address { Street = "1 Main St", Country = "NL" },
    Payment = new CardPayment { Amount = 12.6m, Last4 = "4242" },
    Flags = OrderFlags.Gift | OrderFlags.Express,
    Position = new Coordinates { X = 1, Y = 2 },
};

Check("order", order, AppXmlContext.Default.Order, back =>
    back.Id == 7 && back.Status == OrderStatus.Shipped && back.Placed == order.Placed && back.Discount == 0.1m &&
    back.Lines.SequenceEqual(order.Lines) && back.Tags.SequenceEqual(order.Tags) &&
    back.Totals.Count == 2 && back.Totals["tax"] == 2.1m &&
    back.Shipping is { Street: "1 Main St", Country: "NL" } &&
    back.Payment is CardPayment { Amount: 12.6m, Last4: "4242" } &&
    back.Flags == (OrderFlags.Gift | OrderFlags.Express) && back.Position is { X: 1, Y: 2 });

Check("account", Account.Create("acc-1", "secret"), AppXmlContext.Default.Account, back => back.Id == "acc-1" && back.GetToken() == "secret");

// A type the context does not describe must be rejected (no reflection fallback in the AOT build).
try
{
    XmlSerializer.Serialize(new Unlisted(), AppXmlContext.Default.Options);
    Fail("unlisted", "expected NotSupportedException");
}
catch (NotSupportedException)
{
}

Console.WriteLine(failures == 0 ? "OK" : $"{failures} failure(s)");
return failures == 0 ? 0 : 1;

void Check<T>(string name, T value, XmlNext.Text.Xml.Serialization.Metadata.XmlTypeInfo<T> typeInfo, Func<T, bool> isExpected)
{
    try
    {
        string xml = XmlSerializer.Serialize(value, typeInfo);
        Console.WriteLine($"{name}: {xml}");

        T? back = XmlSerializer.Deserialize(xml, typeInfo);
        if (back is null || !isExpected(back))
        {
            Fail(name, "the deserialized value differs from the original");
            return;
        }

        string again = XmlSerializer.Serialize(back, typeInfo);
        if (again != xml)
        {
            Fail(name, $"round trip{Environment.NewLine}  first:  {xml}{Environment.NewLine}  second: {again}");
        }
    }
    catch (Exception ex)
    {
        Fail(name, ex.ToString());
    }
}

void Fail(string name, string message)
{
    failures++;
    Console.WriteLine($"FAIL {name}: {message}");
}

[XmlSerializable(typeof(Order))]
[XmlSerializable(typeof(Account))]
internal partial class AppXmlContext : XmlSerializerContext
{
}

public enum OrderStatus
{
    Pending,
    Shipped,
}

[Flags]
public enum OrderFlags
{
    None = 0,
    Gift = 1,
    Express = 2,
}

public class Order
{
    [XmlAttribute]
    public int Id { get; set; }

    public OrderStatus Status { get; set; }

    public DateTime Placed { get; set; }

    public decimal? Discount { get; set; }

    public Line[] Lines { get; set; } = [];

    public List<string> Tags { get; set; } = [];

    public Dictionary<string, decimal> Totals { get; set; } = [];

    public Address? Shipping { get; set; }

    public Payment? Payment { get; set; }

    public OrderFlags Flags { get; set; }

    public Coordinates? Position { get; set; }
}

public record Line(string Sku, int Quantity);

public class Address
{
    public string Street { get; init; } = "";

    public string Country { get; init; } = "";
}

[XmlInclude(typeof(CardPayment))]
public class Payment
{
    public decimal Amount { get; set; }
}

public class CardPayment : Payment
{
    public string Last4 { get; set; } = "";
}

public struct Coordinates
{
    public int X { get; set; }

    public int Y { get; set; }
}

/// <summary>Non-public constructor and members, reached through [UnsafeAccessor].</summary>
public class Account
{
    [XmlConstructor]
    private Account()
    {
    }

    public static Account Create(string id, string token) => new() { Id = id, Token = token };

    [XmlIncludeMember]
    public string Id { get; private init; } = "";

    [XmlIncludeMember]
    private string Token { get; set; } = "";

    public string GetToken() => Token;
}

public class Unlisted
{
    public int Value { get; set; }
}
