using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Verifies, that the AfsExplorerService is routing all operations through the AfsAggregationPipe of the current profile.
  /// </summary>
  [TestClass]
  public class AfsExplorerAggregationRoutingTests {

    private string _TempRoot;
    private string _DirOuter;
    private string _DirInner;
    private AfsExplorerSessionManager _SessionManager;
    private AfsExplorerService _Service;

    [TestInitialize]
    public void Setup() {

      _TempRoot = Path.Combine(Path.GetTempPath(), "AfsExplorerRoutingTests", Guid.NewGuid().ToString("N"));
      _DirOuter = Path.Combine(_TempRoot, "Outer");
      _DirInner = Path.Combine(_TempRoot, "Inner");
      Directory.CreateDirectory(_DirOuter);
      Directory.CreateDirectory(_DirInner);

      // the outer source contains a physical directory, which is shadowed by the nested mount-point
      Directory.CreateDirectory(Path.Combine(_DirOuter, "Inner"));
      File.WriteAllText(Path.Combine(_DirOuter, "Inner", "shadowed.txt"), "Shadowed");
      File.WriteAllText(Path.Combine(_DirOuter, "outer.txt"), "Outer");
      File.WriteAllText(Path.Combine(_DirInner, "inner.txt"), "Inner");

      AfsRepositoryProviderRegistry registry = new AfsRepositoryProviderRegistry();
      registry.Register(new AfsLocalRepositoryProviderFactory(new string[0]));

      AfsMountPointDefinition brokenMount = new AfsMountPointDefinition();
      brokenMount.MountPath = "/Broken";
      brokenMount.ProviderType = "UnknownProviderType";
      brokenMount.Settings = new Dictionary<string, string>();

      AfsInMemoryMountTreeStore store = new AfsInMemoryMountTreeStore();
      store.SaveMountPoints("default", new AfsMountPointDefinition[] {
        CreateMount("/Outer", _DirOuter, false),
        CreateMount("/Outer/Inner", _DirInner, false),
        brokenMount
      });

      _SessionManager = new AfsExplorerSessionManager(store, new AfsFixedProfileContext("default"), registry, null);

      _Service = new AfsExplorerService(
        _SessionManager,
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

    [TestMethod]
    public void ResolveFile_ReturnsAggregationPipeAndVirtualKey() {

      IAfsRepository repository;
      string fileKey;
      _Service.ResolveFile("/Outer/Inner/inner.txt", out repository, out fileKey);

      Assert.AreSame(_SessionManager.GetCurrentRepository(), repository);
      Assert.AreEqual("/Outer/Inner/inner.txt", fileKey);

      using (MemoryStream stream = new MemoryStream()) {
        AfsContentTransfer.ReadFileToStream(repository, fileKey, stream);
        Assert.AreEqual("Inner", Text.Encoding.UTF8.GetString(stream.ToArray()));
      }

    }

    [TestMethod]
    public void ListDirectory_NestedMountPoint_ShadowsSourceDirectory() {

      AfsExplorerEntry[] outerEntries = _Service.ListDirectory("/Outer");

      CollectionAssert.AreEqual(new string[] { "Inner", "outer.txt" }, outerEntries.Select((AfsExplorerEntry e) => e.Name).ToArray());
      Assert.IsTrue(outerEntries[0].IsMountPoint);
      Assert.IsFalse(outerEntries[0].IsVirtual);

      AfsExplorerEntry[] innerEntries = _Service.ListDirectory("/Outer/Inner");

      CollectionAssert.AreEqual(new string[] { "inner.txt" }, innerEntries.Select((AfsExplorerEntry e) => e.Name).ToArray());
      Assert.AreEqual("/Outer/Inner/inner.txt", innerEntries[0].Path);

    }

    [TestMethod]
    public void UnavailableMount_IsListedButCannotBeOpened() {

      AfsExplorerEntry[] rootEntries = _Service.ListDirectory("/");

      CollectionAssert.AreEquivalent(new string[] { "Broken", "Outer" }, rootEntries.Select((AfsExplorerEntry e) => e.Name).ToArray());
      Assert.ThrowsException<InvalidOperationException>(() => _Service.ListDirectory("/Broken"));

      // other mounts are not affected
      Assert.AreEqual(2, _Service.ListDirectory("/Outer").Length);

    }

    [TestMethod]
    public void Search_DoesNotReturnShadowedFiles() {

      AfsExplorerEntry[] result = _Service.Search("/", "*.txt", 100);

      CollectionAssert.AreEquivalent(
        new string[] { "/Outer/outer.txt", "/Outer/Inner/inner.txt" },
        result.Select((AfsExplorerEntry e) => e.Path).ToArray()
      );

    }

    [TestMethod]
    public void Modifications_AreVisibleThroughTheAggregatedRepository() {

      using (MemoryStream content = new MemoryStream(Text.Encoding.UTF8.GetBytes("Uploaded"))) {
        _Service.UploadFile("/Outer/Inner", "uploaded.txt", null, content, false);
      }

      AfsAggregationPipe repository = _SessionManager.GetCurrentRepository();

      Assert.IsTrue(repository.CheckFileExists("/Outer/Inner/uploaded.txt"));
      Assert.IsTrue(File.Exists(Path.Combine(_DirInner, "uploaded.txt")));
      Assert.IsFalse(File.Exists(Path.Combine(_DirOuter, "Inner", "uploaded.txt")));

    }

    [TestMethod]
    public void Move_FromNestedMountToOuterMount_CopiesContentAcrossSources() {

      AfsExplorerOperationResult result = _Service.Move(new string[] { "/Outer/Inner/inner.txt" }, "/Outer");

      Assert.AreEqual(0, result.Errors.Length, string.Join(";", result.Errors));
      Assert.AreEqual("Inner", File.ReadAllText(Path.Combine(_DirOuter, "inner.txt")));
      Assert.IsFalse(File.Exists(Path.Combine(_DirInner, "inner.txt")));

    }

    [TestMethod]
    public void Delete_MountPointRoot_IsRejected() {

      AfsExplorerOperationResult result = _Service.Delete(new string[] { "/Outer/Inner" });

      Assert.AreEqual(1, result.Errors.Length);
      Assert.IsTrue(File.Exists(Path.Combine(_DirInner, "inner.txt")));

    }

    [TestMethod]
    public void CurrentProfileRepository_AcceptsCamelCasedAttributeNames() {

      // the UJMW.DynamicClient is serializing dictionary keys in camelCase ('directory' instead of 'Directory')
      AfsCurrentProfileRepository repository = new AfsCurrentProfileRepository(_SessionManager);

      Dictionary<string, string> filter = new Dictionary<string, string>();
      filter["directory"] = "/Outer";

      string[] found = repository.SearchFilesByAttribute(filter, "fileFullName", 100, 0);

      CollectionAssert.AreEqual(new string[] { "/Outer/outer.txt" }, found);

      Dictionary<string, string> newFile = new Dictionary<string, string>();
      newFile["fileFullName"] = "/Outer/Inner/created.txt";

      string contentPushOtp;
      string intendedFileKey;
      bool started = repository.TryBeginCreateNewFile(newFile, "text/plain", out contentPushOtp, out intendedFileKey);

      Assert.IsTrue(started);
      Assert.IsTrue(repository.TryPushFileContent(ref contentPushOtp, Text.Encoding.UTF8.GetBytes("Created"), false));
      Assert.AreEqual("Created", File.ReadAllText(Path.Combine(_DirInner, "created.txt")));

    }

    [TestMethod]
    public void SaveMountPoints_ReplacesTheCachedAggregationPipe() {

      AfsAggregationPipe before = _SessionManager.GetCurrentRepository();
      Assert.AreSame(before, _SessionManager.GetCurrentRepository());

      string error = _SessionManager.SaveCurrentMountPoints(new AfsMountPointDefinition[] {
        CreateMount("/Other", _DirInner, true)
      });
      Assert.AreEqual(string.Empty, error);

      AfsAggregationPipe after = _SessionManager.GetCurrentRepository();
      Assert.AreNotSame(before, after);
      CollectionAssert.AreEqual(new string[] { "Other" }, _Service.ListDirectory("/").Select((AfsExplorerEntry e) => e.Name).ToArray());

    }

  }

}
