using System.Collections.Generic;
using System.IO.Compression;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace System.IO.Abstraction.Git {

  [TestClass]
  public class AfsGitObjectTests {

    [TestMethod]
    public void ComputeObjectId_MatchesGit() {

      string blobId = AfsGitHash.ComputeObjectId(AfsGitObjectType.Blob, Encoding.ASCII.GetBytes("hello\n"));
      Assert.AreEqual("ce013625030ba8dba906f756967f9e9ca394464a", blobId);

      string emptyTreeId = AfsGitHash.ComputeObjectId(AfsGitObjectType.Tree, new byte[0]);
      Assert.AreEqual(AfsGitHash.EmptyTreeId, emptyTreeId);
    }

    [TestMethod]
    public void HexConversion_RoundTrips() {

      byte[] raw = AfsGitHash.FromHex("ce013625030ba8dba906f756967f9e9ca394464a");

      Assert.AreEqual(20, raw.Length);
      Assert.AreEqual("ce013625030ba8dba906f756967f9e9ca394464a", AfsGitHash.ToHex(raw, 0, raw.Length));
      Assert.IsTrue(AfsGitHash.IsValidId("ce013625030ba8dba906f756967f9e9ca394464a"));
      Assert.IsFalse(AfsGitHash.IsValidId("CE013625030ba8dba906f756967f9e9ca394464a"));
      Assert.IsFalse(AfsGitHash.IsValidId("ce01"));
    }

    [TestMethod]
    public void TreeSerialization_UsesGitSortOrder() {

      // git sorts directories as if they had a trailing slash: 'a.txt' < 'a/' < 'a0'
      List<AfsGitTreeEntry> entries = new List<AfsGitTreeEntry>();
      entries.Add(new AfsGitTreeEntry(AfsGitTreeEntry.ModeFile, "a0", AfsGitHash.EmptyTreeId));
      entries.Add(new AfsGitTreeEntry(AfsGitTreeEntry.ModeDirectory, "a", AfsGitHash.EmptyTreeId));
      entries.Add(new AfsGitTreeEntry(AfsGitTreeEntry.ModeFile, "a.txt", AfsGitHash.EmptyTreeId));

      byte[] serialized = AfsGitTree.Serialize(entries);
      AfsGitTreeEntry[] parsed = AfsGitTree.Parse(serialized);

      Assert.AreEqual(3, parsed.Length);
      Assert.AreEqual("a.txt", parsed[0].Name);
      Assert.AreEqual("a", parsed[1].Name);
      Assert.IsTrue(parsed[1].IsDirectory);
      Assert.AreEqual("a0", parsed[2].Name);
    }

    [TestMethod]
    public void Inflater_MatchesZLibStream() {

      Random random = new Random(4711);

      for (int round = 0; round < 20; round++) {

        // mix of compressible and random content (to cover stored, fixed and dynamic blocks)
        int length = random.Next(0, 200000);
        byte[] original = new byte[length];
        for (int i = 0; i < length; i++) {
          if (round % 3 == 0) {
            original[i] = (byte)random.Next(256);
          } else {
            original[i] = (byte)("The quick brown fox jumps over the lazy dog. "[(i + round) % 45]);
          }
        }

        CompressionLevel level = CompressionLevel.Optimal;
        if (round % 4 == 1) {
          level = CompressionLevel.NoCompression;
        } else if (round % 4 == 2) {
          level = CompressionLevel.Fastest;
        }

        byte[] compressed;
        using (MemoryStream buffer = new MemoryStream()) {
          using (ZLibStream zlib = new ZLibStream(buffer, level, true)) {
            zlib.Write(original, 0, original.Length);
          }
          compressed = buffer.ToArray();
        }

        // trailing garbage must not be consumed (pack files contain the next object behind it)
        byte[] input = new byte[compressed.Length + 7];
        Buffer.BlockCopy(compressed, 0, input, 3, compressed.Length);

        int consumed;
        byte[] inflated = AfsGitInflater.InflateZlib(input, 3, original.Length, out consumed);

        Assert.AreEqual(compressed.Length, consumed, "round " + round.ToString());
        CollectionAssert.AreEqual(original, inflated, "round " + round.ToString());
      }

    }

    [TestMethod]
    public void PackWriterOutput_CanBeReadAgain() {

      List<AfsGitObject> objects = new List<AfsGitObject>();
      objects.Add(new AfsGitObject(AfsGitObjectType.Blob, Encoding.ASCII.GetBytes("hello\n")));
      objects.Add(new AfsGitObject(AfsGitObjectType.Blob, new byte[0]));
      objects.Add(new AfsGitObject(AfsGitObjectType.Tree, new byte[0]));

      byte[] pack = AfsGitPackWriter.Write(objects);
      List<AfsGitObject> read = AfsGitPackReader.ReadAll(pack, (string id) => null);

      Assert.AreEqual(3, read.Count);
      Assert.AreEqual("ce013625030ba8dba906f756967f9e9ca394464a", read[0].Id);
      Assert.AreEqual(AfsGitHash.EmptyTreeId, read[2].Id);
    }

    [TestMethod]
    public void Delta_IsApplied() {

      byte[] baseData = Encoding.ASCII.GetBytes("0123456789");

      // header: base size 10, result size 7 | copy offset 2 size 5 | insert 2 bytes 'AB'
      byte[] delta = new byte[] { 10, 7, 0x91, 2, 5, 2, (byte)'A', (byte)'B' };

      byte[] result = AfsGitDelta.Apply(baseData, delta);

      Assert.AreEqual("23456AB", Encoding.ASCII.GetString(result));
    }

  }

}
