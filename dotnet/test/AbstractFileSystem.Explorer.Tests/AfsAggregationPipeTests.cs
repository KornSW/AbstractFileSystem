using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace System.IO.Abstraction.Explorer {

  [TestClass]
  public class AfsAggregationPipeTests {

    private string _TempRoot;
    private string _DirA;
    private string _DirB;

    [TestInitialize]
    public void Setup() {

      _TempRoot = Path.Combine(Path.GetTempPath(), "AfsAggregationPipeTests_" + Guid.NewGuid().ToString("N"));
      _DirA = Path.Combine(_TempRoot, "A");
      _DirB = Path.Combine(_TempRoot, "B");

      Directory.CreateDirectory(Path.Combine(_DirA, "sub"));
      Directory.CreateDirectory(_DirB);
      File.WriteAllText(Path.Combine(_DirA, "a.txt"), "content-a");
      File.WriteAllText(Path.Combine(_DirA, "sub", "s.txt"), "content-s");
      File.WriteAllText(Path.Combine(_DirB, "b.txt"), "content-b");

    }

    [TestCleanup]
    public void Cleanup() {

      if (Directory.Exists(_TempRoot)) {
        Directory.Delete(_TempRoot, true);
      }

    }

    /// <summary>
    /// Creates '/data/a' (rw) and '/data/b' (read-only).
    /// </summary>
    private AfsAggregationPipe CreatePipe() {

      return new AfsAggregationPipe(
        new AfsAggregationPipe.AfsAggregationMountpoint(new AfsLocalRepository(_DirA), "/data/a"),
        new AfsAggregationPipe.AfsAggregationMountpoint(new AfsLocalRepository(_DirB), "/data/b", true)
      );

    }

    [TestMethod]
    public void VirtualDirectories_AreDerivedFromMountPoints() {

      AfsAggregationPipe pipe = this.CreatePipe();

      bool isReadOnly;
      string[] rootChildren = pipe.GetValueRange(AfsWellknownAttributeNames.Directory, "/*", out isReadOnly);
      string[] dataChildren = pipe.GetValueRange(AfsWellknownAttributeNames.Directory, "/data/*", out isReadOnly);
      string[] aChildren = pipe.GetValueRange(AfsWellknownAttributeNames.Directory, "/data/a/*", out isReadOnly);

      CollectionAssert.AreEquivalent(new string[] { "/data" }, rootChildren);
      CollectionAssert.AreEquivalent(new string[] { "/data/a", "/data/b" }, dataChildren);
      CollectionAssert.AreEquivalent(new string[] { "/data/a/sub" }, aChildren);

    }

    [TestMethod]
    public void ListAndSearch_ReturnAggregateKeys() {

      AfsAggregationPipe pipe = this.CreatePipe();

      string[] allFiles = pipe.ListAllFiles(AfsWellknownAttributeNames.FileFullName, 100, 0);
      CollectionAssert.AreEqual(new string[] { "/data/a/a.txt", "/data/a/sub/s.txt", "/data/b/b.txt" }, allFiles);

      Dictionary<string, string> filter = new Dictionary<string, string>();
      filter[AfsWellknownAttributeNames.Directory] = "/data/a/sub";
      string[] subFiles = pipe.SearchFilesByAttribute(filter, AfsWellknownAttributeNames.FileName, 100, 0);
      CollectionAssert.AreEqual(new string[] { "/data/a/sub/s.txt" }, subFiles);

      string[] paged = pipe.ListAllFiles(AfsWellknownAttributeNames.FileFullName, 1, 1);
      CollectionAssert.AreEqual(new string[] { "/data/a/sub/s.txt" }, paged);

    }

    [TestMethod]
    public void LoadFileAttributes_TranslatesPaths() {

      AfsAggregationPipe pipe = this.CreatePipe();

      Dictionary<string, string>[] attributes = pipe.LoadFileAttributes(
        new string[] { "/data/a/sub/s.txt" },
        new string[] { AfsWellknownAttributeNames.FileFullName, AfsWellknownAttributeNames.Directory, AfsWellknownAttributeNames.FileName }
      );

      Assert.AreEqual("/data/a/sub/s.txt", attributes[0][AfsWellknownAttributeNames.FileFullName]);
      Assert.AreEqual("/data/a/sub", attributes[0][AfsWellknownAttributeNames.Directory]);
      Assert.AreEqual("s.txt", attributes[0][AfsWellknownAttributeNames.FileName]);
      Assert.AreEqual(AfsWellknownAttributeNames.FileFullName, pipe.GetAvailableAttributes()[0].AttributeName);

    }

    [TestMethod]
    public void ContentOperations_AreRoutedToTheSource() {

      AfsAggregationPipe pipe = this.CreatePipe();

      Dictionary<string, string> attributes = new Dictionary<string, string>();
      attributes[AfsWellknownAttributeNames.Directory] = "/data/a/sub";
      attributes[AfsWellknownAttributeNames.FileName] = "new.txt";

      string pushOtp;
      string intendedKey;
      Assert.IsTrue(pipe.TryBeginCreateNewFile(attributes, "text/plain", out pushOtp, out intendedKey));
      Assert.AreEqual("/data/a/sub/new.txt", intendedKey);
      Assert.IsTrue(pipe.TryPushFileContent(ref pushOtp, Encoding.UTF8.GetBytes("hello"), false));

      Assert.AreEqual("hello", File.ReadAllText(Path.Combine(_DirA, "sub", "new.txt")));

      string contentType;
      long size;
      string pullOtp;
      byte[] content;
      Assert.IsTrue(pipe.TryBeginPullFileContent("/data/b/b.txt", out contentType, out size, out pullOtp));
      Assert.IsTrue(pipe.TryPullFileContent(ref pullOtp, out content, false, 0, size));

      Assert.AreEqual("content-b", Encoding.UTF8.GetString(content));

    }

    [TestMethod]
    public void ReadOnlyMount_RejectsWriteOperations() {

      AfsAggregationPipe pipe = this.CreatePipe();

      Assert.IsFalse(pipe.TryDeleteFile("/data/b/b.txt"));
      Assert.IsFalse(pipe.CanDelete(new string[] { "/data/b/b.txt" }));
      Assert.IsTrue(File.Exists(Path.Combine(_DirB, "b.txt")));

      Assert.IsTrue(pipe.TryDeleteFile("/data/a/a.txt"));
      Assert.IsFalse(File.Exists(Path.Combine(_DirA, "a.txt")));

    }

    [TestMethod]
    public void CrossMountMoves_AndVirtualDirectoryChanges_AreRejected() {

      AfsAggregationPipe pipe = this.CreatePipe();

      Assert.IsFalse(pipe.UpdateKey("/data/a/a.txt", "/data/b/a.txt"));
      Assert.IsTrue(pipe.UpdateKey("/data/a/a.txt", "/data/a/sub/moved.txt"));
      Assert.IsTrue(File.Exists(Path.Combine(_DirA, "sub", "moved.txt")));

      Assert.IsFalse(pipe.TryRemoveFromValueRange(AfsWellknownAttributeNames.Directory, "/data/a"));
      Assert.IsFalse(pipe.TryAddToValueRange(AfsWellknownAttributeNames.Directory, "/data/b/new"));
      Assert.IsTrue(pipe.TryAddToValueRange(AfsWellknownAttributeNames.Directory, "/data/a/new"));
      Assert.IsTrue(Directory.Exists(Path.Combine(_DirA, "new")));

    }

    [TestMethod]
    public void UnavailableMount_IsSkippedForEnumeration() {

      AfsAggregationPipe pipe = new AfsAggregationPipe(
        new AfsAggregationPipe.AfsAggregationMountpoint(new AfsLocalRepository(_DirA), "/a"),
        new AfsAggregationPipe.AfsAggregationMountpoint(() => { throw new InvalidOperationException("offline"); }, "/broken")
      );

      string[] files = pipe.ListAllFiles(AfsWellknownAttributeNames.FileFullName, 100, 0);

      CollectionAssert.AreEqual(new string[] { "/a/a.txt", "/a/sub/s.txt" }, files);

    }

    [TestMethod]
    public void PathTraversal_IsRejected() {

      AfsAggregationPipe pipe = this.CreatePipe();

      Assert.ThrowsException<ArgumentException>(() => pipe.CheckFileExists("/data/a/../b/b.txt"));

    }

  }

}
