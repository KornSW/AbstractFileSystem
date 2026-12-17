using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace System.IO.Abstraction.Explorer {

  [TestClass]
  public class AfsExplorerServiceTests {

    private string _TempRoot;
    private string _DirA;
    private string _DirB;
    private AfsExplorerService _Service;

    [TestInitialize]
    public void Setup() {

      _TempRoot = Path.Combine(Path.GetTempPath(), "AfsExplorerTests", Guid.NewGuid().ToString("N"));
      _DirA = Path.Combine(_TempRoot, "A");
      _DirB = Path.Combine(_TempRoot, "B");
      Directory.CreateDirectory(_DirA);
      Directory.CreateDirectory(_DirB);

      Directory.CreateDirectory(Path.Combine(_DirA, "Sub"));
      File.WriteAllText(Path.Combine(_DirA, "hello.txt"), "Hello World");
      File.WriteAllText(Path.Combine(_DirA, "Sub", "nested.txt"), "Nested");

      AfsRepositoryProviderRegistry registry = new AfsRepositoryProviderRegistry();
      registry.Register(new AfsLocalRepositoryProviderFactory(new string[0]));

      AfsInMemoryMountTreeStore store = new AfsInMemoryMountTreeStore();
      store.SaveMountPoints("default", new AfsMountPointDefinition[] {
        CreateMount("/Data/A", _DirA, false),
        CreateMount("/Data/B", _DirB, false),
        CreateMount("/ReadOnly", _DirA, true)
      });

      AfsExplorerSessionManager sessionManager = new AfsExplorerSessionManager(
        store, new AfsFixedProfileContext("default"), registry, null
      );

      _Service = new AfsExplorerService(
        sessionManager,
        new AfsExplorerApplicationHost("Test", "Test", true),
        new AfsGenericShellConvenienceProvider()
      );

    }

    [TestCleanup]
    public void Cleanup() {

      if (Directory.Exists(_TempRoot)) {
        Directory.Delete(_TempRoot, true);
      }

    }

    private static AfsMountPointDefinition CreateMount(string mountPath, string rootDirectory, bool isReadOnly) {

      AfsMountPointDefinition mountPoint = new AfsMountPointDefinition();
      mountPoint.MountPath = mountPath;
      mountPoint.ProviderType = AfsLocalRepositoryProviderFactory.ProviderTypeName;
      mountPoint.IsReadOnly = isReadOnly;
      mountPoint.Settings = new Dictionary<string, string>();
      mountPoint.Settings[AfsLocalRepositoryProviderFactory.RootDirectorySetting] = rootDirectory;

      return mountPoint;
    }

    private string[] ListNames(string path) {
      return _Service.ListDirectory(path).Select((AfsExplorerEntry e) => e.Name).ToArray();
    }

    [TestMethod]
    public void ListDirectory_Root_ShowsVirtualAndMountDirectories() {

      AfsExplorerEntry[] entries = _Service.ListDirectory("/");

      CollectionAssert.AreEquivalent(new string[] { "Data", "ReadOnly" }, entries.Select((AfsExplorerEntry e) => e.Name).ToArray());
      Assert.IsTrue(entries.Single((AfsExplorerEntry e) => e.Name == "Data").IsVirtual);
      Assert.IsTrue(entries.Single((AfsExplorerEntry e) => e.Name == "ReadOnly").IsMountPoint);

    }

    [TestMethod]
    public void ListDirectory_DirectoriesOfMounts_CarryTheProviderType() {

      AfsExplorerEntry[] rootEntries = _Service.ListDirectory("/");
      Assert.AreEqual(string.Empty, rootEntries.Single((AfsExplorerEntry e) => e.Name == "Data").ProviderType);
      Assert.AreEqual(AfsLocalRepositoryProviderFactory.ProviderTypeName, rootEntries.Single((AfsExplorerEntry e) => e.Name == "ReadOnly").ProviderType);

      AfsExplorerEntry[] quickEntries = _Service.ListDirectoryQuick("/Data");
      Assert.IsTrue(quickEntries.All((AfsExplorerEntry e) => e.ProviderType == AfsLocalRepositoryProviderFactory.ProviderTypeName));

      AfsExplorerEntry subDirectory = _Service.ListDirectory("/Data/A").Single((AfsExplorerEntry e) => e.Name == "Sub");
      Assert.IsFalse(subDirectory.IsMountPoint);
      Assert.AreEqual(AfsLocalRepositoryProviderFactory.ProviderTypeName, subDirectory.ProviderType);

      AfsExplorerEntry[] details = _Service.LoadEntryDetails(new string[0], new string[] { "/Data/A", "/Data/A/Sub" });
      Assert.AreEqual(2, details.Length);
      Assert.IsTrue(details.All((AfsExplorerEntry e) => e.ProviderType == AfsLocalRepositoryProviderFactory.ProviderTypeName));

    }

    [TestMethod]
    public void BuiltInFolderIcons_AreSvgDataUrls() {

      AfsProviderFolderIcon[] icons = new AfsProviderFolderIcon[] {
        AfsBuiltInFolderIcons.OneDriveRoot, AfsBuiltInFolderIcons.NetworkDriveRoot, AfsBuiltInFolderIcons.GitOverlay
      };

      foreach (AfsProviderFolderIcon icon in icons) {
        Assert.IsTrue(icon.ImageUrl.StartsWith("data:image/svg+xml;base64,"));
        string svg = Text.Encoding.UTF8.GetString(Convert.FromBase64String(icon.ImageUrl.Substring(icon.ImageUrl.IndexOf(',') + 1)));
        Xml.Linq.XDocument.Parse(svg);
      }

      Assert.IsFalse(AfsBuiltInFolderIcons.OneDriveRoot.IsOverlay);
      Assert.IsFalse(AfsBuiltInFolderIcons.NetworkDriveRoot.IsOverlay);
      Assert.IsTrue(AfsBuiltInFolderIcons.GitOverlay.IsOverlay);

    }

    [TestMethod]
    public void ListDirectory_Mount_ShowsDirectoriesFirstThenFiles() {

      AfsExplorerEntry[] entries = _Service.ListDirectory("/Data/A");

      Assert.AreEqual(2, entries.Length);
      Assert.AreEqual("Sub", entries[0].Name);
      Assert.IsTrue(entries[0].IsDirectory);
      Assert.AreEqual("hello.txt", entries[1].Name);
      Assert.AreEqual(11L, entries[1].SizeBytes);
      Assert.AreEqual("/Data/A/hello.txt", entries[1].Path);

    }

    [TestMethod]
    public void CreateDirectory_And_Rename_Works() {

      AfsExplorerOperationResult created = _Service.CreateDirectory("/Data/A", "New");
      Assert.AreEqual(0, created.Errors.Length, string.Join(";", created.Errors));
      Assert.IsTrue(Directory.Exists(Path.Combine(_DirA, "New")));

      AfsExplorerOperationResult renamed = _Service.Rename("/Data/A/hello.txt", "renamed.txt");
      Assert.AreEqual(0, renamed.Errors.Length, string.Join(";", renamed.Errors));
      Assert.IsTrue(File.Exists(Path.Combine(_DirA, "renamed.txt")));
      Assert.IsFalse(File.Exists(Path.Combine(_DirA, "hello.txt")));

    }

    [TestMethod]
    public void Copy_AcrossMounts_CopiesDirectoryRecursively() {

      AfsExplorerOperationResult result = _Service.Copy(new string[] { "/Data/A/Sub", "/Data/A/hello.txt" }, "/Data/B");

      Assert.AreEqual(0, result.Errors.Length, string.Join(";", result.Errors));
      Assert.AreEqual("Nested", File.ReadAllText(Path.Combine(_DirB, "Sub", "nested.txt")));
      Assert.AreEqual("Hello World", File.ReadAllText(Path.Combine(_DirB, "hello.txt")));
      Assert.IsTrue(File.Exists(Path.Combine(_DirA, "hello.txt")));

    }

    [TestMethod]
    public void Copy_IntoSameDirectory_CreatesCopyName() {

      AfsExplorerOperationResult result = _Service.Copy(new string[] { "/Data/A/hello.txt" }, "/Data/A");

      Assert.AreEqual(0, result.Errors.Length, string.Join(";", result.Errors));
      Assert.IsTrue(File.Exists(Path.Combine(_DirA, "hello - Copy.txt")));

    }

    [TestMethod]
    public void Move_AcrossMounts_RemovesSource() {

      AfsExplorerOperationResult result = _Service.Move(new string[] { "/Data/A/Sub" }, "/Data/B");

      Assert.AreEqual(0, result.Errors.Length, string.Join(";", result.Errors));
      Assert.IsTrue(File.Exists(Path.Combine(_DirB, "Sub", "nested.txt")));
      Assert.IsFalse(Directory.Exists(Path.Combine(_DirA, "Sub")));

    }

    [TestMethod]
    public void Move_IntoItself_IsRejected() {

      AfsExplorerOperationResult result = _Service.Move(new string[] { "/Data/A/Sub" }, "/Data/A/Sub");

      Assert.AreEqual(1, result.Errors.Length);
      Assert.IsTrue(Directory.Exists(Path.Combine(_DirA, "Sub")));

    }

    [TestMethod]
    public void Delete_DirectoryRecursively() {

      AfsExplorerOperationResult result = _Service.Delete(new string[] { "/Data/A/Sub" });

      Assert.AreEqual(0, result.Errors.Length, string.Join(";", result.Errors));
      Assert.IsFalse(Directory.Exists(Path.Combine(_DirA, "Sub")));

    }

    [TestMethod]
    public void Modifications_OnReadOnlyMount_AreRejected() {

      AfsExplorerOperationResult result = _Service.Delete(new string[] { "/ReadOnly/hello.txt" });

      Assert.AreEqual(1, result.Errors.Length);
      Assert.IsTrue(File.Exists(Path.Combine(_DirA, "hello.txt")));

    }

    [TestMethod]
    public void Upload_And_ResolveFile_RoundTrip() {

      byte[] content = new byte[3 * 1024 * 1024 + 17];
      new Random(42).NextBytes(content);

      using (MemoryStream uploadStream = new MemoryStream(content)) {
        string path = _Service.UploadFile("/Data/B", "big.bin", null, uploadStream, false);
        Assert.AreEqual("/Data/B/big.bin", path);
      }

      IAfsRepository repository;
      string fileKey;
      _Service.ResolveFile("/Data/B/big.bin", out repository, out fileKey);

      using (MemoryStream downloadStream = new MemoryStream()) {
        AfsContentTransfer.ReadFileToStream(repository, fileKey, downloadStream);
        CollectionAssert.AreEqual(content, downloadStream.ToArray());
      }

    }

    [TestMethod]
    public void Search_FindsNestedFiles() {

      AfsExplorerEntry[] result = _Service.Search("/Data", "nest*", 10);

      Assert.AreEqual(1, result.Length);
      Assert.AreEqual("/Data/A/Sub/nested.txt", result[0].Path);

    }

    [TestMethod]
    public void ListDirectoryQuick_ReturnsEntriesWithoutDetails() {

      AfsExplorerEntry[] entries = _Service.ListDirectoryQuick("/Data/A");

      Assert.AreEqual(2, entries.Length);
      Assert.AreEqual("Sub", entries[0].Name);
      Assert.IsTrue(entries[0].IsDirectory);
      Assert.IsTrue(entries[0].DetailsPending);
      Assert.AreEqual("hello.txt", entries[1].Name);
      Assert.AreEqual("/Data/A/hello.txt", entries[1].Path);
      Assert.AreEqual(0L, entries[1].SizeBytes);
      Assert.AreEqual(string.Empty, entries[1].TimeOfLastWrite);
      Assert.IsTrue(entries[1].DetailsPending);

    }

    [TestMethod]
    public void LoadEntryDetails_LoadsDetailsInBulkAndSkipsUnknownPaths() {

      AfsExplorerEntry[] details = _Service.LoadEntryDetails(
        new string[] { "/Data/A/hello.txt", "/Data/A/Sub/nested.txt", "/Data/A/missing.txt", "/Unknown/x.txt" },
        new string[] { "/Data/A/Sub", "/Data", "/Unknown" }
      );

      AfsExplorerEntry hello = details.Single((AfsExplorerEntry e) => e.Path == "/Data/A/hello.txt");
      Assert.AreEqual(11L, hello.SizeBytes);
      Assert.IsFalse(string.IsNullOrEmpty(hello.TimeOfLastWrite));
      Assert.IsFalse(hello.DetailsPending);

      AfsExplorerEntry nested = details.Single((AfsExplorerEntry e) => e.Path == "/Data/A/Sub/nested.txt");
      Assert.AreEqual(6L, nested.SizeBytes);

      Assert.IsTrue(details.Single((AfsExplorerEntry e) => e.Path == "/Data/A/Sub").IsDirectory);
      Assert.IsTrue(details.Single((AfsExplorerEntry e) => e.Path == "/Data").IsVirtual);
      Assert.IsFalse(details.Any((AfsExplorerEntry e) => e.Path.StartsWith("/Unknown")));

    }

    [TestMethod]
    public void PathUtil_NormalizesAndRejectsTraversal() {

      Assert.AreEqual("/a/b", AfsPathUtil.Normalize("a\\b/"));
      Assert.AreEqual("/", AfsPathUtil.Normalize(""));
      Assert.ThrowsException<ArgumentException>(() => AfsPathUtil.Normalize("/a/../b"));

    }

  }

}
