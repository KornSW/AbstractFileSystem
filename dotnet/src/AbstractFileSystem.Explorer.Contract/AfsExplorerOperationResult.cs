
namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Result of a (batch-)operation like Move, Copy or Delete.
  /// </summary>
  public class AfsExplorerOperationResult {

    private int _SucceededCount = 0;
    private string[] _Errors = new string[0];
    private string[] _ResultingPaths = new string[0];
    private string _Action = string.Empty;

    public int SucceededCount {
      get {
        return _SucceededCount;
      }
      set {
        _SucceededCount = value;
      }
    }

    /// <summary>
    /// Human readable messages for each item which could not be processed.
    /// </summary>
    public string[] Errors {
      get {
        return _Errors;
      }
      set {
        _Errors = value;
      }
    }

    /// <summary>
    /// The new paths of the affected items (for example after a rename or move), which can be used to restore the selection.
    /// </summary>
    public string[] ResultingPaths {
      get {
        return _ResultingPaths;
      }
      set {
        _ResultingPaths = value;
      }
    }

    /// <summary>
    /// Used by 'Open': 'Handled' (the host has opened the file natively) or 'Download' (the UI has to handle it).
    /// </summary>
    public string Action {
      get {
        return _Action;
      }
      set {
        _Action = value;
      }
    }

  }

}
