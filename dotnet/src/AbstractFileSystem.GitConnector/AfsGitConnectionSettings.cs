using System.Collections.Generic;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// The settings of a Git repository connection (without secrets - those are provided by an 'IAfsGitCredentialSource').
  /// </summary>
  public class AfsGitConnectionSettings {

    private string _RepositoryUrl = string.Empty;
    private string _Branch = string.Empty;
    private string _CommitAuthorName = "AFS GitConnector";
    private string _CommitAuthorEmail = "afs-gitconnector@localhost";
    private string _CommitMessageTemplate = "{Operation} '{Path}'";
    private int _RefreshIntervalSeconds = 30;
    private int _TimeoutSeconds = 100;
    private bool _ReadOnly = false;
    private string _PartialFetchFilter = "blob:none";
    private bool _PreferProtocolV2 = true;
    private long _MaxSnapshotBytes = 256L * 1024L * 1024L;
    private long _BlobCacheBytes = 64L * 1024L * 1024L;
    private string _EmptyDirectoryPlaceholderName = ".gitkeep";
    private int _MaxPushRetries = 3;
    private int _MaxConnections = 4;

    /// <summary>
    /// The HTTPS URL of the repository - exactly the URL used for 'git clone'
    /// (e.g. 'https://host/org/repo.git'). Credentials must NOT be part of the URL.
    /// </summary>
    public string RepositoryUrl {
      get {
        return _RepositoryUrl;
      }
      set {
        _RepositoryUrl = value;
      }
    }

    /// <summary>
    /// The branch name (e.g. 'main'). Empty = the default branch of the remote repository (its HEAD).
    /// </summary>
    public string Branch {
      get {
        return _Branch;
      }
      set {
        _Branch = value;
      }
    }

    public string CommitAuthorName {
      get {
        return _CommitAuthorName;
      }
      set {
        _CommitAuthorName = value;
      }
    }

    public string CommitAuthorEmail {
      get {
        return _CommitAuthorEmail;
      }
      set {
        _CommitAuthorEmail = value;
      }
    }

    /// <summary>
    /// The commit message for every change. Supported placeholders: '{Operation}' and '{Path}'.
    /// </summary>
    public string CommitMessageTemplate {
      get {
        return _CommitMessageTemplate;
      }
      set {
        _CommitMessageTemplate = value;
      }
    }

    /// <summary>
    /// The maximum age (in seconds) of the known branch state, before the server is asked for changes again
    /// (one lightweight request; the snapshot is only reloaded, if the branch has moved).
    /// </summary>
    public int RefreshIntervalSeconds {
      get {
        return _RefreshIntervalSeconds;
      }
      set {
        _RefreshIntervalSeconds = value;
      }
    }

    public int TimeoutSeconds {
      get {
        return _TimeoutSeconds;
      }
      set {
        _TimeoutSeconds = value;
      }
    }

    /// <summary>
    /// True, to reject all write operations (no commits will be created).
    /// </summary>
    public bool ReadOnly {
      get {
        return _ReadOnly;
      }
      set {
        _ReadOnly = value;
      }
    }

    /// <summary>
    /// The object filter for loading the directory structure without file contents ('blob:none').
    /// File contents are then loaded on demand. If empty or not supported by the server, the complete
    /// snapshot of the branch (all files of the latest commit) is loaded into memory instead.
    /// </summary>
    public string PartialFetchFilter {
      get {
        return _PartialFetchFilter;
      }
      set {
        _PartialFetchFilter = value;
      }
    }

    /// <summary>
    /// False, to force the Git wire protocol version 0 (for troubleshooting only).
    /// </summary>
    public bool PreferProtocolV2 {
      get {
        return _PreferProtocolV2;
      }
      set {
        _PreferProtocolV2 = value;
      }
    }

    /// <summary>
    /// The maximum size of a complete snapshot (only relevant, if partial fetching is not available).
    /// </summary>
    public long MaxSnapshotBytes {
      get {
        return _MaxSnapshotBytes;
      }
      set {
        _MaxSnapshotBytes = value;
      }
    }

    /// <summary>
    /// The maximum size of the in-memory cache for on-demand loaded file contents.
    /// </summary>
    public long BlobCacheBytes {
      get {
        return _BlobCacheBytes;
      }
      set {
        _BlobCacheBytes = value;
      }
    }

    /// <summary>
    /// Git cannot store empty directories - therefore a file with this name is created within directories,
    /// which would become empty. Such files are hidden in listings.
    /// </summary>
    public string EmptyDirectoryPlaceholderName {
      get {
        return _EmptyDirectoryPlaceholderName;
      }
      set {
        _EmptyDirectoryPlaceholderName = value;
      }
    }

    /// <summary>
    /// How often a change is re-applied on top of the latest remote state, if the branch was moved concurrently.
    /// </summary>
    public int MaxPushRetries {
      get {
        return _MaxPushRetries;
      }
      set {
        _MaxPushRetries = value;
      }
    }

    public int MaxConnections {
      get {
        return _MaxConnections;
      }
      set {
        _MaxConnections = value;
      }
    }

    /// <summary>
    /// Returns the normalized repository URL (no trailing slash, no credentials, no query).
    /// </summary>
    public string GetNormalizedRepositoryUrl() {

      Uri uri;
      if (!Uri.TryCreate((_RepositoryUrl ?? string.Empty).Trim(), UriKind.Absolute, out uri)) {
        throw new ArgumentException("The repository URL '" + _RepositoryUrl + "' is invalid.");
      }

      return uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped).TrimEnd('/');
    }

    /// <summary>
    /// Returns the full name of the configured branch ('refs/heads/...') or null, if the remote default branch should be used.
    /// </summary>
    public string GetBranchRefName() {

      if (string.IsNullOrWhiteSpace(_Branch)) {
        return null;
      }

      string branch = _Branch.Trim();
      if (branch.StartsWith("refs/", StringComparison.Ordinal)) {
        return branch;
      }

      return "refs/heads/" + branch;
    }

    /// <summary>
    /// Returns an empty string, if the settings are valid - otherwise a description of the problems.
    /// </summary>
    public string Validate() {

      List<string> errors = new List<string>();

      Uri uri;
      if (!Uri.TryCreate((_RepositoryUrl ?? string.Empty).Trim(), UriKind.Absolute, out uri)) {
        errors.Add("The repository URL is invalid.");
      } else {

        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) {
          errors.Add("Only HTTPS (or HTTP) repository URLs are supported.");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo)) {
          errors.Add("The repository URL must not contain credentials (use a credential source instead).");
        }

      }

      if (_Branch != null && (_Branch.Contains(" ") || _Branch.Contains("..") || _Branch.Contains("\\"))) {
        errors.Add("The branch name is invalid.");
      }

      if (_TimeoutSeconds <= 0) {
        errors.Add("The timeout must be greater than 0.");
      }

      if (_MaxConnections <= 0) {
        errors.Add("MaxConnections must be greater than 0.");
      }

      if (_MaxPushRetries < 0) {
        errors.Add("MaxPushRetries must not be negative.");
      }

      if (!string.IsNullOrEmpty(_EmptyDirectoryPlaceholderName) && (_EmptyDirectoryPlaceholderName.Contains("/") || _EmptyDirectoryPlaceholderName.Contains("\\"))) {
        errors.Add("The placeholder name must not contain path separators.");
      }

      return string.Join(" ", errors);
    }

  }

}
