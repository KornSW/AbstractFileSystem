using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace System.IO.Abstraction.Explorer.Windows {

  /// <summary>
  /// Windows specific shell convenience features (without any P/Invoke):
  /// native icons (incl. the icons embedded into EXE files), registered shell verbs,
  /// opening files with the associated application, reveal in Windows Explorer,
  /// file clipboard and drag-out (the last two require a UI thread, see 'uiThreadInvoker').
  /// </summary>
  public class AfsWindowsShellConvenienceProvider : AfsGenericShellConvenienceProvider {

    private const string _VerbCommandPrefix = "verb:";
    private const string _OpenWithCommandId = "openwith";
    private const string _TerminalCommandId = "terminal";
    private const string _CopyLocalPathCommandId = "copylocalpath";

    private const string _ExtensionIconPrefix = "ext:";
    private const string _FileIconPrefix = "file:";

    private static string[] _ExtensionsWithIndividualIcons = new string[] { ".exe", ".ico", ".lnk", ".url", ".msi", ".scr", ".cpl" };

    private Control _UiThreadInvoker;
    private string _IconSampleDirectory;
    private Dictionary<string, byte[]> _IconCache = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Creates the provider.
    /// </summary>
    /// <param name="uiThreadInvoker">
    /// A control which belongs to the STA UI thread (required for clipboard and drag-out, can be null for service hosts).
    /// </param>
    public AfsWindowsShellConvenienceProvider(Control uiThreadInvoker) {
      _UiThreadInvoker = uiThreadInvoker;
      _IconSampleDirectory = Path.Combine(Path.GetTempPath(), "AfsExplorer", "IconSamples");
    }

    public override string ProviderName {
      get {
        return "Windows";
      }
    }

    public override bool RequiresLocalPaths {
      get {
        return true;
      }
    }

    /// <summary>
    /// Enables the native capabilities.
    /// </summary>
    public override void ApplyCapabilities(AfsExplorerHostInfo hostInfo) {

      hostInfo.SupportsNativeIcons = true;
      hostInfo.SupportsNativeContextMenu = true;
      hostInfo.SupportsNativeOpen = true;
      hostInfo.SupportsRevealInOsExplorer = true;
      hostInfo.SupportsClipboardFiles = (_UiThreadInvoker != null);
      hostInfo.SupportsNativeDragOut = (_UiThreadInvoker != null);

    }

    #region " Icons "

    /// <summary>
    /// Returns an icon key per extension or (for EXE/ICO/LNK files) per file.
    /// </summary>
    public override string GetIconKey(AfsShellItem item) {

      if (item.IsDirectory) {
        return string.Empty;
      }

      string extension = Path.GetExtension(item.Name).ToLowerInvariant();

      if (_ExtensionsWithIndividualIcons.Contains(extension) && !string.IsNullOrEmpty(item.LocalPath)) {
        return _FileIconPrefix + item.LocalPath;
      }

      if (string.IsNullOrEmpty(extension)) {
        return _ExtensionIconPrefix + ".";
      }

      return _ExtensionIconPrefix + extension;
    }

    /// <summary>
    /// Loads the associated icon as PNG.
    /// </summary>
    public override byte[] LoadIconPng(string iconKey, int sizePx) {

      string cacheKey = iconKey + "|" + sizePx;

      lock (_IconCache) {
        byte[] cached;
        if (_IconCache.TryGetValue(cacheKey, out cached)) {
          return cached;
        }
      }

      string sourceFile = null;

      if (iconKey.StartsWith(_FileIconPrefix, StringComparison.Ordinal)) {
        sourceFile = iconKey.Substring(_FileIconPrefix.Length);
      }
      else if (iconKey.StartsWith(_ExtensionIconPrefix, StringComparison.Ordinal)) {
        sourceFile = this.GetIconSampleFile(iconKey.Substring(_ExtensionIconPrefix.Length));
      }

      byte[] png = null;
      if (sourceFile != null && File.Exists(sourceFile)) {
        png = this.ExtractIconAsPng(sourceFile, sizePx);
      }

      lock (_IconCache) {
        _IconCache[cacheKey] = png;
      }

      return png;
    }

    /// <summary>
    /// The associated icon can only be extracted from an existing file -> create an empty sample file per extension.
    /// </summary>
    private string GetIconSampleFile(string extension) {

      if (extension == "." || extension.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) {
        extension = string.Empty;
      }

      Directory.CreateDirectory(_IconSampleDirectory);
      string sampleFile = Path.Combine(_IconSampleDirectory, "sample" + extension);

      if (!File.Exists(sampleFile)) {
        File.WriteAllBytes(sampleFile, new byte[0]);
      }

      return sampleFile;
    }

    private byte[] ExtractIconAsPng(string fileName, int sizePx) {

      Icon icon;
      try {
        icon = Icon.ExtractAssociatedIcon(fileName);
      }
      catch (ArgumentException) {
        return null;
      }

      if (icon == null) {
        return null;
      }

      using (icon) {
        using (Bitmap source = icon.ToBitmap()) {
          using (Bitmap scaled = new Bitmap(sizePx, sizePx, PixelFormat.Format32bppArgb)) {

            using (Graphics graphics = Graphics.FromImage(scaled)) {
              graphics.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
              graphics.DrawImage(source, 0, 0, sizePx, sizePx);
            }

            using (MemoryStream stream = new MemoryStream()) {
              scaled.Save(stream, ImageFormat.Png);
              return stream.ToArray();
            }

          }
        }
      }

    }

    #endregion

    #region " Context Menu / Commands "

    /// <summary>
    /// Returns the registered shell verbs (for a single file) and some additional Windows commands.
    /// </summary>
    public override AfsExplorerMenuItem[] GetContextMenuItems(AfsShellItem[] items) {

      List<AfsExplorerMenuItem> menuItems = new List<AfsExplorerMenuItem>();

      if (items.Length == 1 && !items[0].IsDirectory) {

        string extension = Path.GetExtension(items[0].Name);
        string sampleFile = this.GetIconSampleFile(extension);

        string[] verbs;
        try {
          verbs = new ProcessStartInfo(sampleFile).Verbs;
        }
        catch (Exception) {
          verbs = new string[0];
        }

        foreach (string verb in verbs) {

          if (string.Equals(verb, "open", StringComparison.OrdinalIgnoreCase)) {
            continue; // already covered by the UI's own 'Open'
          }

          AfsExplorerMenuItem menuItem = new AfsExplorerMenuItem();
          menuItem.CommandId = _VerbCommandPrefix + verb;
          menuItem.Label = this.GetVerbLabel(verb);
          menuItem.Group = "Verbs";
          menuItems.Add(menuItem);

        }

        AfsExplorerMenuItem openWith = new AfsExplorerMenuItem();
        openWith.CommandId = _OpenWithCommandId;
        openWith.Label = "Open with...";
        openWith.Group = "Verbs";
        menuItems.Add(openWith);

      }

      if (items.Length == 1 && items[0].IsDirectory && !string.IsNullOrEmpty(items[0].LocalPath)) {

        AfsExplorerMenuItem terminal = new AfsExplorerMenuItem();
        terminal.CommandId = _TerminalCommandId;
        terminal.Label = "Open terminal here";
        terminal.Group = "Windows";
        menuItems.Add(terminal);

      }

      if (items.Length > 0 && items.All((AfsShellItem i) => !string.IsNullOrEmpty(i.LocalPath))) {

        AfsExplorerMenuItem copyLocalPath = new AfsExplorerMenuItem();
        copyLocalPath.CommandId = _CopyLocalPathCommandId;
        copyLocalPath.Label = "Copy local path";
        copyLocalPath.Group = "Windows";
        menuItems.Add(copyLocalPath);

      }

      return menuItems.ToArray();
    }

    private string GetVerbLabel(string verb) {

      switch (verb.ToLowerInvariant()) {
        case "edit":
          return "Edit";
        case "print":
          return "Print";
        case "printto":
          return "Print to...";
        case "runas":
          return "Run as administrator";
        case "runasuser":
          return "Run as different user";
        case "openas":
          return "Open with...";
        case "play":
          return "Play";
        case "preview":
          return "Preview";
        default:
          if (verb.Length > 1) {
            return char.ToUpperInvariant(verb[0]) + verb.Substring(1);
          }
          return verb;
      }

    }

    /// <summary>
    /// Executes a command, which was provided by 'GetContextMenuItems'.
    /// </summary>
    public override bool TryExecuteCommand(string commandId, AfsShellItem[] items) {

      if (items.Length == 0 || string.IsNullOrEmpty(commandId)) {
        return false;
      }

      if (commandId.StartsWith(_VerbCommandPrefix, StringComparison.Ordinal)) {

        string localPath = items[0].LocalPath;
        if (string.IsNullOrEmpty(localPath)) {
          return false;
        }

        ProcessStartInfo startInfo = new ProcessStartInfo(localPath);
        startInfo.UseShellExecute = true;
        startInfo.Verb = commandId.Substring(_VerbCommandPrefix.Length);
        startInfo.WorkingDirectory = Path.GetDirectoryName(localPath);
        Process.Start(startInfo);

        return true;
      }

      if (commandId == _OpenWithCommandId) {

        string localPath = items[0].LocalPath;
        if (string.IsNullOrEmpty(localPath)) {
          return false;
        }

        ProcessStartInfo startInfo = new ProcessStartInfo("rundll32.exe", "shell32.dll,OpenAs_RunDLL " + localPath);
        startInfo.UseShellExecute = false;
        Process.Start(startInfo);

        return true;
      }

      if (commandId == _TerminalCommandId) {

        ProcessStartInfo startInfo = new ProcessStartInfo("powershell.exe");
        startInfo.UseShellExecute = true;
        startInfo.WorkingDirectory = items[0].LocalPath;
        Process.Start(startInfo);

        return true;
      }

      if (commandId == _CopyLocalPathCommandId) {

        string text = string.Join(Environment.NewLine, items.Select((AfsShellItem i) => i.LocalPath));

        return this.InvokeOnUiThread(() => {
          Clipboard.SetText(text);
        });
      }

      return false;
    }

    #endregion

    #region " Open / Reveal / Clipboard / Drag-Out "

    /// <summary>
    /// Opens the file with its associated application.
    /// </summary>
    public override bool TryOpen(AfsShellItem item) {

      if (item.IsDirectory || string.IsNullOrEmpty(item.LocalPath)) {
        return false;
      }

      ProcessStartInfo startInfo = new ProcessStartInfo(item.LocalPath);
      startInfo.UseShellExecute = true;
      startInfo.WorkingDirectory = Path.GetDirectoryName(item.LocalPath);
      Process.Start(startInfo);

      return true;
    }

    /// <summary>
    /// Opens the Windows Explorer and selects the item.
    /// </summary>
    public override bool TryRevealInOsExplorer(AfsShellItem item) {

      if (string.IsNullOrEmpty(item.LocalPath)) {
        return false;
      }

      ProcessStartInfo startInfo = new ProcessStartInfo("explorer.exe", "/select,\"" + item.LocalPath + "\"");
      startInfo.UseShellExecute = false;
      Process.Start(startInfo);

      return true;
    }

    /// <summary>
    /// Puts the items as file drop list into the Windows clipboard.
    /// </summary>
    public override bool TryCopyToClipboard(AfsShellItem[] items) {

      StringCollection fileDropList = this.CreateFileDropList(items);
      if (fileDropList.Count == 0) {
        return false;
      }

      return this.InvokeOnUiThread(() => {
        Clipboard.SetFileDropList(fileDropList);
      });
    }

    /// <summary>
    /// Starts an OLE drag operation with the items (on the UI thread).
    /// </summary>
    public override bool TryBeginDragOut(AfsShellItem[] items) {

      StringCollection fileDropList = this.CreateFileDropList(items);
      if (fileDropList.Count == 0 || _UiThreadInvoker == null || _UiThreadInvoker.IsDisposed) {
        return false;
      }

      string[] files = fileDropList.Cast<string>().ToArray();

      // BeginInvoke: the drag loop blocks until the drop has finished - the service call must return immediately
      _UiThreadInvoker.BeginInvoke(new Action(() => {
        DataObject dataObject = new DataObject(DataFormats.FileDrop, files);
        _UiThreadInvoker.DoDragDrop(dataObject, DragDropEffects.Copy);
      }));

      return true;
    }

    private StringCollection CreateFileDropList(AfsShellItem[] items) {

      StringCollection fileDropList = new StringCollection();

      foreach (AfsShellItem item in items) {

        if (!string.IsNullOrEmpty(item.LocalPath) && (File.Exists(item.LocalPath) || Directory.Exists(item.LocalPath))) {
          fileDropList.Add(item.LocalPath);
        }

      }

      return fileDropList;
    }

    private bool InvokeOnUiThread(Action action) {

      if (_UiThreadInvoker == null || _UiThreadInvoker.IsDisposed) {
        return false;
      }

      if (_UiThreadInvoker.InvokeRequired) {
        _UiThreadInvoker.Invoke(action);
      }
      else {
        action.Invoke();
      }

      return true;
    }

    #endregion

  }

}
