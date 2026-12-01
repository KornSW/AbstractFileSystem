using System.Collections.Generic;
using System.Linq;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// One mounted repository within an AfsMountTree.
  /// </summary>
  public class AfsMount {

    private AfsMountPointDefinition _Definition;
    private AfsRepositoryProviderRegistry _Registry;
    private string _MountPath;
    private IAfsRepository _Repository = null;
    private string _KeyAttributeName = null;
    private string _CreationError = null;
    private object _SyncRoot = new object();

    public AfsMount(AfsMountPointDefinition definition, AfsRepositoryProviderRegistry registry) {
      _Definition = definition;
      _Registry = registry;
      _MountPath = AfsPathUtil.Normalize(definition.MountPath);
    }

    public string MountPath {
      get {
        return _MountPath;
      }
    }

    public bool IsReadOnly {
      get {
        return _Definition.IsReadOnly;
      }
    }

    public AfsMountPointDefinition Definition {
      get {
        return _Definition;
      }
    }

    /// <summary>
    /// The repository (created on first access). Throws an InvalidOperationException, if it could not be created.
    /// </summary>
    public IAfsRepository Repository {
      get {

        lock (_SyncRoot) {

          if (_Repository == null && _CreationError == null) {
            try {
              _Repository = _Registry.CreateRepository(_Definition);
            }
            catch (Exception ex) {
              _CreationError = ex.Message;
            }
          }

          if (_Repository == null) {
            throw new InvalidOperationException("The mount '" + _MountPath + "' is not available: " + _CreationError);
          }

          return _Repository;
        }

      }
    }

    /// <summary>
    /// The name of the attribute, which represents the file key within the repository.
    /// </summary>
    public string KeyAttributeName {
      get {

        if (_KeyAttributeName == null) {

          AfsAttributeDescriptor[] descriptors = this.Repository.GetAvailableAttributes();
          if (descriptors != null && descriptors.Length > 0) {
            _KeyAttributeName = descriptors[0].AttributeName;
          }
          else {
            _KeyAttributeName = AfsWellknownAttributeNames.FileFullName;
          }

        }

        return _KeyAttributeName;
      }
    }

  }

  /// <summary>
  /// The (user-specific) virtual directory tree, which is composed of multiple mounted repositories.
  /// </summary>
  public class AfsMountTree {

    private AfsMount[] _Mounts;

    public AfsMountTree(AfsMountPointDefinition[] definitions, AfsRepositoryProviderRegistry registry) {

      if (definitions == null) {
        definitions = new AfsMountPointDefinition[0];
      }

      // longest paths first, so that nested mounts are winning
      _Mounts = definitions.Select(
        (AfsMountPointDefinition d) => new AfsMount(d, registry)
      ).OrderByDescending(
        (AfsMount m) => m.MountPath.Length
      ).ToArray();

    }

    public AfsMount[] Mounts {
      get {
        return _Mounts;
      }
    }

    /// <summary>
    /// Resolves the mount which contains the given (normalized) path.
    /// </summary>
    public bool TryResolve(string path, out AfsMount mount, out string relativePath) {

      foreach (AfsMount candidate in _Mounts) {

        if (AfsPathUtil.IsSameOrBelow(path, candidate.MountPath)) {
          mount = candidate;
          relativePath = AfsPathUtil.GetRelative(path, candidate.MountPath);
          return true;
        }

      }

      mount = null;
      relativePath = null;

      return false;
    }

    /// <summary>
    /// True, if the given path is the root of a mount.
    /// </summary>
    public bool IsMountPoint(string path) {

      return _Mounts.Any(
        (AfsMount m) => string.Equals(m.MountPath, path, StringComparison.OrdinalIgnoreCase)
      );

    }

    /// <summary>
    /// True, if the given path is the root or a parent of any mount path.
    /// </summary>
    public bool IsVirtualDirectory(string path) {

      if (path == "/") {
        return true;
      }

      return _Mounts.Any(
        (AfsMount m) => m.MountPath.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)
      );

    }

    /// <summary>
    /// Returns the names of the directories, which are (directly) below the given path because of mount paths.
    /// The value is the mount, if the child itself is a mount point (otherwise null).
    /// </summary>
    public Dictionary<string, AfsMount> GetMountDerivedChildren(string path) {

      Dictionary<string, AfsMount> children = new Dictionary<string, AfsMount>(StringComparer.OrdinalIgnoreCase);

      foreach (AfsMount mount in _Mounts) {

        if (mount.MountPath == path || !AfsPathUtil.IsSameOrBelow(mount.MountPath, path)) {
          continue;
        }

        string relative = AfsPathUtil.GetRelative(mount.MountPath, path).TrimStart('/');
        int slashIndex = relative.IndexOf('/');

        string childName;
        if (slashIndex < 0) {
          childName = relative;
        }
        else {
          childName = relative.Substring(0, slashIndex);
        }

        bool isMountPoint = (slashIndex < 0);

        if (!children.ContainsKey(childName)) {
          children[childName] = null;
        }
        if (isMountPoint) {
          children[childName] = mount;
        }

      }

      return children;
    }

  }

}
