using System.Text;
using Docryx.AD;
using Docryx.AD.Access;
using Docryx.DMS.InMemory;
using Docryx.DMS.Model;
using Docryx.DMS.Squidex;
using Docryx.DMS.Structures;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using global::Squidex.ClientLibrary;

namespace Docryx.DMS.Tests;

public class ContentTableTests
{
    private static readonly DocryxUser Editor = new("docryx:editor", "editor", "Editor", RoleMapping.SquidexDefaults().Resolve("Editor"));

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Json_is_stored_as_a_document_and_gives_back_the_same_bytes()
    {
        var bytes = Encoding.UTF8.GetBytes("{\n  \"partner\": \"ACME s.r.o.\",\n  \"total\": 2420.00,\n  \"items\": [\n    {\n      \"quantity\": 2,\n      \"paid\": true,\n      \"note\": null\n    }\n  ]\n}");
        var value = ContentRows.Encode(bytes, ContentStructure.MediaType);

        var document = Assert.IsType<BsonDocument>(value);
        Assert.Equal("ACME s.r.o.", document["partner"].AsString);
        Assert.Equal(2420.00m, document["total"].AsDecimal);
        Assert.Equal(bytes, ContentRows.Decode(value));
    }

    [Theory]
    [InlineData("text/markdown", "# Nadpis\n\nŽluťoučký kůň")]
    [InlineData("text/plain", "plain text")]
    [InlineData("application/json", "{\"a\": 1e2}")] // not written back the same way, so kept as text
    [InlineData("application/json", "[1, 2,")] // broken JSON
    public void Text_is_stored_as_a_string(string mediaType, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var value = ContentRows.Encode(bytes, mediaType);

        Assert.Equal(text, Assert.IsType<BsonString>(value).Value);
        Assert.Equal(bytes, ContentRows.Decode(value));
    }

    [Theory]
    [InlineData("application/pdf")]
    [InlineData("text/plain")] // not valid UTF-8
    public void Other_content_is_stored_as_binary(string mediaType)
    {
        byte[] bytes = [0x25, 0x50, 0x44, 0x46, 0xff, 0xfe, 0x00, 0x80];
        var value = ContentRows.Encode(bytes, mediaType);

        Assert.IsType<BsonBinaryData>(value);
        Assert.Equal(bytes, ContentRows.Decode(value));
    }

    [Theory]
    [InlineData("dms_invoices", true)]
    [InlineData("Invoices2026", true)]
    [InlineData("documents", false)]
    [InlineData("document_contents", false)]
    [InlineData("dms-invoices", false)]
    [InlineData("a.b", false)]
    [InlineData("", false)]
    public void Table_names_are_checked(string name, bool valid) => Assert.Equal(valid, ContentRows.IsValidTableName(name));

    [Fact]
    public void Squidex_schema_tag_names_the_table()
    {
        static SchemaDto Schema(params string[] tags) => new() { Name = "dms-invoices", Properties = new SchemaPropertiesDto { Tags = [.. tags] }, Fields = [] };

        Assert.Equal("dms_invoices", SquidexDataDictionaryProvider.TableOf(Schema("other", "table: dms_invoices")));
        Assert.Null(SquidexDataDictionaryProvider.TableOf(Schema()));
        Assert.Throws<InvalidOperationException>(() => SquidexDataDictionaryProvider.TableOf(Schema("table:documents")));
    }

    [Fact]
    public async Task Every_version_adds_a_row_whose_id_is_the_metadata_entry_id()
    {
        var options = Options.Create(new DmsOptions());
        var references = new ConfiguredReferenceDataProvider(options);
        var contents = new InMemoryContentStore();
        var metadata = new InMemoryMetadataStore();
        var documents = new DocumentService(new InMemoryDocumentRepository(), contents, metadata, references,
            new ConfiguredDataDictionaryProvider(options), new InMemoryFolderStore(), new InMemoryNumberSeriesStore(),
            new InMemoryNumberCounterStore(), new AccessControl(), new StaticAccessPolicyProvider(), options);

        var header = await documents.CreateAsync(Editor, new NewDocument("Faktura", "invoice-received",
            ContentUpload.FromBytes("faktura.md", "text/markdown", Encoding.UTF8.GetBytes("# Faktura 1"))), Ct);
        var v2 = await documents.AddContentAsync(Editor, header.Id,
            ContentUpload.FromBytes("faktura.md", "text/markdown", Encoding.UTF8.GetBytes("# Faktura 2")), ct: Ct);

        foreach (var (contentId, text) in new[] { (header.CurrentContentId!, "# Faktura 1"), (v2.ContentId, "# Faktura 2") })
        {
            // The row lives in the dictionary's table and shares its id with the Squidex entry.
            Assert.Equal(text, contents.Row("dms_invoices", contentId)!.AsString);
            Assert.Equal(contentId, (await metadata.GetAsync("dms-invoices", contentId, Ct))!.Content.ContentId);
            Assert.Equal("dms_invoices", (await documents.GetContentInfoAsync(Editor, contentId, Ct))!.Table);
        }

        Assert.Equal(v2.ContentId, v2.MetadataId);
        Assert.Equal("# Faktura 2", Encoding.UTF8.GetString((await documents.GetCurrentContentAsync(Editor, header.Id, Ct))!.Data));
        Assert.True((await documents.VerifyAsync(Editor, header.Id, ct: Ct)).IsValid);

        // A metadata-only change stores no content and gets its own entry id.
        var v3 = await documents.AddMetadataAsync(Editor, header.Id, new MetadataChange(Title: "Faktura ACME"), ct: Ct);
        Assert.Equal(v2.ContentId, v3.ContentId);
        Assert.NotEqual(v3.ContentId, v3.MetadataId);
    }
}
