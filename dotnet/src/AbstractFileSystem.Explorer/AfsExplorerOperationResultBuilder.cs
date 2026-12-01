using System.Collections.Generic;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Collects the results of (batch) operations.
  /// </summary>
  internal class AfsExplorerOperationResultBuilder {

    public const string ActionNone = "None";
    public const string ActionHandled = "Handled";
    public const string ActionDownload = "Download";

    private int _SucceededCount = 0;
    private List<string> _Errors = new List<string>();
    private List<string> _ResultingPaths = new List<string>();
    private string _Action = ActionNone;

    public void AddSuccess(string resultingPath) {

      _SucceededCount++;

      if (!string.IsNullOrEmpty(resultingPath)) {
        _ResultingPaths.Add(resultingPath);
      }

    }

    public void AddError(string itemName, Exception ex) {

      if (string.IsNullOrEmpty(itemName)) {
        _Errors.Add(ex.Message);
      }
      else {
        _Errors.Add(itemName + ": " + ex.Message);
      }

    }

    public void SetAction(string action) {
      _Action = action;
    }

    public AfsExplorerOperationResult Build() {

      AfsExplorerOperationResult result = new AfsExplorerOperationResult();
      result.SucceededCount = _SucceededCount;
      result.Errors = _Errors.ToArray();
      result.ResultingPaths = _ResultingPaths.ToArray();
      result.Action = _Action;

      return result;
    }

  }

}
