using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Utils;

namespace System.IO.Abstraction {

  /// <summary>
  /// Common IAfsRepository implementation for remote file servers (e.g. FTP/FTPS, SFTP or Git), which are accessed via
  /// pooled 'IAfsRemoteFileSession's. Provides the same semantics as the 'AfsLocalRepository' (keys like '/dir/file',
  /// managed 'Directory' value range, OTP based content operations).
  /// </summary>
  [DebuggerDisplay("{InfoString}")]
  public abstract class AfsRemoteRepositoryBase : IAfsRepository {

    private static readonly TimeSpan _ListingCacheTtl = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan _StaleOperationTimeout = TimeSpan.FromMinutes(10);

    #region " nested types "

    private class CachedListing {

      private AfsRemoteEntry[] _Entries;
      private DateTime _LoadedUtc;

      public CachedListing(AfsRemoteEntry[] entries) {
        _Entries = entries;
        _LoadedUtc = DateTime.UtcNow;
      }

      /// <summary>
      /// Null = the directory does not exist.
      /// </summary>
      public AfsRemoteEntry[] Entries {
        get {
          return _Entries;
        }
      }

      public DateTime LoadedUtc {
        get {
          return _LoadedUtc;
        }
      }

    }

    /// <summary>
    /// Represents a currently open Content-Access-Operation (addressed via OTP).
    /// Push operations are spooled into a temporary file and uploaded as a whole when they are completed.
    /// Pull operations keep a leased session and an open read stream between the chunks.
    /// </summary>
    private class ContentOperation {

      private bool _IsPush;
      private string _FileKey;
      private bool _IsCreateNew;
      private bool _IsAppend;
      private FileStream _Spool;
      private long _Size;
      private long _Position;
      private IAfsRemoteFileSession _Session;
      private Stream _Stream;
      private DateTime _LastAccessUtc;

      public ContentOperation(bool isPush, string fileKey, bool isCreateNew, bool isAppend, long size) {

        _IsPush = isPush;
        _FileKey = fileKey;
        _IsCreateNew = isCreateNew;
        _IsAppend = isAppend;
        _Size = size;
        _LastAccessUtc = DateTime.UtcNow;

        if (isPush) {
          _Spool = new FileStream(
            Path.GetTempFileName(), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose
          );
        }

      }

      public bool IsPush {
        get {
          return _IsPush;
        }
      }

      public string FileKey {
        get {
          return _FileKey;
        }
      }

      public bool IsCreateNew {
        get {
          return _IsCreateNew;
        }
      }

      public bool IsAppend {
        get {
          return _IsAppend;
        }
      }

      public FileStream Spool {
        get {
          return _Spool;
        }
      }

      public long Size {
        get {
          return _Size;
        }
      }

      public long Position {
        get {
          return _Position;
        }
        set {
          _Position = value;
        }
      }

      public IAfsRemoteFileSession Session {
        get {
          return _Session;
        }
        set {
          _Session = value;
        }
      }

      public Stream Stream {
        get {
          return _Stream;
        }
        set {
          _Stream = value;
        }
      }

      public DateTime LastAccessUtc {
        get {
          return _LastAccessUtc;
        }
        set {
          _LastAccessUtc = value;
        }
      }

    }

    #endregion

    private AfsRemoteSessionPool _Pool;
    private string _RootPath;
    private Dictionary<string, CachedListing> _ListingCache = new Dictionary<string, CachedListing>(StringComparer.Ordinal);
    private Dictionary<string, ContentOperation> _OpenContentOperations = new Dictionary<string, ContentOperation>();

    /// <summary>
    /// Creates the repository.
    /// </summary>
    /// <param name="pool">The session pool (owned by the caller, it is NOT disposed by the repository).</param>
    /// <param name="rootPath">The server directory, which is represented as root ('/') of the repository.</param>
    protected AfsRemoteRepositoryBase(AfsRemoteSessionPool pool, string rootPath) {

      if (pool == null) {
        throw new ArgumentNullException(nameof(pool));
      }

      _Pool = pool;
      _RootPath = NormalizeKey(rootPath);
    }

    /// <summary>
    /// The session pool used by this repository.
    /// </summary>
    protected AfsRemoteSessionPool Pool {
      get {
        return _Pool;
      }
    }

    /// <summary>
    /// The normalized root path on the server ('/' or '/a/b').
    /// </summary>
    public string RootPath {
      get {
        return _RootPath;
      }
    }

    /// <summary>
    /// True, if the protocol supports appending content to existing files.
    /// </summary>
    protected virtual bool SupportsAppend {
      get {
        return true;
      }
    }

