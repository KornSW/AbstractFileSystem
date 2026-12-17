using Logging.SmartStandards.CopyForAbstractFileSystem;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace System.IO.Abstraction {

  /// <summary>
  /// Applies a caching feature when accessing slow source repositories (for example over internet connections).
  /// It is an explicit wrapper - the inner repository itself stays a pure real-time access.
  /// <list type="bullet">
  ///   <item>Metadata (listings, searches, attributes, capabilities, value ranges) is cached in memory
  ///   for the 'MetadataTimeToLive'.</item>
  ///   <item>File contents and thumbnails are cached on disk (within the 'CacheDirectory', limited to 'MaxSizeBytes'
  ///   via LRU eviction). An entry is valid as long as the stamp ('FileSizeBytes' + 'TimeOfLastWrite') of the source file
  ///   is unchanged. If the source does not provide a 'TimeOfLastWrite', the entry additionally expires after the
  ///   'UnstampedContentTimeToLive'.</item>
  ///   <item>Every write operation through this pipe invalidates the metadata and the cached contents of the affected files.</item>
  /// </list>
  /// </summary>
  [DebuggerDisplay("{InfoString} (AfsCachingPipe)")]
  public class AfsCachingPipe : IAfsRepository, IAfsLocalPathResolver {

    private const string _LocalPullOtpPrefix = "afs-cache:";
    private const string _KindContent = "content";
    private const string _KindThumbnail = "thumbnail";
    private const int _DownloadChunkSizeBytes = 1024 * 1024;

    private static readonly TimeSpan _LocalPullTimeout = TimeSpan.FromMinutes(30);

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private IAfsRepository _InnerRepository;

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private string _LocalCacheDirectory;

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private long _MaxSizeBytes;

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private TimeSpan _MetadataTimeToLive = TimeSpan.FromSeconds(30);

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private TimeSpan _UnstampedContentTimeToLive = TimeSpan.FromMinutes(5);

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private AfsCacheDiskStore _DiskStore = null;

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private string _OriginIdentity = null;

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private object _SyncRoot = new object();

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private long _MetadataGeneration = 0;

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private Dictionary<string, AfsCacheMetadataEntry> _MetadataCache = new Dictionary<string, AfsCacheMetadataEntry>(StringComparer.Ordinal);

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private Dictionary<string, AfsCacheMetadataEntry> _AttributeCache = new Dictionary<string, AfsCacheMetadataEntry>(StringComparer.Ordinal);

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private Dictionary<string, AfsCacheDiskEntry> _LocalPulls = new Dictionary<string, AfsCacheDiskEntry>(StringComparer.Ordinal);

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private Dictionary<string, DateTime> _LocalPullStartTimes = new Dictionary<string, DateTime>(StringComparer.Ordinal);

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private Dictionary<string, string> _PendingPushKeys = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Builds a cache directory, which is unique for the given identity of a store (see 'GetOriginIdentity').
    /// </summary>
    /// <param name="storeIdentity">The origin identity of the cached repository.</param>
    /// <param name="localCacheDirectory">The base directory (or null to use '%LOCALAPPDATA%\AFS-Cache').</param>
    public static string BuildIdentityRelatedCacheDir(string storeIdentity, string localCacheDirectory = null) {

      if (string.IsNullOrWhiteSpace(localCacheDirectory)) {
        localCacheDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AFS-Cache");
      }

      if (storeIdentity == null) {
        storeIdentity = string.Empty;
      }

      return Path.Combine(localCacheDirectory, ComputeHash(storeIdentity));
    }

    /// <summary> </summary>
    /// <param name="innerRepository">An AFS Repsitory that contains the files to be accessed.</param>
    /// <param name="localCacheDirectory">A directory on the local disk, where the cache should be located
    /// (or null to use a default, which is derived from the origin identity of the inner repository)</param>
    /// <param name="maxSizeBytes">Limit the size of the cache (0 will disable the caching)</param>
    public AfsCachingPipe(IAfsRepository innerRepository, string localCacheDirectory = null, long maxSizeBytes = 50 * 1024 * 1024) {

      if (innerRepository == null) {
        throw new ArgumentNullException(nameof(innerRepository));
      }

      // ATTENTION: if maxSizeBytes <= 0 the pipe acts as it would not be present,
      // so in this case the localCacheDirectory MUST NOT be created or accessed!
      _InnerRepository = innerRepository;
      _LocalCacheDirectory = localCacheDirectory;
      _MaxSizeBytes = maxSizeBytes;

    }

    public IAfsRepository InnerRepository {
      get {
        return _InnerRepository;
      }
    }

    /// <summary>
    /// The size limit of the disk cache (0 = the pipe is fully transparent).
    /// </summary>
    public long MaxSizeBytes {
      get {
        return _MaxSizeBytes;
      }
    }

    /// <summary>
    /// True, if the caching is active (MaxSizeBytes > 0).
    /// </summary>
    public bool IsCachingEnabled {
      get {
        return (_MaxSizeBytes > 0);
      }
    }

    /// <summary>
    /// How long metadata (listings, searches, attributes, capabilities, value ranges) is cached in memory (default: 30 seconds).
    /// Changes which are made directly at the source (not through this pipe) become visible after this time.
    /// TimeSpan.Zero disables the metadata cache.
    /// </summary>
    public TimeSpan MetadataTimeToLive {
      get {
        return _MetadataTimeToLive;
      }
      set {
        _MetadataTimeToLive = value;
        this.InvalidateMetadata();
      }
    }

    /// <summary>
    /// How long contents are cached for sources, which do not provide a 'TimeOfLastWrite' (default: 5 minutes).
    /// </summary>
    public TimeSpan UnstampedContentTimeToLive {
      get {
        return _UnstampedContentTimeToLive;
      }
      set {
        _UnstampedContentTimeToLive = value;
      }
    }

    /// <summary>
    /// The directory of the disk cache (accessing this property does not create the directory).
    /// </summary>
    public string CacheDirectory {
      get {
        if (string.IsNullOrWhiteSpace(_LocalCacheDirectory)) {
          _LocalCacheDirectory = BuildIdentityRelatedCacheDir(this.GetOriginIdentity());
        }
        return _LocalCacheDirectory;
      }
    }

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    internal virtual string InfoString {
      get {
        return this.GetOriginIdentity();
      }
    }

    /// <summary>
    /// Discards all cached metadata (the next access will load it from the inner repository).
    /// </summary>
    public void InvalidateMetadata() {
      lock (_SyncRoot) {
        _MetadataGeneration = _MetadataGeneration + 1;
        _MetadataCache.Clear();
        _AttributeCache.Clear();
      }
    }

    /// <summary>
    /// Discards all cached metadata and removes all cached contents from the disk.
    /// </summary>
    public void ClearCache() {

      this.InvalidateMetadata();

      if (this.IsCachingEnabled) {
        this.GetDiskStore().Clear();
      }

    }

    public string GetOriginIdentity() {

      if (!this.IsCachingEnabled) {
        return _InnerRepository.GetOriginIdentity();
      }

      if (_OriginIdentity == null) {
        _OriginIdentity = _InnerRepository.GetOriginIdentity();
      }

      return _OriginIdentity;
    }

    public AfsRepositoryCapabilities GetCapabilities() {
      return this.GetOrLoadMetadata<AfsRepositoryCapabilities>(
        "capabilities",
        () => _InnerRepository.GetCapabilities()
      );
    }

    public AfsAttributeDescriptor[] GetAvailableAttributes() {
      return CloneArray(
        this.GetOrLoadMetadata<AfsAttributeDescriptor[]>(
          "attributes",
          () => _InnerRepository.GetAvailableAttributes()
        )
      );
    }

    #region " pre-checks for certain file operations "

    public bool CanDelete(string[] fileKeys) {
      return _InnerRepository.CanDelete(fileKeys);
    }

    public bool CanDownloadContent(string[] fileKeys) {
      return _InnerRepository.CanDownloadContent(fileKeys);
    }

    public bool CanOverwrite(string[] fileKeys) {
      return _InnerRepository.CanOverwrite(fileKeys);
    }

    public bool CanUpdateAttributes(string[] fileKeys) {
      return _InnerRepository.CanUpdateAttributes(fileKeys);
    }

    #endregion

    #region " listings & searches "

    public string[] ListAllFiles(string sortingAttributeName, int limit, int skip) {
      return CloneArray(
        this.GetOrLoadMetadata<string[]>(
          BuildCacheKey("list", sortingAttributeName, limit, skip),
          () => _InnerRepository.ListAllFiles(sortingAttributeName, limit, skip)
        )
      );
    }

    public string[] SearchFilesByAttribute(Dictionary<string, string> attributesToFilter, string sortingAttributeName, int limit, int skip) {
      return CloneArray(
        this.GetOrLoadMetadata<string[]>(
          BuildCacheKey("searchByAttribute", SerializeFilter(attributesToFilter), sortingAttributeName, limit, skip),
          () => _InnerRepository.SearchFilesByAttribute(attributesToFilter, sortingAttributeName, limit, skip)
        )
      );
    }

    public string[] SearchFilesByContent(string textWithinContent, Dictionary<string, string> attributesToFilter, string sortingAttributeName, int limit, int skip) {
      return CloneArray(
        this.GetOrLoadMetadata<string[]>(
          BuildCacheKey("searchByContent", textWithinContent, SerializeFilter(attributesToFilter), sortingAttributeName, limit, skip),
          () => _InnerRepository.SearchFilesByContent(textWithinContent, attributesToFilter, sortingAttributeName, limit, skip)
        )
      );
    }

    public bool CheckFileExists(string fileKey) {
      return this.GetOrLoadMetadata<bool>(
        BuildCacheKey("exists", fileKey),
        () => _InnerRepository.CheckFileExists(fileKey)
      );
    }

    #endregion

    #region " attributes "

    public Dictionary<string, string>[] LoadFileAttributes(string[] fileKeys, string[] includedAttributeNames) {

      if (!this.IsMetadataCachingActive || fileKeys == null || includedAttributeNames == null) {
        return _InnerRepository.LoadFileAttributes(fileKeys, includedAttributeNames);
      }

      DateTime now = DateTime.UtcNow;
      HashSet<string> namesToLoad = new HashSet<string>(includedAttributeNames, StringComparer.Ordinal);
      Dictionary<string, string>[] cachedResult = new Dictionary<string, string>[fileKeys.Length];
      bool allHit = true;
      long generation;

      lock (_SyncRoot) {

        generation = _MetadataGeneration;

        for (int i = 0; i < fileKeys.Length; i++) {

          AfsCacheMetadataEntry entry = null;
          bool isHit = (
            fileKeys[i] != null &&
            _AttributeCache.TryGetValue(fileKeys[i], out entry) &&
            !entry.IsExpired(now) &&
            entry.LoadedAttributeNames.IsSupersetOf(includedAttributeNames)
          );

          if (isHit) {
            cachedResult[i] = new Dictionary<string, string>((Dictionary<string, string>)entry.Value);
          }
          else {
            allHit = false;
            if (entry != null && !entry.IsExpired(now)) {
              // load the union, so that the previously requested attributes stay cached
              namesToLoad.UnionWith(entry.LoadedAttributeNames);
            }
          }

        }

      }

      if (allHit) {
        return cachedResult;
      }

      string[] namesToLoadArray = namesToLoad.ToArray();
      Dictionary<string, string>[] loaded = _InnerRepository.LoadFileAttributes(fileKeys, namesToLoadArray);

      if (loaded == null || loaded.Length != fileKeys.Length) {
        return loaded;
      }

      lock (_SyncRoot) {

        if (generation == _MetadataGeneration) {

          DateTime expiresUtc = DateTime.UtcNow + _MetadataTimeToLive;
          for (int i = 0; i < fileKeys.Length; i++) {
            if (fileKeys[i] != null && loaded[i] != null) {
              _AttributeCache[fileKeys[i]] = new AfsCacheMetadataEntry(
                new Dictionary<string, string>(loaded[i]),
                expiresUtc,
                new HashSet<string>(namesToLoadArray, StringComparer.Ordinal)
              );
            }
          }

        }

      }

      return loaded;
    }

    public bool UpdateKey(string oldFileKey, string newFileKey) {
      try {
        return _InnerRepository.UpdateKey(oldFileKey, newFileKey);
      }
      finally {
        this.InvalidateAfterWrite(oldFileKey, newFileKey);
      }
    }

    public Dictionary<string, string> UpdateAttributes(Dictionary<string, string> attributes) {

      string fileKey = this.TryGetFileKeyFromAttributes(attributes);
      Dictionary<string, string> result = null;

      try {
        result = _InnerRepository.UpdateAttributes(attributes);
        return result;
      }
      finally {

        string newFileKey = null;
        if (result != null) {
          newFileKey = this.TryGetFileKeyFromAttributes(result);
        }

        this.InvalidateAfterWrite(fileKey, newFileKey);

      }

    }

    #endregion

    #region " content (write) "

    public bool TryBeginCreateNewFile(Dictionary<string, string> attributeValues, string contentType, out string contentPushOtp, out string intendedFileKeyOnSuccess) {

      contentPushOtp = null;
      intendedFileKeyOnSuccess = null;

      try {

        bool success = _InnerRepository.TryBeginCreateNewFile(attributeValues, contentType, out contentPushOtp, out intendedFileKeyOnSuccess);
        if (success) {
          this.RegisterPendingPush(contentPushOtp, intendedFileKeyOnSuccess);
        }

        return success;
      }
      finally {
        this.InvalidateAfterWrite(intendedFileKeyOnSuccess);
      }

    }

    public bool TryBeginOverwriteFile(string fileKey, string contentType, out string contentPushOtp) {

      contentPushOtp = null;

      try {

        bool success = _InnerRepository.TryBeginOverwriteFile(fileKey, contentType, out contentPushOtp);
        if (success) {
          this.RegisterPendingPush(contentPushOtp, fileKey);
        }

        return success;
      }
      finally {
        this.InvalidateAfterWrite(fileKey);
      }

    }

    public bool TryBeginAppendFileContent(string fileKey, out string contentPushOtp) {

      contentPushOtp = null;

      try {

        bool success = _InnerRepository.TryBeginAppendFileContent(fileKey, out contentPushOtp);
        if (success) {
          this.RegisterPendingPush(contentPushOtp, fileKey);
        }

        return success;
      }
      finally {
        this.InvalidateAfterWrite(fileKey);
      }

    }

    public bool TryPushFileContent(ref string contentPushOtp, byte[] content, bool willContinuePush) {

      string fileKey = this.TakePendingPush(contentPushOtp);
      bool success = false;

      try {
        success = _InnerRepository.TryPushFileContent(ref contentPushOtp, content, willContinuePush);
        return success;
      }
      finally {

        if (success && willContinuePush) {
          this.RegisterPendingPush(contentPushOtp, fileKey);
        }

        this.InvalidateAfterWrite(fileKey);

      }

    }

    public bool TryDeleteFile(string fileKey) {
      try {
        return _InnerRepository.TryDeleteFile(fileKey);
      }
      finally {
        this.InvalidateAfterWrite(fileKey);
      }
    }

    public void ContentOperationComplete(string contentPushOrPullOtp) {

      if (IsLocalPullOtp(contentPushOrPullOtp)) {
        AfsCacheDiskEntry entry = this.TakeLocalPull(contentPushOrPullOtp);
        if (entry != null) {
          this.GetDiskStore().Release(entry);
        }
        return;
      }

      string fileKey = this.TakePendingPush(contentPushOrPullOtp);

      try {
        _InnerRepository.ContentOperationComplete(contentPushOrPullOtp);
      }
      finally {
        if (fileKey != null) {
          this.InvalidateAfterWrite(fileKey);
        }
      }

    }

    #endregion

    #region " content (read) "

    public bool TryBeginPullFileContent(string fileKey, out string contentType, out long contentSizeBytes, out string contentPullOtp) {

      if (!this.IsCachingEnabled) {
        return _InnerRepository.TryBeginPullFileContent(fileKey, out contentType, out contentSizeBytes, out contentPullOtp);
      }

      long generation = this.CurrentMetadataGeneration;

      string stamp;
      bool hasTimeStamp;
      if (!this.TryGetContentStamp(fileKey, out stamp, out hasTimeStamp)) {
        return _InnerRepository.TryBeginPullFileContent(fileKey, out contentType, out contentSizeBytes, out contentPullOtp);
      }

      AfsCacheDiskStore store = this.GetDiskStore();
      string indexKey = BuildIndexKey(_KindContent, fileKey);

      AfsCacheDiskEntry cachedEntry = store.TryAcquire(indexKey, stamp, hasTimeStamp, _UnstampedContentTimeToLive);
      if (cachedEntry != null) {
        contentType = cachedEntry.ContentType;
        contentSizeBytes = cachedEntry.SizeBytes;
        contentPullOtp = this.RegisterLocalPull(cachedEntry);
        return true;
      }

      string innerOtp;
      if (!_InnerRepository.TryBeginPullFileContent(fileKey, out contentType, out contentSizeBytes, out innerOtp)) {
        contentPullOtp = null;
        return false;
      }

      if (contentSizeBytes < 0 || contentSizeBytes > _MaxSizeBytes) {
        // too large for the cache (or unknown size) -> real-time access
        contentPullOtp = innerOtp;
        return true;
      }

      string tempFilePath = null;
      long downloadedBytes = 0;

      try {

        tempFilePath = store.CreateTempFilePath();
        using (FileStream stream = new FileStream(tempFilePath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
          downloadedBytes = this.DownloadContent(ref innerOtp, contentSizeBytes, stream);
        }

      }
      catch (Exception ex) {

        DevLogger.LogWarning("AFS cache: the content of '{fileKey}' could not be cached ({message}) - falling back to real-time access.", fileKey, ex.Message);

        if (innerOtp != null) {
          this.TryCompleteInnerOperation(innerOtp);
        }
        TryDeleteTempFile(tempFilePath);

        return _InnerRepository.TryBeginPullFileContent(fileKey, out contentType, out contentSizeBytes, out contentPullOtp);
      }

      AfsCacheDiskEntry newEntry = new AfsCacheDiskEntry();
      newEntry.IndexKey = indexKey;
      newEntry.FileKey = fileKey;
      newEntry.Kind = _KindContent;
      newEntry.Stamp = stamp;
      newEntry.HasTimeStamp = hasTimeStamp;
      newEntry.ContentType = contentType;
      newEntry.SizeBytes = downloadedBytes;
      newEntry.CreatedUtc = DateTime.UtcNow;
      newEntry.FileBaseName = indexKey + "." + Guid.NewGuid().ToString("N");

      if (!store.TryCommit(newEntry, tempFilePath, _MaxSizeBytes, true)) {
        return _InnerRepository.TryBeginPullFileContent(fileKey, out contentType, out contentSizeBytes, out contentPullOtp);
      }

      if (generation != this.CurrentMetadataGeneration) {
        // a write happened while downloading -> the running pull is served, but the entry is not kept
        store.Invalidate(new string[] { fileKey });
      }

      contentSizeBytes = downloadedBytes;
      contentPullOtp = this.RegisterLocalPull(newEntry);
      return true;
    }

    public bool TryPullFileContent(ref string contentPullOtp, out byte[] content, bool willContinuePull, long byteOffset, long byteCount) {

      if (!IsLocalPullOtp(contentPullOtp)) {
        return _InnerRepository.TryPullFileContent(ref contentPullOtp, out content, willContinuePull, byteOffset, byteCount);
      }

      AfsCacheDiskEntry entry = this.TakeLocalPull(contentPullOtp);
      if (entry == null) {
        content = null;
        return false;
      }

      AfsCacheDiskStore store = this.GetDiskStore();

      try {
        content = store.ReadData(entry, byteOffset, byteCount);
      }
      catch (Exception ex) {
        DevLogger.LogError(ex);
        store.Release(entry);
        content = null;
        return false;
      }

      if (willContinuePull) {
        contentPullOtp = this.RegisterLocalPull(entry);
      }
      else {
        store.Release(entry);
      }

      return true;
    }

    public byte[] LoadThumnail(string fileKey, int sizePx, bool square) {

      if (!this.IsCachingEnabled) {
        return _InnerRepository.LoadThumnail(fileKey, sizePx, square);
      }

      long generation = this.CurrentMetadataGeneration;

      string stamp;
      bool hasTimeStamp;
      if (!this.TryGetContentStamp(fileKey, out stamp, out hasTimeStamp)) {
        return _InnerRepository.LoadThumnail(fileKey, sizePx, square);
      }

      AfsCacheDiskStore store = this.GetDiskStore();
      string indexKey = BuildIndexKey(_KindThumbnail, BuildCacheKey(fileKey, sizePx, square));

      AfsCacheDiskEntry cachedEntry = store.TryAcquire(indexKey, stamp, hasTimeStamp, _UnstampedContentTimeToLive);
      if (cachedEntry != null) {
        try {
          return store.ReadData(cachedEntry, 0, long.MaxValue);
        }
        catch (Exception ex) {
          DevLogger.LogError(ex);
        }
        finally {
          store.Release(cachedEntry);
        }
      }

      byte[] thumbnail = _InnerRepository.LoadThumnail(fileKey, sizePx, square);

      if (thumbnail != null && thumbnail.Length > _MaxSizeBytes) {
        return thumbnail;
      }

      string tempFilePath = null;
      try {

        if (thumbnail != null) {
          tempFilePath = store.CreateTempFilePath();
          File.WriteAllBytes(tempFilePath, thumbnail);
        }

        AfsCacheDiskEntry newEntry = new AfsCacheDiskEntry();
        newEntry.IndexKey = indexKey;
        newEntry.FileKey = fileKey;
        newEntry.Kind = _KindThumbnail;
        newEntry.Stamp = stamp;
        newEntry.HasTimeStamp = hasTimeStamp;
        newEntry.ContentType = "image/png";
        newEntry.IsNullContent = (thumbnail == null);
        if (thumbnail != null) {
          newEntry.SizeBytes = thumbnail.Length;
        }
        newEntry.CreatedUtc = DateTime.UtcNow;
        newEntry.FileBaseName = indexKey + "." + Guid.NewGuid().ToString("N");

        if (store.TryCommit(newEntry, tempFilePath, _MaxSizeBytes, false) && generation != this.CurrentMetadataGeneration) {
          store.Invalidate(new string[] { fileKey });
        }

      }
      catch (Exception ex) {
        DevLogger.LogWarning("AFS cache: the thumbnail of '{fileKey}' could not be cached: {message}", fileKey, ex.Message);
        TryDeleteTempFile(tempFilePath);
      }

      return thumbnail;
    }

    #endregion

    #region " ManagedValueRange "

    public string[] GetValueRange(string attributeName, string filter, out bool isReadOnly) {

      Tuple<string[], bool> result = this.GetOrLoadMetadata<Tuple<string[], bool>>(
        BuildCacheKey("valueRange", attributeName, filter),
        () => {
          bool innerIsReadOnly;
          string[] values = _InnerRepository.GetValueRange(attributeName, filter, out innerIsReadOnly);
          return new Tuple<string[], bool>(values, innerIsReadOnly);
        }
      );

      isReadOnly = result.Item2;
      return CloneArray(result.Item1);
    }

    public bool TryAddToValueRange(string attributeName, string valueToAdd) {
      try {
        return _InnerRepository.TryAddToValueRange(attributeName, valueToAdd);
      }
      finally {
        this.InvalidateMetadata();
      }
    }

    public bool TryRemoveFromValueRange(string attributeName, string valueToRemove) {
      try {
        return _InnerRepository.TryRemoveFromValueRange(attributeName, valueToRemove);
      }
      finally {
        this.InvalidateMetadata();
      }
    }

    #endregion

    #region " IAfsLocalPathResolver "

    public bool TryResolveLocalPath(string fileKeyOrDirectory, out string localPath) {

      IAfsLocalPathResolver resolver = _InnerRepository as IAfsLocalPathResolver;
      if (resolver == null) {
        localPath = null;
        return false;
      }

      return resolver.TryResolveLocalPath(fileKeyOrDirectory, out localPath);
    }

    #endregion

    #region " helpers "

    private bool IsMetadataCachingActive {
      get {
        return (this.IsCachingEnabled && _MetadataTimeToLive > TimeSpan.Zero);
      }
    }

    private long CurrentMetadataGeneration {
      get {
        lock (_SyncRoot) {
          return _MetadataGeneration;
        }
      }
    }

    private AfsCacheDiskStore GetDiskStore() {

      if (_DiskStore == null) {
        _DiskStore = AfsCacheDiskStore.GetInstance(this.CacheDirectory);
      }

      return _DiskStore;
    }

    private T GetOrLoadMetadata<T>(string cacheKey, Func<T> loader) {

      if (!this.IsMetadataCachingActive) {
        return loader.Invoke();
      }

      long generation;

      lock (_SyncRoot) {

        AfsCacheMetadataEntry entry;
        if (_MetadataCache.TryGetValue(cacheKey, out entry) && !entry.IsExpired(DateTime.UtcNow)) {
          return (T)entry.Value;
        }

        generation = _MetadataGeneration;
      }

      T value = loader.Invoke();

      lock (_SyncRoot) {
        if (generation == _MetadataGeneration) {
          _MetadataCache[cacheKey] = new AfsCacheMetadataEntry(value, DateTime.UtcNow + _MetadataTimeToLive, null);
        }
      }

      return value;
    }

    /// <summary>
    /// Discards the metadata and the cached contents of the given files (unknown keys can be passed as null).
    /// </summary>
    private void InvalidateAfterWrite(params string[] fileKeys) {

      this.InvalidateMetadata();

      if (!this.IsCachingEnabled) {
        return;
      }

      try {
        this.GetDiskStore().Invalidate(fileKeys.Where((string k) => k != null).ToArray());
      }
      catch (Exception ex) {
        DevLogger.LogError(ex);
      }

    }

    private bool TryGetContentStamp(string fileKey, out string stamp, out bool hasTimeStamp) {

      stamp = null;
      hasTimeStamp = false;

      if (fileKey == null) {
        return false;
      }

      try {

        Dictionary<string, string>[] attributes = this.LoadFileAttributes(
          new string[] { fileKey },
          new string[] { AfsWellknownAttributeNames.FileSizeBytes, AfsWellknownAttributeNames.TimeOfLastWrite }
        );

        if (attributes == null || attributes.Length != 1 || attributes[0] == null) {
          return false;
        }

        string size;
        if (!attributes[0].TryGetValue(AfsWellknownAttributeNames.FileSizeBytes, out size) || size == null) {
          size = string.Empty;
        }

        string timeOfLastWrite;
        if (!attributes[0].TryGetValue(AfsWellknownAttributeNames.TimeOfLastWrite, out timeOfLastWrite) || timeOfLastWrite == null) {
          timeOfLastWrite = string.Empty;
        }

        stamp = size + "|" + timeOfLastWrite;
        hasTimeStamp = !string.IsNullOrWhiteSpace(timeOfLastWrite);
        return true;
      }
      catch (Exception ex) {
        DevLogger.LogTrace("AFS cache: the stamp of '{fileKey}' could not be loaded ({message}) - using real-time access.", fileKey, ex.Message);
        return false;
      }

    }

    /// <summary>
    /// Downloads the whole content of an inner pull operation into the given stream.
    /// The OTP is set to null, as soon as the inner operation has been completed.
    /// </summary>
    private long DownloadContent(ref string innerOtp, long contentSizeBytes, Stream target) {

      if (contentSizeBytes == 0) {
        _InnerRepository.ContentOperationComplete(innerOtp);
        innerOtp = null;
        return 0;
      }

      long offset = 0;
      while (offset < contentSizeBytes) {

        long count = contentSizeBytes - offset;
        if (count > _DownloadChunkSizeBytes) {
          count = _DownloadChunkSizeBytes;
        }
        bool willContinue = ((offset + count) < contentSizeBytes);

        byte[] chunk;
        bool success = _InnerRepository.TryPullFileContent(ref innerOtp, out chunk, willContinue, offset, count);
        if (!willContinue || !success) {
          innerOtp = null;
        }

        if (!success) {
          throw new IOException("The inner repository rejected the pull at offset " + offset.ToString() + ".");
        }
        if (chunk == null || chunk.Length == 0) {
          throw new IOException("The inner repository returned no content at offset " + offset.ToString() + ".");
        }

        target.Write(chunk, 0, chunk.Length);
        offset = offset + chunk.Length;

        if (innerOtp == null && offset < contentSizeBytes) {
          throw new IOException("The inner repository returned less content than announced.");
        }

      }

      if (innerOtp != null) {
        this.TryCompleteInnerOperation(innerOtp);
        innerOtp = null;
      }

      return offset;
    }

    private void TryCompleteInnerOperation(string innerOtp) {
      try {
        _InnerRepository.ContentOperationComplete(innerOtp);
      }
      catch (Exception ex) {
        DevLogger.LogTrace("AFS cache: completing an inner content operation failed: {message}", ex.Message);
      }
    }

    private string RegisterLocalPull(AfsCacheDiskEntry entry) {

      string otp = _LocalPullOtpPrefix + Guid.NewGuid().ToString("N");
      List<AfsCacheDiskEntry> leakedEntries = new List<AfsCacheDiskEntry>();

      lock (_SyncRoot) {

        DateTime now = DateTime.UtcNow;
        foreach (KeyValuePair<string, DateTime> startTime in _LocalPullStartTimes.ToArray()) {
          if ((now - startTime.Value) > _LocalPullTimeout) {
            leakedEntries.Add(_LocalPulls[startTime.Key]);
            _LocalPulls.Remove(startTime.Key);
            _LocalPullStartTimes.Remove(startTime.Key);
          }
        }

        _LocalPulls[otp] = entry;
        _LocalPullStartTimes[otp] = now;

      }

      foreach (AfsCacheDiskEntry leakedEntry in leakedEntries) {
        this.GetDiskStore().Release(leakedEntry);
      }

      return otp;
    }

    private AfsCacheDiskEntry TakeLocalPull(string otp) {

      lock (_SyncRoot) {

        AfsCacheDiskEntry entry;
        if (!_LocalPulls.TryGetValue(otp, out entry)) {
          return null;
        }

        _LocalPulls.Remove(otp);
        _LocalPullStartTimes.Remove(otp);
        return entry;
      }

    }

    private void RegisterPendingPush(string otp, string fileKey) {

      if (otp == null || fileKey == null) {
        return;
      }

      lock (_SyncRoot) {
        _PendingPushKeys[otp] = fileKey;
      }

    }

    private string TakePendingPush(string otp) {

      if (otp == null) {
        return null;
      }

      lock (_SyncRoot) {

        string fileKey;
        if (!_PendingPushKeys.TryGetValue(otp, out fileKey)) {
          return null;
        }

        _PendingPushKeys.Remove(otp);
        return fileKey;
      }

    }

    private string TryGetFileKeyFromAttributes(Dictionary<string, string> attributes) {

      if (attributes == null) {
        return null;
      }

      try {

        AfsAttributeDescriptor[] descriptors = this.GetAvailableAttributes();
        if (descriptors == null || descriptors.Length == 0 || descriptors[0] == null) {
          return null;
        }

        string fileKey;
        if (attributes.TryGetValue(descriptors[0].AttributeName, out fileKey)) {
          return fileKey;
        }

      }
      catch (Exception ex) {
        DevLogger.LogTrace("AFS cache: the key attribute could not be evaluated: {message}", ex.Message);
      }

      return null;
    }

    private static bool IsLocalPullOtp(string otp) {
      return (otp != null && otp.StartsWith(_LocalPullOtpPrefix, StringComparison.Ordinal));
    }

    private static T[] CloneArray<T>(T[] source) {

      if (source == null) {
        return null;
      }

      return (T[])source.Clone();
    }

    private static string BuildCacheKey(params object[] parts) {

      StringBuilder sb = new StringBuilder();
      foreach (object part in parts) {

        if (part == null) {
          sb.Append("\u0000");
        }
        else {
          sb.Append(Convert.ToString(part, System.Globalization.CultureInfo.InvariantCulture));
        }

        sb.Append("\u001F");
      }

      return sb.ToString();
    }

    private static string SerializeFilter(Dictionary<string, string> attributesToFilter) {

      if (attributesToFilter == null) {
        return null;
      }

      return JsonConvert.SerializeObject(new SortedDictionary<string, string>(attributesToFilter, StringComparer.Ordinal));
    }

    private static string BuildIndexKey(string kind, string itemKey) {
      return ComputeHash(kind + "\u001F" + itemKey);
    }

    private static string ComputeHash(string value) {

      using (SHA256 sha = SHA256.Create()) {

        byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(value));

        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < 16; i++) {
          sb.Append(hash[i].ToString("x2"));
        }

        return sb.ToString();
      }

    }

    private static void TryDeleteTempFile(string tempFilePath) {

      if (tempFilePath == null) {
        return;
      }

      try {
        if (File.Exists(tempFilePath)) {
          File.Delete(tempFilePath);
        }
      }
      catch (IOException) {
        // will be removed by the orphan cleanup of the disk store
      }
      catch (UnauthorizedAccessException) {
        // will be removed by the orphan cleanup of the disk store
      }

    }

    #endregion

  }

}
