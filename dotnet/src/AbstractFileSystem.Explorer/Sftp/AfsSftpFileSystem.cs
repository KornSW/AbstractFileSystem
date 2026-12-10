using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace System.IO.Abstraction.Explorer.Sftp {

  /// <summary>
  /// Exposes the (aggregated) virtual mount tree of an AfsExplorerService with file system semantics as required
  /// by SFTP/SCP clients (FileZilla, WebDrive, SyncBackPro, WinSCP, OpenSSH). All paths are virtual and jailed
  /// into the mount tree: '..' segments are collapsed and can never leave the virtual root.
  /// </summary>
  public class AfsSftpFileSystem {

    private AfsExplorerService _Explorer;

    public AfsSftpFileSystem(AfsExplorerService explorer) {

      if (explorer == null) {
        throw new ArgumentNullException(nameof(explorer));
      }

      _Explorer = explorer;

    }

    public AfsExplorerService Explorer {
      get {
        return _Explorer;
      }
    }

    #region " Paths "

    /// <summary>
    /// Resolves a client path (absolute or relative to the virtual root) to a normalized virtual path.
    /// '.' and '..' segments are collapsed - '..' at the root stays at the root (path jail).
    /// </summary>
    public static string ResolvePath(string path) {

      if (string.IsNullOrWhiteSpace(path)) {
        return "/";
      }

      string[] segments = path.Replace('\\', '/').Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
      List<string> resolvedSegments = new List<string>();

      foreach (string segment in segments) {

        if (segment == ".") {
          continue;
        }

        if (segment == "..") {
          if (resolvedSegments.Count > 0) {
            resolvedSegments.RemoveAt(resolvedSegments.Count - 1);
          }
          continue;
        }

        resolvedSegments.Add(segment);

      }

      if (resolvedSegments.Count == 0) {
        return "/";
      }

      return "/" + string.Join("/", resolvedSegments);
    }

    #endregion

    #region " Lookup "

    /// <summary>
    /// Returns the entry of the given path or null, if it does not exist.
    /// </summary>
    public AfsExplorerEntry TryGetEntry(string path) {

      string resolvedPath = ResolvePath(path);

      if (resolvedPath == "/") {

        AfsExplorerEntry root = new AfsExplorerEntry();
        root.Path = "/";
        root.Name = "/";
        root.IsDirectory = true;
        root.IsVirtual = true;
        root.IsReadOnly = true;

        return root;
      }

      string parentPath = AfsPathUtil.GetParent(resolvedPath);
      string name = AfsPathUtil.GetName(resolvedPath);

      AfsExplorerEntry[] siblings;
      try {
        siblings = _Explorer.ListDirectory(parentPath);
      }
      catch (DirectoryNotFoundException) {
        return null;
      }
      catch (FileNotFoundException) {
        return null;
      }

      AfsExplorerEntry match = siblings.FirstOrDefault(
        (AfsExplorerEntry e) => string.Equals(e.Name, name, StringComparison.Ordinal)
      );

      if (match == null) {
        match = siblings.FirstOrDefault(
          (AfsExplorerEntry e) => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)
        );
      }

      return match;
    }

    /// <summary>
    /// Returns the entry of the given path or throws a FileNotFoundException.
    /// </summary>
    public AfsExplorerEntry GetEntry(string path) {

      AfsExplorerEntry entry = this.TryGetEntry(path);
      if (entry == null) {
        throw new FileNotFoundException("The path '" + ResolvePath(path) + "' does not exist.");
      }

      return entry;
    }

    /// <summary>
    /// Lists the content of a directory.
    /// </summary>
    public AfsExplorerEntry[] ListDirectory(string path) {

      AfsExplorerEntry entry = this.GetEntry(path);
      if (!entry.IsDirectory) {
        throw new DirectoryNotFoundException("The path '" + entry.Path + "' is not a directory.");
      }

      return _Explorer.ListDirectory(ResolvePath(path));
    }

    #endregion

    #region " Attributes "

    /// <summary>
    /// Builds the SFTP attributes of an entry (permissions reflect directory/read-only, times are UTC seconds).
    /// </summary>
    public static AfsSftpAttributes BuildAttributes(AfsExplorerEntry entry) {

      AfsSftpAttributes attributes = new AfsSftpAttributes();

      if (entry.IsDirectory) {

        attributes.Size = 0;
        if (entry.IsReadOnly) {
          attributes.Permissions = AfsSftpConstants.S_IFDIR | Convert.ToUInt32("555", 8);
        }
        else {
          attributes.Permissions = AfsSftpConstants.S_IFDIR | Convert.ToUInt32("755", 8);
        }

      }
      else {

        attributes.Size = (ulong)Math.Max(0, entry.SizeBytes);
        if (entry.IsReadOnly) {
          attributes.Permissions = AfsSftpConstants.S_IFREG | Convert.ToUInt32("444", 8);
        }
        else {
          attributes.Permissions = AfsSftpConstants.S_IFREG | Convert.ToUInt32("644", 8);
        }

      }

      attributes.SetUidGid(0, 0);

      uint unixTime = ToUnixTime(entry.TimeOfLastWrite);
      attributes.SetTimes(unixTime, unixTime);

      return attributes;
    }

    /// <summary>
    /// Converts an ISO 8601 timestamp into unix time (seconds, UTC). Unknown values result in 0.
    /// </summary>
    public static uint ToUnixTime(string isoTimestamp) {

      if (string.IsNullOrWhiteSpace(isoTimestamp)) {
        return 0;
      }

      DateTimeOffset timestamp;
      if (!DateTimeOffset.TryParse(isoTimestamp, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out timestamp)) {
        return 0;
      }

      long seconds = timestamp.ToUnixTimeSeconds();
      if (seconds < 0) {
        return 0;
      }
      if (seconds > uint.MaxValue) {
        return uint.MaxValue;
      }

      return (uint)seconds;
    }

    /// <summary>
    /// Builds an 'ls -l' like line (used as 'longname' within SSH_FXP_NAME responses).
    /// </summary>
    public static string BuildLongName(AfsExplorerEntry entry, AfsSftpAttributes attributes) {

      string mode;
      if (entry.IsDirectory) {
        mode = "d";
      }
      else {
        mode = "-";
      }

      if (entry.IsReadOnly) {
        mode = mode + "r-xr-xr-x";
      }
      else if (entry.IsDirectory) {
        mode = mode + "rwxr-xr-x";
      }
      else {
        mode = mode + "rw-r--r--";
      }

      DateTime modificationTime = DateTimeOffset.FromUnixTimeSeconds(attributes.ModificationTime).UtcDateTime;
      string timeText = modificationTime.ToString("MMM dd yyyy", CultureInfo.InvariantCulture);
      if (modificationTime > DateTime.UtcNow.AddMonths(-6)) {
        timeText = modificationTime.ToString("MMM dd HH:mm", CultureInfo.InvariantCulture);
      }

      return (
        mode + " 1 afs afs " +
        attributes.Size.ToString(CultureInfo.InvariantCulture).PadLeft(12) + " " +
        timeText + " " + entry.Name
      );
    }

    /// <summary>
    /// Tries to apply the modification time to a file (best effort, only supported by repositories,
    /// which accept 'TimeOfLastWrite' as updatable attribute). Returns false, if it was not applied.
    /// </summary>
    public bool TrySetModificationTime(string path, uint unixTime) {

      string resolvedPath = ResolvePath(path);
      AfsExplorerEntry entry = this.TryGetEntry(resolvedPath);
      if (entry == null || entry.IsDirectory || entry.IsReadOnly) {
        return false;
      }

      IAfsRepository repository;
      string fileKey;
      _Explorer.ResolveFile(resolvedPath, out repository, out fileKey);

      Dictionary<string, string> changes = new Dictionary<string, string>();
      changes[AfsWellknownAttributeNames.FileFullName] = fileKey;
      changes[AfsWellknownAttributeNames.TimeOfLastWrite] = DateTimeOffset.FromUnixTimeSeconds(unixTime).UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

      Dictionary<string, string> differences = repository.UpdateAttributes(changes);
      if (differences == null) {
        return false;
      }

      return !differences.ContainsKey(AfsWellknownAttributeNames.TimeOfLastWrite);
    }

    #endregion

    #region " Modifications "

    /// <summary>
    /// Creates a directory (the parent has to exist and must be writable).
    /// </summary>
    public void CreateDirectory(string path) {

      string resolvedPath = ResolvePath(path);
      if (resolvedPath == "/") {
        throw new IOException("The root directory already exists.");
      }

      if (this.TryGetEntry(resolvedPath) != null) {
        throw new IOException("An item named '" + AfsPathUtil.GetName(resolvedPath) + "' already exists.");
      }

      AfsExplorerEntry parent = this.GetEntry(AfsPathUtil.GetParent(resolvedPath));
      this.EnsureWritableDirectory(parent);

      AfsExplorerOperationResult result = _Explorer.CreateDirectory(parent.Path, AfsPathUtil.GetName(resolvedPath));
      ThrowOnErrors(result);

    }

    /// <summary>
    /// Removes an empty directory.
    /// </summary>
    public void RemoveDirectory(string path) {

      AfsExplorerEntry entry = this.GetEntry(path);
      if (!entry.IsDirectory) {
        throw new IOException("The path '" + entry.Path + "' is not a directory.");
      }

      this.EnsureDeletable(entry);

      if (_Explorer.ListDirectory(entry.Path).Length > 0) {
        throw new IOException("The directory '" + entry.Path + "' is not empty.");
      }

      ThrowOnErrors(_Explorer.Delete(new string[] { entry.Path }));

    }

    /// <summary>
    /// Removes a file.
    /// </summary>
    public void RemoveFile(string path) {

      AfsExplorerEntry entry = this.GetEntry(path);
      if (entry.IsDirectory) {
        throw new IOException("The path '" + entry.Path + "' is a directory.");
      }

      this.EnsureDeletable(entry);
      ThrowOnErrors(_Explorer.Delete(new string[] { entry.Path }));

    }

    /// <summary>
    /// Renames/moves a file or directory. With 'overwrite' an existing target FILE is replaced
    /// (POSIX semantics as used by 'posix-rename@openssh.com' and the temp-file uploads of sync tools).
    /// </summary>
    public void Rename(string sourcePath, string targetPath, bool overwrite) {

      AfsExplorerEntry source = this.GetEntry(sourcePath);
      string resolvedTarget = ResolvePath(targetPath);

      if (resolvedTarget == "/") {
        throw new IOException("The root directory cannot be a rename target.");
      }
      if (AfsPathUtil.IsSameOrBelow(resolvedTarget, source.Path) && !string.Equals(resolvedTarget, source.Path, StringComparison.OrdinalIgnoreCase)) {
        throw new IOException("An item cannot be moved into itself.");
      }

      this.EnsureDeletable(source);

      AfsExplorerEntry targetParent = this.GetEntry(AfsPathUtil.GetParent(resolvedTarget));
      this.EnsureWritableDirectory(targetParent);

      string targetName = AfsPathUtil.GetName(resolvedTarget);
      AfsPathUtil.ValidateName(targetName);

      bool isCaseOnlyRename = string.Equals(source.Path, resolvedTarget, StringComparison.OrdinalIgnoreCase);
      if (string.Equals(source.Path, resolvedTarget, StringComparison.Ordinal)) {
        return;
      }

      AfsExplorerEntry existingTarget = null;
      if (!isCaseOnlyRename) {
        existingTarget = this.TryGetEntry(resolvedTarget);
      }

      if (existingTarget != null) {

        if (!overwrite || existingTarget.IsDirectory || source.IsDirectory) {
          throw new IOException("An item named '" + targetName + "' already exists.");
        }

        this.EnsureDeletable(existingTarget);
        ThrowOnErrors(_Explorer.Delete(new string[] { existingTarget.Path }));

      }

      string sourceParent = AfsPathUtil.GetParent(source.Path);
      string currentPath = source.Path;

      if (!string.Equals(sourceParent, targetParent.Path, StringComparison.OrdinalIgnoreCase)) {
        ThrowOnErrors(_Explorer.Move(new string[] { currentPath }, targetParent.Path));
        currentPath = AfsPathUtil.Combine(targetParent.Path, source.Name);
      }

      if (!string.Equals(AfsPathUtil.GetName(currentPath), targetName, StringComparison.Ordinal)) {
        ThrowOnErrors(_Explorer.Rename(currentPath, targetName));
      }

    }

    #endregion

    #region " Content "

    /// <summary>
    /// Reads up to 'count' bytes at the given offset (returns an empty array at EOF).
    /// </summary>
    public byte[] ReadContent(string path, long offset, int count) {

      IAfsRepository repository;
      string fileKey;
      _Explorer.ResolveFile(ResolvePath(path), out repository, out fileKey);

      string contentType;
      long contentSizeBytes;
      string pullOtp;
      if (!repository.TryBeginPullFileContent(fileKey, out contentType, out contentSizeBytes, out pullOtp)) {
        throw new IOException("The file could not be opened for reading.");
      }

      if (offset >= contentSizeBytes || count <= 0) {
        repository.ContentOperationComplete(pullOtp);
        return new byte[0];
      }

      long effectiveCount = Math.Min((long)count, contentSizeBytes - offset);
      byte[] content;
      bool success = repository.TryPullFileContent(ref pullOtp, out content, false, offset, effectiveCount);
      if (!success) {
        throw new IOException("The file content could not be read.");
      }

      if (content == null) {
        return new byte[0];
      }

      return content;
    }

    /// <summary>
    /// Copies the whole content of a file into the target stream.
    /// </summary>
    public void ReadContentToStream(string path, Stream target) {

      IAfsRepository repository;
      string fileKey;
      _Explorer.ResolveFile(ResolvePath(path), out repository, out fileKey);

      AfsContentTransfer.ReadFileToStream(repository, fileKey, target);

    }

    /// <summary>
    /// Creates or overwrites a file with the content of the given stream (read from the current position).
    /// </summary>
    public void WriteContent(string path, Stream content) {

      string resolvedPath = ResolvePath(path);
      if (resolvedPath == "/") {
        throw new IOException("The root directory cannot be written.");
      }

      AfsExplorerEntry existing = this.TryGetEntry(resolvedPath);
      if (existing != null) {

        if (existing.IsDirectory) {
          throw new IOException("The path '" + resolvedPath + "' is a directory.");
        }
        if (existing.IsReadOnly) {
          throw new UnauthorizedAccessException("The file '" + resolvedPath + "' is read-only.");
        }

      }
      else {

        AfsExplorerEntry parent = this.GetEntry(AfsPathUtil.GetParent(resolvedPath));
        this.EnsureWritableDirectory(parent);

      }

      _Explorer.UploadFile(AfsPathUtil.GetParent(resolvedPath), AfsPathUtil.GetName(resolvedPath), null, content, true);

    }

    #endregion

    #region " Helpers "

    /// <summary>
    /// Throws an UnauthorizedAccessException, if no items can be created within the given directory.
    /// </summary>
    public void EnsureWritableDirectory(AfsExplorerEntry directory) {

      if (!directory.IsDirectory) {
        throw new DirectoryNotFoundException("The path '" + directory.Path + "' is not a directory.");
      }
      if (directory.IsVirtual || directory.IsReadOnly) {
        throw new UnauthorizedAccessException("The directory '" + directory.Path + "' is read-only.");
      }

    }

    private void EnsureDeletable(AfsExplorerEntry entry) {

      if (entry.IsVirtual || entry.IsMountPoint || entry.IsReadOnly) {
        throw new UnauthorizedAccessException("The item '" + entry.Path + "' cannot be modified.");
      }

    }

    private static void ThrowOnErrors(AfsExplorerOperationResult result) {

      if (result.Errors != null && result.Errors.Length > 0) {
        throw new IOException(result.Errors[0]);
      }

    }

    #endregion

  }

}
