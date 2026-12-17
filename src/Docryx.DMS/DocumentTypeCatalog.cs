using Docryx.DMS.Model;

namespace Docryx.DMS;

/// <summary>
/// The fixed list of document types. The list comes from configuration
/// (<see cref="DmsOptions.DocumentTypes"/>); when none is configured, <see cref="Defaults"/> is used.
/// </summary>
public sealed class DocumentTypeCatalog
{
    private readonly Dictionary<string, DocumentTypeDefinition> byCode;

    /// <summary>Creates the catalog and validates the list (codes must be unique and non-empty).</summary>
    public DocumentTypeCatalog(IEnumerable<DocumentTypeDefinition>? configured)
    {
        var list = configured?.ToList() is { Count: > 0 } c ? c : Defaults.ToList();
        byCode = new Dictionary<string, DocumentTypeDefinition>(StringComparer.OrdinalIgnoreCase);

        foreach (var type in list)
        {
            if (string.IsNullOrWhiteSpace(type.Code))
            {
                throw new InvalidOperationException("A document type has an empty code.");
            }

            if (!byCode.TryAdd(type.Code, type))
            {
                throw new InvalidOperationException($"Document type code '{type.Code}' is defined twice.");
            }
        }

        All = list;
    }

    /// <summary>Starter list used when the configuration defines no types.</summary>
    public static IReadOnlyList<DocumentTypeDefinition> Defaults { get; } =
    [
        new() { Code = "invoice-received", Name = "Received invoice" },
        new() { Code = "invoice-issued", Name = "Issued invoice" },
        new() { Code = "contract", Name = "Contract" },
        new() { Code = "order", Name = "Order" },
        new() { Code = "quote", Name = "Quote" },
        new() { Code = "delivery-note", Name = "Delivery note" },
        new() { Code = "receipt", Name = "Receipt" },
        new() { Code = "bank-statement", Name = "Bank statement" },
        new() { Code = "correspondence", Name = "Correspondence" },
        new() { Code = "hr", Name = "HR document" },
        new() { Code = "other", Name = "Other" },
    ];

    /// <summary>All types in display order.</summary>
    public IReadOnlyList<DocumentTypeDefinition> All { get; }

    /// <summary>Returns the type with the given code or throws <see cref="UnknownDocumentTypeException"/>.</summary>
    public DocumentTypeDefinition Require(string? code) =>
        code is not null && byCode.TryGetValue(code.Trim(), out var type)
            ? type
            : throw new UnknownDocumentTypeException(code, byCode.Keys);
}

/// <summary>Raised when a document type is not in the fixed list.</summary>
public sealed class UnknownDocumentTypeException(string? code, IEnumerable<string> allowed)
    : ArgumentException($"Unknown document type '{code}'. Allowed: {string.Join(", ", allowed)}.");
