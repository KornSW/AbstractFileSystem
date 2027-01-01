using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using Utils;

namespace System.IO.Abstraction {

  [DebuggerDisplay("{InfoString} (AfsLocalRepository)")]
  public class AfsLocalRepository : IAfsRepository, IAfsLocalPathResolver {

    private string _RootDir;
    private bool _StrictEnumeration;

    /// <summary>
    /// Represents a currently open Content-Access-Operation (addressed via OTP).
    /// </summary>
    private class ContentOperation {

      private FileStream _Stream;
      private bool _IsPush;
      private string _FileFullName;

      public ContentOperation(FileStream stream, bool isPush, string fileFullName) {
        _Stream = stream;
        _IsPush = isPush;
        _FileFullName = fileFullName;
      }

      public FileStream Stream {
        get {
          return _Stream;
        }
      }

      public bool IsPush {
        get {
          return _IsPush;
        }
      }

      public string FileFullName {
        get {
          return _FileFullName;
        }
      }

    }

    private Dictionary<string, ContentOperation> _OpenContentOperations = new Dictionary<string, ContentOperation>();

    public AfsLocalRepository(string rootDir) : this(rootDir, false) {
    }

    /// <summary>Enables fail-closed directory enumeration for database consumers.</summary>
    public AfsLocalRepository(string rootDir, bool strictEnumeration) {
      _StrictEnumeration = strictEnumeration;
      _RootDir = Path.GetFullPath(rootDir);
      if (!_RootDir.EndsWith(Path.DirectorySeparatorChar.ToString())) {
        _RootDir = _RootDir + Path.DirectorySeparatorChar.ToString();
      }
    }

    /// <summary>Enables strict enumeration before sharing this provider with database clients.</summary>
    public void EnableStrictEnumeration() {
      _StrictEnumeration = true;
    }

    #region " internal Helpers "

    private string fileKeyToFileFullName(string fileKey) {
      if (fileKey.StartsWith("/")) {
        fileKey = fileKey.Substring(1);
      }
      string fileFullName = Path.GetFullPath(Path.Combine(_RootDir, fileKey.Replace('/', Path.DirectorySeparatorChar)));

      // protection against path traversal ('../..') out of the root directory
      string rootWithoutSeparator = _RootDir.TrimEnd(Path.DirectorySeparatorChar);
      bool isRoot = string.Equals(fileFullName.TrimEnd(Path.DirectorySeparatorChar), rootWithoutSeparator, StringComparison.OrdinalIgnoreCase);
      if (!isRoot && !fileFullName.StartsWith(_RootDir, StringComparison.OrdinalIgnoreCase)) {
        throw new UnauthorizedAccessException("The given key is pointing outside of the repository root!");
      }

      return fileFullName;
    }

    private string fileFullNameToFileKey(string fileFullName) {
      string fileKey = "/" + fileFullName.Substring(_RootDir.Length).Replace(Path.DirectorySeparatorChar, '/');
      return fileKey;
    }

    #endregion

    public AfsRepositoryCapabilities GetCapabilities() {
      return new AfsRepositoryCapabilities {
        CanCreateNewFile = true,
        CanCreateOverwriteFile = true,
        CanDeleteFile = true,
        CanDownloadFileContent = true,
        CanListFilesAndAttributes = true,
        CanLoadThumnails = false,
        CanSearchFilesByContent = false
      };
    }

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    internal virtual string InfoString {
      get {
        return this.GetOriginIdentity();
      }
    }

    public string GetOriginIdentity() {
      return $"fs://{Environment.MachineName}/{_RootDir.Replace(Path.DirectorySeparatorChar,'/')}";
    }

    public AfsAttributeDescriptor[] GetAvailableAttributes() {
      return new AfsAttributeDescriptor[] {
        AfsWellknownAttributes.FileFullName(),
        AfsWellknownAttributes.FileName(updatable: true),
        AfsWellknownAttributes.Directory(updatable: true),
        AfsWellknownAttributes.FileSizeBytes(),
        AfsWellknownAttributes.TimeOfCreation(),
        AfsWellknownAttributes.TimeOfLastWrite()
      };
    }

