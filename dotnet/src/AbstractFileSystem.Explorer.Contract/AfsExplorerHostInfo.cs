
namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Describes the host (WebService or Desktop) and the capabilities which are available for the UI.
  /// </summary>
  public class AfsExplorerHostInfo {

    private string _HostKind = string.Empty;
    private string _HostDisplayName = string.Empty;
    private string _ShellProviderName = string.Empty;
    private string _ProfileId = string.Empty;
    private bool _CanConfigureMounts = false;
    private bool _SupportsNativeIcons = false;
    private bool _SupportsNativeContextMenu = false;
    private bool _SupportsNativeOpen = false;
    private bool _SupportsNativeDragOut = false;
    private bool _SupportsRevealInOsExplorer = false;
    private bool _SupportsClipboardFiles = false;
    private bool _SupportsOpenExternalUrl = false;
    private int _MaxUploadChunkBytes = 1048576;
    private bool _IsBackendAdministrationAvailable = false;
    private bool _BackendAdministrationRequiresToken = false;

    /// <summary>
    /// True, if the backend administration methods are published (on the route 'api/repository').
    /// </summary>
    public bool IsBackendAdministrationAvailable {
      get {
        return _IsBackendAdministrationAvailable;
      }
      set {
        _IsBackendAdministrationAvailable = value;
      }
    }

    /// <summary>
    /// True, if calls to the backend administration methods require a bearer token (with the administration scope).
    /// </summary>
    public bool BackendAdministrationRequiresToken {
      get {
        return _BackendAdministrationRequiresToken;
      }
      set {
        _BackendAdministrationRequiresToken = value;
      }
    }

    /// <summary>
    /// 'WebService' or 'Desktop'.
    /// </summary>
    public string HostKind {
      get {
        return _HostKind;
      }
      set {
        _HostKind = value;
      }
    }

    public string HostDisplayName {
      get {
        return _HostDisplayName;
      }
      set {
        _HostDisplayName = value;
      }
    }

    /// <summary>
    /// Name of the active IAfsShellConvenienceProvider (for example 'Generic' or 'Windows').
    /// </summary>
    public string ShellProviderName {
      get {
        return _ShellProviderName;
      }
      set {
        _ShellProviderName = value;
      }
    }

    /// <summary>
    /// The profile, which was used to resolve the user-specific mount tree.
    /// </summary>
    public string ProfileId {
      get {
        return _ProfileId;
      }
      set {
        _ProfileId = value;
      }
    }

    public bool CanConfigureMounts {
      get {
        return _CanConfigureMounts;
      }
      set {
        _CanConfigureMounts = value;
      }
    }

    public bool SupportsNativeIcons {
      get {
        return _SupportsNativeIcons;
      }
      set {
        _SupportsNativeIcons = value;
      }
    }

    public bool SupportsNativeContextMenu {
      get {
        return _SupportsNativeContextMenu;
      }
      set {
        _SupportsNativeContextMenu = value;
      }
    }

    public bool SupportsNativeOpen {
      get {
        return _SupportsNativeOpen;
      }
      set {
        _SupportsNativeOpen = value;
      }
    }

    public bool SupportsNativeDragOut {
      get {
        return _SupportsNativeDragOut;
      }
      set {
        _SupportsNativeDragOut = value;
      }
    }

    public bool SupportsRevealInOsExplorer {
      get {
        return _SupportsRevealInOsExplorer;
      }
      set {
        _SupportsRevealInOsExplorer = value;
      }
    }

    public bool SupportsClipboardFiles {
      get {
        return _SupportsClipboardFiles;
      }
      set {
        _SupportsClipboardFiles = value;
      }
    }

    /// <summary>
    /// True, if external URLs must be opened via 'IAfsExplorerService.OpenExternalUrl' (in the default browser of the OS),
    /// because the UI is embedded into a WebView (like the Desktop host).
    /// </summary>
    public bool SupportsOpenExternalUrl {
      get {
        return _SupportsOpenExternalUrl;
      }
      set {
        _SupportsOpenExternalUrl = value;
      }
    }

    public int MaxUploadChunkBytes {
      get {
        return _MaxUploadChunkBytes;
      }
      set {
        _MaxUploadChunkBytes = value;
      }
    }

  }

}
