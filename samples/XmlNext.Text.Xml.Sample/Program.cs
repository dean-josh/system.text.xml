using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Nodes;
using XmlNext.Text.Xml.Serialization;

// ---------------------------------------------------------------- serializer
var order = new Order
{
    Id = 42,
    Customer = "Contoso & Sons",
    Placed = new DateTime(2026, 10, 3, 9, 30, 0, DateTimeKind.Utc),
    Lines =
    {
        new OrderLine { Sku = "A-100", Quantity = 2, Price = 9.99m },
        new OrderLine { Sku = "B-200", Quantity = 1, Price = 120m },
    },
    Notes = { "fragile", "gift" },
};

var options = new XmlSerializerOptions { WriteIndented = true, WriteXmlDeclaration = true };
string xml = XmlSerializer.Serialize(order, options);
Console.WriteLine(xml);
Console.WriteLine();

Order roundTripped = XmlSerializer.Deserialize<Order>(xml)!;
Console.WriteLine($"Round-tripped order {roundTripped.Id} with {roundTripped.Lines.Count} lines for {roundTripped.Customer}.");
Console.WriteLine();

// ---------------------------------------------------------------- reader
var reader = new Utf8XmlReader("<doc><item id='1'>one</item><item id='2'>two</item></doc>"u8);
while (reader.Read())
{
    if (reader.TokenType == XmlTokenType.StartElement && reader.LocalNameEquals("item"u8))
    {
        reader.TryGetAttribute("id", out string? id);
        Console.WriteLine($"item {id}: {reader.ReadContentAsString()}");
    }
}

Console.WriteLine();

// ---------------------------------------------------------------- read-only DOM
using (XmlDocument document = XmlDocument.Parse(xml))
{
    foreach (XmlElement line in document.RootElement.GetElement("Lines").EnumerateElements("Line"))
    {
        Console.WriteLine($"{line.GetAttribute("sku")} x{line.GetElement("Quantity").GetInt32()}");
    }
}

Console.WriteLine();

// ---------------------------------------------------------------- mutable DOM
XmlElementNode root = XmlNode.Parse("<config><setting name='mode'>fast</setting></config>");
root.AddElement("setting", "on").SetAttribute("name", "logging");
Console.WriteLine(root.ToXmlString(new XmlWriterOptions { Indented = true }));

[XmlRoot("order")]
public class Order
{
    [XmlAttribute("id")]
    public int Id { get; set; }

    public string? Customer { get; set; }

    public DateTime Placed { get; set; }

    [XmlArrayItem("Line")]
    public List<OrderLine> Lines { get; set; } = new();

    [XmlElement("Note")]
    public List<string> Notes { get; set; } = new();
}

public class OrderLine
{
    [XmlAttribute("sku")]
    public string Sku { get; set; } = "";

    public int Quantity { get; set; }

    public decimal Price { get; set; }
}
