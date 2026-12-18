using System.Globalization;
using System.Text.Json.Nodes;
using Docryx.AD;
using Docryx.AD.Access;
using Docryx.DMS.InMemory;
using Docryx.DMS.Model;
using Docryx.DMS.Structures;
using Microsoft.Extensions.Options;

namespace Docryx.DMS.Tests;

public class StructuredDocumentServiceTests
{
    private static readonly DocryxUser Editor = new("docryx:editor", "editor", "Editor", RoleMapping.SquidexDefaults().Resolve("Editor"));
    private static readonly DocryxUser Reader = new("docryx:reader", "reader", "Reader", RoleMapping.SquidexDefaults().Resolve("Reader"));
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private readonly InMemoryContentStore contents = new();
    private readonly DocumentService documents;
    private readonly StructuredDocumentService sut;

    public StructuredDocumentServiceTests()
    {
        var options = Options.Create(new DmsOptions());
        var references = new ConfiguredReferenceDataProvider(options);
        documents = new DocumentService(new InMemoryDocumentRepository(), contents, new InMemoryMetadataStore(), references,
            new ConfiguredDataDictionaryProvider(options), new InMemoryFolderStore(), new InMemoryNumberSeriesStore(),
            new InMemoryNumberCounterStore(), new AccessControl(), new DocumentAuthorizer(new StaticAccessPolicyProvider()), options);
        sut = new StructuredDocumentService(documents, new ConfiguredContentStructureProvider(options), references,
            new Docryx.DMS.Lookups.LookupService(new Docryx.DMS.Lookups.ConfiguredLookupProvider(options), references));
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonObject Invoice(decimal unitPrice = 1000m) => new()
    {
        ["number"] = "2026-001",
        ["partner"] = "ACME s.r.o.",
        ["issueDate"] = "2026-12-18",
        ["dueDate"] = "2027-01-01",
        ["items"] = new JsonArray
        {
            new JsonObject { ["description"] = "Konzultace", ["quantity"] = 2, ["unitPrice"] = unitPrice, ["vatRate"] = 21 },
        },
    };

    [Fact]
    public async Task Values_of_lookup_fields_must_exist_in_their_lists()
    {
        var bad = Invoice();
        bad["currency"] = "XYZ";
        ((JsonObject)bad["items"]![0]!)["unit"] = "kssdsd";
        var ex = await Assert.ThrowsAsync<StructuredDataException>(() =>
            sut.CreateAsync(Editor, new NewStructuredDocument("Faktura", "invoice-issued", bad), Invariant, Ct));
        Assert.Equal(["currency", "items[1].unit"], ex.Errors.Select(e => e.Path));
        Assert.All(ex.Errors, e => Assert.Equal(StructuredDataProblem.NotInLookup, e.Problem));

        // Codes are compared ignoring case; numbers by value (VAT rate 21 = "21").
        var good = Invoice();
        good["currency"] = "eur";
        Assert.NotNull(await sut.CreateAsync(Editor, new NewStructuredDocument("Faktura", "invoice-issued", good), Invariant, Ct));

        // A postal code, address type and country typed by hand are checked too.
        var person = new JsonObject
        {
            ["firstName"] = "Jan",
            ["lastName"] = "Novák",
            ["addresses"] = new JsonArray { new JsonObject { ["description"] = "Chata", ["street"] = "Husova 1", ["zip"] = "506 01", ["city"] = "Jičín", ["country"] = "CZ" } },
        };
        var header = await sut.CreateAsync(Editor, new NewStructuredDocument("Jan Novák", "person", person), Invariant, Ct);
        ((JsonObject)person["addresses"]![0]!)["zip"] = "999 99";
        ex = await Assert.ThrowsAsync<StructuredDataException>(() =>
            sut.SaveAsync(Editor, header.Id, person, culture: Invariant, ct: Ct));
        Assert.Equal("addresses[1].zip", Assert.Single(ex.Errors).Path);
    }

    [Fact]
    public async Task Structure_of_a_type_has_localized_labels()
    {
        var structure = await sut.GetStructureAsync("invoice-issued", Ct);
        var cs = CultureInfo.GetCultureInfo("cs");

        Assert.NotNull(structure);
        Assert.Equal("Položky", Docryx.DMS.Localization.Resolve(structure.Find("items")!.Name, cs));
        Assert.Equal("Cena za jednotku", Docryx.DMS.Localization.Resolve(structure.Find("items")!.Fields.Single(f => f.Code == "unitPrice").Name, cs));
        Assert.Null(await sut.GetStructureAsync("contract", Ct));

        // Lookup lists survive the localization of the structure.
        var person = await sut.GetStructureAsync("person", Ct);
        var kind = person!.Find("phones")!.Fields.Single(f => f.Code == "kind");
        Assert.Equal("Typ", Docryx.DMS.Localization.Resolve(kind.Name, cs));
        Assert.Equal("lookup-contact-types", kind.Lookup);
        Assert.Equal("description", person.Find("addresses")!.Fields.Single(f => f.Code == "description").LookupColumn);
    }

    [Fact]
    public async Task Create_stores_the_data_as_json_content_and_fills_metadata()
    {
        var header = await sut.CreateAsync(Editor, new NewStructuredDocument("Faktura ACME", "invoice-issued", Invoice()), Invariant, Ct);

        var content = await documents.GetCurrentContentAsync(Editor, header.Id, Ct);
        Assert.Equal(ContentStructure.MediaType, content!.MediaType);
        Assert.Equal("Faktura ACME.json", content.FileName);

        var stored = await sut.GetAsync(Editor, header.Id, ct: Ct);
        Assert.Equal(2420m, (decimal)stored!.Data["total"]!);

        var entry = await documents.GetMetadataAsync(Editor, header.Id, ct: Ct);
        Assert.Equal("2420", entry!.Values["amount"]);
        Assert.Equal("ACME s.r.o.", entry.Values["partner"]);
        Assert.Equal("2026-001", entry.Values["number"]);
        Assert.Equal("2027-01-01", entry.Values["due-date"]);
        Assert.Equal("CZK", entry.Values["currency"]);
        Assert.False(entry.Values.ContainsKey("note"));
    }

    [Fact]
    public async Task Save_adds_a_content_version_and_updates_metadata_in_the_same_version()
    {
        var header = await sut.CreateAsync(Editor, new NewStructuredDocument("Faktura", "invoice-issued", Invoice()), Invariant, Ct);
        var firstContent = header.CurrentContentId;

        var version = await sut.SaveAsync(Editor, header.Id, Invoice(1500m), "price changed", Invariant, Ct);

        Assert.NotNull(version);
        Assert.Equal(2, version.Number);
        Assert.Equal(DocumentAction.ContentAdded, version.Action);
        var entry = await documents.GetMetadataAsync(Editor, header.Id, ct: Ct);
        Assert.Equal("3630", entry!.Values["amount"]);
        Assert.Contains("content", entry.ChangedFields);
        Assert.Contains(DocumentService.ValuePrefix + "amount", entry.ChangedFields);

        // The first content is unchanged (immutable) and still readable.
        var old = await sut.GetAsync(Editor, header.Id, 1, Ct);
        Assert.Equal(2420m, (decimal)old!.Data["total"]!);
        Assert.Equal(firstContent, old.Content.Id);
        Assert.True((await documents.VerifyAsync(Editor, header.Id, ct: Ct)).IsValid);
    }

    [Fact]
    public async Task Saving_the_same_data_creates_no_version()
    {
        var header = await sut.CreateAsync(Editor, new NewStructuredDocument("Faktura", "invoice-issued", Invoice()), Invariant, Ct);

        Assert.Null(await sut.SaveAsync(Editor, header.Id, Invoice(), ct: Ct));
        Assert.Equal(1, (await documents.GetAsync(Editor, header.Id, Ct))!.CurrentVersion);
    }

    [Fact]
    public async Task Invalid_data_are_rejected_before_anything_is_stored()
    {
        var input = Invoice();
        input.Remove("partner");

        await Assert.ThrowsAsync<StructuredDataException>(() =>
            sut.CreateAsync(Editor, new NewStructuredDocument("Faktura", "invoice-issued", input), Invariant, Ct));
        Assert.Empty((await documents.ListAsync(Editor, ct: Ct)));
    }

    [Fact]
    public async Task Types_without_a_structure_and_file_content_are_reported()
    {
        await Assert.ThrowsAsync<NotStructuredException>(() =>
            sut.CreateAsync(Editor, new NewStructuredDocument("Smlouva", "contract", Invoice()), Invariant, Ct));

        var file = await documents.CreateAsync(Editor, new NewDocument("Sken", "invoice-received",
            ContentUpload.FromBytes("scan.pdf", "application/pdf", [1, 2, 3])), Ct);
        Assert.Null(await sut.GetAsync(Editor, file.Id, ct: Ct));

        // A scanned invoice can get structured content later; it becomes the next version.
        var version = await sut.SaveAsync(Editor, file.Id, Invoice(), ct: Ct, culture: Invariant);
        Assert.Equal(2, version!.Number);
        Assert.NotNull(await sut.GetAsync(Editor, file.Id, ct: Ct));
    }

    [Fact]
    public async Task Saving_needs_the_edit_level()
    {
        var header = await sut.CreateAsync(Editor, new NewStructuredDocument("Faktura", "invoice-issued", Invoice()), Invariant, Ct);

        await Assert.ThrowsAsync<DocryxAccessDeniedException>(() => sut.SaveAsync(Reader, header.Id, Invoice(2000m), ct: Ct));
    }
}
