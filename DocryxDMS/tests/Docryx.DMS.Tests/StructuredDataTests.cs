using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Docryx.DMS.Squidex;
using Docryx.DMS.Structures;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace Docryx.DMS.Tests;

public class StructuredDataTests
{
    private static readonly CultureInfo Czech = CultureInfo.GetCultureInfo("cs-CZ");

    private static ContentStructure Invoice => ConfiguredContentStructureProvider.DefaultStructures.Single(s => s.Name == "struct-invoice");

    private static JsonObject SampleInput() => new()
    {
        ["partner"] = "ACME s.r.o.",
        ["issueDate"] = "18.12.2026",
        ["dueDate"] = "2027-01-01",
        ["currency"] = "CZK",
        ["items"] = new JsonArray
        {
            new JsonObject { ["description"] = "Konzultace", ["quantity"] = "2,5", ["unit"] = "h", ["unitPrice"] = "1 200", ["vatRate"] = "21" },
            new JsonObject { ["description"] = "Licence", ["quantity"] = 1, ["unitPrice"] = 999.99m, ["vatRate"] = 12 },
        },
    };

    [Theory]
    [InlineData("1 + 2 * 3", 7)]
    [InlineData("(1 + 2) * 3", 9)]
    [InlineData("-a + b / 4", 0)]
    [InlineData("round(10 / 3, 2)", 3.33)]
    [InlineData("round(2.5)", 3)]
    [InlineData("max(a, b, 1) - min(a, b)", 6)]
    [InlineData("abs(a - b)", 6)]
    [InlineData("sum(items.x) + count(items)", 8)]
    [InlineData("missing * 2", 0)]
    public void Formula_evaluates_arithmetic_functions_and_aggregates(string text, double expected)
    {
        var fields = new Dictionary<string, decimal?> { ["a"] = 2, ["b"] = 8 };
        var value = Formula.Parse(text).Evaluate(
            name => fields.GetValueOrDefault(name),
            (_, field) => field is null ? [null, null] : [1m, 5m]);

        Assert.Equal((decimal)expected, value);
    }

    [Fact]
    public void Formula_division_by_zero_gives_an_empty_value()
    {
        Assert.Null(Formula.Parse("a / b").Evaluate(_ => 0, (_, _) => []));
    }

    [Theory]
    [InlineData("a +")]
    [InlineData("foo(a)")]
    [InlineData("sum(items)")]
    [InlineData("round(1, 2, 3)")]
    [InlineData("(a")]
    [InlineData("a $ b")]
    public void Invalid_formulas_are_rejected(string text)
    {
        Assert.Throws<FormulaException>(() => Formula.Parse(text));
    }

    [Fact]
    public void Starter_structures_are_valid()
    {
        Assert.All(ConfiguredContentStructureProvider.DefaultStructures, StructuredData.Check);
    }

    [Theory]
    [InlineData("quantity * price")] // unknown field
    [InlineData("later * 2")] // computed field defined after the formula
    [InlineData("sum(items.description)")] // not a number
    [InlineData("sum(total.x)")] // not a collection
    public void Structures_with_bad_formulas_are_rejected(string formula)
    {
        var structure = new ContentStructure
        {
            Name = "struct-test",
            Fields =
            [
                new StructureField
                {
                    Code = "items",
                    Type = StructureFieldType.Collection,
                    Fields = [new StructureField { Code = "description" }, new StructureField { Code = "quantity", Type = StructureFieldType.Number }],
                },
                new StructureField { Code = "total", Type = StructureFieldType.Number, Formula = formula },
                new StructureField { Code = "later", Type = StructureFieldType.Number, Formula = "1" },
            ],
        };

        Assert.Throws<InvalidContentStructureException>(() => StructuredData.Check(structure));
    }

    [Fact]
    public void Structures_with_bad_field_names_or_nesting_are_rejected()
    {
        var badName = new ContentStructure { Name = "s", Fields = [new StructureField { Code = "unit-price" }] };
        var nested = new ContentStructure
        {
            Name = "s",
            Fields =
            [
                new StructureField
                {
                    Code = "a",
                    Type = StructureFieldType.Collection,
                    Fields = [new StructureField { Code = "b", Type = StructureFieldType.Collection, Fields = [new StructureField { Code = "c" }] }],
                },
            ],
        };

        Assert.Throws<InvalidContentStructureException>(() => StructuredData.Check(badName));
        Assert.Throws<InvalidContentStructureException>(() => StructuredData.Check(nested));
    }

