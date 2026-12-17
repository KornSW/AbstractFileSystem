using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// Parsing and serialization of Git commit objects (only the parts required by the connector).
  /// </summary>
  internal static class AfsGitCommit {

    /// <summary>
    /// Returns the id of the root tree of a commit.
    /// </summary>
    public static string GetTreeId(byte[] commitData) {

      string text = Encoding.UTF8.GetString(commitData);
      foreach (string line in text.Split('\n')) {

        if (line.Length == 0) {
          break;
        }

        if (line.StartsWith("tree ", StringComparison.Ordinal)) {
          return line.Substring(5).Trim();
        }

      }

      throw new AfsGitProtocolException("Invalid commit object (missing tree).");
    }

    /// <summary>
    /// Creates the content of a commit object.
    /// </summary>
    public static byte[] Serialize(
      string treeId, string[] parentIds, string authorName, string authorEmail, DateTimeOffset timestamp, string message
    ) {

      string signature = (
        SanitizeIdentity(authorName) + " <" + SanitizeIdentity(authorEmail) + "> " +
        timestamp.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture) + " " + FormatOffset(timestamp.Offset)
      );

      StringBuilder content = new StringBuilder();
      content.Append("tree ").Append(treeId).Append('\n');

      foreach (string parentId in parentIds) {
        content.Append("parent ").Append(parentId).Append('\n');
      }

      content.Append("author ").Append(signature).Append('\n');
      content.Append("committer ").Append(signature).Append('\n');
      content.Append('\n');

      string normalizedMessage = (message ?? string.Empty).Replace("\r\n", "\n").TrimEnd('\n');
      content.Append(normalizedMessage).Append('\n');

      return Encoding.UTF8.GetBytes(content.ToString());
    }

    private static string SanitizeIdentity(string value) {

      if (string.IsNullOrWhiteSpace(value)) {
        return "unknown";
      }

      List<char> chars = new List<char>();
      foreach (char c in value) {

        if (c != '<' && c != '>' && c != '\n' && c != '\r' && c != '\0') {
          chars.Add(c);
        }

      }

      return new string(chars.ToArray()).Trim();
    }

    private static string FormatOffset(TimeSpan offset) {

      string sign = "+";
      if (offset < TimeSpan.Zero) {
        sign = "-";
        offset = offset.Negate();
      }

      return sign + offset.Hours.ToString("00", CultureInfo.InvariantCulture) + offset.Minutes.ToString("00", CultureInfo.InvariantCulture);
    }

  }

}
