
namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Optional, platform specific convenience features (native icons, native context menu entries,
  /// opening files with the associated application, drag-out into the OS file manager, ...).
  /// There is always a generic (platform independent) fallback implementation.
  /// This is NOT a transportable contract - it is implemented within the host.
  /// </summary>
  public interface IAfsShellConvenienceProvider {

    /// <summary>
    /// For example 'Generic' or 'Windows'.
    /// </summary>
    string ProviderName { get; }

    /// <summary>
    /// Sets the capability flags (SupportsNativeIcons, ...) on the given host info.
    /// </summary>
    void ApplyCapabilities(AfsExplorerHostInfo hostInfo);

    /// <summary>
    /// Returns a key for 'LoadIconPng' or an empty string, if the UI should use its own generic icon.
    /// </summary>
    string GetIconKey(AfsShellItem item);

    /// <summary>
    /// Returns the PNG image for the given icon key (or null).
    /// </summary>
    byte[] LoadIconPng(string iconKey, int sizePx);

    /// <summary>
    /// Returns additional context menu items for the given selection.
    /// </summary>
    AfsExplorerMenuItem[] GetContextMenuItems(AfsShellItem[] items);

    /// <summary>
    /// Executes a command which was provided by 'GetContextMenuItems'.
    /// </summary>
    bool TryExecuteCommand(string commandId, AfsShellItem[] items);

    /// <summary>
    /// Opens the item with its associated application (returns false, if the UI should handle this).
    /// </summary>
    bool TryOpen(AfsShellItem item);

    bool TryRevealInOsExplorer(AfsShellItem item);

    bool TryBeginDragOut(AfsShellItem[] items);

    bool TryCopyToClipboard(AfsShellItem[] items);

    /// <summary>
    /// Opens an (absolute http/https) URL in the default browser of the operating system. Required by hosts which
    /// are embedding the UI into a WebView, where external pages (like the Microsoft login) cannot be opened
    /// (returns false, if the UI should open the URL itself).
    /// </summary>
    bool TryOpenExternalUrl(string url);

    /// <summary>
    /// True, if the provider requires local paths (for items from non-local mounts, the
    /// explorer service will export a temporary copy before calling the provider).
    /// </summary>
    bool RequiresLocalPaths { get; }

  }

  /// <summary>
  /// An item (file or directory) which is passed to the 'IAfsShellConvenienceProvider'.
  /// </summary>
  public class AfsShellItem {

    private string _VirtualPath = string.Empty;
    private string _Name = string.Empty;
    private bool _IsDirectory = false;
    private IAfsRepository _Repository = null;
    private string _FileKey = string.Empty;
    private string _LocalPath = string.Empty;

    public string VirtualPath {
      get {
        return _VirtualPath;
      }
      set {
        _VirtualPath = value;
      }
    }

    public string Name {
      get {
        return _Name;
      }
      set {
        _Name = value;
      }
    }

    public bool IsDirectory {
      get {
        return _IsDirectory;
      }
      set {
        _IsDirectory = value;
      }
    }

    /// <summary>
    /// The repository which contains the item (null for virtual directories).
    /// </summary>
    public IAfsRepository Repository {
      get {
        return _Repository;
      }
      set {
        _Repository = value;
      }
    }

    /// <summary>
    /// The key within the repository (for directories: the directory path within the repository).
    /// </summary>
    public string FileKey {
      get {
        return _FileKey;
      }
      set {
        _FileKey = value;
      }
    }

    /// <summary>
    /// The physical path (empty if the item is not available within the local file system).
    /// </summary>
    public string LocalPath {
      get {
        return _LocalPath;
      }
      set {
        _LocalPath = value;
      }
    }

  }

}
