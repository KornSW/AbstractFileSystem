
namespace System.IO.Abstraction {

  /// <summary>
  /// OPTIONAL extension of an 'IAfsRepository', which can be implemented by repositories
  /// whose files physically exist on the local file system of the current process.
  /// Consumers (like shell convenience providers) can use this to offer native features
  /// (native icons, native context menus, shell-execute) without materializing a temporary copy.
  /// This is NOT part of the transportable (UJMW) contract!
  /// </summary>
  public interface IAfsLocalPathResolver {

    /// <summary>
    /// Tries to resolve the given fileKey (or directory path) to a local file system path.
    /// Returns false, if the item is not located on the local file system.
    /// </summary>
    /// <param name="fileKeyOrDirectory">a fileKey or a value of the 'Directory' attribute</param>
    /// <param name="localPath">the full local path</param>
    bool TryResolveLocalPath(string fileKeyOrDirectory, out string localPath);

  }

}
