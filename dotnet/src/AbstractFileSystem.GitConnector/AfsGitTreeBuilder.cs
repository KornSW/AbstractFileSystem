using System.Collections.Generic;
using System.Linq;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// Applies file/directory mutations to a snapshot and creates the new tree objects.
  /// Directories are implicit in Git (they exist as long as they contain files) - therefore every directory,
  /// which would become empty, gets a placeholder file.
  /// </summary>
  internal class AfsGitTreeBuilder {

    private class DirectoryNode {

      private string _OriginalId;
      private Dictionary<string, AfsGitTreeEntry> _Entries;
      private Dictionary<string, DirectoryNode> _Children = new Dictionary<string, DirectoryNode>(StringComparer.Ordinal);

      public DirectoryNode(string originalId, IEnumerable<AfsGitTreeEntry> entries) {
        _OriginalId = originalId;
        _Entries = entries.ToDictionary((AfsGitTreeEntry e) => e.Name, StringComparer.Ordinal);
      }

      /// <summary>
      /// The id of the unmodified tree or null for new directories.
      /// </summary>
      public string OriginalId {
        get {
          return _OriginalId;
        }
      }

      public Dictionary<string, AfsGitTreeEntry> Entries {
        get {
          return _Entries;
        }
      }

      /// <summary>
      /// The loaded (potentially modified) sub directories.
      /// </summary>
      public Dictionary<string, DirectoryNode> Children {
        get {
          return _Children;
        }
      }

    }

    private AfsGitSnapshot _Snapshot;
    private string _PlaceholderName;
    private DirectoryNode _Root;
    private List<AfsGitObject> _NewBlobs = new List<AfsGitObject>();

    public AfsGitTreeBuilder(AfsGitSnapshot snapshot, string placeholderName) {
      _Snapshot = snapshot;
      _PlaceholderName = placeholderName;
      _Root = new DirectoryNode(snapshot.RootTreeId, snapshot.GetTree(snapshot.RootTreeId));
    }

    /// <summary>
    /// Returns the entry of a file (or null, if there is no file at the given path).
    /// </summary>
    public AfsGitTreeEntry GetFile(string path) {

      string name;
      DirectoryNode directory = this.GetParent(path, false, out name);
      if (directory == null) {
        return null;
      }

      AfsGitTreeEntry entry;
      if (directory.Entries.TryGetValue(name, out entry) && entry.IsFile) {
        return entry;
      }

      return null;
    }

    /// <summary>
    /// Returns true, if there is a file or a directory at the given path.
    /// </summary>
    public bool Exists(string path) {

      string name;
      DirectoryNode directory = this.GetParent(path, false, out name);

      return (directory != null && directory.Entries.ContainsKey(name));
    }

    /// <summary>
    /// Creates or overwrites a file (the mode of an existing file is kept).
    /// </summary>
    public void SetFile(string path, byte[] content) {

      string name;
      DirectoryNode directory = this.GetParent(path, true, out name);

      string mode = AfsGitTreeEntry.ModeFile;
      AfsGitTreeEntry existing;
      if (directory.Entries.TryGetValue(name, out existing)) {

        if (!existing.IsFile) {
          throw new IOException("The path '" + path + "' is not a file.");
        }

        mode = existing.Mode;
      }

      AfsGitObject blob = new AfsGitObject(AfsGitObjectType.Blob, content);
      _NewBlobs.Add(blob);

      directory.Entries[name] = new AfsGitTreeEntry(mode, name, blob.Id);
    }

    /// <summary>
    /// Moves a file (the target must not exist).
    /// </summary>
    public void MoveFile(string fromPath, string toPath) {

      AfsGitTreeEntry source = this.GetFile(fromPath);
      if (source == null) {
        throw new FileNotFoundException("The file '" + fromPath + "' does not exist.");
      }

      if (this.Exists(toPath)) {
        throw new IOException("The target '" + toPath + "' already exists.");
      }

      string fromName;
      DirectoryNode fromDirectory = this.GetParent(fromPath, false, out fromName);
      fromDirectory.Entries.Remove(fromName);

      string toName;
      DirectoryNode toDirectory = this.GetParent(toPath, true, out toName);
      toDirectory.Entries[toName] = new AfsGitTreeEntry(source.Mode, toName, source.ObjectId);
    }

    public void DeleteFile(string path) {

      string name;
      DirectoryNode directory = this.GetParent(path, false, out name);

      AfsGitTreeEntry entry;
      if (directory == null || !directory.Entries.TryGetValue(name, out entry) || !entry.IsFile) {
        throw new FileNotFoundException("The file '" + path + "' does not exist.");
      }

      directory.Entries.Remove(name);
    }

    /// <summary>
    /// Creates a directory (including all missing parents).
    /// </summary>
    public void CreateDirectory(string path) {
      this.GetDirectory(SplitPath(path), true);
    }

    /// <summary>
    /// Deletes a directory - only, if it contains nothing but the placeholder file.
    /// </summary>
    public void DeleteDirectory(string path) {

      string[] segments = SplitPath(path);
      if (segments.Length == 0) {
        throw new IOException("The root directory cannot be deleted.");
      }

      DirectoryNode directory = this.GetDirectory(segments, false);
      if (directory == null) {
        throw new DirectoryNotFoundException("The directory '" + path + "' does not exist.");
      }

      bool hasContent = directory.Entries.Keys.Any((string n) => !this.IsPlaceholder(directory, n));
      if (hasContent) {
        throw new IOException("The directory '" + path + "' is not empty.");
      }

      string name;
      DirectoryNode parent = this.GetParent(path, false, out name);
      parent.Entries.Remove(name);
      parent.Children.Remove(name);
    }

    /// <summary>
    /// Creates all new/modified objects (blobs and trees) and returns the id of the new root tree.
    /// </summary>
    public string Build(List<AfsGitObject> newObjects) {

      Dictionary<string, AfsGitObject> uniqueObjects = new Dictionary<string, AfsGitObject>(StringComparer.Ordinal);
      string rootId = this.BuildDirectory(_Root, true, uniqueObjects);

      // only blobs, which are still referenced are transferred
      HashSet<string> referencedBlobIds = new HashSet<string>(StringComparer.Ordinal);
      this.CollectReferencedBlobIds(_Root, referencedBlobIds);

      foreach (AfsGitObject blob in _NewBlobs) {

        if (referencedBlobIds.Contains(blob.Id)) {
          uniqueObjects[blob.Id] = blob;
        }

      }

      newObjects.AddRange(uniqueObjects.Values);

      return rootId;
    }

    #region " helpers "

    private static string[] SplitPath(string path) {
      return path.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
    }

    private bool IsPlaceholder(DirectoryNode directory, string name) {

      if (string.IsNullOrEmpty(_PlaceholderName) || !string.Equals(name, _PlaceholderName, StringComparison.Ordinal)) {
        return false;
      }

      return directory.Entries[name].IsFile;
    }

    private DirectoryNode GetParent(string path, bool create, out string name) {

      string[] segments = SplitPath(path);
      if (segments.Length == 0) {
        throw new IOException("The root path is not a file.");
      }

      name = segments[segments.Length - 1];

      return this.GetDirectory(segments.Take(segments.Length - 1).ToArray(), create);
    }

    private DirectoryNode GetDirectory(string[] segments, bool create) {

      DirectoryNode current = _Root;

      foreach (string segment in segments) {

        DirectoryNode child;
        if (current.Children.TryGetValue(segment, out child)) {
          current = child;
          continue;
        }

        AfsGitTreeEntry entry;
        if (current.Entries.TryGetValue(segment, out entry)) {

          if (!entry.IsDirectory) {
            throw new IOException("The path segment '" + segment + "' is a file, not a directory.");
          }

          child = new DirectoryNode(entry.ObjectId, _Snapshot.GetTree(entry.ObjectId));
        } else {

          if (!create) {
            return null;
          }

          child = new DirectoryNode(null, new AfsGitTreeEntry[0]);
          current.Entries[segment] = new AfsGitTreeEntry(AfsGitTreeEntry.ModeDirectory, segment, AfsGitHash.EmptyTreeId);
        }

        current.Children[segment] = child;
        current = child;
      }

      return current;
    }

    private string BuildDirectory(DirectoryNode directory, bool isRoot, Dictionary<string, AfsGitObject> newObjects) {

      foreach (KeyValuePair<string, DirectoryNode> child in directory.Children) {

        // a child could have been replaced/removed by a later operation
        AfsGitTreeEntry childEntry;
        if (!directory.Entries.TryGetValue(child.Key, out childEntry) || !childEntry.IsDirectory) {
          continue;
        }

        string childId = this.BuildDirectory(child.Value, false, newObjects);
        directory.Entries[child.Key] = new AfsGitTreeEntry(AfsGitTreeEntry.ModeDirectory, child.Key, childId);
      }

      // Git cannot store empty directories (except the root)
      if (!isRoot && directory.Entries.Count == 0) {

        if (string.IsNullOrEmpty(_PlaceholderName)) {
          throw new IOException("Empty directories cannot be stored without a placeholder file name.");
        }

        AfsGitObject placeholder = new AfsGitObject(AfsGitObjectType.Blob, new byte[0]);
        _NewBlobs.Add(placeholder);
        directory.Entries[_PlaceholderName] = new AfsGitTreeEntry(AfsGitTreeEntry.ModeFile, _PlaceholderName, placeholder.Id);
      }

      AfsGitObject tree = new AfsGitObject(AfsGitObjectType.Tree, AfsGitTree.Serialize(directory.Entries.Values));
      if (tree.Id != directory.OriginalId) {
        newObjects[tree.Id] = tree;
      }

      return tree.Id;
    }

    private void CollectReferencedBlobIds(DirectoryNode directory, HashSet<string> target) {

      foreach (AfsGitTreeEntry entry in directory.Entries.Values) {

        if (entry.IsFile) {
          target.Add(entry.ObjectId);
        }

      }

      foreach (KeyValuePair<string, DirectoryNode> child in directory.Children) {

        AfsGitTreeEntry childEntry;
        if (directory.Entries.TryGetValue(child.Key, out childEntry) && childEntry.IsDirectory) {
          this.CollectReferencedBlobIds(child.Value, target);
        }

      }

    }

    #endregion

  }

}
