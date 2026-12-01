using System.Collections.Generic;
using System.Linq;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Resolved location of a virtual path.
  /// </summary>
  internal class AfsResolvedLocation {

    private string _VirtualPath;
    private AfsMount _Mount;
    private string _RelativePath;

    public AfsResolvedLocation(string virtualPath, AfsMount mount, string relativePath) {
      _VirtualPath = virtualPath;
      _Mount = mount;
      _RelativePath = relativePath;
    }

    public string VirtualPath {
      get {
        return _VirtualPath;
      }
    }

    /// <summary>
    /// null for purely virtual directories.
    /// </summary>
    public AfsMount Mount {
      get {
        return _Mount;
      }
    }

    /// <summary>
    /// The path within the repository ('/' = root of the mount).
    /// </summary>
    public string RelativePath {
      get {
        return _RelativePath;
      }
    }

  }

  /// <summary>
  /// Default implementation of IAfsExplorerService (operates on the mount tree of the current profile).
  /// </summary>
  public class AfsExplorerService : IAfsExplorerService {

    private AfsExplorerSessionManager _SessionManager;
    private IAfsExplorerApplicationHost _ApplicationHost;
    private IAfsShellConvenienceProvider _ShellProvider;

    public AfsExplorerService(
      AfsExplorerSessionManager sessionManager,
      IAfsExplorerApplicationHost applicationHost,
      IAfsShellConvenienceProvider shellProvider
    ) {
      _SessionManager = sessionManager;
      _ApplicationHost = applicationHost;
      _ShellProvider = shellProvider;
    }

    private AfsMountTree MountTree {
      get {
        return _SessionManager.GetCurrentMountTree();
      }
    }

    #region " Host Info "

    /// <summary>
    /// Returns information about the host and its capabilities.
    /// </summary>
    public AfsExplorerHostInfo GetHostInfo() {

      AfsExplorerHostInfo hostInfo = new AfsExplorerHostInfo();
      hostInfo.HostKind = _ApplicationHost.HostKind;
      hostInfo.HostDisplayName = _ApplicationHost.HostDisplayName;
      hostInfo.CanConfigureMounts = _ApplicationHost.AllowMountConfiguration;
      hostInfo.ProfileId = _SessionManager.GetCurrentProfileId();
      hostInfo.ShellProviderName = _ShellProvider.ProviderName;
      hostInfo.MaxUploadChunkBytes = AfsContentTransfer.ChunkSize;

      _ShellProvider.ApplyCapabilities(hostInfo);

      return hostInfo;
    }

    #endregion

    #region " Listing / Search "

    /// <summary>
    /// Lists all directories and files of a directory (directories first, sorted by name).
    /// </summary>
    public AfsExplorerEntry[] ListDirectory(string path) {

      return this.ListDirectoryInternal(path, true, false);
    }

    /// <summary>
    /// Lists all directories and files of a directory without loading expensive details
    /// (they can be loaded afterwards in bulk via 'LoadEntryDetails').
    /// </summary>
    public AfsExplorerEntry[] ListDirectoryQuick(string path) {

      return this.ListDirectoryInternal(path, true, true);
    }

    /// <summary>
    /// Lists the sub directories of a directory.
    /// </summary>
    public AfsExplorerEntry[] ListSubDirectories(string path) {

      return this.ListDirectoryInternal(path, false, false);
    }

    /// <summary>
    /// Loads the details of the given files and directories in bulk (grouped per mount).
    /// </summary>
    public AfsExplorerEntry[] LoadEntryDetails(string[] filePaths, string[] directoryPaths) {

      List<AfsExplorerEntry> result = new List<AfsExplorerEntry>();

      if (filePaths != null && filePaths.Length > 0) {
        result.AddRange(this.LoadFileDetails(filePaths));
      }

      if (directoryPaths != null && directoryPaths.Length > 0) {
        result.AddRange(this.LoadDirectoryDetails(directoryPaths));
      }

      return result.ToArray();
    }

    private AfsExplorerEntry[] LoadFileDetails(string[] filePaths) {

      Dictionary<AfsMount, List<AfsResolvedLocation>> locationsPerMount = new Dictionary<AfsMount, List<AfsResolvedLocation>>();

      foreach (string filePath in filePaths) {

        AfsResolvedLocation location = this.TryResolve(filePath);
        if (location == null || location.Mount == null || location.RelativePath == "/") {
          continue;
        }

        List<AfsResolvedLocation> locations;
        if (!locationsPerMount.TryGetValue(location.Mount, out locations)) {
          locations = new List<AfsResolvedLocation>();
          locationsPerMount[location.Mount] = locations;
        }
        locations.Add(location);

      }

      List<AfsExplorerEntry> result = new List<AfsExplorerEntry>();

      foreach (KeyValuePair<AfsMount, List<AfsResolvedLocation>> group in locationsPerMount) {

        string[] virtualDirectories = group.Value.Select((AfsResolvedLocation l) => AfsPathUtil.GetParent(l.VirtualPath)).ToArray();
        string[] fileKeys = group.Value.Select((AfsResolvedLocation l) => l.RelativePath).ToArray();

        try {
          result.AddRange(this.BuildFileEntries(group.Key, virtualDirectories, fileKeys));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException) {
          // unavailable mounts or inaccessible files -> the UI keeps the entries without details
          continue;
        }

      }

      return result.ToArray();
    }

    private AfsExplorerEntry[] LoadDirectoryDetails(string[] directoryPaths) {

      List<AfsExplorerEntry> result = new List<AfsExplorerEntry>();

      foreach (string directoryPath in directoryPaths) {

        AfsResolvedLocation location = this.TryResolve(directoryPath);
        if (location == null) {
          continue;
        }

        AfsExplorerEntry entry = new AfsExplorerEntry();
        entry.Path = location.VirtualPath;
        entry.Name = AfsPathUtil.GetName(location.VirtualPath);
        entry.IsDirectory = true;

        try {

          if (location.Mount == null) {
            entry.IsVirtual = true;
            entry.IsReadOnly = true;
            entry.IconKey = this.GetIconKey(entry, null, "/");
          }
          else if (location.RelativePath == "/") {
            entry.IsMountPoint = true;
            entry.IsReadOnly = location.Mount.IsReadOnly;
            entry.IconKey = this.GetIconKey(entry, this.GetRepositoryForIcons(location.Mount), "/");
          }
          else {
            entry.IsReadOnly = location.Mount.IsReadOnly;
            entry.IconKey = this.GetIconKey(entry, location.Mount.Repository, location.RelativePath);
          }

        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException) {
          // unavailable mounts or inaccessible directories -> the UI keeps its generic icon
          continue;
        }

        result.Add(entry);

      }

      return result.ToArray();
    }

    private AfsResolvedLocation TryResolve(string path) {

      try {
        return this.Resolve(path);
      }
      catch (Exception ex) when (ex is FileNotFoundException || ex is ArgumentException) {
        // vanished or invalid paths are simply omitted from bulk results
        return null;
      }

    }

    private AfsExplorerEntry[] ListDirectoryInternal(string path, bool includeFiles, bool quick) {

      string normalizedPath = AfsPathUtil.Normalize(path);
      AfsMountTree mountTree = this.MountTree;

      Dictionary<string, AfsExplorerEntry> directories = new Dictionary<string, AfsExplorerEntry>(StringComparer.OrdinalIgnoreCase);
      List<AfsExplorerEntry> files = new List<AfsExplorerEntry>();

      // 1) directories, which are coming from mount paths
      Dictionary<string, AfsMount> mountChildren = mountTree.GetMountDerivedChildren(normalizedPath);
      foreach (KeyValuePair<string, AfsMount> mountChild in mountChildren) {

        AfsExplorerEntry entry = new AfsExplorerEntry();
        entry.Name = mountChild.Key;
        entry.Path = AfsPathUtil.Combine(normalizedPath, mountChild.Key);
        entry.IsDirectory = true;
        entry.IsMountPoint = (mountChild.Value != null);
        entry.IsVirtual = (mountChild.Value == null);
        entry.IsReadOnly = (mountChild.Value == null || mountChild.Value.IsReadOnly);

        if (quick) {
          entry.DetailsPending = true;
        }
        else {
          entry.IconKey = this.GetIconKey(entry, this.GetRepositoryForIcons(mountChild.Value), "/");
        }

        directories[entry.Name] = entry;

      }

      // 2) content of the repository (if the path is located within a mount)
      AfsMount mount;
      string relativePath;
      if (mountTree.TryResolve(normalizedPath, out mount, out relativePath)) {

        IAfsRepository repository = mount.Repository;

        foreach (string subDirectoryKey in this.GetSubDirectoryKeys(mount, relativePath)) {

          string name = AfsPathUtil.GetName(subDirectoryKey);
          if (string.IsNullOrEmpty(name) || directories.ContainsKey(name)) {
            continue;
          }

          AfsExplorerEntry entry = new AfsExplorerEntry();
          entry.Name = name;
          entry.Path = AfsPathUtil.Combine(normalizedPath, name);
          entry.IsDirectory = true;
          entry.IsReadOnly = mount.IsReadOnly;

          if (quick) {
            entry.DetailsPending = true;
          }
          else {
            entry.IconKey = this.GetIconKey(entry, repository, subDirectoryKey);
          }

          directories[name] = entry;

        }

        if (includeFiles) {

          string[] fileKeys = this.GetFileKeys(mount, relativePath);

          if (quick) {
            files.AddRange(this.BuildQuickFileEntries(mount, normalizedPath, fileKeys));
          }
          else {
            string[] virtualDirectories = Enumerable.Repeat(normalizedPath, fileKeys.Length).ToArray();
            files.AddRange(this.BuildFileEntries(mount, virtualDirectories, fileKeys));
          }

        }

      }
      else if (!mountTree.IsVirtualDirectory(normalizedPath)) {
        throw new DirectoryNotFoundException("The directory '" + normalizedPath + "' does not exist.");
      }

      List<AfsExplorerEntry> result = new List<AfsExplorerEntry>();
      result.AddRange(directories.Values.OrderBy((AfsExplorerEntry e) => e.Name, StringComparer.OrdinalIgnoreCase));
      result.AddRange(files.OrderBy((AfsExplorerEntry e) => e.Name, StringComparer.OrdinalIgnoreCase));

      return result.ToArray();
    }

    /// <summary>
    /// Searches recursively for files with matching names.
    /// </summary>
    public AfsExplorerEntry[] Search(string path, string namePattern, int limit) {

      if (limit <= 0) {
        limit = 500;
      }

      string normalizedPath = AfsPathUtil.Normalize(path);
      Text.RegularExpressions.Regex matcher = AfsPathUtil.CreateNameMatcher(namePattern);
      List<AfsExplorerEntry> result = new List<AfsExplorerEntry>();

      this.SearchRecursive(normalizedPath, matcher, limit, result, 0);

      return result.ToArray();
    }

    private void SearchRecursive(string directoryPath, Text.RegularExpressions.Regex matcher, int limit, List<AfsExplorerEntry> result, int depth) {

      if (result.Count >= limit || depth > 64) {
        return;
      }

      AfsExplorerEntry[] entries;
      try {
        entries = this.ListDirectoryInternal(directoryPath, true, false);
      }
      catch (Exception) {
        // unavailable mounts or inaccessible directories are skipped during search
        return;
      }

      foreach (AfsExplorerEntry entry in entries) {

        if (result.Count >= limit) {
          return;
        }

        if (matcher.IsMatch(entry.Name)) {
          result.Add(entry);
        }

      }

      foreach (AfsExplorerEntry entry in entries) {

        if (entry.IsDirectory) {
          this.SearchRecursive(entry.Path, matcher, limit, result, depth + 1);
        }

      }

    }

    #endregion

    #region " Modifications "

    /// <summary>
    /// Creates a new directory.
    /// </summary>
    public AfsExplorerOperationResult CreateDirectory(string parentPath, string name) {

      AfsExplorerOperationResultBuilder result = new AfsExplorerOperationResultBuilder();

      try {

        AfsPathUtil.ValidateName(name);
        string newPath = AfsPathUtil.Combine(parentPath, name);
        AfsResolvedLocation location = this.ResolveWritable(newPath);

        if (this.DirectoryExists(location) || this.FileExists(location)) {
          throw new IOException("An item named '" + name + "' already exists.");
        }

        if (!location.Mount.Repository.TryAddToValueRange(AfsWellknownAttributeNames.Directory, location.RelativePath)) {
          throw new IOException("The repository does not support creating directories.");
        }

        result.AddSuccess(location.VirtualPath);

      }
      catch (Exception ex) {
        result.AddError(name, ex);
      }

      return result.Build();
    }

    /// <summary>
    /// Renames a file or directory.
    /// </summary>
    public AfsExplorerOperationResult Rename(string path, string newName) {

      AfsExplorerOperationResultBuilder result = new AfsExplorerOperationResultBuilder();

      try {

        AfsPathUtil.ValidateName(newName);
        string sourcePath = AfsPathUtil.Normalize(path);
        string targetPath = AfsPathUtil.Combine(AfsPathUtil.GetParent(sourcePath), newName);

        this.TransferItem(sourcePath, targetPath, true);
        result.AddSuccess(targetPath);

      }
      catch (Exception ex) {
        result.AddError(AfsPathUtil.GetNameUnchecked(path), ex);
      }

      return result.Build();
    }

    /// <summary>
    /// Moves items into a target directory.
    /// </summary>
    public AfsExplorerOperationResult Move(string[] sourcePaths, string targetDirectory) {

      return this.TransferItems(sourcePaths, targetDirectory, true);
    }

    /// <summary>
    /// Copies items into a target directory.
    /// </summary>
    public AfsExplorerOperationResult Copy(string[] sourcePaths, string targetDirectory) {

      return this.TransferItems(sourcePaths, targetDirectory, false);
    }

    private AfsExplorerOperationResult TransferItems(string[] sourcePaths, string targetDirectory, bool move) {

      AfsExplorerOperationResultBuilder result = new AfsExplorerOperationResultBuilder();
      string normalizedTargetDirectory = AfsPathUtil.Normalize(targetDirectory);

      if (sourcePaths == null) {
        sourcePaths = new string[0];
      }

      foreach (string sourcePath in sourcePaths) {

        try {

          string normalizedSourcePath = AfsPathUtil.Normalize(sourcePath);
          string name = AfsPathUtil.GetName(normalizedSourcePath);

          if (AfsPathUtil.IsSameOrBelow(normalizedTargetDirectory, normalizedSourcePath)) {
            throw new InvalidOperationException("An item cannot be moved or copied into itself.");
          }

          string targetPath = AfsPathUtil.Combine(normalizedTargetDirectory, name);

          // copying into the same directory -> create 'name - Copy.ext'
          if (!move && string.Equals(targetPath, normalizedSourcePath, StringComparison.OrdinalIgnoreCase)) {
            targetPath = this.GetFreeCopyPath(normalizedTargetDirectory, name);
          }
          else if (move && string.Equals(targetPath, normalizedSourcePath, StringComparison.OrdinalIgnoreCase)) {
            continue;
          }

          this.TransferItem(normalizedSourcePath, targetPath, move);
          result.AddSuccess(targetPath);

        }
        catch (Exception ex) {
          result.AddError(AfsPathUtil.GetNameUnchecked(sourcePath), ex);
        }

      }

      return result.Build();
    }

    /// <summary>
    /// Deletes files and directories (recursively).
    /// </summary>
    public AfsExplorerOperationResult Delete(string[] paths) {

      AfsExplorerOperationResultBuilder result = new AfsExplorerOperationResultBuilder();

      if (paths == null) {
        paths = new string[0];
      }

      foreach (string path in paths) {

        try {

          AfsResolvedLocation location = this.ResolveWritable(path);

          if (location.RelativePath == "/") {
            throw new InvalidOperationException("The root of a mount cannot be deleted (remove the mount instead).");
          }

          if (this.FileExists(location)) {
            this.DeleteFile(location.Mount, location.RelativePath);
          }
          else if (this.DirectoryExists(location)) {
            this.DeleteDirectoryRecursive(location.Mount, location.RelativePath);
          }
          else {
            throw new FileNotFoundException("The item does not exist.");
          }

          result.AddSuccess(location.VirtualPath);

        }
        catch (Exception ex) {
          result.AddError(AfsPathUtil.GetNameUnchecked(path), ex);
        }

      }

      return result.Build();
    }

    #endregion

    #region " Shell Convenience "

    /// <summary>
    /// Returns additional context menu items provided by the shell provider.
    /// </summary>
    public AfsExplorerMenuItem[] GetContextMenuItems(string[] paths) {

      AfsShellItem[] items = this.CreateShellItems(paths);
      AfsExplorerMenuItem[] menuItems = _ShellProvider.GetContextMenuItems(items);
      if (menuItems == null) {
        return new AfsExplorerMenuItem[0];
      }

      return menuItems;
    }

    /// <summary>
    /// Executes a command of the shell provider.
    /// </summary>
    public AfsExplorerOperationResult ExecuteCommand(string commandId, string[] paths) {

      AfsExplorerOperationResultBuilder result = new AfsExplorerOperationResultBuilder();

      try {

        AfsShellItem[] items = this.CreateShellItems(paths, true);
        if (_ShellProvider.TryExecuteCommand(commandId, items)) {
          result.AddSuccess(string.Empty);
          result.SetAction(AfsExplorerOperationResultBuilder.ActionHandled);
        }
        else {
          result.AddError(commandId, new NotSupportedException("The command is not supported."));
        }

      }
      catch (Exception ex) {
        result.AddError(commandId, ex);
      }

      return result.Build();
    }

    /// <summary>
    /// Opens a file natively (if supported), otherwise the UI is instructed to download it.
    /// </summary>
    public AfsExplorerOperationResult Open(string path) {

      AfsExplorerOperationResultBuilder result = new AfsExplorerOperationResultBuilder();

      try {

        AfsShellItem[] items = this.CreateShellItems(new string[] { path }, true);
        if (_ShellProvider.TryOpen(items[0])) {
          result.SetAction(AfsExplorerOperationResultBuilder.ActionHandled);
        }
        else {
          result.SetAction(AfsExplorerOperationResultBuilder.ActionDownload);
        }
        result.AddSuccess(items[0].VirtualPath);

      }
      catch (Exception ex) {
        result.AddError(AfsPathUtil.GetNameUnchecked(path), ex);
      }

      return result.Build();
    }

    /// <summary>
    /// Reveals the item within the explorer of the operating system.
    /// </summary>
    public AfsExplorerOperationResult RevealInOsExplorer(string path) {

      return this.InvokeShell(new string[] { path }, (AfsShellItem[] items) => _ShellProvider.TryRevealInOsExplorer(items[0]));
    }

    /// <summary>
    /// Starts a native drag-out operation.
    /// </summary>
    public AfsExplorerOperationResult BeginNativeDragOut(string[] paths) {

      return this.InvokeShell(paths, (AfsShellItem[] items) => _ShellProvider.TryBeginDragOut(items));
    }

    /// <summary>
    /// Copies the items into the clipboard of the operating system.
    /// </summary>
    public AfsExplorerOperationResult CopyToOsClipboard(string[] paths) {

      return this.InvokeShell(paths, (AfsShellItem[] items) => _ShellProvider.TryCopyToClipboard(items));
    }

    private AfsExplorerOperationResult InvokeShell(string[] paths, Func<AfsShellItem[], bool> operation) {

      AfsExplorerOperationResultBuilder result = new AfsExplorerOperationResultBuilder();

      try {

        AfsShellItem[] items = this.CreateShellItems(paths, true);
        if (items.Length == 0) {
          throw new ArgumentException("No items were given.");
        }

        if (operation.Invoke(items)) {
          result.AddSuccess(string.Empty);
          result.SetAction(AfsExplorerOperationResultBuilder.ActionHandled);
        }
        else {
          result.AddError(string.Empty, new NotSupportedException("This operation is not supported by the current host."));
        }

      }
      catch (Exception ex) {
        result.AddError(string.Empty, ex);
      }

      return result.Build();
    }

    /// <summary>
    /// Creates the items, which are passed to the shell provider (incl. local paths, if available).
    /// </summary>
    internal AfsShellItem[] CreateShellItems(string[] paths) {

      return this.CreateShellItems(paths, false);
    }

    /// <summary>
    /// Creates the shell items. When 'exportNonLocalFiles' is true and the shell provider requires local paths,
    /// files of non-local repositories are exported into a temporary directory.
    /// </summary>
    internal AfsShellItem[] CreateShellItems(string[] paths, bool exportNonLocalFiles) {

      AfsShellItem[] items = this.CreateShellItemsInternal(paths);

      if (exportNonLocalFiles && _ShellProvider.RequiresLocalPaths) {

        foreach (AfsShellItem item in items) {

          if (string.IsNullOrEmpty(item.LocalPath) && !item.IsDirectory && item.Repository != null) {
            item.LocalPath = this.ExportToTempFile(item);
          }

        }

      }

      return items;
    }

    private string ExportToTempFile(AfsShellItem item) {

      string exportDirectory = Path.Combine(Path.GetTempPath(), "AfsExplorer", Guid.NewGuid().ToString("N"));
      Directory.CreateDirectory(exportDirectory);

      string localPath = Path.Combine(exportDirectory, item.Name);
      using (FileStream stream = new FileStream(localPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
        AfsContentTransfer.ReadFileToStream(item.Repository, item.FileKey, stream);
      }

      return localPath;
    }

    private AfsShellItem[] CreateShellItemsInternal(string[] paths) {

      if (paths == null) {
        return new AfsShellItem[0];
      }

      List<AfsShellItem> items = new List<AfsShellItem>();

      foreach (string path in paths) {

        AfsResolvedLocation location = this.Resolve(path);

        AfsShellItem item = new AfsShellItem();
        item.VirtualPath = location.VirtualPath;
        item.Name = AfsPathUtil.GetName(location.VirtualPath);

        if (location.Mount == null) {
          item.IsDirectory = true;
        }
        else {

          item.Repository = location.Mount.Repository;
          item.FileKey = location.RelativePath;
          item.IsDirectory = !this.FileExists(location);

          IAfsLocalPathResolver resolver = item.Repository as IAfsLocalPathResolver;
          string localPath;
          if (resolver != null && resolver.TryResolveLocalPath(location.RelativePath, out localPath)) {
            item.LocalPath = localPath;
          }

        }

        items.Add(item);

      }

      return items.ToArray();
    }

    /// <summary>
    /// Returns the repository of a mount (only if the shell provider needs local paths and the mount is available).
    /// </summary>
    private IAfsRepository GetRepositoryForIcons(AfsMount mount) {

      if (mount == null || !_ShellProvider.RequiresLocalPaths) {
        return null;
      }

      try {
        return mount.Repository;
      }
      catch (InvalidOperationException) {
        // unavailable mount -> the UI will use its generic icon
        return null;
      }

    }

    private string GetIconKey(AfsExplorerEntry entry, IAfsRepository repository, string fileKey) {

      AfsShellItem item = new AfsShellItem();
      item.VirtualPath = entry.Path;
      item.Name = entry.Name;
      item.IsDirectory = entry.IsDirectory;
      item.Repository = repository;

      if (repository != null) {

        item.FileKey = fileKey;

        IAfsLocalPathResolver resolver = repository as IAfsLocalPathResolver;
        string localPath;
        if (resolver != null && resolver.TryResolveLocalPath(fileKey, out localPath)) {
          item.LocalPath = localPath;
        }

      }

      string iconKey = _ShellProvider.GetIconKey(item);
      if (iconKey == null) {
        return string.Empty;
      }

      return iconKey;
    }

    #endregion

    #region " Content (used by the HTTP endpoints) "

    /// <summary>
    /// Opens the repository and file key of a file (for downloads).
    /// </summary>
    public void ResolveFile(string path, out IAfsRepository repository, out string fileKey) {

      AfsResolvedLocation location = this.Resolve(path);
      if (location.Mount == null || !this.FileExists(location)) {
        throw new FileNotFoundException("The file '" + path + "' does not exist.");
      }

      repository = location.Mount.Repository;
      fileKey = location.RelativePath;
    }

    /// <summary>
    /// Uploads a file (overwrites an existing file, if 'overwrite' is true).
    /// </summary>
    public string UploadFile(string directoryPath, string fileName, string contentType, Stream content, bool overwrite) {

      AfsPathUtil.ValidateName(fileName);
      string targetPath = AfsPathUtil.Combine(directoryPath, fileName);
      AfsResolvedLocation location = this.ResolveWritable(targetPath);
      IAfsRepository repository = location.Mount.Repository;

      if (string.IsNullOrWhiteSpace(contentType)) {
        contentType = AfsMimeTypes.GetMimeTypeByFileName(fileName);
      }

      string pushOtp;
      if (this.FileExists(location)) {

        if (!overwrite) {
          throw new IOException("The file '" + fileName + "' already exists.");
        }
        if (!repository.TryBeginOverwriteFile(location.RelativePath, contentType, out pushOtp)) {
          throw new IOException("The file '" + fileName + "' could not be overwritten.");
        }

      }
      else {

        Dictionary<string, string> attributes = this.BuildCreationAttributes(location.Mount, location.RelativePath);
        string intendedFileKey;
        if (!repository.TryBeginCreateNewFile(attributes, contentType, out pushOtp, out intendedFileKey)) {
          throw new IOException("The file '" + fileName + "' could not be created.");
        }

      }

      AfsContentTransfer.WriteStreamToFile(repository, pushOtp, content);

      return location.VirtualPath;
    }

    #endregion

    #region " Internal Helpers "

    internal AfsResolvedLocation Resolve(string path) {

      string normalizedPath = AfsPathUtil.Normalize(path);
      AfsMountTree mountTree = this.MountTree;

      AfsMount mount;
      string relativePath;
      if (mountTree.TryResolve(normalizedPath, out mount, out relativePath)) {
        return new AfsResolvedLocation(normalizedPath, mount, relativePath);
      }

      if (mountTree.IsVirtualDirectory(normalizedPath)) {
        return new AfsResolvedLocation(normalizedPath, null, null);
      }

      throw new FileNotFoundException("The path '" + normalizedPath + "' does not exist.");
    }

    private AfsResolvedLocation ResolveWritable(string path) {

      string normalizedPath = AfsPathUtil.Normalize(path);
      AfsMount mount;
      string relativePath;

      if (!this.MountTree.TryResolve(normalizedPath, out mount, out relativePath)) {
        throw new InvalidOperationException("The location '" + normalizedPath + "' is virtual (not part of any mounted repository).");
      }
      if (mount.IsReadOnly) {
        throw new UnauthorizedAccessException("The mount '" + mount.MountPath + "' is read-only.");
      }

      return new AfsResolvedLocation(normalizedPath, mount, relativePath);
    }

    private bool IsHierarchical(AfsMount mount) {

      AfsAttributeDescriptor[] descriptors = mount.Repository.GetAvailableAttributes();
      if (descriptors == null) {
        return false;
      }

      return descriptors.Any((AfsAttributeDescriptor d) => d.AttributeName == AfsWellknownAttributeNames.Directory);
    }

    private string[] GetSubDirectoryKeys(AfsMount mount, string relativeDirectory) {

      if (!this.IsHierarchical(mount)) {
        return new string[0];
      }

      string filter;
      if (relativeDirectory == "/") {
        filter = "/*";
      }
      else {
        filter = relativeDirectory + "/*";
      }

      bool isReadOnly;
      string[] keys = mount.Repository.GetValueRange(AfsWellknownAttributeNames.Directory, filter, out isReadOnly);
      if (keys == null) {
        return new string[0];
      }

      return keys.Where(
        (string k) => string.Equals(AfsPathUtil.GetParent(k), relativeDirectory, StringComparison.OrdinalIgnoreCase)
      ).ToArray();
    }

    private string[] GetFileKeys(AfsMount mount, string relativeDirectory) {

      IAfsRepository repository = mount.Repository;

      if (!this.IsHierarchical(mount)) {

        // flat repositories: all files are shown within the root of the mount
        if (relativeDirectory != "/") {
          return new string[0];
        }

        return repository.ListAllFiles(mount.KeyAttributeName, int.MaxValue, 0) ?? new string[0];
      }

      Dictionary<string, string> filter = new Dictionary<string, string>();
      filter[AfsWellknownAttributeNames.Directory] = relativeDirectory;

      string[] keys = repository.SearchFilesByAttribute(filter, AfsWellknownAttributeNames.FileName, int.MaxValue, 0);
      if (keys == null) {
        return new string[0];
      }

      return keys;
    }

    /// <summary>
    /// Builds file entries containing only name based information (no size, timestamps or native icons).
    /// </summary>
    private AfsExplorerEntry[] BuildQuickFileEntries(AfsMount mount, string virtualDirectory, string[] fileKeys) {

      if (fileKeys.Length == 0) {
        return new AfsExplorerEntry[0];
      }

      string[] names = new string[fileKeys.Length];

      if (mount.KeyAttributeName == AfsWellknownAttributeNames.FileFullName) {

        // the key already contains the name -> no repository roundtrip required
        for (int i = 0; i < fileKeys.Length; i++) {
          names[i] = AfsPathUtil.GetNameUnchecked(fileKeys[i]);
        }

      }
      else {

        string[] attributeNames = new string[] { AfsWellknownAttributeNames.FileName };
        Dictionary<string, string>[] attributeSets = mount.Repository.LoadFileAttributes(fileKeys, attributeNames);

        for (int i = 0; i < fileKeys.Length; i++) {

          string name = string.Empty;
          if (attributeSets != null && i < attributeSets.Length && attributeSets[i] != null) {
            name = this.GetAttribute(attributeSets[i], AfsWellknownAttributeNames.FileName);
          }
          if (string.IsNullOrEmpty(name)) {
            name = AfsPathUtil.GetNameUnchecked(fileKeys[i]);
          }
          names[i] = name;

        }

      }

      AfsExplorerEntry[] entries = new AfsExplorerEntry[fileKeys.Length];

      for (int i = 0; i < fileKeys.Length; i++) {

        AfsExplorerEntry entry = new AfsExplorerEntry();
        entry.Name = names[i];
        entry.Path = AfsPathUtil.Combine(virtualDirectory, names[i]);
        entry.IsDirectory = false;
        entry.IsReadOnly = mount.IsReadOnly;
        entry.MimeType = AfsMimeTypes.GetMimeTypeByFileName(names[i]);
        entry.DetailsPending = true;
        entries[i] = entry;

      }

      return entries;
    }

    private AfsExplorerEntry[] BuildFileEntries(AfsMount mount, string[] virtualDirectories, string[] fileKeys) {

      if (fileKeys.Length == 0) {
        return new AfsExplorerEntry[0];
      }

      string[] attributeNames = new string[] {
        mount.KeyAttributeName,
        AfsWellknownAttributeNames.FileName,
        AfsWellknownAttributeNames.FileSizeBytes,
        AfsWellknownAttributeNames.TimeOfLastWrite,
        AfsWellknownAttributeNames.MimeType
      };

      Dictionary<string, string>[] attributeSets = mount.Repository.LoadFileAttributes(fileKeys, attributeNames.Distinct().ToArray());
      List<AfsExplorerEntry> entries = new List<AfsExplorerEntry>();

      for (int i = 0; i < fileKeys.Length; i++) {

        Dictionary<string, string> attributes = new Dictionary<string, string>();
        if (attributeSets != null && i < attributeSets.Length && attributeSets[i] != null) {
          attributes = attributeSets[i];
        }

        string name = this.GetAttribute(attributes, AfsWellknownAttributeNames.FileName);
        if (string.IsNullOrEmpty(name)) {
          name = AfsPathUtil.GetNameUnchecked(fileKeys[i]);
        }

        AfsExplorerEntry entry = new AfsExplorerEntry();
        entry.Name = name;
        entry.Path = AfsPathUtil.Combine(virtualDirectories[i], name);
        entry.IsDirectory = false;
        entry.IsReadOnly = mount.IsReadOnly;
        entry.TimeOfLastWrite = this.GetAttribute(attributes, AfsWellknownAttributeNames.TimeOfLastWrite);
        entry.MimeType = this.GetAttribute(attributes, AfsWellknownAttributeNames.MimeType);

        if (string.IsNullOrEmpty(entry.MimeType)) {
          entry.MimeType = AfsMimeTypes.GetMimeTypeByFileName(name);
        }

        long sizeBytes;
        if (long.TryParse(this.GetAttribute(attributes, AfsWellknownAttributeNames.FileSizeBytes), out sizeBytes)) {
          entry.SizeBytes = sizeBytes;
        }

        entry.IconKey = this.GetIconKey(entry, mount.Repository, fileKeys[i]);
        entries.Add(entry);

      }

      return entries.ToArray();
    }

    private string GetAttribute(Dictionary<string, string> attributes, string name) {

      string value;
      if (attributes.TryGetValue(name, out value) && value != null) {
        return value;
      }

      return string.Empty;
    }

    private bool FileExists(AfsResolvedLocation location) {

      if (location.Mount == null || location.RelativePath == "/") {
        return false;
      }

      return location.Mount.Repository.CheckFileExists(location.RelativePath);
    }

    private bool DirectoryExists(AfsResolvedLocation location) {

      if (location.Mount == null) {
        return true;
      }
      if (location.RelativePath == "/") {
        return true;
      }
      if (!this.IsHierarchical(location.Mount)) {
        return false;
      }

      string[] siblings = this.GetSubDirectoryKeys(location.Mount, AfsPathUtil.GetParent(location.RelativePath));

      return siblings.Any((string k) => string.Equals(k, location.RelativePath, StringComparison.OrdinalIgnoreCase));
    }

    private Dictionary<string, string> BuildCreationAttributes(AfsMount mount, string relativeFilePath) {

      Dictionary<string, string> attributes = new Dictionary<string, string>();
      attributes[AfsWellknownAttributeNames.Directory] = AfsPathUtil.GetParent(relativeFilePath);
      attributes[AfsWellknownAttributeNames.FileName] = AfsPathUtil.GetName(relativeFilePath);

      if (mount.KeyAttributeName == AfsWellknownAttributeNames.FileFullName) {
        attributes[AfsWellknownAttributeNames.FileFullName] = relativeFilePath;
      }

      return attributes;
    }

    private string GetFreeCopyPath(string directoryPath, string name) {

      string extension = Path.GetExtension(name);
      string baseName = Path.GetFileNameWithoutExtension(name);

      for (int i = 1; i < 1000; i++) {

        string suffix = " - Copy";
        if (i > 1) {
          suffix = " - Copy (" + i + ")";
        }

        string candidatePath = AfsPathUtil.Combine(directoryPath, baseName + suffix + extension);
        AfsResolvedLocation candidate = this.Resolve(directoryPath);
        AfsResolvedLocation candidateLocation = new AfsResolvedLocation(
          candidatePath, candidate.Mount, AfsPathUtil.Combine(candidate.RelativePath ?? "/", baseName + suffix + extension)
        );

        if (candidate.Mount == null || (!this.FileExists(candidateLocation) && !this.DirectoryExists(candidateLocation))) {
          return candidatePath;
        }

      }

      throw new IOException("No free name could be found for the copy of '" + name + "'.");
    }

    /// <summary>
    /// Moves or copies a single file or directory to the given target path.
    /// </summary>
    private void TransferItem(string sourcePath, string targetPath, bool move) {

      AfsResolvedLocation source;
      if (move) {
        source = this.ResolveWritable(sourcePath);
        if (source.RelativePath == "/") {
          throw new InvalidOperationException("The root of a mount cannot be moved or renamed (edit the mount configuration instead).");
        }
      }
      else {
        source = this.Resolve(sourcePath);
        if (source.Mount == null) {
          throw new InvalidOperationException("Virtual directories cannot be copied.");
        }
      }

      AfsResolvedLocation target = this.ResolveWritable(targetPath);

      bool targetExists = this.FileExists(target) || this.DirectoryExists(target);
      bool isCaseOnlyRename = string.Equals(source.VirtualPath, target.VirtualPath, StringComparison.OrdinalIgnoreCase);
      if (targetExists && !isCaseOnlyRename) {
        throw new IOException("An item named '" + AfsPathUtil.GetName(targetPath) + "' already exists in the target directory.");
      }

      if (this.FileExists(source)) {
        this.TransferFile(source.Mount, source.RelativePath, target.Mount, target.RelativePath, move);
      }
      else if (this.DirectoryExists(source)) {
        this.TransferDirectory(source.Mount, source.RelativePath, target.Mount, target.RelativePath, move);
      }
      else {
        throw new FileNotFoundException("The item '" + sourcePath + "' does not exist.");
      }

    }

    private void TransferFile(AfsMount sourceMount, string sourceKey, AfsMount targetMount, string targetKey, bool move) {

      bool sameMount = object.ReferenceEquals(sourceMount, targetMount);

      if (move && sameMount && sourceMount.KeyAttributeName == AfsWellknownAttributeNames.FileFullName) {

        if (!sourceMount.Repository.UpdateKey(sourceKey, targetKey)) {
          throw new IOException("The file could not be moved.");
        }
        return;

      }

      if (move && sameMount) {

        Dictionary<string, string> changes = new Dictionary<string, string>();
        changes[sourceMount.KeyAttributeName] = sourceKey;
        changes[AfsWellknownAttributeNames.Directory] = AfsPathUtil.GetParent(targetKey);
        changes[AfsWellknownAttributeNames.FileName] = AfsPathUtil.GetName(targetKey);

        if (sourceMount.Repository.UpdateAttributes(changes) == null) {
          throw new IOException("The file could not be moved.");
        }
        return;

      }

      Dictionary<string, string> creationAttributes = this.BuildCreationAttributes(targetMount, targetKey);
      AfsContentTransfer.CopyFile(sourceMount.Repository, sourceKey, targetMount.Repository, creationAttributes);

      if (move) {
        this.DeleteFile(sourceMount, sourceKey);
      }

    }

    private void TransferDirectory(AfsMount sourceMount, string sourceDirectory, AfsMount targetMount, string targetDirectory, bool move) {

      if (!targetMount.Repository.TryAddToValueRange(AfsWellknownAttributeNames.Directory, targetDirectory)) {
        throw new IOException("The directory '" + targetDirectory + "' could not be created.");
      }

      foreach (string fileKey in this.GetFileKeys(sourceMount, sourceDirectory)) {

        string fileName = AfsPathUtil.GetNameUnchecked(fileKey);
        this.TransferFile(sourceMount, fileKey, targetMount, AfsPathUtil.Combine(targetDirectory, fileName), move);

      }

      foreach (string subDirectoryKey in this.GetSubDirectoryKeys(sourceMount, sourceDirectory)) {

        string subDirectoryName = AfsPathUtil.GetName(subDirectoryKey);
        this.TransferDirectory(sourceMount, subDirectoryKey, targetMount, AfsPathUtil.Combine(targetDirectory, subDirectoryName), move);

      }

      if (move) {
        sourceMount.Repository.TryRemoveFromValueRange(AfsWellknownAttributeNames.Directory, sourceDirectory);
      }

    }

    private void DeleteFile(AfsMount mount, string fileKey) {

      if (!mount.Repository.TryDeleteFile(fileKey)) {
        throw new IOException("The file '" + fileKey + "' could not be deleted.");
      }

    }

    private void DeleteDirectoryRecursive(AfsMount mount, string directoryKey) {

      foreach (string fileKey in this.GetFileKeys(mount, directoryKey)) {
        this.DeleteFile(mount, fileKey);
      }

      foreach (string subDirectoryKey in this.GetSubDirectoryKeys(mount, directoryKey)) {
        this.DeleteDirectoryRecursive(mount, subDirectoryKey);
      }

      if (!mount.Repository.TryRemoveFromValueRange(AfsWellknownAttributeNames.Directory, directoryKey)) {
        throw new IOException("The directory '" + directoryKey + "' could not be deleted.");
      }

    }

    #endregion

  }

}
