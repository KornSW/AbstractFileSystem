
namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Represents a file or directory within the (virtual) mount tree of the AFS-Explorer.
  /// </summary>
  public class AfsExplorerEntry {

    private string _Path = string.Empty;
    private string _Name = string.Empty;
    private bool _IsDirectory = false;
    private bool _IsMountPoint = false;
    private bool _IsVirtual = false;
    private long _SizeBytes = 0;
    private string _TimeOfLastWrite = string.Empty;
    private string _MimeType = string.Empty;
    private string _IconKey = string.Empty;
    private bool _IsReadOnly = false;
    private bool _DetailsPending = false;
    private string _ProviderType = string.Empty;

    /// <summary>
    /// The full virtual path (always starting with '/'), for example '/Documents/Invoices/2024.pdf'.
    /// </summary>
    public string Path {
      get {
        return _Path;
      }
      set {
        _Path = value;
      }
    }

    /// <summary>
    /// The last segment of the path (file name or directory name).
    /// </summary>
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
    /// True, when this directory is the root of a mounted repository.
    /// </summary>
    public bool IsMountPoint {
      get {
        return _IsMountPoint;
      }
      set {
        _IsMountPoint = value;
      }
    }

    /// <summary>
    /// True for directories which only exist because of nested mount paths (they are not part of any repository).
    /// </summary>
    public bool IsVirtual {
      get {
        return _IsVirtual;
      }
      set {
        _IsVirtual = value;
      }
    }

    public long SizeBytes {
      get {
        return _SizeBytes;
      }
      set {
        _SizeBytes = value;
      }
    }

    /// <summary>
    /// ISO 8601 formatted timestamp (or empty if unknown).
    /// </summary>
    public string TimeOfLastWrite {
      get {
        return _TimeOfLastWrite;
      }
      set {
        _TimeOfLastWrite = value;
      }
    }

    public string MimeType {
      get {
        return _MimeType;
      }
      set {
        _MimeType = value;
      }
    }

    /// <summary>
    /// A key, which can be used to load a native icon from the host (empty = the UI uses its own generic icons).
    /// </summary>
    public string IconKey {
      get {
        return _IconKey;
      }
      set {
        _IconKey = value;
      }
    }

    public bool IsReadOnly {
      get {
        return _IsReadOnly;
      }
      set {
        _IsReadOnly = value;
      }
    }

    /// <summary>
    /// True, when the expensive details (size, timestamps, icon) were not loaded yet
    /// (see 'IAfsExplorerService.LoadEntryDetails').
    /// </summary>
    public bool DetailsPending {
      get {
        return _DetailsPending;
      }
      set {
        _DetailsPending = value;
      }
    }

    /// <summary>
    /// The provider type of the mount, to which this directory belongs (empty for virtual directories) - used by
    /// the UI to show the provider specific folder icons (see 'AfsProviderTypeDescriptor.RootFolderIcon').
    /// </summary>
    public string ProviderType {
      get {
        return _ProviderType;
      }
      set {
        _ProviderType = value;
      }
    }

  }

}