    [Fact]
    public void Normalize_converts_input_typed_in_the_user_culture_and_computes_totals()
    {
        var result = StructuredData.Normalize(Invoice, SampleInput(), Czech);

        Assert.True(result.IsValid, string.Join(", ", result.Errors));
        var data = result.Data;
        Assert.Equal("struct-invoice", (string?)data[ContentStructure.StructureProperty]);
        Assert.Equal("2026-12-18", (string?)data["issueDate"]);
        var first = data["items"]![0]!;
        Assert.Equal(2.5m, (decimal)first["quantity"]!);
        Assert.Equal(3000m, (decimal)first["amount"]!);
        Assert.Equal(630m, (decimal)first["vat"]!);
        Assert.Equal(3630m, (decimal)first["total"]!);
        var second = data["items"]![1]!;
        Assert.Equal(120m, (decimal)second["vat"]!);
        Assert.Equal(3999.99m, (decimal)data["amount"]!);
        Assert.Equal(750m, (decimal)data["vat"]!);
        Assert.Equal(4749.99m, (decimal)data["total"]!);
    }

    [Fact]
    public void Computed_values_from_input_are_ignored()
    {
        var input = SampleInput();
        input["total"] = 1;
        ((JsonObject)input["items"]![0]!)["amount"] = 5;

        var data = StructuredData.Require(Invoice, input, Czech);

        Assert.Equal(3000m, (decimal)data["items"]![0]!["amount"]!);
        Assert.Equal(4749.99m, (decimal)data["total"]!);
    }

    [Fact]
    public void Normalize_reports_missing_and_invalid_values_with_their_place()
    {
        var input = new JsonObject
        {
            ["issueDate"] = "not a date",
            ["currency"] = "GBP",
            ["items"] = new JsonArray { new JsonObject { ["quantity"] = "x", ["unitPrice"] = "10", ["vatRate"] = "150" } },
        };

        var result = StructuredData.Normalize(Invoice, input, Czech);

        Assert.Contains(result.Errors, e => e.Path == "partner" && e.Problem == StructuredDataProblem.Required);
        Assert.Contains(result.Errors, e => e.Path == "issueDate" && e.Problem == StructuredDataProblem.InvalidValue);
        Assert.Contains(result.Errors, e => e.Path == "dueDate" && e.Problem == StructuredDataProblem.Required);
        Assert.Contains(result.Errors, e => e.Path == "items[1].description" && e.Problem == StructuredDataProblem.Required && e.Item == 1);
        Assert.Contains(result.Errors, e => e.Path == "items[1].quantity" && e.Problem == StructuredDataProblem.InvalidValue);
        Assert.Contains(result.Errors, e => e.Path == "items[1].vatRate" && e.Problem == StructuredDataProblem.TooLarge);
        Assert.Throws<StructuredDataException>(() => StructuredData.Require(Invoice, input, Czech));
    }

    [Fact]
    public void Required_collection_needs_an_item()
    {
        var input = SampleInput();
        input["items"] = new JsonArray();

        var result = StructuredData.Normalize(Invoice, input, Czech);

        Assert.Equal("items", Assert.Single(result.Errors).Path);
    }

    [Fact]
    public void Decimals_and_digits_limit_input_and_round_computed_values()
    {
        var input = SampleInput();
        var item = (JsonObject)input["items"]![0]!;
        item["unitPrice"] = "10,005"; // 3 decimals, 2 allowed
        item["quantity"] = "12345678"; // 8 digits before the point, 10 - 3 = 7 allowed
        ((JsonObject)input["items"]![1]!)["vatRate"] = "12,5"; // whole numbers only

        var result = StructuredData.Normalize(Invoice, input, Czech);

        Assert.Contains(result.Errors, e => e.Path == "items[1].unitPrice" && e.Problem == StructuredDataProblem.TooManyDecimals);
        Assert.Contains(result.Errors, e => e.Path == "items[1].quantity" && e.Problem == StructuredDataProblem.TooManyDigits);
        Assert.Contains(result.Errors, e => e.Path == "items[2].vatRate" && e.Problem == StructuredDataProblem.TooManyDecimals);

        // 3 × 0.35 at 21 % VAT: 0.2205 is rounded to 0.22 because vat has 2 decimals.
        var data = StructuredData.Require(Invoice, new JsonObject
        {
            ["partner"] = "A", ["issueDate"] = "2026-12-18", ["dueDate"] = "2026-12-31",
            ["items"] = new JsonArray { new JsonObject { ["description"] = "x", ["quantity"] = 3, ["unitPrice"] = 0.35m, ["vatRate"] = 21 } },
        }, Czech);
        Assert.Equal(0.22m, (decimal)data["items"]![0]!["vat"]!);
        Assert.Equal(1.27m, (decimal)data["total"]!);
    }

