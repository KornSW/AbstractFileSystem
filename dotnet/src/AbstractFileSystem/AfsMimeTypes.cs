using System.Collections.Generic;

namespace System.IO.Abstraction {

  /// <summary>
  /// Minimal, platform independent lookup for MIME types based on file extensions.
  /// </summary>
  public static class AfsMimeTypes {

    /// <summary>
    /// Fallback which is used for any unknown extension.
    /// </summary>
    public const string Default = "application/octet-stream";

    private static Dictionary<string, string> _MimeTypesByExtension = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
      { ".txt", "text/plain" },
      { ".log", "text/plain" },
      { ".md", "text/markdown" },
      { ".csv", "text/csv" },
      { ".htm", "text/html" },
      { ".html", "text/html" },
      { ".css", "text/css" },
      { ".js", "text/javascript" },
      { ".json", "application/json" },
      { ".xml", "application/xml" },
      { ".pdf", "application/pdf" },
      { ".zip", "application/zip" },
      { ".png", "image/png" },
      { ".jpg", "image/jpeg" },
      { ".jpeg", "image/jpeg" },
      { ".gif", "image/gif" },
      { ".bmp", "image/bmp" },
      { ".svg", "image/svg+xml" },
      { ".webp", "image/webp" },
      { ".ico", "image/x-icon" },
      { ".mp3", "audio/mpeg" },
      { ".wav", "audio/wav" },
      { ".mp4", "video/mp4" },
      { ".webm", "video/webm" },
      { ".doc", "application/msword" },
      { ".docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document" },
      { ".xls", "application/vnd.ms-excel" },
      { ".xlsx", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" },
      { ".ppt", "application/vnd.ms-powerpoint" },
      { ".pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation" }
    };

    /// <summary>
    /// Returns the MIME type for the given file name (or 'application/octet-stream' if unknown).
    /// </summary>
    public static string GetMimeTypeByFileName(string fileName) {

      if (string.IsNullOrWhiteSpace(fileName)) {
        return Default;
      }

      string extension = Path.GetExtension(fileName);
      string mimeType;
      if (_MimeTypesByExtension.TryGetValue(extension, out mimeType)) {
        return mimeType;
      }

      return Default;
    }

  }

}
