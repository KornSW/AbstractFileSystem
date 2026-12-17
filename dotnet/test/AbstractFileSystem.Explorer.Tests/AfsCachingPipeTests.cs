using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace System.IO.Abstraction.Explorer {

  [TestClass]
  public class AfsCachingPipeTests {

    private string _TempRoot;
    private string _SourceDir;
    private string _CacheDir;

    [TestInitialize]
    public void Setup() {

      _TempRoot = Path.Combine(Path.GetTempPath(), "AfsCachingPipeTests", Guid.NewGuid().ToString("N"));
      _SourceDir = Path.Combine(_TempRoot, "Source");
      _CacheDir = Path.Combine(_TempRoot, "Cache");
      Directory.CreateDirectory(_SourceDir);

    }

    [TestCleanup]
    public void Cleanup() {

      if (Directory.Exists(_TempRoot)) {
        Directory.Delete(_TempRoot, true);
      }

    }

    #region " helpers "

    private string WriteSourceFile(string name, string content) {

      string path = Path.Combine(_SourceDir, name);
      File.WriteAllText(path, content);

      return path;
    }

    private static void ReplaceContentKeepingTimeStamp(string path, string newContent) {

      DateTime lastWriteTimeUtc = File.GetLastWriteTimeUtc(path);
      File.WriteAllText(path, newContent);
      File.SetLastWriteTimeUtc(path, lastWriteTimeUtc);

    }

    private static string ReadContent(IAfsRepository repository, string fileKey) {

      string contentType;
      long sizeBytes;
      string otp;
      Assert.IsTrue(repository.TryBeginPullFileContent(fileKey, out contentType, out sizeBytes, out otp));

      if (sizeBytes == 0) {
        repository.ContentOperationComplete(otp);
        return string.Empty;
      }

      byte[] content;
      Assert.IsTrue(repository.TryPullFileContent(ref otp, out content, false, 0, sizeBytes));

      return Encoding.UTF8.GetString(content);
    }

    private static string[] ListKeys(IAfsRepository repository) {
      return repository.ListAllFiles(AfsWellknownAttributeNames.FileFullName, 100, 0);
    }

    private string[] GetCachedDataFiles() {

      if (!Directory.Exists(_CacheDir)) {
        return new string[0];
      }

      return Directory.GetFiles(_CacheDir, "*.dat");
    }

    private AfsCachingPipe CreatePipe(IAfsRepository inner, long maxSizeBytes) {

      AfsCachingPipe pipe = new AfsCachingPipe(inner, _CacheDir, maxSizeBytes);
      pipe.MetadataTimeToLive = TimeSpan.Zero;

      return pipe;
    }

    #endregion

    [TestMethod]
    public void Content_IsServedFromCache_WhileTheStampIsUnchanged() {

      string path = this.WriteSourceFile("hello.txt", "Hello World");
      AfsCachingPipe pipe = this.CreatePipe(new AfsLocalRepository(_SourceDir), 1024 * 1024);
      string key = ListKeys(pipe).Single();

      Assert.AreEqual("Hello World", ReadContent(pipe, key));
      Assert.AreEqual(1, this.GetCachedDataFiles().Length);

      // same size + same time stamp -> the cache cannot detect the change (proves that the cache is used)
      ReplaceContentKeepingTimeStamp(path, "Hallo Welt!");
      Assert.AreEqual("Hello World", ReadContent(pipe, key));

    }

    [TestMethod]
    public void Content_IsReloaded_WhenTheSourceHasChanged() {

      string path = this.WriteSourceFile("hello.txt", "Hello World");
      AfsCachingPipe pipe = this.CreatePipe(new AfsLocalRepository(_SourceDir), 1024 * 1024);
      string key = ListKeys(pipe).Single();

      Assert.AreEqual("Hello World", ReadContent(pipe, key));

      File.WriteAllText(path, "Changed");
      File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(1));

      Assert.AreEqual("Changed", ReadContent(pipe, key));
      Assert.AreEqual(1, this.GetCachedDataFiles().Length);

    }

    [TestMethod]
    public void Content_IsReadInBlocks_FromTheCache() {

      this.WriteSourceFile("abc.txt", "ABCDEFGHIJ");
      AfsCachingPipe pipe = this.CreatePipe(new AfsLocalRepository(_SourceDir), 1024 * 1024);
      string key = ListKeys(pipe).Single();

      Assert.AreEqual("ABCDEFGHIJ", ReadContent(pipe, key));

      string contentType;
      long sizeBytes;
      string otp;
      Assert.IsTrue(pipe.TryBeginPullFileContent(key, out contentType, out sizeBytes, out otp));
      Assert.AreEqual(10, sizeBytes);

      byte[] first;
      Assert.IsTrue(pipe.TryPullFileContent(ref otp, out first, true, 0, 4));
      byte[] second;
      Assert.IsTrue(pipe.TryPullFileContent(ref otp, out second, false, 4, 100));

      Assert.AreEqual("ABCD", Encoding.UTF8.GetString(first));
      Assert.AreEqual("EFGHIJ", Encoding.UTF8.GetString(second));

      byte[] afterCompletion;
      Assert.IsFalse(pipe.TryPullFileContent(ref otp, out afterCompletion, false, 0, 1));

    }

    [TestMethod]
    public void UnstampedContent_ExpiresAfterTheTimeToLive() {

      string path = this.WriteSourceFile("hello.txt", "Hello World");
      IAfsRepository inner = AfsTimeStampHidingProxy.Create(new AfsLocalRepository(_SourceDir));
      AfsCachingPipe pipe = this.CreatePipe(inner, 1024 * 1024);
      pipe.UnstampedContentTimeToLive = TimeSpan.FromHours(1);
      string key = ListKeys(pipe).Single();

      Assert.AreEqual("Hello World", ReadContent(pipe, key));

      File.WriteAllText(path, "Hallo Welt!");
      Assert.AreEqual("Hello World", ReadContent(pipe, key));

      pipe.UnstampedContentTimeToLive = TimeSpan.Zero;
      Assert.AreEqual("Hallo Welt!", ReadContent(pipe, key));

    }

    [TestMethod]
    public void Metadata_IsCachedUntilAWriteThroughThePipe() {

      this.WriteSourceFile("first.txt", "1");
      AfsCachingPipe pipe = new AfsCachingPipe(new AfsLocalRepository(_SourceDir), _CacheDir, 1024 * 1024);
      pipe.MetadataTimeToLive = TimeSpan.FromHours(1);

      string[] keys = ListKeys(pipe);
      Assert.AreEqual(1, keys.Length);

      // a change directly at the source is hidden by the metadata cache
      this.WriteSourceFile("second.txt", "2");
      Assert.AreEqual(1, ListKeys(pipe).Length);

      // a write through the pipe invalidates the metadata
      Assert.IsTrue(pipe.TryDeleteFile(keys[0]));
      string[] keysAfterDelete = ListKeys(pipe);
      Assert.AreEqual(1, keysAfterDelete.Length);
      Assert.AreNotEqual(keys[0], keysAfterDelete[0]);

    }

    [TestMethod]
    public void Delete_ThroughThePipe_RemovesTheCachedContent() {

      this.WriteSourceFile("hello.txt", "Hello World");
      AfsCachingPipe pipe = this.CreatePipe(new AfsLocalRepository(_SourceDir), 1024 * 1024);
      string key = ListKeys(pipe).Single();

      ReadContent(pipe, key);
      Assert.AreEqual(1, this.GetCachedDataFiles().Length);

      Assert.IsTrue(pipe.TryDeleteFile(key));
      Assert.AreEqual(0, this.GetCachedDataFiles().Length);
      Assert.IsFalse(pipe.CheckFileExists(key));

    }

    [TestMethod]
    public void Eviction_KeepsTheCacheWithinItsSizeLimit() {

      this.WriteSourceFile("a.txt", "AAAAAAAAAA");
      this.WriteSourceFile("b.txt", "BBBBBBBBBB");
      this.WriteSourceFile("c.txt", "CCCCCCCCCC");
      AfsCachingPipe pipe = this.CreatePipe(new AfsLocalRepository(_SourceDir), 25);

      foreach (string key in ListKeys(pipe)) {
        Assert.AreEqual(10, ReadContent(pipe, key).Length);
      }

      string[] dataFiles = this.GetCachedDataFiles();
      Assert.AreEqual(2, dataFiles.Length);
      Assert.IsTrue(dataFiles.Sum((string f) => new FileInfo(f).Length) <= 25);

    }

    [TestMethod]
    public void LargeFiles_AreAccessedInRealTime() {

      this.WriteSourceFile("large.txt", "This content is larger than the cache");
      AfsCachingPipe pipe = this.CreatePipe(new AfsLocalRepository(_SourceDir), 10);
      string key = ListKeys(pipe).Single();

      Assert.AreEqual("This content is larger than the cache", ReadContent(pipe, key));
      Assert.AreEqual(0, this.GetCachedDataFiles().Length);

    }

    [TestMethod]
    public void DisabledCache_IsTransparent_AndDoesNotTouchTheCacheDirectory() {

      string path = this.WriteSourceFile("hello.txt", "Hello World");
      AfsCachingPipe pipe = new AfsCachingPipe(new AfsLocalRepository(_SourceDir), _CacheDir, 0);
      string key = ListKeys(pipe).Single();

      Assert.AreEqual("Hello World", ReadContent(pipe, key));
      ReplaceContentKeepingTimeStamp(path, "Hallo Welt!");
      Assert.AreEqual("Hallo Welt!", ReadContent(pipe, key));

      this.WriteSourceFile("second.txt", "2");
      Assert.AreEqual(2, ListKeys(pipe).Length);

      Assert.IsFalse(Directory.Exists(_CacheDir));

    }

    [TestMethod]
    public void IdentityRelatedCacheDir_IsOneDirectoryLevelPerIdentity() {

      string first = AfsCachingPipe.BuildIdentityRelatedCacheDir("https://example.com/a/b?x=1", _CacheDir);
      string second = AfsCachingPipe.BuildIdentityRelatedCacheDir("https://example.com/a/c?x=1", _CacheDir);

      Assert.AreEqual(_CacheDir, Path.GetDirectoryName(first));
      Assert.AreEqual(_CacheDir, Path.GetDirectoryName(second));
      Assert.AreNotEqual(first, second);
      Assert.AreEqual(first, AfsCachingPipe.BuildIdentityRelatedCacheDir("https://example.com/a/b?x=1", _CacheDir));

    }

    [TestMethod]
    public void SessionManager_WrapsMountsWithEnableCaching() {

      this.WriteSourceFile("hello.txt", "Hello World");

      AfsRepositoryProviderRegistry registry = new AfsRepositoryProviderRegistry();
      registry.Register(new AfsLocalRepositoryProviderFactory(new string[0]));

      AfsExplorerSessionManager sessionManager = new AfsExplorerSessionManager(
        new AfsInMemoryMountTreeStore(), new AfsFixedProfileContext("default"), registry, null
      );
      sessionManager.MountCache.CacheDirectory = _CacheDir;

      AfsMountPointDefinition mountPoint = new AfsMountPointDefinition();
      mountPoint.MountPath = "/Cached";
      mountPoint.ProviderType = AfsLocalRepositoryProviderFactory.ProviderTypeName;
      mountPoint.Settings = new Dictionary<string, string>();
      mountPoint.Settings[AfsLocalRepositoryProviderFactory.RootDirectorySetting] = _SourceDir;

      Assert.IsInstanceOfType(sessionManager.CreateMountRepository(mountPoint), typeof(AfsLocalRepository));

      mountPoint.EnableCaching = true;
      IAfsRepository cachedRepository = sessionManager.CreateMountRepository(mountPoint);
      Assert.IsInstanceOfType(cachedRepository, typeof(AfsCachingPipe));
      Assert.IsTrue(((AfsCachingPipe)cachedRepository).CacheDirectory.StartsWith(_CacheDir, StringComparison.OrdinalIgnoreCase));

      AfsAggregationPipe aggregation = sessionManager.CreateAggregationPipe(new AfsMountPointDefinition[] { mountPoint });
      Assert.IsInstanceOfType(aggregation.MountPoints.Single().SourceRepository, typeof(AfsCachingPipe));

      string key = aggregation.ListAllFiles(AfsWellknownAttributeNames.FileFullName, 100, 0).Single();
      Assert.AreEqual("Hello World", ReadContent(aggregation, key));

    }

  }

}