    [Fact]
    public void Computed_values_that_are_too_long_are_reported()
    {
        var input = SampleInput();
        var item = (JsonObject)input["items"]![0]!;
        item["quantity"] = "9999999";
        item["unitPrice"] = "9999999999,99";

        var result = StructuredData.Normalize(Invoice, input, Czech);

        Assert.Contains(result.Errors, e => e.Path == "items[1].amount" && e.Problem == StructuredDataProblem.TooManyDigits);
        Assert.Contains(result.Errors, e => e.Path == "total" && e.Problem == StructuredDataProblem.TooManyDigits);
    }

    [Theory]
    [InlineData(StructureFieldType.Text, 2, null)] // only numbers are formatted
    [InlineData(StructureFieldType.Number, 11, null)]
    [InlineData(StructureFieldType.Number, 2, 2)] // digits must be more than decimals
    [InlineData(StructureFieldType.Number, null, 29)]
    public void Invalid_number_formats_are_rejected(StructureFieldType type, int? decimals, int? digits)
    {
        var structure = new ContentStructure { Name = "s", Fields = [new StructureField { Code = "a", Type = type, Decimals = decimals, Digits = digits }] };

        Assert.Throws<InvalidContentStructureException>(() => StructuredData.Check(structure));
    }

    [Fact]
    public void Person_contacts_are_checked_against_their_formats()
    {
        var person = ConfiguredContentStructureProvider.DefaultStructures.Single(s => s.Name == "struct-person");
        StructuredData.Check(person);
        var input = new JsonObject
        {
            ["titleBefore"] = "Ing.",
            ["firstName"] = "Jan",
            ["lastName"] = "Novák",
            ["functions"] = new JsonArray { new JsonObject { ["position"] = "Jednatel", ["company"] = "ACME s.r.o.", ["companyId"] = "123" } },
            ["phones"] = new JsonArray { new JsonObject { ["phone"] = "+420 777 123 456", ["primary"] = true }, new JsonObject { ["phone"] = "abc" } },
            ["emails"] = new JsonArray { new JsonObject { ["email"] = "jan.novak@acme.cz" }, new JsonObject { ["email"] = "jan.novak" } },
            ["websites"] = new JsonArray { new JsonObject { ["url"] = "www.acme.cz" }, new JsonObject { ["url"] = "not a url" } },
            ["messengers"] = new JsonArray { new JsonObject { ["service"] = "Signal", ["handle"] = "+420777123456" }, new JsonObject { ["service"] = "ICQ", ["handle"] = "1" } },
        };

        var result = StructuredData.Normalize(person, input, Czech);

        Assert.Equal(
            ["functions[1].companyId", "phones[2].phone", "emails[2].email", "websites[2].url", "messengers[2].service"],
            result.Errors.Select(e => e.Path));
        Assert.Equal(StructuredDataProblem.InvalidFormat, result.Errors[0].Problem);
        Assert.Equal(StructuredDataProblem.NotAllowed, result.Errors[4].Problem);
        Assert.Equal("mobile", (string?)result.Data["phones"]![0]!["kind"]);
        Assert.Equal("work", (string?)result.Data["emails"]![0]!["kind"]);
        Assert.Equal("ACME s.r.o.", (string?)result.Data["functions"]![0]!["company"]);
    }