    #region " pre-checks for certain file operations "

    public bool CanDelete(string[] fileKeys) {
      return true;
    }

    public bool CanDownloadContent(string[] fileKeys) {
      return true;
    }

    public bool CanOverwrite(string[] fileKeys) {
      return true;
    }

    public bool CanUpdateAttributes(string[] fileKeys) {
      return true;
    }

    #endregion

    private IEnumerable<string> EnumerateFileFullNames(string rootDir, string directoryMatch, string fileNameMatch) {

      if (string.IsNullOrWhiteSpace(fileNameMatch)) {
        fileNameMatch = "*";
      }

      IEnumerable<string> allFiles;
      if (string.IsNullOrWhiteSpace(directoryMatch)) {
        var di = new DirectoryInfo(rootDir);
        allFiles = this.GetFileInfosRecursive(di, fileNameMatch);
      } 
      else if (!directoryMatch.Contains("*")) {
        var di = new DirectoryInfo(Path.Combine(rootDir, directoryMatch));//TODO: remove leading /
        allFiles = SafeGetFiles(di.FullName, fileNameMatch);
      }
      else { //full MINIMATCH/GLOB
        var di = new DirectoryInfo(rootDir);
        allFiles = this.GetFileInfosRecursive(di, fileNameMatch);
        allFiles = Minimatcher.FilterMulti(allFiles, directoryMatch + "/" + fileNameMatch);
      }

      foreach (var file in allFiles) {
        yield return file;
      }

    }

    private IEnumerable<string> GetFileInfosRecursive(DirectoryInfo dirInfo, string fileNameMatch) {

      foreach (string file in SafeGetFiles(dirInfo.FullName, fileNameMatch)) {
        yield return file;
      }

      foreach (string subDir in SafeGetDirectories(dirInfo.FullName)) {
        foreach (string file in this.GetFileInfosRecursive(new DirectoryInfo(subDir), fileNameMatch)) {
          yield return file;
        }
      }

    }

    /// <summary>
    /// Returns the full names of the files within a directory. Inaccessible directories
    /// (missing permissions, vanished directories, invalid/too long paths, ...) are treated as empty.
    /// </summary>
    private string[] SafeGetFiles(string directoryFullName, string fileNameMatch) {

      if (string.IsNullOrWhiteSpace(fileNameMatch)) {
        fileNameMatch = "*";
      }

      if (_StrictEnumeration) {
        try {
          return Directory.GetFiles(directoryFullName, fileNameMatch);
        } catch (DirectoryNotFoundException) {
          this.VerifyAccessibleRoot();
          return new string[0];
        }
      }
      try {
#if NET_CORE
        return Directory.GetFiles(directoryFullName, fileNameMatch, CreateSafeEnumerationOptions());
#else
        return Directory.GetFiles(directoryFullName, fileNameMatch);
#endif
      }
      catch (Exception ex) when (IsAccessException(ex)) {
        return new string[0];
      }

    }

    /// <summary>
    /// Returns the full names of the direct sub directories of a directory. Inaccessible directories
    /// (missing permissions, vanished directories, invalid/too long paths, ...) are treated as empty.
    /// </summary>
    private string[] SafeGetDirectories(string directoryFullName) {

      if (_StrictEnumeration) {
        try {
          return Directory.GetDirectories(directoryFullName, "*");
        } catch (DirectoryNotFoundException) {
          this.VerifyAccessibleRoot();
          return new string[0];
        }
      }
      try {
#if NET_CORE
        return Directory.GetDirectories(directoryFullName, "*", CreateSafeEnumerationOptions());
#else
        return Directory.GetDirectories(directoryFullName);
#endif
      }
      catch (Exception ex) when (IsAccessException(ex)) {
        return new string[0];
      }

    }

#if NET_CORE
    /// <summary>
    /// Same semantics as the classic overloads (hidden/system entries included, non recursive),
    /// but inaccessible entries are skipped without throwing an exception at all.
    /// </summary>
    private static EnumerationOptions CreateSafeEnumerationOptions() {

      EnumerationOptions options = new EnumerationOptions();
      options.IgnoreInaccessible = true;
      options.AttributesToSkip = 0;
      options.RecurseSubdirectories = false;

      return options;
    }
#endif

