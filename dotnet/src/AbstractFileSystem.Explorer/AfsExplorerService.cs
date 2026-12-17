using System.Collections.Generic;
using System.Linq;
using AfsAggregationMountpoint = System.IO.Abstraction.AfsAggregationPipe.AfsAggregationMountpoint;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Resolved location of a virtual path (= a key or directory within the AfsAggregationPipe).
  /// </summary>
  internal class AfsResolvedLocation {

    private string _VirtualPath;
    private AfsAggregationMountpoint _MountPoint;
    private string _RelativePath;

    public AfsResolvedLocation(string virtualPath, AfsAggregationMountpoint mountPoint, string relativePath) {
      _VirtualPath = virtualPath;
      _MountPoint = mountPoint;
      _RelativePath = relativePath;
    }

    /// <summary>
    /// The normalized virtual path, which is also the key/directory within the AfsAggregationPipe.
    /// </summary>
    public string VirtualPath {
      get {
        return _VirtualPath;
      }
    }

    /// <summary>
    /// The responsible mount-point (null for purely virtual directories).
    /// </summary>
    public AfsAggregationMountpoint MountPoint {
      get {
        return _MountPoint;
      }
    }

    /// <summary>
    /// The path within the mount-point ('/' = root of the mount-point, null for purely virtual directories).
    /// </summary>
    public string RelativePath {
      get {
        return _RelativePath;
      }
    }

  }

  /// <summary>
  /// Default implementation of IAfsExplorerService. All operations are executed against the AfsAggregationPipe
  /// of the current profile (which is composed from the mount configuration), so the virtual paths of the
  /// explorer are identical to the keys/directories of the aggregated repository.
  /// </summary>
  public class AfsExplorerService : IAfsExplorerService {

    private AfsExplorerSessionManager _SessionManager;
    private IAfsExplorerApplicationHost _ApplicationHost;
    private IAfsShellConvenienceProvider _ShellProvider;
    private AfsBackendAdministrationSettings _AdministrationSettings = new AfsBackendAdministrationSettings();

    public AfsExplorerService(
      AfsExplorerSessionManager sessionManager,
      IAfsExplorerApplicationHost applicationHost,
      IAfsShellConvenienceProvider shellProvider,
      AfsBackendAdministrationSettings administrationSettings
    ) : this(sessionManager, applicationHost, shellProvider) {

      if (administrationSettings != null) {
        _AdministrationSettings = administrationSettings;
      }

    }

    public AfsExplorerService(
      AfsExplorerSessionManager sessionManager,
      IAfsExplorerApplicationHost applicationHost,
      IAfsShellConvenienceProvider shellProvider
    ) {
      _SessionManager = sessionManager;
      _ApplicationHost = applicationHost;
      _ShellProvider = shellProvider;
    }

    /// <summary>
    /// The aggregated repository of the current profile.
    /// </summary>
    private AfsAggregationPipe Repository {
      get {
        return _SessionManager.GetCurrentRepository();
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
      hostInfo.IsBackendAdministrationAvailable = _AdministrationSettings.IsEnabled;
      hostInfo.BackendAdministrationRequiresToken = !_AdministrationSettings.IsTrustedHost;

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
    /// Loads the details of the given files and directories in bulk (grouped per mount-point).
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

      AfsAggregationPipe repository = this.Repository;
      Dictionary<AfsAggregationMountpoint, List<string>> keysPerMountPoint = new Dictionary<AfsAggregationMountpoint, List<string>>();

      foreach (string filePath in filePaths) {

        AfsResolvedLocation location = this.TryResolve(repository, filePath);
        if (location == null || location.MountPoint == null || location.RelativePath == "/") {
          continue;
        }

        List<string> keys;
        if (!keysPerMountPoint.TryGetValue(location.MountPoint, out keys)) {
          keys = new List<string>();
          keysPerMountPoint[location.MountPoint] = keys;
        }
        keys.Add(location.VirtualPath);

      }

      List<AfsExplorerEntry> result = new List<AfsExplorerEntry>();

      // grouped per mount-point, so that one unavailable source does not affect the others
      foreach (KeyValuePair<AfsAggregationMountpoint, List<string>> group in keysPerMountPoint) {

        string[] fileKeys = group.Value.ToArray();
        string[] virtualDirectories = fileKeys.Select((string k) => AfsPathUtil.GetParent(k)).ToArray();

        try {
          result.AddRange(this.BuildFileEntries(repository, group.Key, virtualDirectories, fileKeys));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidOperationException) {
          // unavailable mounts or inaccessible files -> the UI keeps the entries without details
          continue;
        }

      }

      return result.ToArray();
    }

    private AfsExplorerEntry[] LoadDirectoryDetails(string[] directoryPaths) {

      AfsAggregationPipe repository = this.Repository;
      List<AfsExplorerEntry> result = new List<AfsExplorerEntry>();

      foreach (string directoryPath in directoryPaths) {

        AfsResolvedLocation location = this.TryResolve(repository, directoryPath);
        if (location == null) {
          continue;
        }

        AfsExplorerEntry entry = new AfsExplorerEntry();
        entry.Path = location.VirtualPath;
        entry.Name = AfsPathUtil.GetName(location.VirtualPath);
        entry.IsDirectory = true;

        try {

          if (location.MountPoint == null) {
            entry.IsVirtual = true;
            entry.IsReadOnly = true;
            entry.IconKey = this.GetIconKey(entry, null, location.VirtualPath);
          }
          else if (location.RelativePath == "/") {
            entry.IsMountPoint = true;
            entry.IsReadOnly = location.MountPoint.IsReadOnly;
            entry.ProviderType = _SessionManager.GetProviderTypeOf(location.MountPoint);
            entry.IconKey = this.GetIconKey(entry, this.GetRepositoryForIcons(repository, location.MountPoint), location.VirtualPath);
          }
          else {
            this.EnsureAvailable(location.MountPoint);
            entry.IsReadOnly = location.MountPoint.IsReadOnly;
            entry.ProviderType = _SessionManager.GetProviderTypeOf(location.MountPoint);
            entry.IconKey = this.GetIconKey(entry, repository, location.VirtualPath);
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

    private AfsResolvedLocation TryResolve(AfsAggregationPipe repository, string path) {

      try {
        return this.Resolve(repository, path);
      }
      catch (Exception ex) when (ex is FileNotFoundException || ex is ArgumentException) {
        // vanished or invalid paths are simply omitted from bulk results
        return null;
      }

    }

    private AfsExplorerEntry[] ListDirectoryInternal(string path, bool includeFiles, bool quick) {

      string normalizedPath = AfsPathUtil.Normalize(path);
      AfsAggregationPipe repository = this.Repository;

      AfsAggregationMountpoint owningMountPoint;
      string relativePath;
      bool isWithinMountPoint = repository.TryResolveMountPoint(normalizedPath, out owningMountPoint, out relativePath);

      if (!isWithinMountPoint && !repository.IsVirtualDirectory(normalizedPath)) {
        throw new DirectoryNotFoundException("The directory '" + normalizedPath + "' does not exist.");
      }
      if (isWithinMountPoint) {
        this.EnsureAvailable(owningMountPoint);
      }

      Dictionary<string, AfsExplorerEntry> directories = new Dictionary<string, AfsExplorerEntry>(StringComparer.OrdinalIgnoreCase);
      List<AfsExplorerEntry> files = new List<AfsExplorerEntry>();

      // 1) directories (the aggregation is delivering virtual directories, mount-points and source directories)
      foreach (string subDirectoryPath in this.GetSubDirectoryPaths(repository, normalizedPath)) {

        string name = AfsPathUtil.GetName(subDirectoryPath);
        if (string.IsNullOrEmpty(name) || directories.ContainsKey(name)) {
          continue;
        }

        AfsExplorerEntry entry = this.BuildDirectoryEntry(repository, subDirectoryPath, quick);
        directories[name] = entry;

      }

      // 2) files (only present, if the directory is located within a mount-point)
      if (isWithinMountPoint && includeFiles) {

        string[] fileKeys = this.GetFileKeys(repository, normalizedPath);

        if (quick) {
          files.AddRange(this.BuildQuickFileEntries(repository, owningMountPoint, normalizedPath, fileKeys));
        }
        else {
          string[] virtualDirectories = Enumerable.Repeat(normalizedPath, fileKeys.Length).ToArray();
          files.AddRange(this.BuildFileEntries(repository, owningMountPoint, virtualDirectories, fileKeys));
        }

      }

      List<AfsExplorerEntry> result = new List<AfsExplorerEntry>();
      result.AddRange(directories.Values.OrderBy((AfsExplorerEntry e) => e.Name, StringComparer.OrdinalIgnoreCase));
      result.AddRange(files.OrderBy((AfsExplorerEntry e) => e.Name, StringComparer.OrdinalIgnoreCase));

      return result.ToArray();
    }

    private AfsExplorerEntry BuildDirectoryEntry(AfsAggregationPipe repository, string directoryPath, bool quick) {

      AfsAggregationMountpoint mountPoint = this.FindMountPointByPath(repository, directoryPath);

      AfsExplorerEntry entry = new AfsExplorerEntry();
      entry.Name = AfsPathUtil.GetName(directoryPath);
      entry.Path = directoryPath;
      entry.IsDirectory = true;
      entry.IsMountPoint = (mountPoint != null);
      entry.IsVirtual = (mountPoint == null && repository.IsVirtualDirectory(directoryPath));

      IAfsRepository iconRepository = null;

      if (mountPoint != null) {
        entry.IsReadOnly = mountPoint.IsReadOnly;
        entry.ProviderType = _SessionManager.GetProviderTypeOf(mountPoint);
        if (!quick) {
          iconRepository = this.GetRepositoryForIcons(repository, mountPoint);
        }
      }
      else if (entry.IsVirtual) {
        entry.IsReadOnly = true;
      }
      else {

        AfsAggregationMountpoint owningMountPoint;
        string relativePath;
        if (repository.TryResolveMountPoint(directoryPath, out owningMountPoint, out relativePath)) {
          entry.IsReadOnly = owningMountPoint.IsReadOnly;
          entry.ProviderType = _SessionManager.GetProviderTypeOf(owningMountPoint);
        }
        iconRepository = repository;

      }

      if (quick) {
        entry.DetailsPending = true;
      }
      else {
        entry.IconKey = this.GetIconKey(entry, iconRepository, directoryPath);
      }

      return entry;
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
        AfsAggregationPipe repository = this.Repository;
        string newPath = AfsPathUtil.Combine(parentPath, name);
        AfsResolvedLocation location = this.ResolveWritable(repository, newPath);

        if (this.DirectoryExists(repository, location) || this.FileExists(repository, location)) {
          throw new IOException("An item named '" + name + "' already exists.");
        }

        if (!repository.TryAddToValueRange(AfsWellknownAttributeNames.Directory, location.VirtualPath)) {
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

        this.TransferItem(this.Repository, sourcePath, targetPath, true);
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
      AfsAggregationPipe repository = this.Repository;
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
            targetPath = this.GetFreeCopyPath(repository, normalizedTargetDirectory, name);
          }
          else if (move && string.Equals(targetPath, normalizedSourcePath, StringComparison.OrdinalIgnoreCase)) {
            continue;
          }

          this.TransferItem(repository, normalizedSourcePath, targetPath, move);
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
      AfsAggregationPipe repository = this.Repository;

      if (paths == null) {
        paths = new string[0];
      }

      foreach (string path in paths) {

        try {

          AfsResolvedLocation location = this.ResolveWritable(repository, path);

          if (location.RelativePath == "/") {
            throw new InvalidOperationException("The root of a mount cannot be deleted (remove the mount instead).");
          }

          if (this.FileExists(repository, location)) {
            this.DeleteFile(repository, location.VirtualPath);
          }
          else if (this.DirectoryExists(repository, location)) {
            this.DeleteDirectoryRecursive(repository, location.MountPoint, location.VirtualPath);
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

    /// <summary>
    /// Opens an (absolute http/https) URL in the default browser of the operating system.
    /// </summary>
    public AfsExplorerOperationResult OpenExternalUrl(string url) {

      AfsExplorerOperationResultBuilder result = new AfsExplorerOperationResultBuilder();

      try {

        Uri uri;
        if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)) {
          throw new ArgumentException("Only absolute http/https URLs can be opened.");
        }

        if (_ShellProvider.TryOpenExternalUrl(uri.AbsoluteUri)) {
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

      AfsAggregationPipe repository = this.Repository;
      List<AfsShellItem> items = new List<AfsShellItem>();

      foreach (string path in paths) {

        AfsResolvedLocation location = this.Resolve(repository, path);

        AfsShellItem item = new AfsShellItem();
        item.VirtualPath = location.VirtualPath;
        item.Name = AfsPathUtil.GetName(location.VirtualPath);

        if (location.MountPoint == null) {
          item.IsDirectory = true;
        }
        else {

          this.EnsureAvailable(location.MountPoint);

          item.Repository = repository;
          item.FileKey = location.VirtualPath;
          item.IsDirectory = !this.FileExists(repository, location);

          string localPath;
          if (repository.TryResolveLocalPath(location.VirtualPath, out localPath)) {
            item.LocalPath = localPath;
          }

        }

        items.Add(item);

      }

      return items.ToArray();
    }

    /// <summary>
    /// Returns the aggregated repository for resolving icons of a mount-point (only if the shell provider
    /// needs local paths and the mount-point is available - otherwise the creation of the source is avoided).
    /// </summary>
    private IAfsRepository GetRepositoryForIcons(AfsAggregationPipe repository, AfsAggregationMountpoint mountPoint) {

      if (mountPoint == null || !_ShellProvider.RequiresLocalPaths) {
        return null;
      }

      IAfsRepository sourceRepository;
      if (!mountPoint.TryGetSourceRepository(out sourceRepository)) {
        // unavailable mount -> the UI will use its generic icon
        return null;
      }

      return repository;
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
    /// Returns the (aggregated) repository and the file key of a file (for downloads).
    /// </summary>
    public void ResolveFile(string path, out IAfsRepository repository, out string fileKey) {

      AfsAggregationPipe aggregation = this.Repository;
      AfsResolvedLocation location = this.Resolve(aggregation, path);
      if (location.MountPoint == null || !this.FileExists(aggregation, location)) {
        throw new FileNotFoundException("The file '" + path + "' does not exist.");
      }

      repository = aggregation;
      fileKey = location.VirtualPath;
    }

    /// <summary>
    /// Uploads a file (overwrites an existing file, if 'overwrite' is true).
    /// </summary>
    public string UploadFile(string directoryPath, string fileName, string contentType, Stream content, bool overwrite) {

      AfsPathUtil.ValidateName(fileName);
      AfsAggregationPipe repository = this.Repository;
      string targetPath = AfsPathUtil.Combine(directoryPath, fileName);
      AfsResolvedLocation location = this.ResolveWritable(repository, targetPath);

      if (string.IsNullOrWhiteSpace(contentType)) {
        contentType = AfsMimeTypes.GetMimeTypeByFileName(fileName);
      }

      string pushOtp;
      if (this.FileExists(repository, location)) {

        if (!overwrite) {
          throw new IOException("The file '" + fileName + "' already exists.");
        }
        if (!repository.TryBeginOverwriteFile(location.VirtualPath, contentType, out pushOtp)) {
          throw new IOException("The file '" + fileName + "' could not be overwritten.");
        }

      }
      else {

        Dictionary<string, string> attributes = this.BuildCreationAttributes(location.VirtualPath);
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

    /// <summary>
    /// Resolves a virtual path against the aggregated repository of the current profile.
    /// </summary>
    internal AfsResolvedLocation Resolve(string path) {

      return this.Resolve(this.Repository, path);
    }

    private AfsResolvedLocation Resolve(AfsAggregationPipe repository, string path) {

      string normalizedPath = AfsPathUtil.Normalize(path);

      AfsAggregationMountpoint mountPoint;
      string relativePath;
      if (repository.TryResolveMountPoint(normalizedPath, out mountPoint, out relativePath)) {
        return new AfsResolvedLocation(normalizedPath, mountPoint, relativePath);
      }

      if (repository.IsVirtualDirectory(normalizedPath)) {
        return new AfsResolvedLocation(normalizedPath, null, null);
      }

      throw new FileNotFoundException("The path '" + normalizedPath + "' does not exist.");
    }

    private AfsResolvedLocation ResolveWritable(AfsAggregationPipe repository, string path) {

      string normalizedPath = AfsPathUtil.Normalize(path);
      AfsAggregationMountpoint mountPoint;
      string relativePath;

      if (!repository.TryResolveMountPoint(normalizedPath, out mountPoint, out relativePath)) {
        throw new InvalidOperationException("The location '" + normalizedPath + "' is virtual (not part of any mounted repository).");
      }
      if (mountPoint.IsReadOnly) {
        throw new UnauthorizedAccessException("The mount '" + mountPoint.MountPoint + "' is read-only.");
      }

      this.EnsureAvailable(mountPoint);

      return new AfsResolvedLocation(normalizedPath, mountPoint, relativePath);
    }

    /// <summary>
    /// Throws an InvalidOperationException, if the source repository of the mount-point could not be created.
    /// </summary>
    private void EnsureAvailable(AfsAggregationMountpoint mountPoint) {

      IAfsRepository sourceRepository = mountPoint.SourceRepository;
    }

    /// <summary>
    /// Returns the mount-point, which is mounted exactly at the given path (or null).
    /// </summary>
    private AfsAggregationMountpoint FindMountPointByPath(AfsAggregationPipe repository, string path) {

      return repository.MountPoints.FirstOrDefault(
        (AfsAggregationMountpoint m) => string.Equals(m.MountPoint, path, StringComparison.OrdinalIgnoreCase)
      );

    }

    /// <summary>
    /// Returns the (aggregated) paths of the direct sub directories (incl. virtual directories and mount-points).
    /// </summary>
    private string[] GetSubDirectoryPaths(AfsAggregationPipe repository, string directoryPath) {

      string filter;
      if (directoryPath == "/") {
        filter = "/*";
      }
      else {
        filter = directoryPath + "/*";
      }

      bool isReadOnly;
      string[] paths = repository.GetValueRange(AfsWellknownAttributeNames.Directory, filter, out isReadOnly);
      if (paths == null) {
        return new string[0];
      }

      return paths.Where(
        (string p) => string.Equals(AfsPathUtil.GetParent(p), directoryPath, StringComparison.OrdinalIgnoreCase)
      ).ToArray();
    }

    /// <summary>
    /// Returns the sub directories, which are owned by the given mount-point (nested mount-points and
    /// virtual directories are excluded, so that recursive operations never leave the mount-point).
    /// </summary>
    private string[] GetOwnedSubDirectoryPaths(AfsAggregationPipe repository, AfsAggregationMountpoint mountPoint, string directoryPath) {

      return this.GetSubDirectoryPaths(repository, directoryPath).Where((string p) => {

        if (repository.IsVirtualDirectory(p)) {
          return false;
        }

        AfsAggregationMountpoint owner;
        string relativePath;
        if (!repository.TryResolveMountPoint(p, out owner, out relativePath)) {
          return false;
        }

        return (ReferenceEquals(owner, mountPoint) && relativePath != "/");
      }).ToArray();

    }

    /// <summary>
    /// Returns the (aggregated) keys of the files, which are located directly within the given directory.
    /// </summary>
    private string[] GetFileKeys(AfsAggregationPipe repository, string directoryPath) {

      Dictionary<string, string> filter = new Dictionary<string, string>();
      filter[AfsWellknownAttributeNames.Directory] = directoryPath;

      string[] keys = repository.SearchFilesByAttribute(filter, AfsWellknownAttributeNames.FileFullName, int.MaxValue, 0);
      if (keys == null) {
        return new string[0];
      }

      return keys;
    }

    /// <summary>
    /// Builds file entries containing only name based information (no size, timestamps or native icons).
    /// </summary>
    private AfsExplorerEntry[] BuildQuickFileEntries(AfsAggregationPipe repository, AfsAggregationMountpoint mountPoint, string virtualDirectory, string[] fileKeys) {

      if (fileKeys.Length == 0) {
        return new AfsExplorerEntry[0];
      }

      string[] names = new string[fileKeys.Length];

      if (mountPoint.SourceKeyAttributeName == AfsWellknownAttributeNames.FileFullName) {

        // the key already contains the name -> no repository roundtrip required
        for (int i = 0; i < fileKeys.Length; i++) {
          names[i] = AfsPathUtil.GetNameUnchecked(fileKeys[i]);
        }

      }
      else {

        string[] attributeNames = new string[] { AfsWellknownAttributeNames.FileName };
        Dictionary<string, string>[] attributeSets = repository.LoadFileAttributes(fileKeys, attributeNames);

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
        entry.IsReadOnly = mountPoint.IsReadOnly;
        entry.MimeType = AfsMimeTypes.GetMimeTypeByFileName(names[i]);
        entry.DetailsPending = true;
        entries[i] = entry;

      }

      return entries;
    }

    private AfsExplorerEntry[] BuildFileEntries(AfsAggregationPipe repository, AfsAggregationMountpoint mountPoint, string[] virtualDirectories, string[] fileKeys) {

      if (fileKeys.Length == 0) {
        return new AfsExplorerEntry[0];
      }

      this.EnsureAvailable(mountPoint);

      string[] attributeNames = new string[] {
        AfsWellknownAttributeNames.FileName,
        AfsWellknownAttributeNames.FileSizeBytes,
        AfsWellknownAttributeNames.TimeOfLastWrite,
        AfsWellknownAttributeNames.MimeType
      };

      Dictionary<string, string>[] attributeSets = repository.LoadFileAttributes(fileKeys, attributeNames);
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
        entry.IsReadOnly = mountPoint.IsReadOnly;
        entry.TimeOfLastWrite = this.GetAttribute(attributes, AfsWellknownAttributeNames.TimeOfLastWrite);
        entry.MimeType = this.GetAttribute(attributes, AfsWellknownAttributeNames.MimeType);

        if (string.IsNullOrEmpty(entry.MimeType)) {
          entry.MimeType = AfsMimeTypes.GetMimeTypeByFileName(name);
        }

        long sizeBytes;
        if (long.TryParse(this.GetAttribute(attributes, AfsWellknownAttributeNames.FileSizeBytes), out sizeBytes)) {
          entry.SizeBytes = sizeBytes;
        }

        entry.IconKey = this.GetIconKey(entry, repository, fileKeys[i]);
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

    private bool FileExists(AfsAggregationPipe repository, AfsResolvedLocation location) {

      if (location.MountPoint == null || location.RelativePath == "/") {
        return false;
      }

      return repository.CheckFileExists(location.VirtualPath);
    }

    private bool DirectoryExists(AfsAggregationPipe repository, AfsResolvedLocation location) {

      if (location.MountPoint == null || location.RelativePath == "/") {
        return true;
      }
      if (repository.IsVirtualDirectory(location.VirtualPath)) {
        return true;
      }
      if (!location.MountPoint.IsHierarchical) {
        return false;
      }

      string[] siblings = this.GetSubDirectoryPaths(repository, AfsPathUtil.GetParent(location.VirtualPath));

      return siblings.Any((string p) => string.Equals(p, location.VirtualPath, StringComparison.OrdinalIgnoreCase));
    }

    private Dictionary<string, string> BuildCreationAttributes(string virtualFilePath) {

      Dictionary<string, string> attributes = new Dictionary<string, string>();
      attributes[AfsWellknownAttributeNames.FileFullName] = virtualFilePath;
      attributes[AfsWellknownAttributeNames.Directory] = AfsPathUtil.GetParent(virtualFilePath);
      attributes[AfsWellknownAttributeNames.FileName] = AfsPathUtil.GetName(virtualFilePath);

      return attributes;
    }

    private string GetFreeCopyPath(AfsAggregationPipe repository, string directoryPath, string name) {

      string extension = Path.GetExtension(name);
      string baseName = Path.GetFileNameWithoutExtension(name);

      for (int i = 1; i < 1000; i++) {

        string suffix = " - Copy";
        if (i > 1) {
          suffix = " - Copy (" + i + ")";
        }

        string candidatePath = AfsPathUtil.Combine(directoryPath, baseName + suffix + extension);
        AfsResolvedLocation candidate = this.Resolve(repository, candidatePath);

        if (candidate.MountPoint == null) {
          return candidatePath;
        }
        if (!this.FileExists(repository, candidate) && !this.DirectoryExists(repository, candidate)) {
          return candidatePath;
        }

      }

      throw new IOException("No free name could be found for the copy of '" + name + "'.");
    }

    /// <summary>
    /// Moves or copies a single file or directory to the given target path.
    /// </summary>
    private void TransferItem(AfsAggregationPipe repository, string sourcePath, string targetPath, bool move) {

      AfsResolvedLocation source;
      if (move) {
        source = this.ResolveWritable(repository, sourcePath);
        if (source.RelativePath == "/") {
          throw new InvalidOperationException("The root of a mount cannot be moved or renamed (edit the mount configuration instead).");
        }
      }
      else {
        source = this.Resolve(repository, sourcePath);
        if (source.MountPoint == null) {
          throw new InvalidOperationException("Virtual directories cannot be copied.");
        }
        this.EnsureAvailable(source.MountPoint);
      }

      AfsResolvedLocation target = this.ResolveWritable(repository, targetPath);

      bool targetExists = this.FileExists(repository, target) || this.DirectoryExists(repository, target);
      bool isCaseOnlyRename = string.Equals(source.VirtualPath, target.VirtualPath, StringComparison.OrdinalIgnoreCase);
      if (targetExists && !isCaseOnlyRename) {
        throw new IOException("An item named '" + AfsPathUtil.GetName(targetPath) + "' already exists in the target directory.");
      }

      if (this.FileExists(repository, source)) {
        this.TransferFile(repository, source.MountPoint, source.VirtualPath, target.MountPoint, target.VirtualPath, move);
      }
      else if (this.DirectoryExists(repository, source)) {
        this.TransferDirectory(repository, source.MountPoint, source.VirtualPath, target.VirtualPath, move);
      }
      else {
        throw new FileNotFoundException("The item '" + sourcePath + "' does not exist.");
      }

    }

    private void TransferFile(
      AfsAggregationPipe repository,
      AfsAggregationMountpoint sourceMountPoint, string sourceKey,
      AfsAggregationMountpoint targetMountPoint, string targetKey,
      bool move
    ) {

      bool sameMountPoint = ReferenceEquals(sourceMountPoint, targetMountPoint);

      if (move && sameMountPoint && sourceMountPoint.SourceKeyAttributeName == AfsWellknownAttributeNames.FileFullName) {

        if (!repository.UpdateKey(sourceKey, targetKey)) {
          throw new IOException("The file could not be moved.");
        }
        return;

      }

      if (move && sameMountPoint) {

        Dictionary<string, string> changes = new Dictionary<string, string>();
        changes[AfsWellknownAttributeNames.FileFullName] = sourceKey;
        changes[AfsWellknownAttributeNames.Directory] = AfsPathUtil.GetParent(targetKey);
        changes[AfsWellknownAttributeNames.FileName] = AfsPathUtil.GetName(targetKey);

        if (repository.UpdateAttributes(changes) == null) {
          throw new IOException("The file could not be moved.");
        }
        return;

      }

      // different mount-points -> the content is copied through the aggregation
      AfsContentTransfer.CopyFile(repository, sourceKey, repository, this.BuildCreationAttributes(targetKey));

      if (move) {
        this.DeleteFile(repository, sourceKey);
      }

    }

    private void TransferDirectory(AfsAggregationPipe repository, AfsAggregationMountpoint sourceMountPoint, string sourceDirectory, string targetDirectory, bool move) {

      if (!repository.TryAddToValueRange(AfsWellknownAttributeNames.Directory, targetDirectory)) {
        throw new IOException("The directory '" + targetDirectory + "' could not be created.");
      }

      AfsResolvedLocation targetLocation = this.Resolve(repository, targetDirectory);

      foreach (string fileKey in this.GetFileKeys(repository, sourceDirectory)) {

        string fileName = AfsPathUtil.GetNameUnchecked(fileKey);
        string targetKey = AfsPathUtil.Combine(targetDirectory, fileName);
        this.TransferFile(repository, sourceMountPoint, fileKey, targetLocation.MountPoint, targetKey, move);

      }

      foreach (string subDirectoryPath in this.GetOwnedSubDirectoryPaths(repository, sourceMountPoint, sourceDirectory)) {

        string subDirectoryName = AfsPathUtil.GetName(subDirectoryPath);
        this.TransferDirectory(repository, sourceMountPoint, subDirectoryPath, AfsPathUtil.Combine(targetDirectory, subDirectoryName), move);

      }

      if (move) {
        repository.TryRemoveFromValueRange(AfsWellknownAttributeNames.Directory, sourceDirectory);
      }

    }

    private void DeleteFile(AfsAggregationPipe repository, string fileKey) {

      if (!repository.TryDeleteFile(fileKey)) {
        throw new IOException("The file '" + fileKey + "' could not be deleted.");
      }

    }

    private void DeleteDirectoryRecursive(AfsAggregationPipe repository, AfsAggregationMountpoint mountPoint, string directoryPath) {

      foreach (string fileKey in this.GetFileKeys(repository, directoryPath)) {
        this.DeleteFile(repository, fileKey);
      }

      foreach (string subDirectoryPath in this.GetOwnedSubDirectoryPaths(repository, mountPoint, directoryPath)) {
        this.DeleteDirectoryRecursive(repository, mountPoint, subDirectoryPath);
      }

      if (!repository.TryRemoveFromValueRange(AfsWellknownAttributeNames.Directory, directoryPath)) {
        throw new IOException("The directory '" + directoryPath + "' could not be deleted.");
      }

    }

    #endregion

  }

}
