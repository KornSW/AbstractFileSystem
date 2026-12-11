using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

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
    private const string _ResourceIconPrefix = "res:";

    // format: 'shell:<iconIndex>,<overlayIndex>|<fallbackIconKey>'
    private const string _NativeShellIconPrefix = "shell:";
    private const char _NativeShellIconFallbackSeparator = '|';

    // icon resources of the Windows shell (positive values = index, negative values = resource id)
    private const string _Shell32 = @"%SystemRoot%\System32\shell32.dll";
    private const string _ImageRes = @"%SystemRoot%\System32\imageres.dll";
    private const string _DefaultFolderIcon = _Shell32 + ",3";
    private const string _SystemDriveIcon = _ImageRes + ",-36";
    private const string _RemovableDriveIcon = _Shell32 + ",7";
    private const string _FixedDriveIcon = _Shell32 + ",8";
    private const string _NetworkDriveIcon = _Shell32 + ",9";
    private const string _CdRomDriveIcon = _Shell32 + ",11";
    private const string _RamDriveIcon = _Shell32 + ",12";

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

      // only an interactive desktop (with UI thread) has a user in front of the default browser
      hostInfo.SupportsOpenExternalUrl = (_UiThreadInvoker != null);

    }

    #region " Icons "

    /// <summary>
    /// Returns the icon key of an item. If the native Windows shell is available, the key represents exactly
    /// the icon of the Windows Explorer (incl. overlays like the OneDrive sync state) and additionally contains
    /// the managed icon key as fallback.
    /// </summary>
    public override string GetIconKey(AfsShellItem item) {

      string managedIconKey = this.GetManagedIconKey(item);

      int iconIndex;
      int overlayIndex;
      if (AfsWindowsNativeShellIcons.TryGetSystemIconIndex(item.LocalPath, out iconIndex, out overlayIndex)) {
        return _NativeShellIconPrefix + iconIndex + "," + overlayIndex + _NativeShellIconFallbackSeparator + managedIconKey;
      }

      return managedIconKey;
    }

    /// <summary>
    /// Returns an icon key per extension or (for EXE/ICO/LNK files) per file.
    /// Directories are getting the original shell icon (drive icons, folders with a custom icon like OneDrive or the default folder icon).
    /// </summary>
    private string GetManagedIconKey(AfsShellItem item) {

      if (item.IsDirectory) {
        return _ResourceIconPrefix + this.GetDirectoryIconResource(item.LocalPath);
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

      byte[] png;

      if (iconKey.StartsWith(_NativeShellIconPrefix, StringComparison.Ordinal)) {
        png = this.LoadNativeShellIconPng(iconKey, sizePx);
      }
      else {
        png = this.LoadManagedIconPng(iconKey, sizePx);
      }

      lock (_IconCache) {
        _IconCache[cacheKey] = png;
      }

      return png;
    }

    /// <summary>
    /// Renders the native shell icon or (if this fails) the managed fallback icon.
    /// </summary>
    private byte[] LoadNativeShellIconPng(string iconKey, int sizePx) {

      string nativePart = iconKey.Substring(_NativeShellIconPrefix.Length);
      string fallbackIconKey = string.Empty;

      int separatorIndex = nativePart.IndexOf(_NativeShellIconFallbackSeparator);
      if (separatorIndex >= 0) {
        fallbackIconKey = nativePart.Substring(separatorIndex + 1);
        nativePart = nativePart.Substring(0, separatorIndex);
      }

      string[] indices = nativePart.Split(',');
      int iconIndex = -1;
      int overlayIndex = 0;

      if (indices.Length == 2 && int.TryParse(indices[0], out iconIndex) && int.TryParse(indices[1], out overlayIndex)) {

        using (Bitmap bitmap = AfsWindowsNativeShellIcons.TryGetSystemIcon(iconIndex, overlayIndex, sizePx)) {
          if (bitmap != null) {
            return this.ConvertBitmapToPng(bitmap, sizePx);
          }
        }

      }

      if (string.IsNullOrEmpty(fallbackIconKey)) {
        return null;
      }

      return this.LoadManagedIconPng(fallbackIconKey, sizePx);
    }

    private byte[] LoadManagedIconPng(string iconKey, int sizePx) {

      string sourceFile = null;

      if (iconKey.StartsWith(_FileIconPrefix, StringComparison.Ordinal)) {
        sourceFile = iconKey.Substring(_FileIconPrefix.Length);
      }
      else if (iconKey.StartsWith(_ExtensionIconPrefix, StringComparison.Ordinal)) {
        sourceFile = this.GetIconSampleFile(iconKey.Substring(_ExtensionIconPrefix.Length));
      }

      if (iconKey.StartsWith(_ResourceIconPrefix, StringComparison.Ordinal)) {
        return this.ExtractResourceIconAsPng(iconKey.Substring(_ResourceIconPrefix.Length), sizePx);
      }

      if (sourceFile != null && File.Exists(sourceFile)) {
        return this.ExtractIconAsPng(sourceFile, sizePx);
      }

      return null;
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
        return this.ConvertIconToPng(icon, sizePx);
      }

    }

    /// <summary>
    /// Extracts an icon from a resource location in the format 'path,index' (negative index = resource id).
    /// </summary>
    private byte[] ExtractResourceIconAsPng(string iconResource, int sizePx) {

      string fileName;
      int index;
      if (!TryParseIconResource(iconResource, out fileName, out index) || !File.Exists(fileName)) {
        return null;
      }

      Icon icon;
      try {
        icon = Icon.ExtractIcon(fileName, index, sizePx);
      }
      catch (ArgumentException) {
        return null;
      }
      catch (IOException) {
        return null;
      }

      if (icon == null) {
        return null;
      }

      using (icon) {
        return this.ConvertIconToPng(icon, sizePx);
      }

    }

    private byte[] ConvertIconToPng(Icon icon, int sizePx) {

      using (Bitmap source = icon.ToBitmap()) {
        return this.ConvertBitmapToPng(source, sizePx);
      }

    }

    private byte[] ConvertBitmapToPng(Bitmap source, int sizePx) {

      // icons are only scaled down, never up: the UI recognizes low-resolution icons by their
      // natural size and shows them unscaled (on top of a large generic symbol) instead of blurred
      int targetSize = Math.Min(sizePx, Math.Max(source.Width, source.Height));
      if (targetSize < 1) {
        targetSize = sizePx;
      }

      using (Bitmap scaled = new Bitmap(targetSize, targetSize, PixelFormat.Format32bppArgb)) {

        using (Graphics graphics = Graphics.FromImage(scaled)) {
          graphics.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
          graphics.DrawImage(source, 0, 0, targetSize, targetSize);
        }

        using (MemoryStream stream = new MemoryStream()) {
          scaled.Save(stream, ImageFormat.Png);
          return stream.ToArray();
        }

      }

    }

    /// <summary>
    /// Determines the icon resource ('path,index') of a directory like the Windows Explorer does:
    /// drive roots are getting a drive icon, folders with a 'desktop.ini' (e.g. OneDrive, Downloads, ...)
    /// are getting their custom icon, all other folders the default folder icon.
    /// </summary>
    private string GetDirectoryIconResource(string localPath) {

      if (string.IsNullOrEmpty(localPath)) {
        return Environment.ExpandEnvironmentVariables(this.GetDefaultFolderIcon());
      }

      string driveIcon = this.GetDriveIconResource(localPath);
      if (driveIcon != null) {
        return Environment.ExpandEnvironmentVariables(driveIcon);
      }

      string customIcon = this.GetDesktopIniIconResource(localPath);
      if (customIcon != null) {
        return customIcon;
      }

      return Environment.ExpandEnvironmentVariables(this.GetDefaultFolderIcon());
    }

    /// <summary>
    /// Returns the drive icon resource, if the given path is the root of a drive (otherwise null).
    /// </summary>
    private string GetDriveIconResource(string localPath) {

      string fullPath;
      try {
        fullPath = Path.GetFullPath(localPath);
      }
      catch (ArgumentException) {
        return null;
      }
      catch (NotSupportedException) {
        return null;
      }

      string root = Path.GetPathRoot(fullPath);
      if (string.IsNullOrEmpty(root) || !string.Equals(fullPath.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) {
        return null;
      }

      // UNC share root
      if (root.StartsWith(@"\\", StringComparison.Ordinal)) {
        return _NetworkDriveIcon;
      }

      string systemRoot = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
      if (string.Equals(root, systemRoot, StringComparison.OrdinalIgnoreCase)) {
        return _SystemDriveIcon;
      }

      DriveType driveType;
      try {
        driveType = new DriveInfo(root).DriveType;
      }
      catch (ArgumentException) {
        return _FixedDriveIcon;
      }

      switch (driveType) {
        case DriveType.Removable:
          return _RemovableDriveIcon;
        case DriveType.Network:
          return _NetworkDriveIcon;
        case DriveType.CDRom:
          return _CdRomDriveIcon;
        case DriveType.Ram:
          return _RamDriveIcon;
        default:
          return _FixedDriveIcon;
      }

    }

    /// <summary>
    /// Reads the custom folder icon from the '[.ShellClassInfo]' section of the 'desktop.ini' (null, if there is none).
    /// </summary>
    private string GetDesktopIniIconResource(string directory) {

      string desktopIni = Path.Combine(directory, "desktop.ini");

      string[] lines;
      try {
        if (!File.Exists(desktopIni)) {
          return null;
        }
        lines = File.ReadAllLines(desktopIni);
      }
      catch (IOException) {
        return null;
      }
      catch (UnauthorizedAccessException) {
        return null;
      }

      bool inShellClassInfo = false;
      string iconResource = null;
      string iconFile = null;
      string iconIndex = "0";

      foreach (string rawLine in lines) {

        string line = rawLine.Trim();

        if (line.StartsWith("[", StringComparison.Ordinal)) {
          inShellClassInfo = string.Equals(line, "[.ShellClassInfo]", StringComparison.OrdinalIgnoreCase);
          continue;
        }

        int separatorIndex = line.IndexOf('=');
        if (!inShellClassInfo || separatorIndex <= 0) {
          continue;
        }

        string name = line.Substring(0, separatorIndex).Trim();
        string value = line.Substring(separatorIndex + 1).Trim();

        if (string.Equals(name, "IconResource", StringComparison.OrdinalIgnoreCase)) {
          iconResource = value;
        }
        else if (string.Equals(name, "IconFile", StringComparison.OrdinalIgnoreCase)) {
          iconFile = value;
        }
        else if (string.Equals(name, "IconIndex", StringComparison.OrdinalIgnoreCase)) {
          iconIndex = value;
        }

      }

      if (string.IsNullOrEmpty(iconResource)) {
        if (string.IsNullOrEmpty(iconFile)) {
          return null;
        }
        iconResource = iconFile + "," + iconIndex;
      }

      string fileName;
      int index;
      if (!TryParseIconResource(iconResource, out fileName, out index)) {
        return null;
      }

      // relative icon files are located within the folder itself
      if (!Path.IsPathRooted(fileName)) {
        fileName = Path.Combine(directory, fileName);
      }

      if (!File.Exists(fileName)) {
        return null;
      }

      return fileName + "," + index;
    }

    /// <summary>
    /// Returns the default folder icon as registered within the Windows shell.
    /// </summary>
    private string GetDefaultFolderIcon() {

      using (RegistryKey key = Registry.ClassesRoot.OpenSubKey(@"Folder\DefaultIcon")) {

        if (key != null) {
          string value = key.GetValue(null) as string;
          if (!string.IsNullOrEmpty(value)) {
            return value;
          }
        }

      }

      return _DefaultFolderIcon;
    }

    /// <summary>
    /// Parses an icon resource location like '%SystemRoot%\System32\imageres.dll,-36' (the index is optional).
    /// </summary>
    private static bool TryParseIconResource(string iconResource, out string fileName, out int index) {

      fileName = null;
      index = 0;

      if (string.IsNullOrWhiteSpace(iconResource)) {
        return false;
      }

      string path = iconResource.Trim();
      int commaIndex = path.LastIndexOf(',');
      if (commaIndex > 0) {
        int parsedIndex;
        if (int.TryParse(path.Substring(commaIndex + 1).Trim(), out parsedIndex)) {
          index = parsedIndex;
          path = path.Substring(0, commaIndex);
        }
      }

      fileName = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));

      return (fileName.Length > 0);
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
    /// Opens the URL in the default browser (only for interactive desktop hosts).
    /// </summary>
    public override bool TryOpenExternalUrl(string url) {

      Uri uri;
      if (_UiThreadInvoker == null || !Uri.TryCreate(url, UriKind.Absolute, out uri)) {
        return false;
      }

      if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) {
        return false;
      }

      ProcessStartInfo startInfo = new ProcessStartInfo(uri.AbsoluteUri);
      startInfo.UseShellExecute = true;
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