    [Fact]
    public void Partner_has_register_data_addresses_and_persons()
    {
        var partner = ConfiguredContentStructureProvider.DefaultStructures.Single(s => s.Name == "struct-partner");
        StructuredData.Check(partner);
        var input = new JsonObject
        {
            ["name"] = "ACME s.r.o.",
            ["companyId"] = "1234567",
            ["vatId"] = "CZ12345678",
            ["registeredCapital"] = "200 000",
            ["addresses"] = new JsonArray { new JsonObject { ["description"] = "sídlo", ["street"] = "Václavské náměstí 1", ["zip"] = "110 00", ["city"] = "Praha" } },
            ["persons"] = new JsonArray { new JsonObject { ["fullName"] = "Jan Novák", ["position"] = "jednatel", ["since"] = "1.1.2020" } },
        };

        var result = StructuredData.Normalize(partner, input, Czech);

        Assert.Equal("companyId", Assert.Single(result.Errors).Path);
        Assert.Equal(200000m, (decimal)result.Data["registeredCapital"]!);
        Assert.Equal("2020-01-01", (string?)result.Data["persons"]![0]!["since"]);
        Assert.Equal("sídlo", (string?)result.Data["addresses"]![0]!["description"]);
        Assert.Equal("ACME s.r.o.", StructuredData.ExtractMetadata(partner, result.Data)["partner"]);
    }

    [Fact]
    public void Groups_hold_no_data_and_must_be_at_the_top_level()
    {
        var data = StructuredData.Require(Invoice, SampleInput(), Czech);
        Assert.DoesNotContain(Invoice.Fields.Where(f => f.IsGroup), g => data.ContainsKey(g.Code));
        Assert.Null(Invoice.Find("groupItems"));

        var nested = new ContentStructure
        {
            Name = "s",
            Fields = [new StructureField { Code = "a", Type = StructureFieldType.Collection, Fields = [new StructureField { Code = "g", Type = StructureFieldType.Group }, new StructureField { Code = "b" }] }],
        };
        var tooWide = new ContentStructure { Name = "s", Fields = [new StructureField { Code = "g", Type = StructureFieldType.Group, Columns = 7 }] };
        var usedInFormula = new ContentStructure
        {
            Name = "s",
            Fields = [new StructureField { Code = "g", Type = StructureFieldType.Group }, new StructureField { Code = "x", Type = StructureFieldType.Number, Formula = "g * 2" }],
        };

        Assert.Throws<InvalidContentStructureException>(() => StructuredData.Check(nested));
        Assert.Throws<InvalidContentStructureException>(() => StructuredData.Check(tooWide));
        Assert.Throws<InvalidContentStructureException>(() => StructuredData.Check(usedInFormula));
    }

    [Fact]
    public void Invalid_patterns_are_rejected()
    {
        var structure = new ContentStructure { Name = "s", Fields = [new StructureField { Code = "a", Pattern = "([" }] };

        Assert.Throws<InvalidContentStructureException>(() => StructuredData.Check(structure));
    }

    [Fact]
    public void Empty_data_get_default_values()
    {
        var data = StructuredData.CreateEmpty(Invoice);

        Assert.Equal("CZK", (string?)data["currency"]);
        Assert.Empty(data["items"]!.AsArray());
        Assert.Equal(0m, (decimal)data["total"]!);
    }

    [Fact]
    public void Serialized_form_is_readable_json_in_field_order_and_round_trips()
    {
        var data = StructuredData.Require(Invoice, SampleInput(), Czech);
        data["legacyField"] = "kept";

        var bytes = StructuredData.Serialize(StructuredData.Require(Invoice, data, Czech));
        var text = Encoding.UTF8.GetString(bytes);
        var (name, back) = StructuredData.Deserialize(bytes);

        Assert.StartsWith("{\n  \"$structure\": \"struct-invoice\",\n  \"partner\": \"ACME s.r.o.\"", text.ReplaceLineEndings("\n"));
        Assert.Contains("\"unitPrice\": 1200,", text);
        Assert.Equal("struct-invoice", name);
        Assert.Equal("kept", (string?)back["legacyField"]);
        Assert.Equal(text, Encoding.UTF8.GetString(StructuredData.Serialize(StructuredData.Require(Invoice, back, Czech))));
    }

    [Fact]
    public void Mapped_fields_fill_metadata_values()
    {
        var data = StructuredData.Require(Invoice, SampleInput(), Czech);

        var values = StructuredData.ExtractMetadata(Invoice, data);

        Assert.Equal("ACME s.r.o.", values["partner"]);
        Assert.Equal("2026-12-18", values["issue-date"]);
        Assert.Equal("4749.99", values["amount"]);
        Assert.Equal(string.Empty, values["number"]);
    }