    /// <summary>
    /// True, if the parent directories of a file must be created explicitly before the file is written or moved.
    /// Backends with implicit directories (like Git, where a directory exists as long as it contains a file) return false.
    /// </summary>
    protected virtual bool RequiresExplicitParentDirectories {
      get {
        return true;
      }
    }

    /// <summary>
    /// True, if directory listings should be cached for a few seconds. Backends which already provide listings
    /// from a local snapshot (and whose changes can implicitly affect ancestor directories) return false.
    /// </summary>
    protected virtual bool UseListingCache {
      get {
        return true;
      }
    }

    /// <summary>
    /// True, if the repository must not be modified (all write operations are rejected).
    /// </summary>
    protected virtual bool IsReadOnly {
      get {
        return false;
      }
    }

    /// <summary>
    /// Returns the content size of a file for a pull operation. The default implementation returns the size of the
    /// listing entry - backends which cannot provide the size within the listing (Size = -1) must override this.
    /// </summary>
    /// <param name="remotePath">The absolute path of the file on the server.</param>
    /// <param name="entry">The listing entry of the file.</param>
    protected virtual long ResolveContentSize(string remotePath, AfsRemoteEntry entry) {
      return entry.Size;
    }

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    internal virtual string InfoString {
      get {
        return this.GetOriginIdentity();
      }
    }

    public abstract string GetOriginIdentity();

    #region " key/path helpers "

    /// <summary>
    /// Normalizes a key to '/a/b' (or '/' for the root). Relative segments ('.', '..') are rejected
    /// to protect against path traversal out of the root path.
    /// </summary>
    public static string NormalizeKey(string key) {

      if (string.IsNullOrWhiteSpace(key)) {
        return "/";
      }

      string[] segments = key.Replace('\\', '/').Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
      foreach (string segment in segments) {

        if (segment == "." || segment == "..") {
          throw new UnauthorizedAccessException("The given key is pointing outside of the repository root!");
        }

      }

      return "/" + string.Join("/", segments);
    }

    /// <summary>
    /// Converts a (normalized) key to the absolute path on the server.
    /// </summary>
    protected string ToRemotePath(string normalizedKey) {

      if (_RootPath == "/") {
        return normalizedKey;
      }

      if (normalizedKey == "/") {
        return _RootPath;
      }

      return _RootPath + normalizedKey;
    }

    private static string GetParentKey(string normalizedKey) {

      int lastSlashIndex = normalizedKey.LastIndexOf('/');
      if (lastSlashIndex <= 0) {
        return "/";
      }

      return normalizedKey.Substring(0, lastSlashIndex);
    }

    private static string GetNameOfKey(string normalizedKey) {

      int lastSlashIndex = normalizedKey.LastIndexOf('/');

      return normalizedKey.Substring(lastSlashIndex + 1);
    }

    private static string CombineKey(string directoryKey, string name) {

      if (directoryKey == "/") {
        return "/" + name;
      }

      return directoryKey + "/" + name;
    }

    #endregion

    #region " listing (cached) "

    /// <summary>
    /// Returns the entries of a directory (null, if it does not exist). Listings are cached for a few seconds,
    /// because the explorer usually requests the same directory several times in a row.
    /// </summary>
    private AfsRemoteEntry[] ListEntries(string directoryKey) {

      string remotePath = this.ToRemotePath(directoryKey);

      if (!this.UseListingCache) {
        return _Pool.Execute<AfsRemoteEntry[]>((IAfsRemoteFileSession s) => s.ListDirectory(remotePath));
      }

      lock (_ListingCache) {

        CachedListing cached;
        if (_ListingCache.TryGetValue(directoryKey, out cached) && DateTime.UtcNow - cached.LoadedUtc < _ListingCacheTtl) {
          return cached.Entries;
        }

      }

      AfsRemoteEntry[] entries = _Pool.Execute<AfsRemoteEntry[]>((IAfsRemoteFileSession s) => s.ListDirectory(remotePath));

      lock (_ListingCache) {
        _ListingCache[directoryKey] = new CachedListing(entries);
      }

      return entries;
    }

    /// <summary>
    /// Drops the cached listing of a directory (and of all sub directories).
    /// </summary>
    private void InvalidateListing(string directoryKey) {

      lock (_ListingCache) {

        string prefix = directoryKey.TrimEnd('/') + "/";
        string[] keysToRemove = _ListingCache.Keys.Where(
          (string k) => k == directoryKey || k.StartsWith(prefix, StringComparison.Ordinal)
        ).ToArray();

        foreach (string key in keysToRemove) {
          _ListingCache.Remove(key);
        }

      }

    }

