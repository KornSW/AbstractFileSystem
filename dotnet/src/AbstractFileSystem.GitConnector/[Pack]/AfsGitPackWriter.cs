using System.Collections.Generic;
using System.IO.Compression;
using System.Security.Cryptography;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// Writes a (non thin, non deltified) version 2 pack file.
  /// </summary>
  internal static class AfsGitPackWriter {

    /// <summary>
    /// A complete zlib stream for zero bytes (header, empty final fixed block, Adler-32 = 1).
    /// </summary>
    private static readonly byte[] _EmptyZlibStream = new byte[] { 0x78, 0x9C, 0x03, 0x00, 0x00, 0x00, 0x00, 0x01 };

    public static byte[] Write(IList<AfsGitObject> objects) {

      using (MemoryStream pack = new MemoryStream()) {

        pack.Write(new byte[] { (byte)'P', (byte)'A', (byte)'C', (byte)'K', 0, 0, 0, 2 }, 0, 8);
        WriteInt32BigEndian(pack, objects.Count);

        foreach (AfsGitObject gitObject in objects) {

          WriteObjectHeader(pack, gitObject.Type, gitObject.Data.Length);

          if (gitObject.Data.Length == 0) {
            // the ZLibStream writes nothing at all, if it never received any bytes
            pack.Write(_EmptyZlibStream, 0, _EmptyZlibStream.Length);
            continue;
          }

          using (ZLibStream deflater = new ZLibStream(pack, CompressionLevel.Optimal, true)) {
            deflater.Write(gitObject.Data, 0, gitObject.Data.Length);
          }

        }

        byte[] checksum = SHA1.HashData(new ReadOnlySpan<byte>(pack.GetBuffer(), 0, (int)pack.Length));
        pack.Write(checksum, 0, checksum.Length);

        return pack.ToArray();
      }

    }

    private static void WriteObjectHeader(Stream target, AfsGitObjectType type, long size) {

      int current = (((int)type) << 4) | (int)(size & 0x0F);
      size >>= 4;

      while (size != 0) {
        target.WriteByte((byte)(current | 0x80));
        current = (int)(size & 0x7F);
        size >>= 7;
      }

      target.WriteByte((byte)current);
    }

    private static void WriteInt32BigEndian(Stream target, int value) {
      target.WriteByte((byte)(value >> 24));
      target.WriteByte((byte)(value >> 16));
      target.WriteByte((byte)(value >> 8));
      target.WriteByte((byte)value);
    }

  }

}
