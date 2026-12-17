using System.Collections.Generic;
using System.Text;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// Parsing and serialization of Git tree objects.
  /// </summary>
  internal static class AfsGitTree {

    public static AfsGitTreeEntry[] Parse(byte[] data) {

      List<AfsGitTreeEntry> entries = new List<AfsGitTreeEntry>();
      int position = 0;

      while (position < data.Length) {

        int spaceIndex = Array.IndexOf(data, (byte)' ', position);
        if (spaceIndex < 0) {
          throw new AfsGitProtocolException("Invalid tree object (missing mode separator).");
        }

        int nulIndex = Array.IndexOf(data, (byte)0, spaceIndex + 1);
        if (nulIndex < 0 || nulIndex + 1 + AfsGitHash.IdByteLength > data.Length) {
          throw new AfsGitProtocolException("Invalid tree object (truncated entry).");
        }

        string mode = Encoding.ASCII.GetString(data, position, spaceIndex - position);
        string name = Encoding.UTF8.GetString(data, spaceIndex + 1, nulIndex - spaceIndex - 1);
        string objectId = AfsGitHash.ToHex(data, nulIndex + 1, AfsGitHash.IdByteLength);

        entries.Add(new AfsGitTreeEntry(mode, name, objectId));
        position = nulIndex + 1 + AfsGitHash.IdByteLength;
      }

      return entries.ToArray();
    }

    /// <summary>
    /// Serializes the entries in canonical Git order (byte wise, directories are compared as 'name/').
    /// </summary>
    public static byte[] Serialize(IEnumerable<AfsGitTreeEntry> entries) {

      List<AfsGitTreeEntry> sortedEntries = new List<AfsGitTreeEntry>(entries);
      sortedEntries.Sort(CompareEntries);

      using (MemoryStream buffer = new MemoryStream()) {

        foreach (AfsGitTreeEntry entry in sortedEntries) {

          byte[] header = Encoding.UTF8.GetBytes(entry.Mode + " " + entry.Name + "\0");
          buffer.Write(header, 0, header.Length);

          byte[] id = AfsGitHash.FromHex(entry.ObjectId);
          buffer.Write(id, 0, id.Length);
        }

        return buffer.ToArray();
      }

    }

    internal static int CompareEntries(AfsGitTreeEntry a, AfsGitTreeEntry b) {

      byte[] nameA = GetSortKey(a);
      byte[] nameB = GetSortKey(b);

      int length = Math.Min(nameA.Length, nameB.Length);
      for (int i = 0; i < length; i++) {

        if (nameA[i] != nameB[i]) {
          return nameA[i] - nameB[i];
        }

      }

      return nameA.Length - nameB.Length;
    }

    private static byte[] GetSortKey(AfsGitTreeEntry entry) {

      if (entry.IsDirectory) {
        return Encoding.UTF8.GetBytes(entry.Name + "/");
      }

      return Encoding.UTF8.GetBytes(entry.Name);
    }

  }

}