    /// <summary>
    /// Returns the entry for a key (file or directory) or null.
    /// </summary>
    private AfsRemoteEntry FindEntry(string normalizedKey) {

      if (normalizedKey == "/") {
        return null;
      }

      AfsRemoteEntry[] entries = this.ListEntries(GetParentKey(normalizedKey));
      if (entries == null) {
        return null;
      }

      string name = GetNameOfKey(normalizedKey);

      return entries.FirstOrDefault((AfsRemoteEntry e) => string.Equals(e.Name, name, StringComparison.Ordinal));
    }

    private AfsRemoteEntry FindFile(string normalizedKey) {

      AfsRemoteEntry entry = this.FindEntry(normalizedKey);
      if (entry == null || entry.IsDirectory) {
        return null;
      }

      return entry;
    }

    private void CollectFilesRecursive(string directoryKey, List<KeyValuePair<string, AfsRemoteEntry>> target) {

      AfsRemoteEntry[] entries = this.ListEntries(directoryKey);
      if (entries == null) {
        return;
      }

      foreach (AfsRemoteEntry entry in entries) {

        string key = CombineKey(directoryKey, entry.Name);
        if (entry.IsDirectory) {
          this.CollectFilesRecursive(key, target);
        }
        else {
          target.Add(new KeyValuePair<string, AfsRemoteEntry>(key, entry));
        }

      }

    }

    private void CollectDirectoryKeysRecursive(string directoryKey, List<string> target) {

      AfsRemoteEntry[] entries = this.ListEntries(directoryKey);
      if (entries == null) {
        return;
      }

      foreach (AfsRemoteEntry entry in entries) {

        if (entry.IsDirectory) {
          string key = CombineKey(directoryKey, entry.Name);
          target.Add(key);
          this.CollectDirectoryKeysRecursive(key, target);
        }

      }

    }

    /// <summary>
    /// Creates the given directory (including all missing parent directories) below the root path.
    /// </summary>
    private void EnsureDirectory(IAfsRemoteFileSession session, string directoryKey) {

      if (directoryKey == "/") {
        return;
      }

      string currentKey = "/";
      foreach (string segment in directoryKey.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries)) {

        AfsRemoteEntry[] entries = session.ListDirectory(this.ToRemotePath(currentKey));
        string childKey = CombineKey(currentKey, segment);

        bool exists = (
          entries != null &&
          entries.Any((AfsRemoteEntry e) => e.IsDirectory && string.Equals(e.Name, segment, StringComparison.Ordinal))
        );

        if (!exists) {
          session.CreateDirectory(this.ToRemotePath(childKey));
          this.InvalidateListing(currentKey);
        }

        currentKey = childKey;
      }

    }

    #endregion

    #region " capabilities & attributes "

    public AfsRepositoryCapabilities GetCapabilities() {

      AfsRepositoryCapabilities capabilities = new AfsRepositoryCapabilities();
      capabilities.CanListFilesAndAttributes = true;
      capabilities.CanSearchFilesByContent = false;
      capabilities.CanUpdateKeys = !this.IsReadOnly;
      capabilities.CanUpdateAttributes = !this.IsReadOnly;
      capabilities.CanLoadThumnails = false;
      capabilities.CanCreateNewFile = !this.IsReadOnly;
      capabilities.CanCreateOverwriteFile = !this.IsReadOnly;
      capabilities.CanAppendContent = (this.SupportsAppend && !this.IsReadOnly);
      capabilities.CanDeleteFile = !this.IsReadOnly;
      capabilities.CanDownloadFileContent = true;

      return capabilities;
    }

    public AfsAttributeDescriptor[] GetAvailableAttributes() {

      return new AfsAttributeDescriptor[] {
        AfsWellknownAttributes.FileFullName(),
        AfsWellknownAttributes.FileName(updatable: !this.IsReadOnly),
        AfsWellknownAttributes.Directory(updatable: !this.IsReadOnly),
        AfsWellknownAttributes.FileSizeBytes(),
        AfsWellknownAttributes.TimeOfCreation(),
        AfsWellknownAttributes.TimeOfLastWrite()
      };
    }

    public bool CanDelete(string[] fileKeys) {
      return !this.IsReadOnly;
    }

    public bool CanOverwrite(string[] fileKeys) {
      return !this.IsReadOnly;
    }

    public bool CanDownloadContent(string[] fileKeys) {
      return true;
    }