    [Fact]
    public void Display_uses_the_user_culture()
    {
        var data = StructuredData.Require(Invoice, SampleInput(), Czech);

        Assert.Equal("18.12.2026", StructuredData.ToDisplay(Invoice.Find("issueDate")!, data["issueDate"], Czech));
        Assert.Equal("4\u00A0749,99", StructuredData.ToDisplay(Invoice.Find("total")!, data["total"], Czech));
        Assert.Equal("21", StructuredData.ToDisplay(Invoice.Find("items")!.Fields.Single(f => f.Code == "vatRate"), data["items"]![0]!["vatRate"], Czech));
        Assert.Equal("1\u00A0200,00", StructuredData.ToDisplay(Invoice.Find("items")!.Fields.Single(f => f.Code == "unitPrice"), data["items"]![0]!["unitPrice"], Czech));
    }

    [Theory]
    [InlineData("struct-invoice")]
    [InlineData("struct-person")]
    [InlineData("struct-partner")]
    public void Squidex_structure_schema_matches_the_built_in_structure(string name)
    {
        var builtIn = ConfiguredContentStructureProvider.DefaultStructures.Single(s => s.Name == name);
        var json = File.ReadAllText(Path.Combine(RepoRoot(), "DocryxDMS", "squidex", "structures", name + ".schema.json"));
        var schema = JsonConvert.DeserializeObject<global::Squidex.ClientLibrary.SchemaDto>(json,
            new JsonSerializerSettings { ContractResolver = new CamelCasePropertyNamesContractResolver() })!;

        var fromSquidex = SquidexContentStructureProvider.ToStructure(schema);

        StructuredData.Check(fromSquidex);
        AssertSame(builtIn.Fields, fromSquidex.Fields);
        var labels = ConfiguredReferenceDataProvider.DefaultStructureFields.Select(f => f.Code).ToHashSet();
        Assert.All(builtIn.Fields.Concat(builtIn.Fields.SelectMany(f => f.Fields)), f => Assert.Contains(f.Code, labels));

        static void AssertSame(IReadOnlyList<StructureField> expected, IReadOnlyList<StructureField> actual)
        {
            Assert.Equal(expected.Select(f => f.Code), actual.Select(f => f.Code));
            foreach (var (e, a) in expected.Zip(actual))
            {
                Assert.Equal(e.Type, a.Type);
                Assert.Equal(e.IsRequired, a.IsRequired);
                Assert.Equal(e.Formula, a.Formula);
                Assert.Equal(e.MetadataField, a.MetadataField);
                Assert.Equal(e.DefaultValue, a.DefaultValue);
                Assert.Equal(e.AllowedValues, a.AllowedValues);
                Assert.Equal(e.IsMultiline, a.IsMultiline);
                Assert.Equal(e.MinValue, a.MinValue);
                Assert.Equal(e.MaxValue, a.MaxValue);
                Assert.Equal(e.Decimals, a.Decimals);
                Assert.Equal(e.Digits, a.Digits);
                Assert.Equal(e.Pattern, a.Pattern);
                Assert.Equal(e.Columns, a.Columns);
                Assert.Equal(e.IsCollapsed, a.IsCollapsed);
                Assert.Equal(e.Lookup, a.Lookup);
                Assert.Equal(e.LookupColumn, a.LookupColumn);
                Assert.Equal(e.LookupFill, a.LookupFill);
                Assert.Equal(e.IsLookupOpen, a.IsLookupOpen);
                AssertSame(e.Fields, a.Fields);
            }
        }
    }

    [Fact]
    public void Squidex_structure_fields_seed_matches_the_built_in_labels()
    {
        using var seed = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "DocryxDMS", "squidex", "structure-fields.seed.json")));
        var jobs = seed.RootElement.GetProperty("jobs").EnumerateArray().Select(j => j.GetProperty("data")).ToList();

        Assert.Equal(ConfiguredReferenceDataProvider.DefaultStructureFields.Count, jobs.Count);
        foreach (var (item, data) in ConfiguredReferenceDataProvider.DefaultStructureFields.Zip(jobs))
        {
            Assert.Equal(item.Code, data.GetProperty("code").GetProperty("iv").GetString());
            Assert.Equal(item.SortOrder, data.GetProperty("sortOrder").GetProperty("iv").GetInt32());
            Assert.Equal(item.Name["en"], data.GetProperty("name").GetProperty("en").GetString());
            Assert.Equal(item.Name["cs"], data.GetProperty("name").GetProperty("cs").GetString());
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Docryx.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