    /// <summary>Distinguishes a missing child directory from an inaccessible repository root.</summary>
    private void VerifyAccessibleRoot() {
      FileAttributes attributes = File.GetAttributes(_RootDir);
      if ((attributes & FileAttributes.Directory) == 0) {
        throw new IOException("AFS root is not a directory.");
      }
    }

    /// <summary>
    /// Identifies all kinds of exceptions which are caused by missing access to a file system location.
    /// </summary>
    private static bool IsAccessException(Exception ex) {

      return (
        ex is UnauthorizedAccessException ||
        ex is Security.SecurityException ||
        ex is IOException || // includes DirectoryNotFound, PathTooLong, sharing violations, offline drives
        ex is NotSupportedException ||
        ex is ArgumentException
      );
    }

    private IEnumerable<IDictionary<string,string>> BuildAttributes(IEnumerable<string> fileFullNames, params string[] attribNames) {  
      foreach (var fileFullName in fileFullNames) {

        var fi = new FileInfo(fileFullName);
        string fileKey = this.fileFullNameToFileKey(fileFullName);

        yield return this.LoadFileAttributes(fileKey, attribNames);

        //attribs[AfsWellknownAttributeNames.FileFullName] = fileFullName.Substring(_RootDir.Length - 1).Replace(Path.DirectorySeparatorChar, '/');
        //if (attribNames.Contains(AfsWellknownAttributeNames.Directory)) {
        //  attribs[AfsWellknownAttributeNames.Directory] = Path.GetDirectoryName(fileFullName).Substring(_RootDir.Length - 1).Replace(Path.DirectorySeparatorChar, '/');
        //}
        //if (attribNames.Contains(AfsWellknownAttributeNames.FileName)) {
        //  attribs[AfsWellknownAttributeNames.FileName] = Path.GetFileName(fileFullName);
        //}
        //if (attribNames.Contains(AfsWellknownAttributeNames.FileSizeBytes)) {
        //  attribs[AfsWellknownAttributeNames.FileSizeBytes] = fi.Length.ToString();
        //}   
        //if (attribNames.Contains(AfsWellknownAttributeNames.TimeOfCreation)) {
        //  attribs[AfsWellknownAttributeNames.TimeOfCreation] = fi.CreationTime.ToString();
        //}
        //if (attribNames.Contains(AfsWellknownAttributeNames.TimeOfLastWrite)) {
        //  attribs[AfsWellknownAttributeNames.TimeOfLastWrite] = fi.LastWriteTime.ToString();
        //}      
        
      }
    }

    public string[] ListAllFiles(string sortingAttributeName, int limit, int skip) {
      IEnumerable<string> fileFullNames = this.EnumerateFileFullNames(_RootDir, string.Empty, "*");

      //TEMP:
      //string[] dbg = fileFullNames.ToArray(); 


      if (sortingAttributeName.StartsWith("^")) {

        var fileAttribs = this.BuildAttributes(
          fileFullNames, sortingAttributeName.Substring(1), AfsWellknownAttributeNames.FileFullName
        );

        return (
          fileAttribs.OrderByDescending((a) => a[sortingAttributeName.Substring(1)]).
          Skip(skip).
          Take(limit).
          Select((a)=> a[AfsWellknownAttributeNames.FileFullName]).
          ToArray()
        );

      }
      else {

        var fileAttribs = this.BuildAttributes(
          fileFullNames, sortingAttributeName, AfsWellknownAttributeNames.FileFullName
        );

        return (
          fileAttribs.OrderBy((a) => a[sortingAttributeName]).
          Skip(skip).
          Take(limit).
          Select((a)=> a[AfsWellknownAttributeNames.FileFullName]).
          ToArray()
        );
      }
    }

