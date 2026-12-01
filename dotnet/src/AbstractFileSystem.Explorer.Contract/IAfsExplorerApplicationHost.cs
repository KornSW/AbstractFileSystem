
namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Represents the hosting application (for example the WebService or the Desktop-EXE).
  /// </summary>
  public interface IAfsExplorerApplicationHost {

    /// <summary>
    /// 'WebService' or 'Desktop'.
    /// </summary>
    string HostKind { get; }

    string HostDisplayName { get; }

    /// <summary>
    /// Controls, whether the UI is allowed to modify the mount tree.
    /// </summary>
    bool AllowMountConfiguration { get; }

  }

  /// <summary>
  /// Default implementation of 'IAfsExplorerApplicationHost'.
  /// </summary>
  public class AfsExplorerApplicationHost : IAfsExplorerApplicationHost {

    private string _HostKind;
    private string _HostDisplayName;
    private bool _AllowMountConfiguration;

    public AfsExplorerApplicationHost(string hostKind, string hostDisplayName, bool allowMountConfiguration) {
      _HostKind = hostKind;
      _HostDisplayName = hostDisplayName;
      _AllowMountConfiguration = allowMountConfiguration;
    }

    public string HostKind {
      get {
        return _HostKind;
      }
    }

    public string HostDisplayName {
      get {
        return _HostDisplayName;
      }
    }

    public bool AllowMountConfiguration {
      get {
        return _AllowMountConfiguration;
      }
    }

  }

}
