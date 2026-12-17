using System.Text;
using Docryx.AD;
using Docryx.DMS.InMemory;
using Docryx.DMS.Model;
using Microsoft.Extensions.Options;

namespace Docryx.DMS.Tests;

public class DocumentServiceTests
{
    private static readonly DocryxUser Editor = new("docryx:editor", "editor", "Editor", RoleMapping.SquidexDefaults().Resolve("Editor"));
    private static readonly DocryxUser Reader = new("docryx:reader", "reader", "Reader", RoleMapping.SquidexDefaults().Resolve("Reader"));

    private readonly InMemoryDocumentRepository documents = new();
    private readonly InMemoryContentStore contents = new();
    private readonly InMemoryMetadataStore metadata = new();
    private readonly DocumentService sut;

    public DocumentServiceTests()
    {
        sut = new DocumentService(documents, contents, metadata, new AccessControl(), Options.Create(new DmsOptions { MaxContentBytes = 1024 }));
    }

    private static ContentUpload Text(string text) => ContentUpload.FromBytes("note.txt", "text/plain", Encoding.UTF8.GetBytes(text));

    private Task<DocumentHeader> CreateAsync() =>
        sut.CreateAsync(Editor, new NewDocument("Invoice 2026/001", "invoice-received", Text("v1"),
            new Dictionary<string, string> { ["supplier"] = "ACME" }), TestContext.Current.CancellationToken);

    [Fact]
    public async Task Create_writes_version_1_and_points_to_it()
    {
        var header = await CreateAsync();

        Assert.Equal(1, header.CurrentVersion);
        Assert.Equal(1, header.LastVersion);
        Assert.NotNull(header.CurrentContentId);
        Assert.NotNull(header.CurrentMetadataId);

        var versions = await sut.GetVersionsAsync(Reader, header.Id, TestContext.Current.CancellationToken);
        var v1 = Assert.Single(versions);
        Assert.Equal(VersionChange.Created, v1.Change);
        Assert.Equal(header.CurrentContentId, v1.ContentId);
    }

    [Fact]
    public async Task Versions_form_an_ascending_series_and_pointer_follows_the_latest()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();

        await sut.AddContentAsync(Editor, header.Id, Text("v2"), "second draft", ct);
        await sut.AddMetadataAsync(Editor, header.Id, new Dictionary<string, string> { ["paid"] = "yes" }, ct: ct);

        var versions = await sut.GetVersionsAsync(Reader, header.Id, ct);
        Assert.Equal([1L, 2L, 3L], versions.Select(v => v.Number));
        Assert.Equal([VersionChange.Created, VersionChange.Content, VersionChange.Metadata], versions.Select(v => v.Change));

        // Metadata-only version keeps the content of version 2.
        Assert.Equal(versions[1].ContentId, versions[2].ContentId);

        var current = await sut.GetAsync(Reader, header.Id, ct);
        Assert.Equal(3, current!.CurrentVersion);
        Assert.Equal(versions[2].MetadataId, current.CurrentMetadataId);
    }

    [Fact]
    public async Task Metadata_is_append_only_and_new_entry_is_a_full_snapshot()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();

        await sut.AddMetadataAsync(Editor, header.Id, new Dictionary<string, string> { ["paid"] = "yes" }, ct: ct);

        var history = await sut.GetMetadataHistoryAsync(Reader, header.Id, ct);
        Assert.Equal(2, history.Count);

        // The first entry is untouched.
        Assert.Equal(new Dictionary<string, string> { ["supplier"] = "ACME" }, history[0].Values);
        // The second entry contains old and new values.
        Assert.Equal(new Dictionary<string, string> { ["supplier"] = "ACME", ["paid"] = "yes" }, history[1].Values);
    }

    [Fact]
    public async Task Content_is_directly_accessible_by_id_and_by_version()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();
        var v2 = await sut.AddContentAsync(Editor, header.Id, Text("v2"), ct: ct);

        var direct = await sut.GetContentAsync(Reader, v2.ContentId, ct);
        Assert.Equal("v2", Encoding.UTF8.GetString(direct!.Data));
        Assert.Equal(64, direct.Sha256.Length);

        var first = await sut.GetVersionContentAsync(Reader, header.Id, 1, ct);
        Assert.Equal("v1", Encoding.UTF8.GetString(first!.Data));

        var current = await sut.GetCurrentContentAsync(Reader, header.Id, ct);
        Assert.Equal(v2.ContentId, current!.Id);
    }

    [Fact]
    public async Task Content_can_be_streamed_and_info_matches_bytes()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();

        await using var opened = await sut.OpenContentAsync(Reader, header.CurrentContentId!, ct);
        using var reader = new StreamReader(opened!.Stream);
        Assert.Equal("v1", await reader.ReadToEndAsync(ct));
        Assert.Equal(2, opened.Info.Length);
        Assert.Equal("note.txt", opened.Info.FileName);

        var info = await sut.GetContentInfoAsync(Reader, header.CurrentContentId!, ct);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("v1"u8.ToArray())), info!.Sha256);
    }

    [Fact]
    public async Task Unknown_document_type_is_rejected_and_code_is_normalized()
    {
        var ct = TestContext.Current.CancellationToken;

        await Assert.ThrowsAsync<UnknownDocumentTypeException>(() =>
            sut.CreateAsync(Editor, new NewDocument("x", "invoice", Text("x")), ct));

        var created = await sut.CreateAsync(Editor, new NewDocument("x", " Contract ", Text("x")), ct);
        Assert.Equal("contract", created.DocumentType);
    }

    [Fact]
    public void Configured_document_types_replace_the_defaults()
    {
        var options = new DmsOptions { DocumentTypes = [new() { Code = "a", Name = "A" }] };
        var service = new DocumentService(documents, contents, metadata, new AccessControl(), Options.Create(options));

        Assert.Equal(["a"], service.DocumentTypes.Select(t => t.Code));
        Assert.Equal(DocumentTypeCatalog.Defaults.Count, new DocumentTypeCatalog(null).All.Count);
    }

    [Fact]
    public void Duplicate_document_type_codes_are_rejected()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new DocumentTypeCatalog([new() { Code = "a" }, new() { Code = "A" }]));
    }

    [Fact]
    public async Task Reader_cannot_write()
    {
        await Assert.ThrowsAsync<DocryxAccessDeniedException>(() =>
            sut.CreateAsync(Reader, new NewDocument("x", "other", Text("x")), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Oversized_content_is_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();
        var big = ContentUpload.FromBytes("big.bin", "application/octet-stream", new byte[2048]);

        await Assert.ThrowsAsync<ContentTooLargeException>(() => sut.AddContentAsync(Editor, header.Id, big, ct: ct));

        // Nothing of the rejected upload is kept and the document still points to version 1.
        Assert.Equal(1, contents.BlobCount);
        Assert.Equal(1, (await sut.GetAsync(Reader, header.Id, ct))!.CurrentVersion);
    }

    [Fact]
    public async Task Concurrent_writers_never_reuse_a_version_number()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();

        await Task.WhenAll(Enumerable.Range(0, 20).Select(i =>
            Task.Run(() => sut.AddContentAsync(Editor, header.Id, Text($"c{i}"), ct: ct), ct)));

        var versions = await sut.GetVersionsAsync(Reader, header.Id, ct);
        Assert.Equal(Enumerable.Range(1, 21).Select(i => (long)i), versions.Select(v => v.Number));

        var current = await sut.GetAsync(Reader, header.Id, ct);
        Assert.Equal(21, current!.CurrentVersion);
    }
}
