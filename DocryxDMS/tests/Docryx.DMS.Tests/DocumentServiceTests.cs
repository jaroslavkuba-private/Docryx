using System.Globalization;
using System.Text;
using Docryx.AD;
using Docryx.AD.Access;
using Docryx.DMS.Abstractions;
using Docryx.DMS.InMemory;
using Docryx.DMS.Model;
using Microsoft.Extensions.Options;

namespace Docryx.DMS.Tests;

public class DocumentServiceTests
{
    private static readonly DocryxUser Editor = new("docryx:editor", "editor", "Editor", RoleMapping.SquidexDefaults().Resolve("Editor"));
    private static readonly DocryxUser Owner = new("docryx:owner", "owner", "Owner", RoleMapping.SquidexDefaults().Resolve("Owner"));
    private static readonly DocryxUser Reader = new("docryx:reader", "reader", "Reader", RoleMapping.SquidexDefaults().Resolve("Reader"));

    // Docryx roles: "accounting" edits invoices and reads everything else; "hr" deletes HR documents only.
    private static readonly StaticAccessPolicyProvider Policy = new(
        [
            new AccessRole
            {
                Code = "accounting",
                Rules = [new AccessRule("invoice-received", AccessLevel.Edit), new AccessRule(AccessRule.AnyType, AccessLevel.Read)],
            },
            new AccessRole { Code = "hr", Rules = [new AccessRule("hr", AccessLevel.Delete)] },
        ],
        [new UserRoles("docryx:clerk", ["accounting"]), new UserRoles("docryx:hrman", ["hr"])]);

    // Squidex role Reader, but Docryx roles decide once assigned.
    private static readonly DocryxUser Clerk = new("docryx:clerk", "clerk", "Reader", RoleMapping.SquidexDefaults().Resolve("Reader"));
    private static readonly DocryxUser HrMan = new("docryx:hrman", "hrman", "Reader", RoleMapping.SquidexDefaults().Resolve("Reader"));

    private readonly InMemoryDocumentRepository documents = new();
    private readonly InMemoryContentStore contents = new();
    private readonly InMemoryMetadataStore metadata = new();
    private readonly InMemoryFolderStore folders = new();
    private readonly DocumentService sut;

    public DocumentServiceTests()
    {
        var options = Options.Create(new DmsOptions { MaxContentBytes = 1024 });
        sut = new DocumentService(documents, contents, metadata, new ConfiguredReferenceDataProvider(options), new ConfiguredDataDictionaryProvider(options), folders, new InMemoryNumberSeriesStore(), new InMemoryNumberCounterStore(), new AccessControl(), new DocumentAuthorizer(Policy), options);
    }

    private static ContentUpload Text(string text) => ContentUpload.FromBytes("note.txt", "text/plain", Encoding.UTF8.GetBytes(text));

