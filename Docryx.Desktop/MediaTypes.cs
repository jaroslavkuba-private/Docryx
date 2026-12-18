namespace Docryx.Desktop;

/// <summary>Minimal file extension → MIME type lookup for uploads.</summary>
public static class MediaTypes
{
    private static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = "application/pdf",
        [".txt"] = "text/plain",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        [".xml"] = "application/xml",
        [".json"] = "application/json",
        [".md"] = "text/markdown",
        [".markdown"] = "text/markdown",
        [".csv"] = "text/csv",
        [".html"] = "text/html",
        [".htm"] = "text/html",
        [".css"] = "text/css",
        [".js"] = "text/javascript",
        [".cs"] = "text/x-csharp",
        [".py"] = "text/x-python",
        [".sql"] = "application/sql",
        [".yaml"] = "application/yaml",
        [".yml"] = "application/yaml",
        [".doc"] = "application/msword",
        [".xls"] = "application/vnd.ms-excel",
    };

    /// <summary>Guesses the MIME type from a file name.</summary>
    public static string FromFileName(string fileName) =>
        Known.TryGetValue(Path.GetExtension(fileName), out var type) ? type : "application/octet-stream";
}
