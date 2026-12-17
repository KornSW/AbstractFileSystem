using System.Security.Cryptography;
using System.Text;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// Object id helpers (SHA-1 object format).
  /// </summary>
  internal static class AfsGitHash {

    /// <summary>
    /// The id, which represents 'no object' (used as old/new value for unborn branches).
    /// </summary>
    public const string ZeroId = "0000000000000000000000000000000000000000";

    /// <summary>
    /// The id of the empty tree.
    /// </summary>
    public const string EmptyTreeId = "4b825dc642cb6eb9a060e54bf8d69288fbee4904";

    public const int IdByteLength = 20;

    public const int IdHexLength = 40;

    public static string GetTypeName(AfsGitObjectType type) {

      switch (type) {
        case AfsGitObjectType.Commit:
          return "commit";
        case AfsGitObjectType.Tree:
          return "tree";
        case AfsGitObjectType.Blob:
          return "blob";
        case AfsGitObjectType.Tag:
          return "tag";
        default:
          throw new ArgumentException("The type '" + type.ToString() + "' is not a storable object type.", nameof(type));
      }

    }

    /// <summary>
    /// Computes the object id: SHA-1 over 'type size\0content'.
    /// </summary>
    public static string ComputeObjectId(AfsGitObjectType type, byte[] data) {

      byte[] header = Encoding.ASCII.GetBytes(GetTypeName(type) + " " + data.Length.ToString() + "\0");

      using (IncrementalHash sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1)) {
        sha1.AppendData(header);
        sha1.AppendData(data);
        return ToHex(sha1.GetHashAndReset(), 0, IdByteLength);
      }

    }

    public static string ToHex(byte[] buffer, int offset, int length) {

      StringBuilder hex = new StringBuilder(length * 2);
      for (int i = 0; i < length; i++) {
        hex.Append(buffer[offset + i].ToString("x2"));
      }

      return hex.ToString();
    }

    public static byte[] FromHex(string id) {

      if (!IsValidId(id)) {
        throw new ArgumentException("'" + id + "' is not a valid object id.", nameof(id));
      }

      byte[] bytes = new byte[IdByteLength];
      for (int i = 0; i < IdByteLength; i++) {
        bytes[i] = Convert.ToByte(id.Substring(i * 2, 2), 16);
      }

      return bytes;
    }

    public static bool IsValidId(string id) {

      if (id == null || id.Length != IdHexLength) {
        return false;
      }

      foreach (char c in id) {

        bool isHex = ((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));
        if (!isHex) {
          return false;
        }

      }

      return true;
    }

  }

}