    private bool EvaluateAttribFilter(IDictionary<string,string> attribs, IDictionary<string, string> filter) {
      foreach(var attr in filter) {

        string actualValue = this.GetValueOrEmpty(attribs, attr.Key);

        if (attr.Value != null && attr.Value.Contains("*")) {
          if (!Minimatcher.Check(actualValue, attr.Value)) {
            return false;
          }
        }
        else if (actualValue != attr.Value) {
          return false;
        }

      }
      return true;
    }

    public string[] SearchFilesByAttribute(Dictionary<string, string> attributesToFilter, string sortingAttributeName, int limit, int skip) {

      if (attributesToFilter == null) {
        attributesToFilter = new Dictionary<string, string>();
      }

      bool descending = false;
      if (string.IsNullOrWhiteSpace(sortingAttributeName)) {
        sortingAttributeName = AfsWellknownAttributeNames.FileFullName;
      }
      else if (sortingAttributeName.StartsWith("^")) {
        descending = true;
        sortingAttributeName = sortingAttributeName.Substring(1);
      }

      Dictionary<string, string> remainingFilter = new Dictionary<string, string>(attributesToFilter);
      IEnumerable<string> fileFullNames;

      string directoryFilter;
      if (remainingFilter.TryGetValue(AfsWellknownAttributeNames.Directory, out directoryFilter) && !directoryFilter.Contains("*")) {

        // fast path: only the direct children of one directory are requested
        remainingFilter.Remove(AfsWellknownAttributeNames.Directory);
        string localDir = this.fileKeyToFileFullName(directoryFilter);
        if (_StrictEnumeration || Directory.Exists(localDir)) {
          fileFullNames = SafeGetFiles(localDir, "*");
        }
        else {
          fileFullNames = new string[0];
        }

      }
      else if (remainingFilter.TryGetValue(AfsWellknownAttributeNames.Directory, out directoryFilter)) {

        remainingFilter.Remove(AfsWellknownAttributeNames.Directory);
        string directoryPattern = directoryFilter.TrimEnd('/') + "/*";
        fileFullNames = this.EnumerateFileFullNames(_RootDir, string.Empty, "*").Where(
          (string fullName) => Minimatcher.Check(this.fileFullNameToFileKey(fullName), directoryPattern)
        );

      }
      else {
        fileFullNames = this.EnumerateFileFullNames(_RootDir, string.Empty, "*");
      }

      List<string> includedAttribs = remainingFilter.Keys.ToList();
      includedAttribs.Add(sortingAttributeName);
      includedAttribs.Add(AfsWellknownAttributeNames.FileFullName);

      IEnumerable<IDictionary<string, string>> fileAttribs = this.BuildAttributes(
        fileFullNames, includedAttribs.Distinct().ToArray()
      ).Where(
        (IDictionary<string, string> a) => this.EvaluateAttribFilter(a, remainingFilter)
      );

      if (descending) {
        fileAttribs = fileAttribs.OrderByDescending((a) => this.GetValueOrEmpty(a, sortingAttributeName));
      }
      else {
        fileAttribs = fileAttribs.OrderBy((a) => this.GetValueOrEmpty(a, sortingAttributeName));
      }

      return fileAttribs.Skip(skip).Take(limit).Select(
        (IDictionary<string, string> a) => a[AfsWellknownAttributeNames.FileFullName]
      ).ToArray();

    }

    private string GetValueOrEmpty(IDictionary<string, string> attributes, string attributeName) {

      string value;
      if (attributes.TryGetValue(attributeName, out value) && value != null) {
        return value;
      }

      return string.Empty;
    }

    public string[] SearchFilesByContent(string textWithinContent, Dictionary<string, string> attributesToFilter, string sortingAttributeName, int limit, int skip) {
      return null;
    }

    public Dictionary<string, string>[] LoadFileAttributes(string[] fileKeys, string[] includedAttributeNames) {
      var result  = new List<Dictionary<string, string>>();
      foreach (string fileKey in fileKeys) {
        Dictionary<string, string> attribs = this.LoadFileAttributes(fileKey, includedAttributeNames);
        result.Add(attribs);
      }
      return result.ToArray();
    }

