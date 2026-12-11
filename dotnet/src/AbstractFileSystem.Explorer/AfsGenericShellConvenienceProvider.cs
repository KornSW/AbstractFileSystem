
namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Platform independent fallback: no native features at all - the UI provides everything itself
  /// (generic icons, downloads instead of 'open', browser based drag and drop).
  /// </summary>
  public class AfsGenericShellConvenienceProvider : IAfsShellConvenienceProvider {

    public virtual string ProviderName {
      get {
        return "Generic";
      }
    }

    public virtual bool RequiresLocalPaths {
      get {
        return false;
      }
    }

    public virtual void ApplyCapabilities(AfsExplorerHostInfo hostInfo) {
      hostInfo.SupportsNativeIcons = false;
      hostInfo.SupportsNativeContextMenu = false;
      hostInfo.SupportsNativeOpen = false;
      hostInfo.SupportsNativeDragOut = false;
      hostInfo.SupportsRevealInOsExplorer = false;
      hostInfo.SupportsClipboardFiles = false;
      hostInfo.SupportsOpenExternalUrl = false;
    }

    public virtual string GetIconKey(AfsShellItem item) {
      return string.Empty;
    }

    public virtual byte[] LoadIconPng(string iconKey, int sizePx) {
      return null;
    }

    public virtual AfsExplorerMenuItem[] GetContextMenuItems(AfsShellItem[] items) {
      return new AfsExplorerMenuItem[0];
    }

    public virtual bool TryExecuteCommand(string commandId, AfsShellItem[] items) {
      return false;
    }

    public virtual bool TryOpen(AfsShellItem item) {
      return false;
    }

    public virtual bool TryRevealInOsExplorer(AfsShellItem item) {
      return false;
    }

    public virtual bool TryBeginDragOut(AfsShellItem[] items) {
      return false;
    }

    public virtual bool TryCopyToClipboard(AfsShellItem[] items) {
      return false;
    }

    public virtual bool TryOpenExternalUrl(string url) {
      return false;
    }

  }

}
