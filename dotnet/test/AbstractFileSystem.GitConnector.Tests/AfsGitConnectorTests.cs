using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// End-to-end tests against the original 'git http-backend' (smart HTTP reference implementation).
  /// </summary>
  [TestClass]
  public class AfsGitConnectorTests {

    private GitTestEnvironment _Environment;
    private GitHttpBackendHandler _Handler;

    [TestInitialize]
    public void Initialize() {
      _Environment = new GitTestEnvironment();
      _Handler = new GitHttpBackendHandler(_Environment.RootDirectory);
    }

    [TestCleanup]
    public void Cleanup() {
      _Handler.Dispose();
      _Environment.Dispose();
    }

    #region " Helpers "

    private AfsGitConnector CreateConnector(string repositoryName, string branch, IAfsGitCredentialSource credentials, string rootPath) {

      AfsGitConnectionSettings settings = new AfsGitConnectionSettings();
      settings.RepositoryUrl = "http://git.test.local/" + repositoryName + ".git";
      settings.Branch = branch;
      settings.CommitAuthorName = "AFS Test";
      settings.CommitAuthorEmail = "afs@example.com";

      return new AfsGitConnector(settings, credentials, rootPath, _Handler);
    }

    private static string ReadText(IAfsRepository repository, string fileKey) {

      string contentType;
      long size;
      string otp;
      Assert.IsTrue(repository.TryBeginPullFileContent(fileKey, out contentType, out size, out otp), "pull of " + fileKey);

      byte[] content;
      Assert.IsTrue(repository.TryPullFileContent(ref otp, out content, false, 0, size));
      Assert.AreEqual(size, content.LongLength);

      return Encoding.UTF8.GetString(content);
    }

    private static void CreateFile(IAfsRepository repository, string fileKey, string text) {

      Dictionary<string, string> attributes = new Dictionary<string, string>();
      attributes[AfsWellknownAttributeNames.FileFullName] = fileKey;

      string otp;
      string intendedKey;
      Assert.IsTrue(repository.TryBeginCreateNewFile(attributes, "text/plain", out otp, out intendedKey), "create of " + fileKey);
      Assert.IsTrue(repository.TryPushFileContent(ref otp, Encoding.UTF8.GetBytes(text), false));
    }

    private static string[] ListFiles(IAfsRepository repository, string directory) {

      Dictionary<string, string> filter = new Dictionary<string, string>();
      filter[AfsWellknownAttributeNames.Directory] = directory;

      return repository.SearchFilesByAttribute(filter, AfsWellknownAttributeNames.FileFullName, 100, 0);
    }

    #endregion

    [TestMethod]
    public void ProtocolV2_PartialClone_ListsAndReadsWithoutCloning() {

      _Environment.CreateBareRepository("repo", true);
      _Environment.PushFiles("repo", "main", "initial", "readme.txt", "hello\n", "docs/a.txt", "A", "docs/sub/b.txt", "B");

      using (AfsGitConnector connector = this.CreateConnector("repo", null, null, "/")) {

        CollectionAssert.AreEquivalent(new string[] { "/readme.txt" }, ListFiles(connector, "/"));
        CollectionAssert.AreEquivalent(new string[] { "/docs/a.txt" }, ListFiles(connector, "/docs"));

        bool isReadOnly;
        CollectionAssert.AreEquivalent(new string[] { "/docs/sub" }, connector.GetValueRange(AfsWellknownAttributeNames.Directory, "/docs/*", out isReadOnly));

        Assert.IsTrue(connector.CheckFileExists("/docs/sub/b.txt"));
        Assert.IsFalse(connector.CheckFileExists("/docs/missing.txt"));

        string[] fetchesBeforeRead = _Handler.GetRequestLog().Where((string r) => r.StartsWith("POST")).ToArray();

        Assert.AreEqual("B", ReadText(connector, "/docs/sub/b.txt"));
        Assert.AreEqual("hello\n", ReadText(connector, "/readme.txt"));

        // the blobs are loaded on demand (one request per blob, no clone)
        string[] fetchesAfterRead = _Handler.GetRequestLog().Where((string r) => r.StartsWith("POST")).ToArray();
        Assert.AreEqual(fetchesBeforeRead.Length + 2, fetchesAfterRead.Length);

        StringAssert.Contains(connector.TestConnection(), "protocol v2, partial fetch");
      }

    }

    [TestMethod]
    public void ProtocolV0_WithoutFilterSupport_UsesSnapshot() {

      _Environment.CreateBareRepository("repo", false);
      _Environment.PushFiles("repo", "main", "initial", "readme.txt", "hello\n", "docs/a.txt", "A");
      _Handler.EnableProtocolV2 = false;

      using (AfsGitConnector connector = this.CreateConnector("repo", "main", null, "/")) {

        CollectionAssert.AreEquivalent(new string[] { "/docs/a.txt" }, ListFiles(connector, "/docs"));
        Assert.AreEqual("A", ReadText(connector, "/docs/a.txt"));

        CreateFile(connector, "/docs/new.txt", "New");

        StringAssert.Contains(connector.TestConnection(), "protocol v0, full snapshot");
      }

      Assert.AreEqual("New", _Environment.Show("repo", "main:docs/new.txt"));
      _Environment.Fsck("repo");
    }

    [TestMethod]
    public void WriteOperations_AreCommittedAndPushed() {

      _Environment.CreateBareRepository("repo", true);
      _Environment.PushFiles("repo", "main", "initial", "readme.txt", "hello\n");

      using (AfsGitConnector connector = this.CreateConnector("repo", "main", null, "/")) {

        CreateFile(connector, "/folder/new.txt", "first");
        Assert.AreEqual("first", _Environment.Show("repo", "main:folder/new.txt"));

        string otp;
        Assert.IsTrue(connector.TryBeginOverwriteFile("/folder/new.txt", "text/plain", out otp));
        Assert.IsTrue(connector.TryPushFileContent(ref otp, Encoding.UTF8.GetBytes("second"), false));
        Assert.AreEqual("second", _Environment.Show("repo", "main:folder/new.txt"));

        Assert.IsTrue(connector.TryBeginAppendFileContent("/folder/new.txt", out otp));
        Assert.IsTrue(connector.TryPushFileContent(ref otp, Encoding.UTF8.GetBytes("+third"), false));
        Assert.AreEqual("second+third", _Environment.Show("repo", "main:folder/new.txt"));
        Assert.AreEqual("second+third", ReadText(connector, "/folder/new.txt"));

        Assert.IsTrue(connector.UpdateKey("/folder/new.txt", "/moved/renamed.txt"));
        Assert.AreEqual("second+third", _Environment.Show("repo", "main:moved/renamed.txt"));
        Assert.IsFalse(_Environment.PathExists("repo", "main:folder/new.txt"));

        // like in a file system, the (now empty) source directory remains (persisted via placeholder)
        Assert.IsTrue(_Environment.PathExists("repo", "main:folder/.gitkeep"));

        Assert.IsTrue(connector.TryAddToValueRange(AfsWellknownAttributeNames.Directory, "/empty/nested"));
        Assert.IsTrue(_Environment.PathExists("repo", "main:empty/nested/.gitkeep"));

        bool isReadOnly;
        CollectionAssert.Contains(connector.GetValueRange(AfsWellknownAttributeNames.Directory, "/empty/*", out isReadOnly), "/empty/nested");
        Assert.AreEqual(0, ListFiles(connector, "/empty/nested").Length, "the placeholder must be hidden");

        Assert.IsTrue(connector.TryRemoveFromValueRange(AfsWellknownAttributeNames.Directory, "/empty/nested"));
        Assert.IsFalse(_Environment.PathExists("repo", "main:empty/nested"));

        Assert.IsTrue(connector.TryDeleteFile("/moved/renamed.txt"));
        Assert.IsFalse(_Environment.PathExists("repo", "main:moved/renamed.txt"));
        Assert.IsFalse(connector.CheckFileExists("/moved/renamed.txt"));
      }

      string[] log = _Environment.GetLog("repo", "main");
      Assert.AreEqual(8, log.Length, string.Join(" | ", log));
      Assert.AreEqual("initial", log[log.Length - 1]);

      _Environment.Fsck("repo");
    }

    [TestMethod]
    public void RootPath_RestrictsTheView() {

      _Environment.CreateBareRepository("repo", true);
      _Environment.PushFiles("repo", "main", "initial", "outside.txt", "x", "content/inside.txt", "y");

      using (AfsGitConnector connector = this.CreateConnector("repo", "main", null, "/content")) {

        CollectionAssert.AreEquivalent(new string[] { "/inside.txt" }, ListFiles(connector, "/"));

        CreateFile(connector, "/added.txt", "z");
        StringAssert.Contains(connector.GetOriginIdentity(), "#main/content");
      }

      Assert.AreEqual("z", _Environment.Show("repo", "main:content/added.txt"));
    }

    [TestMethod]
    public void ConcurrentExternalPush_IsMergedByRetry() {

      _Environment.CreateBareRepository("repo", true);
      _Environment.PushFiles("repo", "main", "initial", "readme.txt", "hello\n");

      using (AfsGitConnector connector = this.CreateConnector("repo", "main", null, "/")) {

        Assert.IsTrue(connector.CheckFileExists("/readme.txt"));

        // someone else pushes in the meantime (within the refresh interval of the connector)
        _Environment.PushFiles("repo", "main", "external", "external.txt", "ext");

        CreateFile(connector, "/mine.txt", "mine");
      }

      Assert.AreEqual("ext", _Environment.Show("repo", "main:external.txt"));
      Assert.AreEqual("mine", _Environment.Show("repo", "main:mine.txt"));
      Assert.AreEqual(3, _Environment.GetLog("repo", "main").Length);
    }

    [TestMethod]
    public void ParallelWrites_AreSerialized() {

      _Environment.CreateBareRepository("repo", true);
      _Environment.PushFiles("repo", "main", "initial", "readme.txt", "hello\n");

      using (AfsGitConnector connector = this.CreateConnector("repo", "main", null, "/")) {
        Parallel.For(0, 6, (int i) => CreateFile(connector, "/parallel/file" + i.ToString() + ".txt", i.ToString()));
      }

      for (int i = 0; i < 6; i++) {
        Assert.AreEqual(i.ToString(), _Environment.Show("repo", "main:parallel/file" + i.ToString() + ".txt"));
      }

      _Environment.Fsck("repo");
    }

    [TestMethod]
    public void EmptyRepository_CanBeInitialized() {

      _Environment.CreateBareRepository("empty", true);

      using (AfsGitConnector connector = this.CreateConnector("empty", "main", null, "/")) {

        Assert.AreEqual(0, ListFiles(connector, "/").Length);

        CreateFile(connector, "/first.txt", "1");
        Assert.AreEqual("1", ReadText(connector, "/first.txt"));
      }

      Assert.AreEqual("1", _Environment.Show("empty", "main:first.txt"));
      _Environment.Fsck("empty");
    }

    [TestMethod]
    public void BasicAuthentication_IsSentAndValidated() {

      _Environment.CreateBareRepository("repo", true);
      _Environment.PushFiles("repo", "main", "initial", "readme.txt", "hello\n");

      AfsGitBasicCredentialSource valid = new AfsGitBasicCredentialSource(null, "s3cret-token");
      _Handler.RequiredAuthorization = valid.GetAuthorizationHeaderValue(null);
      Assert.AreEqual("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("git:s3cret-token")), _Handler.RequiredAuthorization);

      using (AfsGitConnector connector = this.CreateConnector("repo", "main", valid, "/")) {
        connector.TestConnection();
        CreateFile(connector, "/authenticated.txt", "ok");
      }

      Assert.AreEqual("ok", _Environment.Show("repo", "main:authenticated.txt"));

      using (AfsGitConnector connector = this.CreateConnector("repo", "main", new AfsGitBasicCredentialSource("git", "wrong"), "/")) {
        Assert.ThrowsException<UnauthorizedAccessException>(() => connector.TestConnection());
      }

      using (AfsGitConnector connector = this.CreateConnector("repo", "main", null, "/")) {
        Assert.ThrowsException<UnauthorizedAccessException>(() => connector.TestConnection());
      }

    }

    [TestMethod]
    public void BearerAuthentication_UsesTheCurrentToken() {

      _Environment.CreateBareRepository("repo", true);
      _Environment.PushFiles("repo", "main", "initial", "readme.txt", "hello\n");

      string currentToken = "token-1";
      _Handler.RequiredAuthorization = "Bearer token-1";

      AfsGitBearerCredentialSource credentials = new AfsGitBearerCredentialSource(() => currentToken);

      using (AfsGitConnector connector = this.CreateConnector("repo", "main", credentials, "/")) {

        connector.TestConnection();

        // token rotation (e.g. refreshed Entra ID access token) is picked up per request
        currentToken = "token-2";
        _Handler.RequiredAuthorization = "Bearer token-2";
        connector.Refresh();

        CreateFile(connector, "/rotated.txt", "ok");
      }

      Assert.AreEqual("ok", _Environment.Show("repo", "main:rotated.txt"));
    }

    [TestMethod]
    public void ReadOnly_RejectsWrites() {

      _Environment.CreateBareRepository("repo", true);
      _Environment.PushFiles("repo", "main", "initial", "readme.txt", "hello\n");

      AfsGitConnectionSettings settings = new AfsGitConnectionSettings();
      settings.RepositoryUrl = "http://git.test.local/repo.git";
      settings.ReadOnly = true;

      using (AfsGitConnector connector = new AfsGitConnector(settings, null, "/", _Handler)) {

        Assert.AreEqual("hello\n", ReadText(connector, "/readme.txt"));
        Assert.IsFalse(connector.TryDeleteFile("/readme.txt"));
        Assert.IsFalse(connector.UpdateKey("/readme.txt", "/other.txt"));
        Assert.IsFalse(connector.TryAddToValueRange(AfsWellknownAttributeNames.Directory, "/new"));

        string otp;
        Assert.IsFalse(connector.TryBeginOverwriteFile("/readme.txt", "text/plain", out otp));
      }

      Assert.AreEqual(1, _Environment.GetLog("repo", "main").Length);
    }

    [TestMethod]
    public void UnknownRepository_ThrowsConnectionException() {

      using (AfsGitConnector connector = this.CreateConnector("missing", "main", null, "/")) {
        Assert.ThrowsException<AfsRemoteConnectionException>(() => connector.TestConnection());
      }

    }

    [TestMethod]
    public void InvalidSettings_AreRejected() {

      AfsGitConnectionSettings settings = new AfsGitConnectionSettings();
      settings.RepositoryUrl = "https://user:pass@example.com/repo.git";

      Assert.ThrowsException<ArgumentException>(() => new AfsGitConnector(settings, null, "/"));
    }

  }

}