    private Task<DocumentHeader> CreateAsync() =>
        sut.CreateAsync(Editor, new NewDocument("Invoice 2026/001", "invoice-received", Text("v1"),
            new Dictionary<string, string> { ["partner"] = "ACME" }), TestContext.Current.CancellationToken);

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
        Assert.Equal(DocumentAction.Created, v1.Action);
        Assert.Equal(header.CurrentContentId, v1.ContentId);
    }

    [Fact]
    public async Task Versions_form_an_ascending_series_and_pointer_follows_the_latest()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();

        await sut.AddContentAsync(Editor, header.Id, Text("v2"), "second draft", ct);
        await sut.AddMetadataAsync(Editor, header.Id, new MetadataChange(Values: new Dictionary<string, string> { ["note"] = "paid" }), ct: ct);

        var versions = await sut.GetVersionsAsync(Reader, header.Id, ct);
        Assert.Equal([1L, 2L, 3L], versions.Select(v => v.Number));
        Assert.Equal([DocumentAction.Created, DocumentAction.ContentAdded, DocumentAction.MetadataChanged], versions.Select(v => v.Action));

        // Every version has its own metadata entry; a metadata-only version keeps the content of version 2.
        Assert.Equal(3, versions.Select(v => v.MetadataId).Distinct().Count());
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

        await sut.AddMetadataAsync(Editor, header.Id, new MetadataChange(Values: new Dictionary<string, string> { ["note"] = "paid" }), ct: ct);

        var history = await sut.GetMetadataHistoryAsync(Reader, header.Id, ct);
        Assert.Equal(2, history.Count);

        // The first entry is untouched.
        Assert.Equal(new Dictionary<string, string> { ["partner"] = "ACME" }, history[0].Values);
        // The second entry contains old and new values and says what changed.
        Assert.Equal(new Dictionary<string, string> { ["partner"] = "ACME", ["note"] = "paid" }, history[1].Values);
        Assert.Equal(["values.note"], history[1].ChangedFields);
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

        await Assert.ThrowsAsync<UnknownReferenceException>(() =>
            sut.CreateAsync(Editor, new NewDocument("x", "invoice", Text("x")), ct));

        var created = await sut.CreateAsync(Editor, new NewDocument("x", " Contract ", Text("x")), ct);
        Assert.Equal("contract", created.DocumentType);
    }

    [Fact]
    public async Task Inactive_document_type_cannot_be_used_for_new_documents()
    {
        var ct = TestContext.Current.CancellationToken;
        var inactive = ReferenceItem.Create("old", 1, "Old", "Starý");
        inactive.IsActive = false;
        var options = Options.Create(new DmsOptions { DocumentTypes = [inactive, ReferenceItem.Create("new", 2, "New", "Nový")] });
        var service = new DocumentService(documents, contents, metadata, new ConfiguredReferenceDataProvider(options), new ConfiguredDataDictionaryProvider(options), folders, new InMemoryNumberSeriesStore(), new InMemoryNumberCounterStore(), new AccessControl(), new DocumentAuthorizer(Policy), options);

        var types = await service.GetDocumentTypesAsync(ct);
        Assert.Equal(["new"], types.Active.Select(t => t.Code));
        Assert.Equal("Old", types.Find("old")!.GetName(CultureInfo.GetCultureInfo("en")));

        await Assert.ThrowsAsync<UnknownReferenceException>(() =>
            service.CreateAsync(Editor, new NewDocument("x", "old", Text("x")), ct));
    }

    [Fact]
    public void Duplicate_reference_codes_are_rejected()
    {
        Assert.Throws<InvalidOperationException>(() =>
            new ReferenceCatalog("t", [new() { Code = "a" }, new() { Code = "A" }]));
    }

    [Fact]
    public async Task Every_entry_records_who_when_what_and_resulting_state()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();
        await sut.AddContentAsync(Editor, header.Id, Text("v2"), "scan replaced", ct);

        var history = await sut.GetMetadataHistoryAsync(Reader, header.Id, ct);
        Assert.Equal([1L, 2L], history.Select(e => e.VersionNumber));

        var created = history[0];
        Assert.Equal(DocumentAction.Created, created.Action);
        Assert.Equal(Editor.Id, created.ActorId);
        Assert.Equal(Editor.DisplayName, created.ActorName);
        Assert.Equal(0, created.OccurredAt.Millisecond);
        Assert.Equal(["title", "documentType", "content", "values.partner"], created.ChangedFields);
        Assert.Equal("Invoice 2026/001", created.Title);
        Assert.Equal("invoice-received", created.DocumentType);

        var content = history[1];
        Assert.Equal(DocumentAction.ContentAdded, content.Action);
        Assert.Equal("scan replaced", content.Reason);
        Assert.Equal(["content"], content.ChangedFields);
        Assert.NotEqual(created.Content.ContentId, content.Content.ContentId);
        Assert.Equal(created.Values, content.Values);
        Assert.Equal(MetadataHasher.Compute(content), content.Hash);
    }

    [Fact]
    public async Task Title_and_type_change_through_metadata()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();

        await sut.AddMetadataAsync(Editor, header.Id, new MetadataChange(Title: "Invoice 2026/001 (paid)", DocumentType: "invoice-issued"), ct: ct);

        var current = await sut.GetAsync(Reader, header.Id, ct);
        Assert.Equal("Invoice 2026/001 (paid)", current!.Title);
        Assert.Equal("invoice-issued", current.DocumentType);
        Assert.Equal(["title", "documentType"], (await sut.GetMetadataAsync(Reader, header.Id, current.CurrentMetadataId!, ct))!.ChangedFields);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            sut.AddMetadataAsync(Editor, header.Id, new MetadataChange(Title: current.Title), ct: ct));
    }

    [Fact]
    public async Task Delete_is_a_metadata_entry_and_keeps_content_and_history()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();

        var deleted = await sut.DeleteAsync(Owner, header.Id, "duplicate upload", ct);
        Assert.Equal(DocumentAction.Deleted, deleted.Action);
        Assert.True(deleted.IsDeleted);

        Assert.Empty(await sut.ListAsync(Reader, ct: ct));
        Assert.Single(await sut.ListAsync(Reader, new DocumentQuery(IncludeDeleted: true), ct));

        // Content stays immutable and readable; the deleted version still points to it.
        Assert.Equal(header.CurrentContentId, deleted.ContentId);
        Assert.NotNull(await sut.GetContentAsync(Reader, deleted.ContentId, ct));

        var entry = (await sut.GetMetadataHistoryAsync(Reader, header.Id, ct))[^1];
        Assert.Equal("duplicate upload", entry.Reason);
        Assert.Equal(["isDeleted"], entry.ChangedFields);
        Assert.True(entry.IsDeleted);

        // A deleted document cannot be changed until it is restored.
        await Assert.ThrowsAsync<DocumentDeletedException>(() => sut.AddContentAsync(Editor, header.Id, Text("x"), ct: ct));

        var restored = await sut.RestoreAsync(Owner, header.Id, "deleted by mistake", ct);
        Assert.Equal(3, restored.Number);
        Assert.False((await sut.GetAsync(Reader, header.Id, ct))!.IsDeleted);
    }

    [Fact]
    public async Task Metadata_is_stored_in_the_data_dictionary_of_the_type()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();
        await sut.CreateAsync(Editor, new NewDocument("Lease", "contract", Text("x")), ct);

        Assert.Equal("dms-invoices", header.DataDictionary);
        Assert.Equal(1, metadata.CountIn("dms-invoices"));
        Assert.Equal(1, metadata.CountIn("dms-contracts"));

        var dictionary = await sut.GetDataDictionaryAsync("invoice-received", ct);
        var due = dictionary.Find("due-date")!;
        Assert.Equal(MetadataFieldType.Date, due.Type);
        Assert.Equal("Datum splatnosti", Localization.Resolve(due.Name, CultureInfo.GetCultureInfo("cs")));
    }

    [Fact]
    public async Task Values_are_validated_and_normalized_by_field_type()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();

        await Assert.ThrowsAsync<MetadataValueException>(() =>
            sut.AddMetadataAsync(Editor, header.Id, new MetadataChange(Values: new Dictionary<string, string> { ["amount"] = "a lot" }), ct: ct));

        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("cs-CZ");
        try
        {
            await sut.AddMetadataAsync(Editor, header.Id, new MetadataChange(Values: new Dictionary<string, string>
            {
                ["amount"] = "1 200,50",
                ["due-date"] = "18.12.2026",
            }), ct: ct);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }

        var current = (await sut.GetMetadataAsync(Reader, header.Id, ct: ct))!;
        Assert.Equal("1200.5", current.Values["amount"]);
        Assert.Equal("2026-12-18", current.Values["due-date"]);

        // An empty value removes the key.
        await sut.AddMetadataAsync(Editor, header.Id, new MetadataChange(Values: new Dictionary<string, string> { ["partner"] = " " }), ct: ct);
        current = (await sut.GetMetadataAsync(Reader, header.Id, ct: ct))!;
        Assert.False(current.Values.ContainsKey("partner"));
        Assert.Equal(["values.partner"], current.ChangedFields);
    }

    [Fact]
    public async Task Type_cannot_change_to_a_type_in_another_data_dictionary()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            sut.AddMetadataAsync(Editor, header.Id, new MetadataChange(DocumentType: "contract"), ct: ct));
    }

    [Fact]
    public async Task Extra_values_outside_the_dictionary_can_be_added_any_time()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();

        await sut.AddMetadataAsync(Editor, header.Id, new MetadataChange(Values: new Dictionary<string, string> { ["project"] = "Alpha" }), ct: ct);

        var current = (await sut.GetMetadataAsync(Reader, header.Id, ct: ct))!;
        Assert.Equal("Alpha", current.Values["project"]);
        Assert.True((await sut.VerifyAsync(Reader, header.Id, ct: ct)).IsValid);
    }

    [Fact]
    public async Task Documents_live_in_a_folder_tree_and_moving_is_a_metadata_entry()
    {
        var ct = TestContext.Current.CancellationToken;
        var accounting = await sut.CreateFolderAsync(Editor, "Accounting", ct: ct);
        var year = await sut.CreateFolderAsync(Editor, "2026", accounting.Id, ct);
        await Assert.ThrowsAsync<FolderNameTakenException>(() => sut.CreateFolderAsync(Editor, "accounting", ct: ct));

        var doc = await sut.CreateAsync(Editor, new NewDocument("Invoice", "invoice-received", Text("x"), FolderId: year.Id), ct);
        Assert.Equal(year.Id, doc.FolderId);
        Assert.Equal("Accounting / 2026", (await sut.GetFoldersAsync(Reader, ct)).PathOf(doc.FolderId));

        Assert.Single(await sut.ListAsync(Reader, new DocumentQuery(FolderId: year.Id), ct));
        Assert.Empty(await sut.ListAsync(Reader, new DocumentQuery(FolderId: accounting.Id), ct));
        Assert.Empty(await sut.ListAsync(Reader, new DocumentQuery(FolderId: string.Empty), ct));

        // A non-empty folder cannot be deleted.
        await Assert.ThrowsAsync<FolderNotEmptyException>(() => sut.DeleteFolderAsync(Owner, year.Id, ct));

        await sut.AddMetadataAsync(Editor, doc.Id, new MetadataChange(FolderId: accounting.Id), ct: ct);
        var entry = (await sut.GetMetadataAsync(Reader, doc.Id, ct: ct))!;
        Assert.Equal(["folderId"], entry.ChangedFields);
        Assert.Equal(accounting.Id, entry.FolderId);
        Assert.Single(await sut.ListAsync(Reader, new DocumentQuery(FolderId: accounting.Id), ct));

        await sut.DeleteFolderAsync(Owner, year.Id, ct);
        await Assert.ThrowsAsync<FolderNotFoundException>(() =>
            sut.AddMetadataAsync(Editor, doc.Id, new MetadataChange(FolderId: year.Id), ct: ct));

        // Back to the root.
        await sut.AddMetadataAsync(Editor, doc.Id, new MetadataChange(FolderId: string.Empty), ct: ct);
        Assert.Single(await sut.ListAsync(Reader, new DocumentQuery(FolderId: string.Empty), ct));
    }

    [Fact]
    public async Task Keywords_are_free_words_and_searchable()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();

        await sut.AddMetadataAsync(Editor, header.Id,
            new MetadataChange(Keywords: ["  Škoda   Octavia ", "servis", "škoda octavia", " "]), ct: ct);
        var entry = (await sut.GetMetadataAsync(Reader, header.Id, ct: ct))!;
        Assert.Equal(["servis", "Škoda Octavia"], entry.Keywords);
        Assert.Equal(["tags"], entry.ChangedFields);

        Assert.Single(await sut.ListAsync(Reader, new DocumentQuery(Search: "octavia"), ct));
        Assert.Single(await sut.ListAsync(Reader, new DocumentQuery(Search: "SERV"), ct));
        Assert.Single(await sut.ListAsync(Reader, new DocumentQuery(Search: "skoda  OCTAVIA"), ct));
        Assert.Single(await sut.ListAsync(Reader, new DocumentQuery(Search: "invoice"), ct));
        Assert.Empty(await sut.ListAsync(Reader, new DocumentQuery(Search: "pneumatiky"), ct));
        Assert.Equal(["servis", "Škoda Octavia"], await sut.GetKeywordsAsync(ct));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            sut.AddMetadataAsync(Editor, header.Id, new MetadataChange(Keywords: [new string('x', 61)]), ct: ct));
        Assert.True((await sut.VerifyAsync(Reader, header.Id, ct: ct)).IsValid);
    }

    [Fact]
    public async Task Roles_grant_levels_per_document_type()
    {
        var ct = TestContext.Current.CancellationToken;
        var invoice = await sut.CreateAsync(Clerk, new NewDocument("Invoice", "invoice-received", Text("x")), ct);
        await Assert.ThrowsAsync<DocryxAccessDeniedException>(() =>
            sut.CreateAsync(Clerk, new NewDocument("Lease", "contract", Text("x")), ct));
        var hr = await sut.CreateAsync(Owner, new NewDocument("Payslip", "hr", Text("x")), ct);
        var contract = await sut.CreateAsync(Owner, new NewDocument("Lease", "contract", Text("x")), ct);

        // Clerk: edit invoices, read the rest, never delete.
        Assert.Equal(AccessLevel.Edit, await sut.GetAccessLevelAsync(Clerk, invoice.Id, ct));
        Assert.Equal(AccessLevel.Read, await sut.GetAccessLevelAsync(Clerk, contract.Id, ct));
        await Assert.ThrowsAsync<DocryxAccessDeniedException>(() => sut.AddContentAsync(Clerk, contract.Id, Text("y"), ct: ct));
        await Assert.ThrowsAsync<DocryxAccessDeniedException>(() => sut.DeleteAsync(Clerk, invoice.Id, "x", ct));

        // HR manager sees only HR documents.
        Assert.Equal([hr.Id], (await sut.ListAsync(HrMan, ct: ct)).Select(d => d.Id));
        await Assert.ThrowsAsync<DocryxAccessDeniedException>(() => sut.GetMetadataAsync(HrMan, invoice.Id, ct: ct));
        await sut.DeleteAsync(HrMan, hr.Id, "duplicate", ct);
    }

    [Fact]
    public async Task Rights_on_a_document_override_roles_and_are_audited()
    {
        var ct = TestContext.Current.CancellationToken;
        var contract = await sut.CreateAsync(Owner, new NewDocument("Lease", "contract", Text("x")), ct);

        // Only users with level Delete may change rights.
        await Assert.ThrowsAsync<DocryxAccessDeniedException>(() => sut.AddMetadataAsync(Editor, contract.Id,
            new MetadataChange(Access: [new AccessEntry(PrincipalKind.User, "clerk", AccessLevel.Delete)]), ct: ct));

        await sut.AddMetadataAsync(Owner, contract.Id, new MetadataChange(Access:
        [
            new AccessEntry(PrincipalKind.User, "clerk", AccessLevel.Edit),     // user by client name
            new AccessEntry(PrincipalKind.Role, "HR", AccessLevel.None),        // role, explicit deny
        ]), ct: ct);

        Assert.Equal(AccessLevel.Edit, await sut.GetAccessLevelAsync(Clerk, contract.Id, ct));
        await sut.AddContentAsync(Clerk, contract.Id, Text("v2"), ct: ct);
        Assert.Equal(AccessLevel.None, await sut.GetAccessLevelAsync(HrMan, contract.Id, ct));

        var entry = (await sut.GetMetadataHistoryAsync(Owner, contract.Id, ct))[1];
        Assert.Equal(["access"], entry.ChangedFields);
        Assert.Equal("hr", entry.Access.Single(a => a.Kind == PrincipalKind.Role).Principal);
        Assert.True((await sut.VerifyAsync(Owner, contract.Id, ct: ct)).IsValid);

        await Assert.ThrowsAsync<UnknownAccessRoleException>(() => sut.AddMetadataAsync(Owner, contract.Id,
            new MetadataChange(Access: [new AccessEntry(PrincipalKind.Role, "nope", AccessLevel.Read)]), ct: ct));
    }

    [Fact]
    public async Task Base_audit_fields_track_created_edited_and_deleted()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();
        await sut.AddContentAsync(Owner, header.Id, Text("v2"), ct: ct);
        await sut.DeleteAsync(Owner, header.Id, "duplicate", ct);

        var history = await sut.GetMetadataHistoryAsync(Reader, header.Id, ct);
        var (created, edited, deleted) = (history[0], history[1], history[2]);

        Assert.Equal("editor", created.CreatedBy);
        Assert.Equal(created.CreatedAt, created.ModifiedAt);
        Assert.Null(created.DeletedBy);

        Assert.Equal("editor", edited.CreatedBy);
        Assert.Equal("owner", edited.ModifiedBy);

        // Deletion is not an edit: modified stays, deleted is filled in.
        Assert.Equal("owner", deleted.ModifiedBy);
        Assert.Equal(edited.ModifiedAt, deleted.ModifiedAt);
        Assert.Equal("owner", deleted.DeletedBy);
        Assert.Equal(deleted.OccurredAt, deleted.DeletedAt);

        await sut.RestoreAsync(Owner, header.Id, "mistake", ct);
        var current = (await sut.GetMetadataHistoryAsync(Reader, header.Id, ct))[^1];
        Assert.Null(current.DeletedAt);
        Assert.Null(current.DeletedBy);
        Assert.True((await sut.VerifyAsync(Reader, header.Id, ct: ct)).IsValid);
    }

    [Fact]
    public async Task Delete_requires_permission_and_reason()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();

        await Assert.ThrowsAsync<DocryxAccessDeniedException>(() => sut.DeleteAsync(Editor, header.Id, "x", ct));
        await Assert.ThrowsAsync<ArgumentException>(() => sut.DeleteAsync(Owner, header.Id, " ", ct));
    }

    [Fact]
    public async Task Verify_detects_metadata_changed_outside_docryx()
    {
        var ct = TestContext.Current.CancellationToken;
        var header = await CreateAsync();
        await sut.AddContentAsync(Editor, header.Id, Text("v2"), ct: ct);

        Assert.True((await sut.VerifyAsync(Reader, header.Id, ct: ct)).IsValid);

        // Someone edits the stored entry directly in Squidex.
        metadata.Tamper(header.CurrentMetadataId!, e => InMemoryMetadataStore.Copy(e, e.Id, title: "forged"));

        var result = await sut.VerifyAsync(Reader, header.Id, ct: ct);
        Assert.False(result.IsValid);
        Assert.Contains(result.Problems, p => p.StartsWith("v1:", StringComparison.Ordinal));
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
