using System.Collections.Generic;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// An immutable state of the branch: the tip commit and all (parsed) trees of it.
  /// A new instance is created for every change, so readers can work without locks.
  /// </summary>
  internal class AfsGitSnapshot {

    private string _CommitId;
    private string _RootTreeId;
    private Dictionary<string, AfsGitTreeEntry[]> _Trees;
    private bool _ContainsAllBlobs;

    /// <summary>
    /// Creates the snapshot.
    /// </summary>
    /// <param name="commitId">The id of the tip commit or null for an unborn branch.</param>
    /// <param name="rootTreeId">The id of the root tree.</param>
    /// <param name="trees">The parsed trees by id (the dictionary is taken over and must not be modified anymore).</param>
    /// <param name="containsAllBlobs">True, if all blobs were fetched together with the trees (no partial fetch).</param>
    public AfsGitSnapshot(string commitId, string rootTreeId, Dictionary<string, AfsGitTreeEntry[]> trees, bool containsAllBlobs) {
      _CommitId = commitId;
      _RootTreeId = rootTreeId;
      _Trees = trees;
      _ContainsAllBlobs = containsAllBlobs;
    }

    /// <summary>
    /// Creates the snapshot of an unborn (empty) branch.
    /// </summary>
    public static AfsGitSnapshot CreateUnborn(bool containsAllBlobs) {
      return new AfsGitSnapshot(null, AfsGitHash.EmptyTreeId, new Dictionary<string, AfsGitTreeEntry[]>(StringComparer.Ordinal), containsAllBlobs);
    }

    /// <summary>
    /// The id of the tip commit or null for an unborn branch.
    /// </summary>
    public string CommitId {
      get {
        return _CommitId;
      }
    }

    public string RootTreeId {
      get {
        return _RootTreeId;
      }
    }

    public bool ContainsAllBlobs {
      get {
        return _ContainsAllBlobs;
      }
    }

    /// <summary>
    /// Returns the entries of a tree.
    /// </summary>
    public AfsGitTreeEntry[] GetTree(string treeId) {

      if (treeId == AfsGitHash.EmptyTreeId) {
        return new AfsGitTreeEntry[0];
      }

      AfsGitTreeEntry[] entries;
      if (_Trees.TryGetValue(treeId, out entries)) {
        return entries;
      }

      throw new AfsGitProtocolException("The tree '" + treeId + "' is not part of the loaded snapshot.");
    }

    /// <summary>
    /// Returns the entry for a path ('/a/b') or null. For the root path a pseudo directory entry is returned.
    /// </summary>
    public AfsGitTreeEntry Resolve(string path) {

      AfsGitTreeEntry current = new AfsGitTreeEntry(AfsGitTreeEntry.ModeDirectory, string.Empty, _RootTreeId);

      foreach (string segment in path.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries)) {

        if (!current.IsDirectory) {
          return null;
        }

        AfsGitTreeEntry next = null;
        foreach (AfsGitTreeEntry entry in this.GetTree(current.ObjectId)) {

          if (string.Equals(entry.Name, segment, StringComparison.Ordinal)) {
            next = entry;
            break;
          }

        }

        if (next == null) {
          return null;
        }

        current = next;
      }

      return current;
    }

    /// <summary>
    /// Creates a successor snapshot (after a commit), which additionally contains the given trees.
    /// </summary>
    public AfsGitSnapshot CreateSuccessor(string commitId, string rootTreeId, IEnumerable<AfsGitObject> newObjects) {

      Dictionary<string, AfsGitTreeEntry[]> trees = new Dictionary<string, AfsGitTreeEntry[]>(_Trees, StringComparer.Ordinal);

      foreach (AfsGitObject newObject in newObjects) {

        if (newObject.Type == AfsGitObjectType.Tree) {
          trees[newObject.Id] = AfsGitTree.Parse(newObject.Data);
        }

      }

      return new AfsGitSnapshot(commitId, rootTreeId, trees, _ContainsAllBlobs);
    }

  }

}
