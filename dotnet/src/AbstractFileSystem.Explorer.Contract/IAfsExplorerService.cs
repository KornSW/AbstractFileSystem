
namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// UJMW-exposable service which is consumed by the AFS-Explorer UI.
  /// All paths are virtual paths within the user-specific mount tree (always starting with '/').
  /// Binary content (upload/download/icons) is NOT transported via this contract, but via
  /// plain HTTP endpoints (see 'AfsExplorerUiExtensions').
  /// </summary>
  public interface IAfsExplorerService {

    /// <summary>
    /// Returns information about the host and the capabilities which are available for the UI.
    /// </summary>
    AfsExplorerHostInfo GetHostInfo();

    /// <summary>
    /// Returns all directories and files which are direct children of the given directory.
    /// </summary>
    AfsExplorerEntry[] ListDirectory(string path);

    /// <summary>
    /// Returns all directories and files which are direct children of the given directory, but without
    /// expensive details (size, timestamps, native icons). Such entries are flagged with 'DetailsPending'
    /// and their details can be loaded in bulk via 'LoadEntryDetails' (for example only for the visible items).
    /// </summary>
    AfsExplorerEntry[] ListDirectoryQuick(string path);

    /// <summary>
    /// Loads the details (size, timestamps, mime type, icon) of the given files and directories in bulk.
    /// Unknown paths are omitted within the result.
    /// </summary>
    AfsExplorerEntry[] LoadEntryDetails(string[] filePaths, string[] directoryPaths);

    /// <summary>
    /// Returns only the sub directories of the given directory (used to lazy-load the tree).
    /// </summary>
    AfsExplorerEntry[] ListSubDirectories(string path);

    /// <summary>
    /// Searches recursively (below the given directory) for files with a name matching the given pattern ('*' allowed).
    /// </summary>
    AfsExplorerEntry[] Search(string path, string namePattern, int limit);

    /// <summary>
    /// Creates a new directory and returns its path within 'ResultingPaths'.
    /// </summary>
    AfsExplorerOperationResult CreateDirectory(string parentPath, string name);

    /// <summary>
    /// Renames a file or directory (within its parent directory).
    /// </summary>
    AfsExplorerOperationResult Rename(string path, string newName);

    /// <summary>
    /// Moves files and/or directories into the target directory (also across different mounts).
    /// </summary>
    AfsExplorerOperationResult Move(string[] sourcePaths, string targetDirectory);

    /// <summary>
    /// Copies files and/or directories into the target directory (also across different mounts).
    /// </summary>
    AfsExplorerOperationResult Copy(string[] sourcePaths, string targetDirectory);

    /// <summary>
    /// Deletes files and/or directories (directories recursively).
    /// </summary>
    AfsExplorerOperationResult Delete(string[] paths);

    /// <summary>
    /// Returns additional (host/platform specific) context menu items for the given selection.
    /// </summary>
    AfsExplorerMenuItem[] GetContextMenuItems(string[] paths);

    /// <summary>
    /// Executes a command which was provided by 'GetContextMenuItems'.
    /// </summary>
    AfsExplorerOperationResult ExecuteCommand(string commandId, string[] paths);

    /// <summary>
    /// Opens a file. When the host is able to open the file natively, 'Action' will be 'Handled',
    /// otherwise 'Download' (the UI has to download/display the file itself).
    /// </summary>
    AfsExplorerOperationResult Open(string path);

    /// <summary>
    /// Reveals the given item within the explorer of the operating system (if supported).
    /// </summary>
    AfsExplorerOperationResult RevealInOsExplorer(string path);

    /// <summary>
    /// Starts a native drag operation (for example to drop files into the Windows Explorer).
    /// Must be called while the mouse button is pressed.
    /// </summary>
    AfsExplorerOperationResult BeginNativeDragOut(string[] paths);

    /// <summary>
    /// Puts the given items into the clipboard of the operating system (if supported).
    /// </summary>
    AfsExplorerOperationResult CopyToOsClipboard(string[] paths);

    /// <summary>
    /// Opens an (absolute http/https) URL in the default browser of the operating system (if supported,
    /// see 'AfsExplorerHostInfo.SupportsOpenExternalUrl') - for hosts which are embedding the UI into a WebView.
    /// </summary>
    AfsExplorerOperationResult OpenExternalUrl(string url);

  }

}
