using System.Text;
using Docryx.AD;
using Docryx.AD.Access;
using Docryx.DMS.Abstractions;
using Docryx.DMS.InMemory;
using Docryx.DMS.Model;
using Microsoft.Extensions.Options;

namespace Docryx.DMS.Tests;

public class NumberSeriesTests
{
    private static readonly DocryxUser Editor = new("docryx:editor", "editor", "Editor", RoleMapping.SquidexDefaults().Resolve("Editor"));
    private static readonly DocryxUser Owner = new("docryx:owner", "owner", "Owner", RoleMapping.SquidexDefaults().Resolve("Owner"));

    private readonly ManualClock clock = new(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero));
    private readonly InMemoryDocumentRepository documents = new();
    private readonly InMemoryMetadataStore metadata = new();
    private readonly InMemoryNumberCounterStore counters = new();
    private readonly DocumentService sut;

    public NumberSeriesTests()
    {
        var options = Options.Create(new DmsOptions());
        sut = new DocumentService(documents, new InMemoryContentStore(), metadata, new ConfiguredReferenceDataProvider(options),
            new ConfiguredDataDictionaryProvider(options), new InMemoryFolderStore(),
            new InMemoryNumberSeriesStore(ConfiguredReferenceDataProvider.DefaultNumberSeries), counters, new AccessControl(), new DocumentAuthorizer(new StaticAccessPolicyProvider()), options, clock);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static ContentUpload Text(string text) => ContentUpload.FromBytes("doc.txt", "text/plain", Encoding.UTF8.GetBytes(text));

    private Task<DocumentHeader> CreateAsync(string type = "invoice-issued", string? series = null) =>
        sut.CreateAsync(Editor, new NewDocument("Invoice", type, Text("x"), NumberSeries: series), Ct);

    private static NumberSeriesDefinition Definition(
        string code = "SML", string format = "SML-{YY}{MM}-{N:3}", NumberingReset reset = NumberingReset.Monthly,
        long start = 1, string[]? types = null, bool isDefault = false) =>
        new(code, new Dictionary<string, string> { ["cs"] = "Smlouvy", ["en"] = "Contracts" }, format, reset, start,
            types ?? ["contract"], isDefault);

    [Theory]
    [InlineData("FAV{YYYY}_{N:5}", 5, "FAV2026_00005")]
    [InlineData("{N}", 42, "42")]
    [InlineData("OBJ/{YY}/{MM}/{N:3}", 7, "OBJ/26/03/007")]
    [InlineData("X{N:2}", 123, "X123")]
    public void Format_fills_placeholders(string format, long sequence, string expected) =>
        Assert.Equal(expected, NumberFormat.Format(format, new DateOnly(2026, 3, 1), sequence));

    [Theory]
    [InlineData("FAV{YYYY}", NumberingReset.Never, InvalidNumberFormatReason.CounterCount)]
    [InlineData("{N}{N}", NumberingReset.Never, InvalidNumberFormatReason.CounterCount)]
    [InlineData("FAV{N:5}", NumberingReset.Yearly, InvalidNumberFormatReason.PeriodMissing)]
    [InlineData("FAV{YYYY}{N}", NumberingReset.Monthly, InvalidNumberFormatReason.PeriodMissing)]
    [InlineData("FAV{DD}{N}", NumberingReset.Never, InvalidNumberFormatReason.UnknownPlaceholder)]
    [InlineData("FAV{N:0}", NumberingReset.Never, InvalidNumberFormatReason.UnknownPlaceholder)]
    [InlineData("FAV{N", NumberingReset.Never, InvalidNumberFormatReason.UnknownPlaceholder)]
    [InlineData("FAV}{N}", NumberingReset.Never, InvalidNumberFormatReason.UnknownPlaceholder)]
    public void Invalid_formats_are_rejected(string format, NumberingReset reset, InvalidNumberFormatReason reason)
    {
        var ex = Assert.Throws<InvalidNumberFormatException>(() => NumberFormat.Validate(format, reset));
        Assert.Equal(reason, ex.Reason);
    }

    [Fact]
    public async Task Default_series_numbers_new_documents_of_its_type()
    {
        var first = await CreateAsync();
        var second = await CreateAsync();

        Assert.Equal("FAV2026_00001", first.DocumentNumber);
        Assert.Equal("FAV", first.NumberSeries);
        Assert.Equal("FAV2026_00002", second.DocumentNumber);

        // The number is part of the metadata entry (and its hash) and of the version row.
        var entry = await sut.GetMetadataAsync(Editor, first.Id, ct: Ct);
        Assert.Equal("FAV2026_00001", entry!.DocumentNumber);
        Assert.Contains("documentNumber", entry.ChangedFields);
        Assert.Equal(MetadataHasher.Compute(entry), entry.Hash);
        Assert.Equal("FAV2026_00001", Assert.Single(await sut.GetVersionsAsync(Editor, first.Id, Ct)).DocumentNumber);
    }

    [Fact]
    public async Task Yearly_series_starts_again_in_a_new_year()
    {
        clock.Now = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal("FAV2026_00001", (await CreateAsync()).DocumentNumber);
        Assert.Equal("FAV2026_00002", (await CreateAsync()).DocumentNumber);

        // 23:30 UTC on 31 December is already the new year in Prague.
        clock.Now = new DateTimeOffset(2026, 12, 31, 23, 30, 0, TimeSpan.Zero);
        Assert.Equal("FAV2027_00001", (await CreateAsync()).DocumentNumber);
    }

    [Fact]
    public async Task Types_without_a_default_series_and_explicit_opt_out_get_no_number()
    {
        Assert.Null((await CreateAsync("contract")).DocumentNumber);
        Assert.Null((await CreateAsync(series: "")).DocumentNumber);
    }

    [Fact]
    public async Task Created_series_is_used_when_chosen_and_rejected_for_other_types()
    {
        await sut.CreateNumberSeriesAsync(Owner, Definition(), Ct);

        clock.Now = new DateTimeOffset(2026, 3, 5, 10, 0, 0, TimeSpan.Zero);
        Assert.Equal("SML-2603-001", (await CreateAsync("contract", "sml")).DocumentNumber);
        await Assert.ThrowsAsync<UnknownReferenceException>(() => CreateAsync("invoice-issued", "SML"));
    }

    [Fact]
    public async Task Raising_the_start_number_continues_from_it()
    {
        await sut.CreateNumberSeriesAsync(Owner, Definition(start: 120), Ct);
        Assert.Equal("SML-2612-120", await sut.PreviewNextNumberAsync(Editor, "SML", Ct));
        Assert.Equal("SML-2612-120", (await CreateAsync("contract", "SML")).DocumentNumber);
        Assert.Equal("SML-2612-121", await sut.PreviewNextNumberAsync(Editor, "SML", Ct));

        await sut.UpdateNumberSeriesAsync(Owner, "SML", Definition(start: 500), Ct);
        Assert.Equal("SML-2612-500", (await CreateAsync("contract", "SML")).DocumentNumber);

        // Lowering it again does not reuse numbers.
        await sut.UpdateNumberSeriesAsync(Owner, "SML", Definition(start: 1), Ct);
        Assert.Equal("SML-2612-501", (await CreateAsync("contract", "SML")).DocumentNumber);
    }

    [Fact]
    public async Task Number_can_be_assigned_later_but_only_once_and_survives_other_changes()
    {
        var doc = await CreateAsync(series: "");
        var version = await sut.AssignNumberAsync(Editor, doc.Id, ct: Ct);
        Assert.Equal("FAV2026_00001", version.DocumentNumber);
        Assert.Equal(["documentNumber"], (await sut.GetMetadataAsync(Editor, doc.Id, ct: Ct))!.ChangedFields);

        await Assert.ThrowsAsync<DocumentAlreadyNumberedException>(() => sut.AssignNumberAsync(Editor, doc.Id, ct: Ct));

        await sut.AddMetadataAsync(Editor, doc.Id, new MetadataChange(Title: "Renamed"), ct: Ct);
        await sut.AddContentAsync(Editor, doc.Id, Text("v3"), ct: Ct);
        var header = await sut.GetAsync(Editor, doc.Id, Ct);
        Assert.Equal("FAV2026_00001", header!.DocumentNumber);
        Assert.True((await sut.VerifyAsync(Editor, doc.Id, ct: Ct)).IsValid);
    }

    [Fact]
    public async Task Concurrent_creation_never_issues_the_same_number()
    {
        var created = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(() => CreateAsync())));
        Assert.Equal(50, created.Select(d => d.DocumentNumber).Distinct().Count());
        Assert.Equal("FAV2026_00050", created.Select(d => d.DocumentNumber).Max());
    }

    [Fact]
    public async Task A_format_change_that_repeats_an_old_number_is_caught()
    {
        await sut.CreateNumberSeriesAsync(Owner, Definition(format: "S{N}", reset: NumberingReset.Never), Ct);
        await CreateAsync("contract", "SML");

        // A second series with the same format would issue "S1" again.
        await sut.CreateNumberSeriesAsync(Owner, Definition(code: "SML2", format: "S{N}", reset: NumberingReset.Never), Ct);
        await Assert.ThrowsAsync<DocumentNumberTakenException>(() => CreateAsync("contract", "SML2"));
    }

    [Fact]
    public async Task Series_definitions_are_validated()
    {
        await Assert.ThrowsAsync<InvalidNumberSeriesException>(() => sut.CreateNumberSeriesAsync(Owner, Definition(code: "bad code"), Ct));
        await Assert.ThrowsAsync<InvalidNumberSeriesException>(() => sut.CreateNumberSeriesAsync(Owner, Definition(code: "fav"), Ct));
        await Assert.ThrowsAsync<InvalidNumberSeriesException>(() => sut.CreateNumberSeriesAsync(Owner, Definition(start: 0), Ct));
        await Assert.ThrowsAsync<InvalidNumberSeriesException>(() => sut.CreateNumberSeriesAsync(Owner, Definition(types: []), Ct));
        await Assert.ThrowsAsync<UnknownReferenceException>(() => sut.CreateNumberSeriesAsync(Owner, Definition(types: ["nope"]), Ct));
        await Assert.ThrowsAsync<InvalidNumberFormatException>(() => sut.CreateNumberSeriesAsync(Owner, Definition(format: "{N}"), Ct));
        await Assert.ThrowsAsync<NumberSeriesDefaultConflictException>(() =>
            sut.CreateNumberSeriesAsync(Owner, Definition(types: ["invoice-issued"], isDefault: true), Ct));
    }

    [Fact]
    public async Task Only_number_series_managers_can_create_series()
    {
        await Assert.ThrowsAsync<DocryxAccessDeniedException>(() => sut.CreateNumberSeriesAsync(Editor, Definition(), Ct));
        Assert.Single(await sut.GetNumberSeriesAsync(Editor, Ct));
    }

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
