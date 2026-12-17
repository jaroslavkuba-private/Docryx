namespace Docryx.DMS.Model;

/// <summary>
/// One entry of the fixed list of document types.
/// </summary>
public sealed class DocumentTypeDefinition
{
    /// <summary>Stable code stored with the document, e.g. <c>contract</c>. Never rename a code in use.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>Display name shown in the UI.</summary>
    public string Name { get; set; } = string.Empty;

    /// <inheritdoc />
    public override string ToString() => Name;
}
