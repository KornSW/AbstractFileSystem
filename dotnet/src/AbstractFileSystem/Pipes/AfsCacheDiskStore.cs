using Logging.SmartStandards.CopyForAbstractFileSystem;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace System.IO.Abstraction {

  /// <summary>
  /// The disk part of the 'AfsCachingPipe': file contents and thumbnails within one cache directory.
  /// There is exactly one instance per cache directory and process (shared by all pipes using that directory),
  /// so that the size limit (LRU eviction) and the pinning of entries, which are currently read, are consistent.
  /// </summary>
  internal class AfsCacheDiskStore {

    private const string _MetaFilePattern = "*.meta.json";
    private const string _DataFileExtension = ".dat";
    private const string _TempFileExtension = ".tmp";

    private static readonly TimeSpan _OrphanAge = TimeSpan.FromDays(1);
    private static Dictionary<string, AfsCacheDiskStore> _Instances = new Dictionary<string, AfsCacheDiskStore>(StringComparer.OrdinalIgnoreCase);

    private string _Directory;
    private object _SyncRoot = new object();
    private bool _IsLoaded = false;
    private Dictionary<string, AfsCacheDiskEntry> _Index = new Dictionary<string, AfsCacheDiskEntry>(StringComparer.Ordinal);
    private long _TotalSizeBytes = 0;

    /// <summary>
    /// Returns the (shared) store for the given directory. The directory is not accessed until the first operation.
    /// </summary>
    public static AfsCacheDiskStore GetInstance(string directory) {

      string fullPath = Path.GetFullPath(directory);

      lock (_Instances) {

        AfsCacheDiskStore instance;
        if (!_Instances.TryGetValue(fullPath, out instance)) {
          instance = new AfsCacheDiskStore(fullPath);
          _Instances[fullPath] = instance;
        }

        return instance;
      }

    }

    private AfsCacheDiskStore(string directory) {
      _Directory = directory;
    }

    public string Directory {
      get {
        return _Directory;
      }
    }

    /// <summary>
    /// The sum of the sizes of all indexed entries.
    /// </summary>
    public long TotalSizeBytes {
      get {
        lock (_SyncRoot) {
          this.EnsureLoaded();
          return _TotalSizeBytes;
        }
      }
    }

    /// <summary>
    /// Creates the directory (if required) and returns the path for a new temporary download file.
    /// </summary>
    public string CreateTempFilePath() {

      lock (_SyncRoot) {
        this.EnsureLoaded();
      }

      return Path.Combine(_Directory, Guid.NewGuid().ToString("N") + _TempFileExtension);
    }

    /// <summary>
    /// Returns the entry (pinned - it must be released via 'Release'), if it exists and matches the given stamp.
    /// Outdated entries are removed. Returns null, if there is no valid entry.
    /// </summary>
    public AfsCacheDiskEntry TryAcquire(string indexKey, string stamp, bool hasTimeStamp, TimeSpan unstampedTimeToLive) {

      lock (_SyncRoot) {

        this.EnsureLoaded();

        AfsCacheDiskEntry entry;
        if (!_Index.TryGetValue(indexKey, out entry)) {
          return null;
        }

        bool isValid = IsValid(entry, stamp, hasTimeStamp, unstampedTimeToLive);
        if (isValid && !entry.IsNullContent && !File.Exists(this.GetPath(entry.DataFileName))) {
          isValid = false;
        }

        if (!isValid) {
          this.RemoveEntry(entry);
          return null;
        }

        entry.PinCount = entry.PinCount + 1;
        entry.LastAccessUtc = DateTime.UtcNow;
        this.TouchMetaFile(entry);

        return entry;
      }

    }

    /// <summary>
    /// Releases an entry, which was pinned via 'TryAcquire' or 'TryCommit'.
    /// </summary>
    public void Release(AfsCacheDiskEntry entry) {

      lock (_SyncRoot) {

        if (entry.PinCount > 0) {
          entry.PinCount = entry.PinCount - 1;
        }

        if (entry.PinCount == 0 && entry.IsObsolete) {
          this.DeleteFiles(entry);
        }

      }

    }

    /// <summary>
    /// Adds a new entry (replaces an existing entry with the same index key) and evicts the least recently used
    /// entries, if the size limit is exceeded. The temporary data file is moved into the cache.
    /// </summary>
    /// <param name="entry">The new entry.</param>
    /// <param name="tempDataFilePath">The downloaded content (null for 'IsNullContent' entries).</param>
    /// <param name="maxSizeBytes">The size limit of the whole directory.</param>
    /// <param name="keepPinned">If true, the entry is returned pinned (it must be released via 'Release').</param>
    /// <returns>False, if the entry could not be written (the temporary file is deleted in this case).</returns>
    public bool TryCommit(AfsCacheDiskEntry entry, string tempDataFilePath, long maxSizeBytes, bool keepPinned) {

      lock (_SyncRoot) {
        this.EnsureLoaded();
      }

      try {

        if (tempDataFilePath != null) {
          File.Move(tempDataFilePath, this.GetPath(entry.DataFileName));
        }

        File.WriteAllText(this.GetPath(entry.MetaFileName), JsonConvert.SerializeObject(entry), Encoding.UTF8);

      }
      catch (Exception ex) {
        DevLogger.LogWarning("AFS cache: the entry for '{fileKey}' could not be written into '{directory}': {message}", entry.FileKey, _Directory, ex.Message);
        TryDeleteFile(tempDataFilePath);
        this.DeleteFiles(entry);
        return false;
      }

      lock (_SyncRoot) {

        AfsCacheDiskEntry existing;
        if (_Index.TryGetValue(entry.IndexKey, out existing)) {
          this.RemoveEntry(existing);
        }

        entry.LastAccessUtc = DateTime.UtcNow;
        if (keepPinned) {
          entry.PinCount = entry.PinCount + 1;
        }

        _Index[entry.IndexKey] = entry;
        _TotalSizeBytes = _TotalSizeBytes + entry.SizeBytes;

        this.EvictIfRequired(maxSizeBytes, entry);

      }

      return true;
    }

    /// <summary>
    /// Removes all entries (contents and thumbnails) of the given fileKeys.
    /// </summary>
    public void Invalidate(IEnumerable<string> fileKeys) {

      HashSet<string> keys = new HashSet<string>(fileKeys.Where((string k) => k != null), StringComparer.Ordinal);
      if (keys.Count == 0) {
        return;
      }

      lock (_SyncRoot) {

        this.EnsureLoaded();

        foreach (AfsCacheDiskEntry entry in _Index.Values.ToArray()) {
          if (keys.Contains(entry.FileKey)) {
            this.RemoveEntry(entry);
          }
        }

      }

    }

    /// <summary>
    /// Removes all entries.
    /// </summary>
    public void Clear() {

      lock (_SyncRoot) {

        this.EnsureLoaded();

        foreach (AfsCacheDiskEntry entry in _Index.Values.ToArray()) {
          this.RemoveEntry(entry);
        }

      }

    }

    /// <summary>
    /// Reads a block of the data file of a (pinned) entry.
    /// </summary>
    public byte[] ReadData(AfsCacheDiskEntry entry, long byteOffset, long byteCount) {

      if (entry.IsNullContent) {
        return null;
      }

      using (FileStream stream = new FileStream(this.GetPath(entry.DataFileName), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {

        long length = stream.Length;
        if (byteOffset < 0) {
          byteOffset = 0;
        }
        if (byteCount <= 0 || byteOffset >= length) {
          return new byte[0];
        }

        long bytesToRead = length - byteOffset;
        if (byteCount < bytesToRead) {
          bytesToRead = byteCount;
        }

        byte[] buffer = new byte[bytesToRead];
        stream.Position = byteOffset;

        int totalRead = 0;
        while (totalRead < buffer.Length) {
          int read = stream.Read(buffer, totalRead, buffer.Length - totalRead);
          if (read <= 0) {
            break;
          }
          totalRead = totalRead + read;
        }

        if (totalRead < buffer.Length) {
          Array.Resize(ref buffer, totalRead);
        }

        return buffer;
      }

    }

    /// <summary>
    /// An entry is valid, if the stamp matches. Entries without a time stamp ('TimeOfLastWrite' not provided
    /// by the source) are additionally limited to the given time to live.
    /// </summary>
    public static bool IsValid(AfsCacheDiskEntry entry, string stamp, bool hasTimeStamp, TimeSpan unstampedTimeToLive) {

      if (!string.Equals(entry.Stamp, stamp, StringComparison.Ordinal)) {
        return false;
      }

      if (hasTimeStamp && entry.HasTimeStamp) {
        return true;
      }

      return ((DateTime.UtcNow - entry.CreatedUtc) < unstampedTimeToLive);
    }

    #region " internal helpers (to be called within the lock) "

    private void EnsureLoaded() {

      if (_IsLoaded) {
        return;
      }
      _IsLoaded = true;

      try {

        System.IO.Directory.CreateDirectory(_Directory);

        foreach (string metaFile in System.IO.Directory.GetFiles(_Directory, _MetaFilePattern)) {

          AfsCacheDiskEntry entry = null;
          try {
            entry = JsonConvert.DeserializeObject<AfsCacheDiskEntry>(File.ReadAllText(metaFile, Encoding.UTF8));
          }
          catch (Exception ex) {
            DevLogger.LogTrace("AFS cache: ignoring the unreadable meta file '{metaFile}': {message}", metaFile, ex.Message);
          }

          bool isUsable = (
            entry != null &&
            !string.IsNullOrEmpty(entry.IndexKey) &&
            string.Equals(entry.MetaFileName, Path.GetFileName(metaFile), StringComparison.OrdinalIgnoreCase) &&
            (entry.IsNullContent || File.Exists(this.GetPath(entry.DataFileName)))
          );
          if (!isUsable) {
            if (IsOrphan(metaFile)) {
              TryDeleteFile(metaFile);
            }
            continue;
          }

          entry.LastAccessUtc = File.GetLastWriteTimeUtc(metaFile);

          AfsCacheDiskEntry existing;
          if (_Index.TryGetValue(entry.IndexKey, out existing)) {
            if (existing.CreatedUtc >= entry.CreatedUtc) {
              this.DeleteFiles(entry);
              continue;
            }
            this.RemoveEntry(existing);
          }

          _Index[entry.IndexKey] = entry;
          _TotalSizeBytes = _TotalSizeBytes + entry.SizeBytes;

        }

        HashSet<string> referencedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (AfsCacheDiskEntry entry in _Index.Values) {
          referencedFiles.Add(entry.DataFileName);
        }

        foreach (string file in System.IO.Directory.GetFiles(_Directory)) {

          string fileName = Path.GetFileName(file);
          bool isContentFile = (
            fileName.EndsWith(_DataFileExtension, StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(_TempFileExtension, StringComparison.OrdinalIgnoreCase)
          );

          if (isContentFile && !referencedFiles.Contains(fileName) && IsOrphan(file)) {
            TryDeleteFile(file);
          }

        }

      }
      catch (Exception ex) {
        DevLogger.LogError(ex);
      }

    }

    private void EvictIfRequired(long maxSizeBytes, AfsCacheDiskEntry entryToKeep) {

      if (maxSizeBytes <= 0) {
        return;
      }

      while (_TotalSizeBytes > maxSizeBytes) {

        AfsCacheDiskEntry oldest = null;
        foreach (AfsCacheDiskEntry entry in _Index.Values) {

          if (entry == entryToKeep || entry.PinCount > 0) {
            continue;
          }

          if (oldest == null || entry.LastAccessUtc < oldest.LastAccessUtc) {
            oldest = entry;
          }

        }

        if (oldest == null) {
          return;
        }

        this.RemoveEntry(oldest);
      }

    }

    private void RemoveEntry(AfsCacheDiskEntry entry) {

      AfsCacheDiskEntry current;
      if (_Index.TryGetValue(entry.IndexKey, out current) && current == entry) {
        _Index.Remove(entry.IndexKey);
        _TotalSizeBytes = _TotalSizeBytes - entry.SizeBytes;
      }

      if (entry.PinCount > 0) {
        entry.IsObsolete = true;
      }
      else {
        this.DeleteFiles(entry);
      }

    }

    private void DeleteFiles(AfsCacheDiskEntry entry) {

      if (!entry.IsNullContent) {
        TryDeleteFile(this.GetPath(entry.DataFileName));
      }

      TryDeleteFile(this.GetPath(entry.MetaFileName));

    }

    private void TouchMetaFile(AfsCacheDiskEntry entry) {

      try {
        File.SetLastWriteTimeUtc(this.GetPath(entry.MetaFileName), DateTime.UtcNow);
      }
      catch (IOException) {
        // the last access time is only an optimization for the eviction after a restart
      }
      catch (UnauthorizedAccessException) {
        // the last access time is only an optimization for the eviction after a restart
      }

    }

    private string GetPath(string fileName) {
      return Path.Combine(_Directory, fileName);
    }

    private static bool IsOrphan(string file) {

      try {
        return ((DateTime.UtcNow - File.GetLastWriteTimeUtc(file)) > _OrphanAge);
      }
      catch (IOException) {
        return false;
      }

    }

    private static void TryDeleteFile(string file) {

      if (string.IsNullOrEmpty(file)) {
        return;
      }

      try {
        if (File.Exists(file)) {
          File.Delete(file);
        }
      }
      catch (IOException ex) {
        DevLogger.LogTrace("AFS cache: '{file}' could not be deleted: {message}", file, ex.Message);
      }
      catch (UnauthorizedAccessException ex) {
        DevLogger.LogTrace("AFS cache: '{file}' could not be deleted: {message}", file, ex.Message);
      }

    }

    #endregion

  }

}
