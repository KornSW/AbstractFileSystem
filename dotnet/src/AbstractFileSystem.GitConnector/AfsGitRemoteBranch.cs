using Logging.SmartStandards.CopyForAbstractFileSystem;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// The (thread safe) state of one remote branch: the latest snapshot (directory structure), on-demand loaded
  /// file contents and the creation of commits, which are pushed directly - without any local clone.
  /// </summary>
  internal class AfsGitRemoteBranch : IDisposable {

    private AfsGitConnectionSettings _Settings;
    private AfsGitSmartHttpTransport _Transport;
    private AfsGitBlobStore _Blobs;

    private object _StateLock = new object();
    private object _CommitLock = new object();

    private AfsGitSnapshot _Snapshot = null;
    private AfsGitServiceInfo _UploadPackInfo = null;
    private string _BranchRefName = null;
    private DateTime _LastCheckUtc = DateTime.MinValue;

    public AfsGitRemoteBranch(AfsGitConnectionSettings settings, IAfsGitCredentialSource credentialSource, HttpMessageHandler httpMessageHandler) {

      _Settings = settings;
      _Blobs = new AfsGitBlobStore(settings.BlobCacheBytes);

      _Transport = new AfsGitSmartHttpTransport(
        settings.GetNormalizedRepositoryUrl(), credentialSource, httpMessageHandler,
        TimeSpan.FromSeconds(settings.TimeoutSeconds), settings.PreferProtocolV2
      );

    }

    public string RepositoryUrl {
      get {
        return _Transport.RepositoryUrl;
      }
    }

    /// <summary>
    /// The full ref name of the branch (available after the first access).
    /// </summary>
    public string BranchRefName {
      get {
        return _BranchRefName;
      }
    }

    public void Dispose() {
      _Transport.Dispose();
    }

    #region " reading "

    /// <summary>
    /// Returns the current snapshot (it is refreshed, if the refresh interval has elapsed).
    /// </summary>
    public AfsGitSnapshot GetSnapshot() {
      this.EnsureCurrent(false);
      return _Snapshot;
    }

    /// <summary>
    /// Returns the entries of a directory (null, if it does not exist). Placeholder files and submodules are hidden.
    /// </summary>
    public AfsRemoteEntry[] ListDirectory(string path) {

      AfsGitSnapshot snapshot = this.GetSnapshot();

      AfsGitTreeEntry directory = snapshot.Resolve(path);
      if (directory == null || !directory.IsDirectory) {
        return null;
      }

      List<AfsRemoteEntry> result = new List<AfsRemoteEntry>();
      foreach (AfsGitTreeEntry entry in snapshot.GetTree(directory.ObjectId)) {

        if (entry.IsSubmodule || (entry.IsFile && this.IsPlaceholderName(entry.Name))) {
          continue;
        }

        if (!entry.IsDirectory && !entry.IsFile) {
          continue;
        }

        AfsRemoteEntry remoteEntry = new AfsRemoteEntry();
        remoteEntry.Name = entry.Name;
        remoteEntry.IsDirectory = entry.IsDirectory;

        if (entry.IsFile) {
          remoteEntry.Size = _Blobs.GetKnownSize(entry.ObjectId);
        }

        result.Add(remoteEntry);
      }

      return result.ToArray();
    }

    /// <summary>
    /// Returns the content of a file (loaded on demand, if required).
    /// </summary>
    public byte[] ReadFile(string path) {

      AfsGitSnapshot snapshot = this.GetSnapshot();

      AfsGitTreeEntry entry = snapshot.Resolve(path);
      if (entry == null || !entry.IsFile) {
        throw new FileNotFoundException("The file '" + path + "' does not exist.");
      }

      return this.ReadBlob(entry.ObjectId);
    }

    private bool IsPlaceholderName(string name) {
      return (!string.IsNullOrEmpty(_Settings.EmptyDirectoryPlaceholderName) && string.Equals(name, _Settings.EmptyDirectoryPlaceholderName, StringComparison.Ordinal));
    }

    /// <summary>
    /// Returns the content of a blob (from the cache or loaded on demand).
    /// </summary>
    public byte[] ReadBlob(string blobId) {

      byte[] data;
      if (_Blobs.TryGet(blobId, out data)) {
        return data;
      }

      AfsGitServiceInfo serviceInfo;
      lock (_StateLock) {
        serviceInfo = _UploadPackInfo;
      }

      DevLogger.LogTrace("Loading Git blob {blobId} from {repositoryUrl}", blobId, _Transport.RepositoryUrl);

      byte[] pack = _Transport.FetchPack(serviceInfo, new string[] { blobId }, 0, null);
      List<AfsGitObject> objects = AfsGitPackReader.ReadAll(pack, _Blobs.Lookup);

      foreach (AfsGitObject gitObject in objects) {

        if (gitObject.Type == AfsGitObjectType.Blob && gitObject.Id == blobId) {
          _Blobs.Add(blobId, gitObject.Data, false);
          return gitObject.Data;
        }

      }

      throw new AfsGitProtocolException("The server did not deliver the requested file content (" + blobId + ").");
    }

    #endregion

    #region " refresh "

    /// <summary>
    /// Asks the server for the current tip of the branch and reloads the snapshot, if the branch has moved.
    /// </summary>
    /// <param name="force">True, to ignore the refresh interval.</param>
    public void EnsureCurrent(bool force) {

      lock (_StateLock) {

        bool isFresh = (
          _Snapshot != null &&
          DateTime.UtcNow - _LastCheckUtc < TimeSpan.FromSeconds(_Settings.RefreshIntervalSeconds)
        );

        if (isFresh && !force) {
          return;
        }

        AfsGitServiceInfo serviceInfo = _Transport.DiscoverUploadPack();
        List<AfsGitRef> refs = _Transport.ListRefs(serviceInfo);

        if (_BranchRefName == null) {
          _BranchRefName = ResolveBranchRefName(_Settings, refs);
        }

        AfsGitRef branchRef = refs.FirstOrDefault((AfsGitRef r) => r.Name == _BranchRefName);
        string tipId = null;
        if (branchRef != null) {
          tipId = branchRef.ObjectId;
        }

        _UploadPackInfo = serviceInfo;

        if (tipId == null) {
          _Snapshot = AfsGitSnapshot.CreateUnborn(!this.CanFetchPartial(serviceInfo));
        } else if (_Snapshot == null || _Snapshot.CommitId != tipId) {
          _Snapshot = this.LoadSnapshot(serviceInfo, tipId);
        }

        _LastCheckUtc = DateTime.UtcNow;
      }

    }

    private static string ResolveBranchRefName(AfsGitConnectionSettings settings, List<AfsGitRef> refs) {

      string configuredRefName = settings.GetBranchRefName();
      if (configuredRefName != null) {
        return configuredRefName;
      }

      AfsGitRef head = refs.FirstOrDefault((AfsGitRef r) => r.Name == "HEAD");
      if (head != null && !string.IsNullOrEmpty(head.SymrefTarget)) {
        return head.SymrefTarget;
      }

      return "refs/heads/main";
    }

    /// <summary>
    /// True, if the structure can be loaded without contents (which are then fetched one by one on demand).
    /// </summary>
    private bool CanFetchPartial(AfsGitServiceInfo serviceInfo) {

      if (string.IsNullOrWhiteSpace(_Settings.PartialFetchFilter) || !serviceInfo.SupportsFetchFeature("filter")) {
        return false;
      }

      // protocol v2 allows to want any object - v0 only, if explicitly enabled by the server
      if (serviceInfo.ProtocolVersion == 2) {
        return true;
      }

      return (serviceInfo.HasCapability("allow-reachable-sha1-in-want") || serviceInfo.HasCapability("allow-any-sha1-in-want"));
    }

    private AfsGitSnapshot LoadSnapshot(AfsGitServiceInfo serviceInfo, string tipId) {

      bool isPartial = this.CanFetchPartial(serviceInfo);

      int depth = 0;
      if (serviceInfo.SupportsFetchFeature("shallow")) {
        depth = 1;
      }

      string filter = null;
      if (isPartial) {
        filter = _Settings.PartialFetchFilter.Trim();
      }

      DevLogger.LogTrace(
        "Loading Git snapshot {tipId} of {repositoryUrl} (protocol v{protocolVersion}, filter '{filter}', depth {depth})",
        tipId, _Transport.RepositoryUrl, serviceInfo.ProtocolVersion, filter, depth
      );

      byte[] pack = _Transport.FetchPack(serviceInfo, new string[] { tipId }, depth, filter);

      if (!isPartial && pack.Length > _Settings.MaxSnapshotBytes) {
        throw new IOException(
          "The Git server does not support partial fetching and the snapshot of the branch (" + pack.Length.ToString() +
          " bytes) exceeds the configured limit (MaxSnapshotBytes = " + _Settings.MaxSnapshotBytes.ToString() + ")."
        );
      }

      List<AfsGitObject> objects = AfsGitPackReader.ReadAll(pack, _Blobs.Lookup);

      Dictionary<string, AfsGitTreeEntry[]> trees = new Dictionary<string, AfsGitTreeEntry[]>(StringComparer.Ordinal);
      List<AfsGitObject> blobs = new List<AfsGitObject>();
      AfsGitObject tipCommit = null;

      foreach (AfsGitObject gitObject in objects) {

        if (gitObject.Type == AfsGitObjectType.Tree) {
          trees[gitObject.Id] = AfsGitTree.Parse(gitObject.Data);
        } else if (gitObject.Type == AfsGitObjectType.Blob) {
          blobs.Add(gitObject);
        } else if (gitObject.Type == AfsGitObjectType.Commit && gitObject.Id == tipId) {
          tipCommit = gitObject;
        }

      }

      if (tipCommit == null) {
        throw new AfsGitProtocolException("The server did not deliver the commit '" + tipId + "'.");
      }

      if (isPartial) {

        // some servers ignore the filter for small objects - such contents are simply cached
        foreach (AfsGitObject blob in blobs) {
          _Blobs.Add(blob.Id, blob.Data, false);
        }

      } else {
        _Blobs.ReplacePinned(blobs);
      }

      return new AfsGitSnapshot(tipId, AfsGitCommit.GetTreeId(tipCommit.Data), trees, !isPartial);
    }

    #endregion

    #region " writing "

    /// <summary>
    /// Applies a mutation to the latest state of the branch, creates a commit and pushes it. If the branch was moved
    /// concurrently, the mutation is re-applied on top of the new state (up to 'MaxPushRetries' times).
    /// </summary>
    /// <param name="operation">The name of the operation (for the commit message).</param>
    /// <param name="path">The affected path (for the commit message).</param>
    /// <param name="mutation">Applies the changes (it can be invoked multiple times and should throw on conflicts).</param>
    public void Commit(string operation, string path, Action<AfsGitTreeBuilder> mutation) {

      if (_Settings.ReadOnly) {
        throw new UnauthorizedAccessException("The Git repository connection is read-only.");
      }

      lock (_CommitLock) {

        string lastRejectReason = null;

        for (int attempt = 0; attempt <= _Settings.MaxPushRetries; attempt++) {

          this.EnsureCurrent(attempt > 0);

          AfsGitServiceInfo receiveInfo = _Transport.DiscoverReceivePack();
          AfsGitRef remoteRef = receiveInfo.Refs.FirstOrDefault((AfsGitRef r) => r.Name == _BranchRefName);
          string remoteTipId = null;
          if (remoteRef != null) {
            remoteTipId = remoteRef.ObjectId;
          }

          AfsGitSnapshot snapshot;
          lock (_StateLock) {
            snapshot = _Snapshot;
          }

          if (remoteTipId != snapshot.CommitId) {
            // the branch was moved in the meantime -> refresh and apply the mutation on top of the new state
            this.EnsureCurrent(true);
            lock (_StateLock) {
              snapshot = _Snapshot;
            }
            if (remoteTipId != snapshot.CommitId) {
              lastRejectReason = "the branch is moving";
              continue;
            }
          }

          AfsGitTreeBuilder builder = new AfsGitTreeBuilder(snapshot, _Settings.EmptyDirectoryPlaceholderName);
          mutation.Invoke(builder);

          List<AfsGitObject> newObjects = new List<AfsGitObject>();
          string newRootTreeId = builder.Build(newObjects);

          if (newRootTreeId == snapshot.RootTreeId && snapshot.CommitId != null) {
            // nothing has changed (e.g. a file was overwritten with identical content)
            return;
          }

          string[] parentIds = new string[0];
          if (snapshot.CommitId != null) {
            parentIds = new string[] { snapshot.CommitId };
          }

          byte[] commitData = AfsGitCommit.Serialize(
            newRootTreeId, parentIds, _Settings.CommitAuthorName, _Settings.CommitAuthorEmail,
            DateTimeOffset.Now, this.BuildCommitMessage(operation, path)
          );

          AfsGitObject commit = new AfsGitObject(AfsGitObjectType.Commit, commitData);
          newObjects.Add(commit);

          string oldId = AfsGitHash.ZeroId;
          if (snapshot.CommitId != null) {
            oldId = snapshot.CommitId;
          }

          byte[] pack = AfsGitPackWriter.Write(newObjects);
          string rejectReason = _Transport.PushRef(receiveInfo, _BranchRefName, oldId, commit.Id, pack);

          if (rejectReason == null) {

            foreach (AfsGitObject newObject in newObjects) {

              if (newObject.Type == AfsGitObjectType.Blob) {
                _Blobs.Add(newObject.Id, newObject.Data, snapshot.ContainsAllBlobs);
              }

            }

            lock (_StateLock) {
              _Snapshot = snapshot.CreateSuccessor(commit.Id, newRootTreeId, newObjects);
              _LastCheckUtc = DateTime.UtcNow;
            }

            DevLogger.LogTrace("Pushed Git commit {commitId} ({operation} '{path}') to {repositoryUrl}", commit.Id, operation, path, _Transport.RepositoryUrl);

            return;
          }

          lastRejectReason = rejectReason;
          DevLogger.LogWarning("Git push to {repositoryUrl} was rejected ({reason}) - retrying on top of the latest state.", _Transport.RepositoryUrl, rejectReason);
        }

        throw new IOException("The change could not be pushed to the Git repository (" + lastRejectReason + ").");
      }

    }

    private string BuildCommitMessage(string operation, string path) {

      string template = _Settings.CommitMessageTemplate;
      if (string.IsNullOrWhiteSpace(template)) {
        template = "{Operation} '{Path}'";
      }

      return template.Replace("{Operation}", operation).Replace("{Path}", path.TrimStart('/'));
    }

    #endregion

    /// <summary>
    /// Returns a short description of the connection state.
    /// </summary>
    public string Describe() {

      AfsGitSnapshot snapshot = this.GetSnapshot();

      AfsGitServiceInfo serviceInfo;
      lock (_StateLock) {
        serviceInfo = _UploadPackInfo;
      }

      string mode = "partial fetch";
      if (snapshot.ContainsAllBlobs) {
        mode = "full snapshot";
      }

      string tip = "unborn";
      if (snapshot.CommitId != null) {
        tip = snapshot.CommitId.Substring(0, 8);
      }

      return (
        "Git smart HTTP (protocol v" + serviceInfo.ProtocolVersion.ToString() + ", " + mode + ") - " +
        _Transport.RepositoryUrl + " @ " + _BranchRefName + " (" + tip + ")"
      );
    }

  }

}
