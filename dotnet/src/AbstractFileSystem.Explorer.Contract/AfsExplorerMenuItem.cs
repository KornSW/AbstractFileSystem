
namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// An additional (usually host-/platform-specific) entry for the context menu of the AFS-Explorer.
  /// </summary>
  public class AfsExplorerMenuItem {

    private string _CommandId = string.Empty;
    private string _Label = string.Empty;
    private string _Group = string.Empty;
    private bool _IsDefault = false;

    /// <summary>
    /// Identifier, which needs to be passed to 'ExecuteCommand'.
    /// </summary>
    public string CommandId {
      get {
        return _CommandId;
      }
      set {
        _CommandId = value;
      }
    }

    public string Label {
      get {
        return _Label;
      }
      set {
        _Label = value;
      }
    }

    /// <summary>
    /// Items with the same group are displayed together (separated from other groups).
    /// </summary>
    public string Group {
      get {
        return _Group;
      }
      set {
        _Group = value;
      }
    }

    public bool IsDefault {
      get {
        return _IsDefault;
      }
      set {
        _IsDefault = value;
      }
    }

  }

}
