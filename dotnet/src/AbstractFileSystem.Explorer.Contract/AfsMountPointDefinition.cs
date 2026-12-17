using System.Collections.Generic;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Describes one repository, which is mounted into the (user-specific) directory tree of the AFS-Explorer.
  /// </summary>
  public class AfsMountPointDefinition {

    private string _MountPath = string.Empty;
    private string _ProviderType = string.Empty;
    private Dictionary<string, string> _Settings = new Dictionary<string, string>();
    private bool _IsReadOnly = false;
    private bool _EnableCaching = false;

    /// <summary>
    /// The virtual path where the repository is mounted, for example '/Documents' or '/Work/Shared'.
    /// Intermediate segments (like '/Work') are displayed as virtual directories.
    /// </summary>
    public string MountPath {
      get {
        return _MountPath;
      }
      set {
        _MountPath = value;
      }
    }

    /// <summary>
    /// The key of a registered provider type (for example 'local' or 'ujmw').
    /// </summary>
    public string ProviderType {
      get {
        return _ProviderType;
      }
      set {
        _ProviderType = value;
      }
    }

    /// <summary>
    /// Provider specific settings (see 'AfsProviderTypeDescriptor.SettingNames').
    /// </summary>
    public Dictionary<string, string> Settings {
      get {
        return _Settings;
      }
      set {
        _Settings = value;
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
    /// If true, the repository is wrapped into an 'AfsCachingPipe' (metadata in memory, contents and thumbnails on disk).
    /// Otherwise it is accessed in real time.
    /// </summary>
    public bool EnableCaching {
      get {
        return _EnableCaching;
      }
      set {
        _EnableCaching = value;
      }
    }

  }

}
