namespace Docryx.DMS.Model;

/// <summary>Content uploaded by a user.</summary>
/// <param name="FileName">Original file name.</param>
/// <param name="MediaType">MIME type.</param>
/// <param name="Data">Raw bytes.</param>
public sealed record ContentUpload(string FileName, string MediaType, byte[] Data);

/// <summary>Input for creating a new document.</summary>
/// <param name="Title">Document title.</param>
/// <param name="DocumentType">Optional document type.</param>
/// <param name="Content">Initial content (version 1).</param>
/// <param name="Metadata">Initial metadata values.</param>
/// <param name="Comment">Optional comment for version 1.</param>
public sealed record NewDocument(
    string Title,
    string? DocumentType,
    ContentUpload Content,
    IReadOnlyDictionary<string, string>? Metadata = null,
    string? Comment = null);
