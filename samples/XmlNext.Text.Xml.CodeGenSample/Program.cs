using XmlNext.Text.Xml;
using XmlNext.Text.Xml.Soap;
using CodeGenSample.Catalog;
using CodeGenSample.Library;

// Types generated at build time from Schemas\library.xsd (see the project file), serialized with the generated context.
var library = new Library { Name = "City library", Opened = new DateOnly(1921, 5, 1) };
library.Book.Add(new Book { Isbn = "978-0-00-000000-1", Title = "XML in practice", Author = { "A. Writer" }, Pages = 320 });
library.Book.Add(new Book { Isbn = "978-0-00-000000-2", Title = "Schemas", Author = { "B. Author", "C. Editor" }, Format = Format.EBook });

string xml = XmlSerializer.Serialize(library, LibraryXmlContext.Default.Library);
Console.WriteLine(xml);

Library read = XmlSerializer.Deserialize(xml, LibraryXmlContext.Default.Library)!;
Console.WriteLine($"{read.Book.Count} books; the second is {read.Book[1].Format}.");

// The service contract generated from Schemas\catalog.wsdl: a request envelope for its operation.
SoapOperation findBook = CatalogXmlContext.Default.ICatalog.FindOperation("FindBook")!;
var request = new FindBookRequestMessage { FindBook = new FindBook { Isbn = "978-0-00-000000-1" } };
Console.WriteLine();
Console.WriteLine($"{findBook.Action} -> {CatalogServiceEndpoints.CatalogSoap}");
Console.WriteLine(SoapSerializer.SerializeRequest(findBook, [request]));

// The client generated for the contract: a SoapClient over HttpClient, with the WSDL's address and SOAP version
// (register it with services.AddHttpClient<CatalogClient>() in an application).
var catalog = new CatalogClient(new HttpClient());
Console.WriteLine();
Console.WriteLine($"{nameof(CatalogClient)} posts to {catalog.Options.Endpoint} ({CatalogClient.DefaultEndpoint}).");