    private Dictionary<string, string> LoadFileAttributes(string fileKey, string[] includedAttributeNames) {
      var attribs = new Dictionary<string, string>();
      string fileFullNameInFsStyle = this.fileKeyToFileFullName(fileKey);

      if(includedAttributeNames.Contains(AfsWellknownAttributeNames.FileFullName))
        attribs[AfsWellknownAttributeNames.FileFullName] = fileKey;

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.Directory))
        attribs[AfsWellknownAttributeNames.Directory] = Path.GetDirectoryName(fileKey.Replace('/', Path.DirectorySeparatorChar)).Replace(Path.DirectorySeparatorChar, '/');

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.FileName))
        attribs[AfsWellknownAttributeNames.FileName] = Path.GetFileName(fileKey.Replace('/', Path.DirectorySeparatorChar));

      bool requiresFileSystemAccess = (
        includedAttributeNames.Contains(AfsWellknownAttributeNames.FileSizeBytes) ||
        includedAttributeNames.Contains(AfsWellknownAttributeNames.TimeOfCreation) ||
        includedAttributeNames.Contains(AfsWellknownAttributeNames.TimeOfLastWrite)
      );
      if (!requiresFileSystemAccess) {
        // name based attributes only -> avoid an expensive file system roundtrip per file
        return attribs;
      }

      var fi = new FileInfo(fileFullNameInFsStyle);
      if (!fi.Exists) {
        // vanished or inaccessible file -> only the name based attributes are available
        return attribs;
      }

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.FileSizeBytes))
        attribs[AfsWellknownAttributeNames.FileSizeBytes] = fi.Length.ToString();

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.TimeOfCreation))
        attribs[AfsWellknownAttributeNames.TimeOfCreation] = fi.CreationTime.ToString("O");

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.TimeOfLastWrite))
        attribs[AfsWellknownAttributeNames.TimeOfLastWrite] = fi.LastWriteTime.ToString("O");

      return attribs;
    }

    public bool CheckFileExists(string fileKey) {
      string fileFullNameInFsStyle = this.fileKeyToFileFullName(fileKey);
      return File.Exists(fileFullNameInFsStyle);
    }

    /// <summary>
    /// Resolves a fileKey or directory to its local path (see 'IAfsLocalPathResolver').
    /// </summary>
    public bool TryResolveLocalPath(string fileKeyOrDirectory, out string localPath) {

      localPath = this.fileKeyToFileFullName(fileKeyOrDirectory);

      return (File.Exists(localPath) || Directory.Exists(localPath));
    }

    /// <summary>
    /// Moves/renames a file (both keys are representing the full name).
    /// </summary>
    public bool UpdateKey(string oldFileKey, string newFileKey) {

      string oldFullName = this.fileKeyToFileFullName(oldFileKey);
      string newFullName = this.fileKeyToFileFullName(newFileKey);

      if (!File.Exists(oldFullName) || File.Exists(newFullName)) {
        return false;
      }

      Directory.CreateDirectory(Path.GetDirectoryName(newFullName));
      File.Move(oldFullName, newFullName);

      return true;
    }

    /// <summary>
    /// Supports renaming (FileName) and moving (Directory). Returns all attributes which are
    /// different to the given ones (including the new key).
    /// </summary>
    public Dictionary<string, string> UpdateAttributes(Dictionary<string, string> attributes) {

      string fileKey;
      if (attributes == null || !attributes.TryGetValue(AfsWellknownAttributeNames.FileFullName, out fileKey)) {
        return null;
      }

      string fullName = this.fileKeyToFileFullName(fileKey);
      if (!File.Exists(fullName)) {
        return null;
      }

      string currentDirectory = this.GetDirectoryOfKey(fileKey);
      string currentFileName = Path.GetFileName(fullName);

      string newDirectory;
      if (!attributes.TryGetValue(AfsWellknownAttributeNames.Directory, out newDirectory) || string.IsNullOrWhiteSpace(newDirectory)) {
        newDirectory = currentDirectory;
      }

      string newFileName;
      if (!attributes.TryGetValue(AfsWellknownAttributeNames.FileName, out newFileName) || string.IsNullOrWhiteSpace(newFileName)) {
        newFileName = currentFileName;
      }

      string newFileKey = this.CombineKey(newDirectory, newFileName);

      if (!string.Equals(newFileKey, fileKey, StringComparison.Ordinal)) {

        bool caseOnlyRename = string.Equals(newFileKey, fileKey, StringComparison.OrdinalIgnoreCase);
        if (!caseOnlyRename && this.CheckFileExists(newFileKey)) {
          return null;
        }

        string newFullName = this.fileKeyToFileFullName(newFileKey);
        Directory.CreateDirectory(Path.GetDirectoryName(newFullName));
        File.Move(fullName, newFullName);

      }

      // build the diff between the requested and the effective values
      Dictionary<string, string> effectiveAttributes = this.LoadFileAttributes(newFileKey, attributes.Keys.ToArray());
      Dictionary<string, string> differences = new Dictionary<string, string>();

      foreach (KeyValuePair<string, string> effectiveAttribute in effectiveAttributes) {

        string requestedValue;
        attributes.TryGetValue(effectiveAttribute.Key, out requestedValue);
        if (!string.Equals(requestedValue, effectiveAttribute.Value, StringComparison.Ordinal)) {
          differences[effectiveAttribute.Key] = effectiveAttribute.Value;
        }

      }

      return differences;
    }

    private string GetDirectoryOfKey(string fileKey) {

      int lastSlashIndex = fileKey.TrimEnd('/').LastIndexOf('/');
      if (lastSlashIndex <= 0) {
        return "/";
      }

      return fileKey.Substring(0, lastSlashIndex);
    }

    private string CombineKey(string directory, string fileName) {

      if (!directory.StartsWith("/")) {
        directory = "/" + directory;
      }

      return directory.TrimEnd('/') + "/" + fileName;
    }

    #region " Content-Access-Operations "

    private string RegisterContentOperation(ContentOperation operation) {

      string otp = Guid.NewGuid().ToString("N");
      lock (_OpenContentOperations) {
        _OpenContentOperations[otp] = operation;
      }

      return otp;
    }

    private ContentOperation TakeContentOperation(string otp) {

      if (string.IsNullOrWhiteSpace(otp)) {
        return null;
      }

      lock (_OpenContentOperations) {
        ContentOperation operation;
        if (_OpenContentOperations.TryGetValue(otp, out operation)) {
          _OpenContentOperations.Remove(otp);
          return operation;
        }
      }

      return null;
    }

    public bool TryBeginCreateNewFile(
      Dictionary<string, string> attributeValues, string contentType,
      out string contentPushOtp, out string intendedFileKeyOnSuccess
    ) {

      contentPushOtp = null;
      intendedFileKeyOnSuccess = null;

      if (attributeValues == null) {
        return false;
      }

      string fileKey;
      if (!attributeValues.TryGetValue(AfsWellknownAttributeNames.FileFullName, out fileKey) || string.IsNullOrWhiteSpace(fileKey)) {

        string directory;
        string fileName;
        attributeValues.TryGetValue(AfsWellknownAttributeNames.Directory, out directory);
        attributeValues.TryGetValue(AfsWellknownAttributeNames.FileName, out fileName);

        if (string.IsNullOrWhiteSpace(fileName)) {
          return false;
        }
        if (string.IsNullOrWhiteSpace(directory)) {
          directory = "/";
        }

        fileKey = this.CombineKey(directory, fileName);
      }

      string fullName = this.fileKeyToFileFullName(fileKey);
      if (File.Exists(fullName)) {
        return false;
      }

      Directory.CreateDirectory(Path.GetDirectoryName(fullName));
      FileStream stream = new FileStream(fullName, FileMode.CreateNew, FileAccess.Write, FileShare.None);

      contentPushOtp = this.RegisterContentOperation(new ContentOperation(stream, true, fullName));
      intendedFileKeyOnSuccess = this.fileFullNameToFileKey(fullName);

      return true;
    }

    public bool TryBeginOverwriteFile(string fileKey, string contentType, out string contentPushOtp) {

      contentPushOtp = null;

      string fullName = this.fileKeyToFileFullName(fileKey);
      if (!File.Exists(fullName)) {
        return false;
      }

      FileStream stream;
      try {
        stream = new FileStream(fullName, FileMode.Truncate, FileAccess.Write, FileShare.None);
      }
      catch (IOException) {
        return false; // locked by another party
      }

      contentPushOtp = this.RegisterContentOperation(new ContentOperation(stream, true, fullName));

      return true;
    }

    public bool TryBeginAppendFileContent(string fileKey, out string contentPushOtp) {

      contentPushOtp = null;

      string fullName = this.fileKeyToFileFullName(fileKey);
      if (!File.Exists(fullName)) {
        return false;
      }

      FileStream stream;
      try {
        stream = new FileStream(fullName, FileMode.Append, FileAccess.Write, FileShare.None);
      }
      catch (IOException) {
        return false; // locked by another party
      }

      contentPushOtp = this.RegisterContentOperation(new ContentOperation(stream, true, fullName));

      return true;
    }

    public bool TryBeginPullFileContent(
      string fileKey, out string contentType, out long contentSizeBytes, out string contentPullOtp
    ) {

      contentType = null;
      contentSizeBytes = 0;
      contentPullOtp = null;

      string fullName = this.fileKeyToFileFullName(fileKey);
      if (!File.Exists(fullName)) {
        return false;
      }

      FileStream stream;
      try {
        stream = new FileStream(fullName, FileMode.Open, FileAccess.Read, FileShare.Read);
      }
      catch (IOException) {
        return false; // locked by another party
      }

      bool transferred = false;
      try {
        contentType = AfsMimeTypes.GetMimeTypeByFileName(fullName);
        contentSizeBytes = stream.Length;
        contentPullOtp = this.RegisterContentOperation(new ContentOperation(stream, false, fullName));
        transferred = true;
        return true;
      } finally {
        if (!transferred) { stream.Dispose(); }
      }
    }

    public void ContentOperationComplete(string contentPushOrPullOtp) {

      ContentOperation operation = this.TakeContentOperation(contentPushOrPullOtp);
      if (operation != null) {
        operation.Stream.Dispose();
      }

    }

    public bool TryPushFileContent(ref string contentPushOtp, byte[] content, bool willContinuePush) {

      ContentOperation operation = this.TakeContentOperation(contentPushOtp);
      if (operation == null) { return false; }
      if (!operation.IsPush) {
        operation.Stream.Dispose();
        return false;
      }

      bool transferred = false;
      try {
        if (content != null && content.Length > 0) {
          operation.Stream.Write(content, 0, content.Length);
        }
        if (willContinuePush) {
          contentPushOtp = this.RegisterContentOperation(operation);
          transferred = true;
        } else {
          operation.Stream.Flush(true);
          contentPushOtp = null;
        }
        return true;
      } finally {
        if (!transferred) { operation.Stream.Dispose(); }
      }
    }

    public bool TryPullFileContent(
      ref string contentPullOtp, out byte[] content, bool willContinuePull, long byteOffset, long byteCount
    ) {

      content = null;

      ContentOperation operation = this.TakeContentOperation(contentPullOtp);
      if (operation == null) { return false; }
      if (operation.IsPush) {
        operation.Stream.Dispose();
        return false;
      }

      FileStream stream = operation.Stream;
      bool transferred = false;
      try {
        if (byteOffset >= 0) { stream.Position = Math.Min(byteOffset, stream.Length); }
        long remaining = stream.Length - stream.Position;
        if (byteCount < 0 || byteCount > remaining) { byteCount = remaining; }
        content = new byte[byteCount];
        int totalRead = 0;
        while (totalRead < byteCount) {
          int read = stream.Read(content, totalRead, (int)Math.Min(int.MaxValue, byteCount - totalRead));
          if (read <= 0) { break; }
          totalRead += read;
        }
        if (totalRead < content.Length) { Array.Resize(ref content, totalRead); }
        if (willContinuePull) {
          contentPullOtp = this.RegisterContentOperation(operation);
          transferred = true;
        } else {
          contentPullOtp = null;
        }
        return true;
      } finally {
        if (!transferred) { stream.Dispose(); }
      }
    }

    #endregion

    public bool TryDeleteFile(string fileKey) {
      string fileFullNameInFsStyle = this.fileKeyToFileFullName(fileKey);
      try {
        File.Delete(fileFullNameInFsStyle);
        return true;
      }
      catch (Exception ex){ 
      }
      return false;
    }

    public byte[] LoadThumnail(string fileKey, int sizePx, bool square) {
      //TODO: unter windows mit passender API-LIB!!!!
      return null;
    }

    #region " ManagedValueRange "

    /// <summary>
    /// For the 'Directory' attribute, this returns directory keys (like '/sub/dir').
    /// A filter like '/sub/*' returns only the direct children (non recursive).
    /// </summary>
    public string[] GetValueRange(string attributeName, string filter, out bool isReadOnly) {

      isReadOnly = false;

      if (attributeName != AfsWellknownAttributeNames.Directory) {
        isReadOnly = true;
        return null;
      }

      if (!string.IsNullOrWhiteSpace(filter) && filter.EndsWith("/*") && !filter.Substring(0, filter.Length - 2).Contains("*")) {

        // fast path: direct children only
        string parentKey = filter.Substring(0, filter.Length - 2);
        if (string.IsNullOrEmpty(parentKey)) {
          parentKey = "/";
        }

        string parentFullName = this.fileKeyToFileFullName(parentKey);
        if (!_StrictEnumeration && !Directory.Exists(parentFullName)) {
          return new string[0];
        }

        List<string> children = new List<string>();
        foreach (string subDir in SafeGetDirectories(parentFullName)) {
          children.Add(this.fileFullNameToFileKey(subDir));
        }

        return children.ToArray();
      }

      List<string> allDirectoryKeys = new List<string>();
      this.CollectDirectoryKeysRecursive(_RootDir, allDirectoryKeys);

      if (string.IsNullOrWhiteSpace(filter) || filter == "*" || filter == "**") {
        return allDirectoryKeys.ToArray();
      }

      return Minimatcher.FilterMulti(allDirectoryKeys, filter).ToArray();
    }

    private void CollectDirectoryKeysRecursive(string directoryFullName, List<string> target) {

      foreach (string subDir in SafeGetDirectories(directoryFullName)) {
        target.Add(this.fileFullNameToFileKey(subDir));
        this.CollectDirectoryKeysRecursive(subDir, target);
      }

    }

    /// <summary>
    /// For the 'Directory' attribute, this creates a new directory.
    /// </summary>
    public bool TryAddToValueRange(string attributeName, string valueToAdd) {

      if (attributeName != AfsWellknownAttributeNames.Directory || string.IsNullOrWhiteSpace(valueToAdd)) {
        return false;
      }

      string fullName = this.fileKeyToFileFullName(valueToAdd);
      if (File.Exists(fullName)) {
        return false;
      }

      Directory.CreateDirectory(fullName);

      return true;
    }

    /// <summary>
    /// For the 'Directory' attribute, this removes an EMPTY directory.
    /// </summary>
    public bool TryRemoveFromValueRange(string attributeName, string valueToRemove) {

      if (attributeName != AfsWellknownAttributeNames.Directory || string.IsNullOrWhiteSpace(valueToRemove)) {
        return false;
      }

      string fullName = this.fileKeyToFileFullName(valueToRemove);
      if (string.Equals(fullName.TrimEnd(Path.DirectorySeparatorChar), _RootDir.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) {
        return false; // the root itself cannot be removed
      }

      if (!Directory.Exists(fullName)) {
        return false;
      }

      try {
        Directory.Delete(fullName, false);
      }
      catch (IOException) {
        return false; // not empty
      }

      return true;
    }

    #endregion

  }

}
