using System.Net.Http;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// IAfsRepository for a branch of a Git repository on any Git hosting platform (like GitHub, Azure DevOps,
  /// GitLab, Gitea or Bitbucket). It uses the Git smart HTTP protocol (the protocol of the Git command line client)
  /// directly - there is no local clone and no dependency to a platform specific API.
  /// Every write operation is committed and pushed immediately.
  /// </summary>
  public class AfsGitConnector : AfsRemoteRepositoryBase, IDisposable {

    private AfsGitRemoteBranch _Branch;
    private AfsGitConnectionSettings _Settings;
    private string _OriginIdentity;

    /// <summary>
    /// Creates the connector (no request is sent until the first access).
    /// </summary>
    /// <param name="settings">The connection settings.</param>
    /// <param name="credentialSource">Provides the HTTP authorization (null for anonymous access).</param>
    /// <param name="rootPath">The directory within the repository, which is represented as root ('/').</param>
    public AfsGitConnector(AfsGitConnectionSettings settings, IAfsGitCredentialSource credentialSource, string rootPath) :
      this(settings, credentialSource, rootPath, null) {
    }

    /// <summary>
    /// Creates the connector (no request is sent until the first access).
    /// </summary>
    /// <param name="settings">The connection settings.</param>
    /// <param name="credentialSource">Provides the HTTP authorization (null for anonymous access).</param>
    /// <param name="rootPath">The directory within the repository, which is represented as root ('/').</param>
    /// <param name="httpMessageHandler">An optional HTTP handler (e.g. for proxies) - it is NOT disposed by the connector.</param>
    public AfsGitConnector(
      AfsGitConnectionSettings settings, IAfsGitCredentialSource credentialSource, string rootPath, HttpMessageHandler httpMessageHandler
    ) : this(CreateBranch(settings, credentialSource, httpMessageHandler), settings, rootPath) {
    }

    private AfsGitConnector(AfsGitRemoteBranch branch, AfsGitConnectionSettings settings, string rootPath) : base(
      new AfsRemoteSessionPool(
        () => new AfsGitFileSession(branch),
        settings.MaxConnections,
        TimeSpan.FromSeconds(settings.TimeoutSeconds * 2)
      ),
      rootPath
    ) {

      _Branch = branch;
      _Settings = settings;

      string branchName = settings.Branch;
      if (string.IsNullOrWhiteSpace(branchName)) {
        branchName = "HEAD";
      }

      _OriginIdentity = "git:" + branch.RepositoryUrl + "#" + branchName.Trim() + this.RootPath;
    }

    private static AfsGitRemoteBranch CreateBranch(
      AfsGitConnectionSettings settings, IAfsGitCredentialSource credentialSource, HttpMessageHandler httpMessageHandler
    ) {

      if (settings == null) {
        throw new ArgumentNullException(nameof(settings));
      }

      string validationError = settings.Validate();
      if (validationError.Length > 0) {
        throw new ArgumentException(validationError);
      }

      return new AfsGitRemoteBranch(settings, credentialSource, httpMessageHandler);
    }

    public override string GetOriginIdentity() {
      return _OriginIdentity;
    }

    protected override bool RequiresExplicitParentDirectories {
      get {
        return false;
      }
    }

    protected override bool UseListingCache {
      get {
        return false;
      }
    }

    protected override bool IsReadOnly {
      get {
        return _Settings.ReadOnly;
      }
    }

    protected override long ResolveContentSize(string remotePath, AfsRemoteEntry entry) {

      if (entry.Size >= 0) {
        return entry.Size;
      }

      // Git listings contain no sizes - the content has to be loaded (it is cached for the following pull)
      return _Branch.ReadFile(remotePath).Length;
    }

    /// <summary>
    /// Asks the server for the latest state of the branch (ignoring the refresh interval).
    /// </summary>
    public void Refresh() {
      _Branch.EnsureCurrent(true);
    }

    /// <summary>
    /// Connects, lists the root path and returns a description of the connection (throws on failure).
    /// </summary>
    public string TestConnection() {

      _Branch.EnsureCurrent(true);

      AfsRemoteEntry[] entries = _Branch.ListDirectory(this.RootPath);
      if (entries == null) {
        throw new DirectoryNotFoundException("The directory '" + this.RootPath + "' does not exist within the branch.");
      }

      return _Branch.Describe() + " - '" + this.RootPath + "' contains " + entries.Length.ToString() + " entries";
    }

    /// <summary>
    /// Connects, lists the root path and returns a description of the connection (throws on failure).
    /// </summary>
    public static string Test(AfsGitConnectionSettings settings, IAfsGitCredentialSource credentialSource, string rootPath) {

      using (AfsGitConnector connector = new AfsGitConnector(settings, credentialSource, rootPath)) {
        return connector.TestConnection();
      }

    }

    public void Dispose() {
      this.Pool.Dispose();
      _Branch.Dispose();
    }

  }

}