    public bool CanUpdateAttributes(string[] fileKeys) {
      return !this.IsReadOnly;
    }

    /// <summary>
    /// Builds the requested attributes of a file (the entry can be null, if only name based attributes are available).
    /// </summary>
    private Dictionary<string, string> BuildAttributes(string normalizedKey, AfsRemoteEntry entry, string[] includedAttributeNames) {

      Dictionary<string, string> attributes = new Dictionary<string, string>();

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.FileFullName)) {
        attributes[AfsWellknownAttributeNames.FileFullName] = normalizedKey;
      }

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.Directory)) {
        attributes[AfsWellknownAttributeNames.Directory] = GetParentKey(normalizedKey);
      }

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.FileName)) {
        attributes[AfsWellknownAttributeNames.FileName] = GetNameOfKey(normalizedKey);
      }

      if (entry == null) {
        return attributes;
      }

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.FileSizeBytes) && entry.Size >= 0) {
        attributes[AfsWellknownAttributeNames.FileSizeBytes] = entry.Size.ToString();
      }

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.TimeOfCreation) && entry.CreatedUtc != DateTime.MinValue) {
        attributes[AfsWellknownAttributeNames.TimeOfCreation] = DateTime.SpecifyKind(entry.CreatedUtc, DateTimeKind.Utc).ToString("O");
      }

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.TimeOfLastWrite) && entry.LastWriteUtc != DateTime.MinValue) {
        attributes[AfsWellknownAttributeNames.TimeOfLastWrite] = DateTime.SpecifyKind(entry.LastWriteUtc, DateTimeKind.Utc).ToString("O");
      }

      return attributes;
    }

    public Dictionary<string, string>[] LoadFileAttributes(string[] fileKeys, string[] includedAttributeNames) {

      List<Dictionary<string, string>> result = new List<Dictionary<string, string>>();

      bool requiresServerAccess = (
        includedAttributeNames.Contains(AfsWellknownAttributeNames.FileSizeBytes) ||
        includedAttributeNames.Contains(AfsWellknownAttributeNames.TimeOfCreation) ||
        includedAttributeNames.Contains(AfsWellknownAttributeNames.TimeOfLastWrite)
      );

      foreach (string fileKey in fileKeys) {

        string normalizedKey = NormalizeKey(fileKey);

        AfsRemoteEntry entry = null;
        if (requiresServerAccess) {
          entry = this.FindFile(normalizedKey);
        }

        result.Add(this.BuildAttributes(normalizedKey, entry, includedAttributeNames));
      }

      return result.ToArray();
    }

    public bool CheckFileExists(string fileKey) {

      return (this.FindFile(NormalizeKey(fileKey)) != null);
    }

    #endregion

    #region " listing & searching "

    public string[] ListAllFiles(string sortingAttributeName, int limit, int skip) {

      return this.SearchFilesByAttribute(null, sortingAttributeName, limit, skip);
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
      List<KeyValuePair<string, AfsRemoteEntry>> files = new List<KeyValuePair<string, AfsRemoteEntry>>();

      string directoryFilter;
      if (remainingFilter.TryGetValue(AfsWellknownAttributeNames.Directory, out directoryFilter) && directoryFilter != null && !directoryFilter.Contains("*")) {

        // fast path: only the direct children of one directory are requested
        remainingFilter.Remove(AfsWellknownAttributeNames.Directory);

        string directoryKey = NormalizeKey(directoryFilter);
        AfsRemoteEntry[] entries = this.ListEntries(directoryKey);
        if (entries != null) {

          foreach (AfsRemoteEntry entry in entries) {
            if (!entry.IsDirectory) {
              files.Add(new KeyValuePair<string, AfsRemoteEntry>(CombineKey(directoryKey, entry.Name), entry));
            }
          }

        }

      }
      else if (directoryFilter != null) {

        remainingFilter.Remove(AfsWellknownAttributeNames.Directory);

        string directoryPattern = directoryFilter.TrimEnd('/') + "/*";
        List<KeyValuePair<string, AfsRemoteEntry>> allFiles = new List<KeyValuePair<string, AfsRemoteEntry>>();
        this.CollectFilesRecursive("/", allFiles);

        files.AddRange(allFiles.Where(
          (KeyValuePair<string, AfsRemoteEntry> f) => Minimatcher.Check(f.Key, directoryPattern)
        ));

      }
      else {
        this.CollectFilesRecursive("/", files);
      }

      List<string> includedAttributes = remainingFilter.Keys.ToList();
      includedAttributes.Add(sortingAttributeName);
      includedAttributes.Add(AfsWellknownAttributeNames.FileFullName);
      string[] includedAttributeNames = includedAttributes.Distinct().ToArray();

      IEnumerable<Dictionary<string, string>> fileAttributes = files.Select(
        (KeyValuePair<string, AfsRemoteEntry> f) => this.BuildAttributes(f.Key, f.Value, includedAttributeNames)
      ).Where(
        (Dictionary<string, string> a) => this.EvaluateAttributeFilter(a, remainingFilter)
      );

      if (descending) {
        fileAttributes = fileAttributes.OrderByDescending((Dictionary<string, string> a) => GetValueOrEmpty(a, sortingAttributeName), StringComparer.Ordinal);
      }
      else {
        fileAttributes = fileAttributes.OrderBy((Dictionary<string, string> a) => GetValueOrEmpty(a, sortingAttributeName), StringComparer.Ordinal);
      }

      return fileAttributes.Skip(skip).Take(limit).Select(
        (Dictionary<string, string> a) => a[AfsWellknownAttributeNames.FileFullName]
      ).ToArray();
    }

    private bool EvaluateAttributeFilter(Dictionary<string, string> attributes, Dictionary<string, string> filter) {

      foreach (KeyValuePair<string, string> filterEntry in filter) {

        string actualValue = GetValueOrEmpty(attributes, filterEntry.Key);

        if (filterEntry.Value != null && filterEntry.Value.Contains("*")) {
          if (!Minimatcher.Check(actualValue, filterEntry.Value)) {
            return false;
          }
        }
        else if (actualValue != filterEntry.Value) {
          return false;
        }

      }

      return true;
    }

    private static string GetValueOrEmpty(Dictionary<string, string> attributes, string attributeName) {

      string value;
      if (attributes.TryGetValue(attributeName, out value) && value != null) {
        return value;
      }

      return string.Empty;
    }

    public string[] SearchFilesByContent(string textWithinContent, Dictionary<string, string> attributesToFilter, string sortingAttributeName, int limit, int skip) {
      return null;
    }

    #endregion

    #region " moving, renaming & deleting "

    /// <summary>
    /// Moves/renames a file (both keys are representing the full name).
    /// </summary>
    public bool UpdateKey(string oldFileKey, string newFileKey) {

      if (this.IsReadOnly) {
        return false;
      }

      string oldKey = NormalizeKey(oldFileKey);
      string newKey = NormalizeKey(newFileKey);

      if (this.FindFile(oldKey) == null || this.FindEntry(newKey) != null) {
        return false;
      }

      string newParentKey = GetParentKey(newKey);

      _Pool.Execute((IAfsRemoteFileSession session) => {
        if (this.RequiresExplicitParentDirectories) {
          this.EnsureDirectory(session, newParentKey);
        }
        session.Rename(this.ToRemotePath(oldKey), this.ToRemotePath(newKey));
      });

      this.InvalidateListing(GetParentKey(oldKey));
      this.InvalidateListing(newParentKey);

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

      string currentKey = NormalizeKey(fileKey);
      if (this.FindFile(currentKey) == null) {
        return null;
      }

      string currentDirectory = GetParentKey(currentKey);
      string currentFileName = GetNameOfKey(currentKey);

      string newDirectory;
      if (!attributes.TryGetValue(AfsWellknownAttributeNames.Directory, out newDirectory) || string.IsNullOrWhiteSpace(newDirectory)) {
        newDirectory = currentDirectory;
      }

      string newFileName;
      if (!attributes.TryGetValue(AfsWellknownAttributeNames.FileName, out newFileName) || string.IsNullOrWhiteSpace(newFileName)) {
        newFileName = currentFileName;
      }

      if (newFileName.Contains("/") || newFileName.Contains("\\")) {
        return null;
      }

      string newKey = CombineKey(NormalizeKey(newDirectory), newFileName);
      Dictionary<string, string> changedAttributes = new Dictionary<string, string>();

      if (newKey == currentKey) {
        return changedAttributes;
      }

      if (!this.UpdateKey(currentKey, newKey)) {
        return null;
      }

      if (newKey != fileKey) {
        changedAttributes[AfsWellknownAttributeNames.FileFullName] = newKey;
      }

      string givenDirectory;
      attributes.TryGetValue(AfsWellknownAttributeNames.Directory, out givenDirectory);
      if (GetParentKey(newKey) != givenDirectory) {
        changedAttributes[AfsWellknownAttributeNames.Directory] = GetParentKey(newKey);
      }

      string givenFileName;
      attributes.TryGetValue(AfsWellknownAttributeNames.FileName, out givenFileName);
      if (newFileName != givenFileName) {
        changedAttributes[AfsWellknownAttributeNames.FileName] = newFileName;
      }

      return changedAttributes;
    }

    public bool TryDeleteFile(string key) {

      if (this.IsReadOnly) {
        return false;
      }

      string normalizedKey = NormalizeKey(key);
      if (this.FindFile(normalizedKey) == null) {
        return false;
      }

      _Pool.Execute((IAfsRemoteFileSession session) => session.DeleteFile(this.ToRemotePath(normalizedKey)));
      this.InvalidateListing(GetParentKey(normalizedKey));

      return true;
    }

    public byte[] LoadThumnail(string fileKey, int sizePx, bool square) {
      return null;
    }

    #endregion

    #region " Content-Access-Operations "

    private string RegisterContentOperation(ContentOperation operation) {

      operation.LastAccessUtc = DateTime.UtcNow;
      string otp = Guid.NewGuid().ToString("N");
      List<ContentOperation> staleOperations = new List<ContentOperation>();

      lock (_OpenContentOperations) {

        // abandoned operations would block a pooled session (pull) or a temp file (push) forever
        string[] staleOtps = _OpenContentOperations.Where(
          (KeyValuePair<string, ContentOperation> o) => DateTime.UtcNow - o.Value.LastAccessUtc > _StaleOperationTimeout
        ).Select((KeyValuePair<string, ContentOperation> o) => o.Key).ToArray();

        foreach (string staleOtp in staleOtps) {
          staleOperations.Add(_OpenContentOperations[staleOtp]);
          _OpenContentOperations.Remove(staleOtp);
        }

        _OpenContentOperations[otp] = operation;
      }

      foreach (ContentOperation staleOperation in staleOperations) {
        this.DiscardOperation(staleOperation);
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

    /// <summary>
    /// Releases all resources of an operation WITHOUT committing it.
    /// </summary>
    private void DiscardOperation(ContentOperation operation) {

      if (operation.IsPush) {
        operation.Spool.Dispose();
      }
      else {
        this.ClosePullStream(operation);
      }

    }

    /// <summary>
    /// Uploads the spooled content of a push operation (and releases the spool).
    /// </summary>
    private void CommitPush(ContentOperation operation) {

      string fileKey = operation.FileKey;
      string parentKey = GetParentKey(fileKey);

      try {

        _Pool.Execute((IAfsRemoteFileSession session) => {

          if (operation.IsCreateNew) {

            if (this.RequiresExplicitParentDirectories) {
              this.EnsureDirectory(session, parentKey);
            }

            // re-check (without cache) - the file could have been created in the meantime
            AfsRemoteEntry[] entries = session.ListDirectory(this.ToRemotePath(parentKey));
            string name = GetNameOfKey(fileKey);
            if (entries != null && entries.Any((AfsRemoteEntry e) => string.Equals(e.Name, name, StringComparison.Ordinal))) {
              throw new IOException("The file '" + fileKey + "' was created by another party in the meantime.");
            }

          }

          operation.Spool.Position = 0;
          session.Upload(operation.Spool, this.ToRemotePath(fileKey), operation.IsAppend);

        });

      }
      finally {
        operation.Spool.Dispose();
        this.InvalidateListing(parentKey);
      }

    }

    private void ClosePullStream(ContentOperation operation) {

      if (operation.Session == null) {
        return;
      }

      // a session, whose transfer was aborted, is not reused (the server state is uncertain)
      bool isReusable = (operation.Position >= operation.Size);

      if (operation.Stream != null) {

        try {
          operation.Stream.Dispose();
        }
        catch (IOException) {
          isReusable = false;
        }

      }

      _Pool.Return(operation.Session, isReusable);
      operation.Stream = null;
      operation.Session = null;
    }

    public bool TryBeginCreateNewFile(
      Dictionary<string, string> attributeValues, string contentType,
      out string contentPushOtp, out string intendedFileKeyOnSuccess
    ) {

      contentPushOtp = null;
      intendedFileKeyOnSuccess = null;

      if (attributeValues == null || this.IsReadOnly) {
        return false;
      }

      string fileKey;
      if (!attributeValues.TryGetValue(AfsWellknownAttributeNames.FileFullName, out fileKey) || string.IsNullOrWhiteSpace(fileKey)) {

        string directory;
        string fileName;
        attributeValues.TryGetValue(AfsWellknownAttributeNames.Directory, out directory);
        attributeValues.TryGetValue(AfsWellknownAttributeNames.FileName, out fileName);

        if (string.IsNullOrWhiteSpace(fileName) || fileName.Contains("/") || fileName.Contains("\\")) {
          return false;
        }

        fileKey = CombineKey(NormalizeKey(directory), fileName);
      }

      string normalizedKey = NormalizeKey(fileKey);
      if (normalizedKey == "/" || this.FindEntry(normalizedKey) != null) {
        return false;
      }

      ContentOperation operation = new ContentOperation(true, normalizedKey, true, false, 0);
      contentPushOtp = this.RegisterContentOperation(operation);
      intendedFileKeyOnSuccess = normalizedKey;

      return true;
    }

    /// <summary>
    /// Note: the existing content is replaced when the push is completed (not when it begins).
    /// </summary>
    public bool TryBeginOverwriteFile(string fileKey, string contentType, out string contentPushOtp) {

      contentPushOtp = null;

      if (this.IsReadOnly) {
        return false;
      }

      string normalizedKey = NormalizeKey(fileKey);
      if (this.FindFile(normalizedKey) == null) {
        return false;
      }

      ContentOperation operation = new ContentOperation(true, normalizedKey, false, false, 0);
      contentPushOtp = this.RegisterContentOperation(operation);

      return true;
    }

    public bool TryBeginAppendFileContent(string fileKey, out string contentPushOtp) {

      contentPushOtp = null;

      if (!this.SupportsAppend || this.IsReadOnly) {
        return false;
      }

      string normalizedKey = NormalizeKey(fileKey);
      if (this.FindFile(normalizedKey) == null) {
        return false;
      }

      ContentOperation operation = new ContentOperation(true, normalizedKey, false, true, 0);
      contentPushOtp = this.RegisterContentOperation(operation);

      return true;
    }

    public bool TryBeginPullFileContent(
      string fileKey, out string contentType, out long contentSizeBytes, out string contentPullOtp
    ) {

      contentType = null;
      contentSizeBytes = 0;
      contentPullOtp = null;

      string normalizedKey = NormalizeKey(fileKey);
      AfsRemoteEntry entry = this.FindFile(normalizedKey);
      if (entry == null) {
        return false;
      }

      long size = this.ResolveContentSize(this.ToRemotePath(normalizedKey), entry);

      // the read stream is opened lazily with the first chunk (at the requested offset)
      ContentOperation operation = new ContentOperation(false, normalizedKey, false, false, size);

      contentType = AfsMimeTypes.GetMimeTypeByFileName(entry.Name);
      contentSizeBytes = size;
      contentPullOtp = this.RegisterContentOperation(operation);

      return true;
    }

    public void ContentOperationComplete(string contentPushOrPullOtp) {

      ContentOperation operation = this.TakeContentOperation(contentPushOrPullOtp);
      if (operation == null) {
        return;
      }

      if (operation.IsPush) {
        this.CommitPush(operation);
      }
      else {
        this.ClosePullStream(operation);
      }

    }

    public bool TryPushFileContent(ref string contentPushOtp, byte[] content, bool willContinuePush) {

      ContentOperation operation = this.TakeContentOperation(contentPushOtp);
      if (operation == null || !operation.IsPush) {
        return false;
      }

      if (content != null && content.Length > 0) {
        operation.Spool.Write(content, 0, content.Length);
      }

      if (willContinuePush) {
        contentPushOtp = this.RegisterContentOperation(operation);
      }
      else {
        contentPushOtp = null;
        this.CommitPush(operation);
      }

      return true;
    }

    public bool TryPullFileContent(
      ref string contentPullOtp, out byte[] content, bool willContinuePull, long byteOffset, long byteCount
    ) {

      content = null;

      ContentOperation operation = this.TakeContentOperation(contentPullOtp);
      if (operation == null || operation.IsPush) {
        return false;
      }

      long offset = operation.Position;
      if (byteOffset >= 0) {
        offset = Math.Min(byteOffset, operation.Size);
      }

      long remaining = operation.Size - offset;
      if (byteCount < 0 || byteCount > remaining) {
        byteCount = remaining;
      }

      try {

        bool requiresNewStream = (operation.Stream == null || operation.Position != offset);
        if (requiresNewStream && byteCount > 0) {

          this.ClosePullStream(operation);

          operation.Session = _Pool.Lease();
          operation.Position = offset;
          operation.Stream = operation.Session.OpenRead(this.ToRemotePath(operation.FileKey), offset);

        }

        content = new byte[byteCount];
        int totalRead = 0;
        while (totalRead < byteCount) {

          int read = operation.Stream.Read(content, totalRead, (int)Math.Min(int.MaxValue, byteCount - totalRead));
          if (read <= 0) {
            break;
          }

          totalRead += read;
        }

        operation.Position = offset + totalRead;

        if (totalRead < content.Length) {
          Array.Resize(ref content, totalRead);
        }

      }
      catch (Exception) {
        // the session is released (not reused), the caller gets the original exception
        this.DiscardOperation(operation);
        contentPullOtp = null;
        throw;
      }

      if (willContinuePull) {
        contentPullOtp = this.RegisterContentOperation(operation);
      }
      else {
        this.ClosePullStream(operation);
        contentPullOtp = null;
      }

      return true;
    }

    #endregion

    #region " ManagedValueRange (directories) "

    /// <summary>
    /// For the 'Directory' attribute, this returns directory keys (like '/sub/dir').
    /// A filter like '/sub/*' returns only the direct children (non recursive).
    /// </summary>
    public string[] GetValueRange(string attributeName, string filter, out bool isReadOnly) {

      isReadOnly = this.IsReadOnly;

      if (attributeName != AfsWellknownAttributeNames.Directory) {
        isReadOnly = true;
        return null;
      }

      if (!string.IsNullOrWhiteSpace(filter) && filter.EndsWith("/*") && !filter.Substring(0, filter.Length - 2).Contains("*")) {

        // fast path: direct children only
        string parentKey = NormalizeKey(filter.Substring(0, filter.Length - 2));

        AfsRemoteEntry[] entries = this.ListEntries(parentKey);
        if (entries == null) {
          return new string[0];
        }

        return entries.Where(
          (AfsRemoteEntry e) => e.IsDirectory
        ).Select(
          (AfsRemoteEntry e) => CombineKey(parentKey, e.Name)
        ).ToArray();
      }

      List<string> allDirectoryKeys = new List<string>();
      this.CollectDirectoryKeysRecursive("/", allDirectoryKeys);

      if (string.IsNullOrWhiteSpace(filter) || filter == "*" || filter == "**") {
        return allDirectoryKeys.ToArray();
      }

      return Minimatcher.FilterMulti(allDirectoryKeys, filter).ToArray();
    }

    /// <summary>
    /// For the 'Directory' attribute, this creates a new directory (including missing parents).
    /// </summary>
    public bool TryAddToValueRange(string attributeName, string valueToAdd) {

      if (attributeName != AfsWellknownAttributeNames.Directory || string.IsNullOrWhiteSpace(valueToAdd) || this.IsReadOnly) {
        return false;
      }

      string directoryKey = NormalizeKey(valueToAdd);
      if (directoryKey == "/") {
        return false;
      }

      AfsRemoteEntry existing = this.FindEntry(directoryKey);
      if (existing != null) {
        return existing.IsDirectory;
      }

      if (this.RequiresExplicitParentDirectories) {
        _Pool.Execute((IAfsRemoteFileSession session) => this.EnsureDirectory(session, directoryKey));
      }
      else {
        // implicit parents: one call creates the whole path (e.g. one single commit for Git)
        _Pool.Execute((IAfsRemoteFileSession session) => session.CreateDirectory(this.ToRemotePath(directoryKey)));
      }

      this.InvalidateListing(GetParentKey(directoryKey));

      return true;
    }

    /// <summary>
    /// For the 'Directory' attribute, this removes an EMPTY directory (never the root).
    /// </summary>
    public bool TryRemoveFromValueRange(string attributeName, string valueToRemove) {

      if (attributeName != AfsWellknownAttributeNames.Directory || string.IsNullOrWhiteSpace(valueToRemove) || this.IsReadOnly) {
        return false;
      }

      string directoryKey = NormalizeKey(valueToRemove);
      if (directoryKey == "/") {
        return false;
      }

      AfsRemoteEntry existing = this.FindEntry(directoryKey);
      if (existing == null || !existing.IsDirectory) {
        return false;
      }

      // some protocols/libraries delete recursively -> the emptiness is checked explicitly
      this.InvalidateListing(directoryKey);
      AfsRemoteEntry[] children = this.ListEntries(directoryKey);
      if (children != null && children.Length > 0) {
        return false;
      }

      _Pool.Execute((IAfsRemoteFileSession session) => session.DeleteDirectory(this.ToRemotePath(directoryKey)));
      this.InvalidateListing(GetParentKey(directoryKey));

      return true;
    }

    #endregion

  }

}
