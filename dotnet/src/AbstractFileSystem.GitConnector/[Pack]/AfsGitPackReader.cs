using System.Collections.Generic;
using System.IO.Compression;
using System.Security.Cryptography;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// Reads a complete pack file (version 2 or 3) from memory and resolves all deltas.
  /// </summary>
  internal static class AfsGitPackReader {

    private class RawEntry {

      public int Offset;
      public AfsGitObjectType Type;
      public byte[] Data;
      public int BaseOffset = -1;
      public string BaseId = null;
      public AfsGitObject Resolved = null;

    }

    /// <summary>
    /// Parses the pack and returns all contained objects (with resolved deltas).
    /// </summary>
    /// <param name="pack">The complete pack (including the trailing checksum).</param>
    /// <param name="externalLookup">
    /// Resolves REF_DELTA bases, which are not part of the pack (thin packs) - may return null.
    /// </param>
    public static List<AfsGitObject> ReadAll(byte[] pack, Func<string, AfsGitObject> externalLookup) {

      if (pack.Length < 32 || pack[0] != 'P' || pack[1] != 'A' || pack[2] != 'C' || pack[3] != 'K') {
        throw new AfsGitProtocolException("Invalid pack data (missing signature).");
      }

      int version = ReadInt32BigEndian(pack, 4);
      if (version != 2 && version != 3) {
        throw new AfsGitProtocolException("Unsupported pack version " + version.ToString() + ".");
      }

      VerifyChecksum(pack);

      int objectCount = ReadInt32BigEndian(pack, 8);
      int endOfObjects = pack.Length - AfsGitHash.IdByteLength;
      int position = 12;

      List<RawEntry> entries = new List<RawEntry>(objectCount);
      Dictionary<int, RawEntry> entriesByOffset = new Dictionary<int, RawEntry>();

      for (int i = 0; i < objectCount; i++) {

        RawEntry entry = new RawEntry();
        entry.Offset = position;

        int header = pack[position];
        position++;

        entry.Type = (AfsGitObjectType)((header >> 4) & 0x07);
        long size = header & 0x0F;
        int shift = 4;

        while ((header & 0x80) != 0) {
          header = pack[position];
          position++;
          size |= ((long)(header & 0x7F)) << shift;
          shift += 7;
        }

        if (size > int.MaxValue) {
          throw new AfsGitProtocolException("Pack object too large.");
        }

        if (entry.Type == AfsGitObjectType.OfsDelta) {

          int current = pack[position];
          position++;
          long distance = current & 0x7F;

          while ((current & 0x80) != 0) {
            distance++;
            current = pack[position];
            position++;
            distance = (distance << 7) + (current & 0x7F);
          }

          entry.BaseOffset = (int)(entry.Offset - distance);
        } else if (entry.Type == AfsGitObjectType.RefDelta) {
          entry.BaseId = AfsGitHash.ToHex(pack, position, AfsGitHash.IdByteLength);
          position += AfsGitHash.IdByteLength;
        } else if (entry.Type < AfsGitObjectType.Commit || entry.Type > AfsGitObjectType.Tag) {
          throw new AfsGitProtocolException("Invalid pack object type " + ((int)entry.Type).ToString() + ".");
        }

        if (i == objectCount - 1) {
          // the last object needs no exact length -> the (much faster) framework decoder can be used
          entry.Data = InflateLast(pack, position, endOfObjects, (int)size);
          position = endOfObjects;
        } else {
          int consumed;
          entry.Data = AfsGitInflater.InflateZlib(pack, position, (int)size, out consumed);
          position += consumed;
        }

        if (entry.Data.Length != size) {
          throw new AfsGitProtocolException("Invalid pack object (size mismatch).");
        }

        entries.Add(entry);
        entriesByOffset[entry.Offset] = entry;
      }

      Dictionary<string, AfsGitObject> objectsById = new Dictionary<string, AfsGitObject>(StringComparer.Ordinal);
      List<AfsGitObject> result = new List<AfsGitObject>(objectCount);

      // non delta objects first (they are required as bases)
      foreach (RawEntry entry in entries) {

        if (entry.BaseOffset < 0 && entry.BaseId == null) {
          entry.Resolved = new AfsGitObject(entry.Type, entry.Data);
          entry.Data = null;
          objectsById[entry.Resolved.Id] = entry.Resolved;
        }

      }

      foreach (RawEntry entry in entries) {
        result.Add(Resolve(entry, entriesByOffset, objectsById, externalLookup, 0));
      }

      return result;
    }

    private static AfsGitObject Resolve(
      RawEntry entry, Dictionary<int, RawEntry> entriesByOffset, Dictionary<string, AfsGitObject> objectsById,
      Func<string, AfsGitObject> externalLookup, int depth
    ) {

      if (entry.Resolved != null) {
        return entry.Resolved;
      }

      if (depth > 10000) {
        throw new AfsGitProtocolException("Invalid pack (delta chain too long).");
      }

      AfsGitObject baseObject = null;

      if (entry.BaseOffset >= 0) {

        RawEntry baseEntry;
        if (!entriesByOffset.TryGetValue(entry.BaseOffset, out baseEntry)) {
          throw new AfsGitProtocolException("Invalid pack (delta base offset not found).");
        }

        baseObject = Resolve(baseEntry, entriesByOffset, objectsById, externalLookup, depth + 1);
      } else {

        if (!objectsById.TryGetValue(entry.BaseId, out baseObject)) {

          // the base could be another (not yet resolved) delta within the pack
          foreach (RawEntry candidate in entriesByOffset.Values) {

            if (candidate.Resolved == null && candidate != entry) {
              AfsGitObject resolvedCandidate = Resolve(candidate, entriesByOffset, objectsById, externalLookup, depth + 1);
              if (resolvedCandidate.Id == entry.BaseId) {
                baseObject = resolvedCandidate;
                break;
              }
            }

          }

          if (baseObject == null && externalLookup != null) {
            baseObject = externalLookup.Invoke(entry.BaseId);
          }

          if (baseObject == null) {
            throw new AfsGitProtocolException("Invalid pack (delta base '" + entry.BaseId + "' not available).");
          }

        }

      }

      byte[] data = AfsGitDelta.Apply(baseObject.Data, entry.Data);
      entry.Resolved = new AfsGitObject(baseObject.Type, data);
      entry.Data = null;
      objectsById[entry.Resolved.Id] = entry.Resolved;

      return entry.Resolved;
    }

    private static byte[] InflateLast(byte[] pack, int offset, int end, int expectedSize) {

      using (MemoryStream compressed = new MemoryStream(pack, offset, end - offset, false)) {
        using (ZLibStream inflater = new ZLibStream(compressed, CompressionMode.Decompress)) {

          byte[] data = new byte[expectedSize];
          int total = 0;
          while (total < expectedSize) {

            int read = inflater.Read(data, total, expectedSize - total);
            if (read <= 0) {
              break;
            }

            total += read;
          }

          if (total != expectedSize) {
            throw new AfsGitProtocolException("Invalid pack object (size mismatch).");
          }

          return data;
        }
      }

    }

    private static void VerifyChecksum(byte[] pack) {

      int contentLength = pack.Length - AfsGitHash.IdByteLength;

      byte[] actual = SHA1.HashData(new ReadOnlySpan<byte>(pack, 0, contentLength));
      for (int i = 0; i < AfsGitHash.IdByteLength; i++) {

        if (actual[i] != pack[contentLength + i]) {
          throw new AfsGitProtocolException("Invalid pack (checksum mismatch).");
        }

      }

    }

    private static int ReadInt32BigEndian(byte[] buffer, int offset) {
      return (buffer[offset] << 24) | (buffer[offset + 1] << 16) | (buffer[offset + 2] << 8) | buffer[offset + 3];
    }

  }

}
