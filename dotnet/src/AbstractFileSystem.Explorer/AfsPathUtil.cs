using System.Text;
using System.Text.RegularExpressions;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Helpers for virtual paths (always '/'-separated and starting with '/').
  /// </summary>
  public static class AfsPathUtil {

    private static char[] _InvalidNameChars = new char[] { '/', '\\', ':', '*', '?', '"', '<', '>', '|' };

    /// <summary>
    /// Normalizes a path to the form '/a/b' (root = '/'). Relative segments ('..') are rejected.
    /// </summary>
    public static string Normalize(string path) {

      if (string.IsNullOrWhiteSpace(path)) {
        return "/";
      }

      string[] segments = path.Replace('\\', '/').Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
      StringBuilder builder = new StringBuilder();

      foreach (string segment in segments) {

        if (segment == ".") {
          continue;
        }
        if (segment == "..") {
          throw new ArgumentException("Relative path segments ('..') are not allowed.");
        }

        builder.Append('/');
        builder.Append(segment);

      }

      if (builder.Length == 0) {
        return "/";
      }

      return builder.ToString();
    }

    /// <summary>
    /// Combines a (normalized) directory path with a name.
    /// </summary>
    public static string Combine(string directoryPath, string name) {

      string normalizedDirectory = Normalize(directoryPath);
      if (normalizedDirectory == "/") {
        return "/" + name;
      }

      return normalizedDirectory + "/" + name;
    }

    /// <summary>
    /// Returns the parent directory ('/' for the root and for first-level items).
    /// </summary>
    public static string GetParent(string path) {

      string normalizedPath = Normalize(path);
      int lastSlashIndex = normalizedPath.LastIndexOf('/');
      if (lastSlashIndex <= 0) {
        return "/";
      }

      return normalizedPath.Substring(0, lastSlashIndex);
    }

    /// <summary>
    /// Returns the last segment of the path (empty for the root).
    /// </summary>
    public static string GetName(string path) {

      string normalizedPath = Normalize(path);
      if (normalizedPath == "/") {
        return string.Empty;
      }

      return normalizedPath.Substring(normalizedPath.LastIndexOf('/') + 1);
    }

    /// <summary>
    /// Returns the last segment without any validation (used for error messages).
    /// </summary>
    public static string GetNameUnchecked(string path) {

      if (path == null) {
        return string.Empty;
      }

      string trimmedPath = path.Replace('\\', '/').TrimEnd('/');
      return trimmedPath.Substring(trimmedPath.LastIndexOf('/') + 1);
    }

    /// <summary>
    /// True, if 'path' equals 'basePath' or is located below it (both normalized, case insensitive).
    /// </summary>
    public static bool IsSameOrBelow(string path, string basePath) {

      if (basePath == "/") {
        return true;
      }
      if (string.Equals(path, basePath, StringComparison.OrdinalIgnoreCase)) {
        return true;
      }

      return path.StartsWith(basePath + "/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Returns the path relative to the base path (in the form '/x/y', '/' if both are equal).
    /// </summary>
    public static string GetRelative(string path, string basePath) {

      if (string.Equals(path, basePath, StringComparison.OrdinalIgnoreCase)) {
        return "/";
      }
      if (basePath == "/") {
        return path;
      }

      return path.Substring(basePath.Length);
    }

    /// <summary>
    /// Throws an ArgumentException, if the given name is not valid for files or directories.
    /// </summary>
    public static void ValidateName(string name) {

      if (string.IsNullOrWhiteSpace(name)) {
        throw new ArgumentException("The name must not be empty.");
      }
      if (name.IndexOfAny(_InvalidNameChars) >= 0) {
        throw new ArgumentException("The name must not contain any of the following characters: / \\ : * ? \" < > |");
      }
      if (name == "." || name == "..") {
        throw new ArgumentException("The name '" + name + "' is not allowed.");
      }
      if (name.EndsWith(" ") || name.EndsWith(".")) {
        throw new ArgumentException("The name must not end with a space or a dot.");
      }

    }

    /// <summary>
    /// Creates a case insensitive matcher for a name pattern. Patterns without '*' or '?' are treated as 'contains'.
    /// </summary>
    public static Regex CreateNameMatcher(string pattern) {

      if (string.IsNullOrWhiteSpace(pattern)) {
        pattern = "*";
      }

      if (pattern.IndexOf('*') < 0 && pattern.IndexOf('?') < 0) {
        pattern = "*" + pattern + "*";
      }

      string regexPattern = "^" + Regex.Escape(pattern.Trim()).Replace("\\*", ".*").Replace("\\?", ".") + "$";

      return new Regex(regexPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

  }

}
