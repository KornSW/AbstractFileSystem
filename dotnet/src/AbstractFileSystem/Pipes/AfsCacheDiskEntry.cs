using Newtonsoft.Json;
using System;

namespace System.IO.Abstraction {

  /// <summary>
  /// One cached content (file content or thumbnail) within the disk cache of the 'AfsCachingPipe'.
  /// The persisted part is stored as '{FileBaseName}.meta.json' next to the data file '{FileBaseName}.dat'.
  /// </summary>
  internal class AfsCacheDiskEntry {

    private string _IndexKey = string.Empty;
    private string _FileKey = string.Empty;
    private string _Kind = string.Empty;
    private string _Stamp = string.Empty;
    private bool _HasTimeStamp = false;
    private string _ContentType = null;
    private long _SizeBytes = 0;
    private bool _IsNullContent = false;
    private DateTime _CreatedUtc = DateTime.UtcNow;
    private string _FileBaseName = string.Empty;
    private DateTime _LastAccessUtc = DateTime.UtcNow;
    private int _PinCount = 0;
    private bool _IsObsolete = false;

    /// <summary>
    /// Hash of the kind and the addressed item (one entry per index key).
    /// </summary>
    public string IndexKey {
      get {
        return _IndexKey;
      }
      set {
        _IndexKey = value;
      }
    }

    /// <summary>
    /// The fileKey within the inner repository (used for the invalidation).
    /// </summary>
    public string FileKey {
      get {
        return _FileKey;
      }
      set {
        _FileKey = value;
      }
    }

    /// <summary>
    /// 'content' or 'thumbnail'.
    /// </summary>
    public string Kind {
      get {
        return _Kind;
      }
      set {
        _Kind = value;
      }
    }

    /// <summary>
    /// The version stamp of the source file ('{FileSizeBytes}|{TimeOfLastWrite}') at the time of caching.
    /// </summary>
    public string Stamp {
      get {
        return _Stamp;
      }
      set {
        _Stamp = value;
      }
    }

    /// <summary>
    /// False, if the source does not provide a 'TimeOfLastWrite' (then the entry expires after the 'UnstampedContentTimeToLive').
    /// </summary>
    public bool HasTimeStamp {
      get {
        return _HasTimeStamp;
      }
      set {
        _HasTimeStamp = value;
      }
    }

    public string ContentType {
      get {
        return _ContentType;
      }
      set {
        _ContentType = value;
      }
    }

    public long SizeBytes {
      get {
        return _SizeBytes;
      }
      set {
        _SizeBytes = value;
      }
    }

    /// <summary>
    /// True, if the source returned null (for example 'no thumbnail available') - there is no data file in this case.
    /// </summary>
    public bool IsNullContent {
      get {
        return _IsNullContent;
      }
      set {
        _IsNullContent = value;
      }
    }

    public DateTime CreatedUtc {
      get {
        return _CreatedUtc;
      }
      set {
        _CreatedUtc = value;
      }
    }

    /// <summary>
    /// Unique base name of the data and meta file ('{IndexKey}.{Guid}').
    /// </summary>
    public string FileBaseName {
      get {
        return _FileBaseName;
      }
      set {
        _FileBaseName = value;
      }
    }

    [JsonIgnore]
    public string DataFileName {
      get {
        return _FileBaseName + ".dat";
      }
    }

    [JsonIgnore]
    public string MetaFileName {
      get {
        return _FileBaseName + ".meta.json";
      }
    }

    /// <summary>
    /// Used for the LRU eviction (initially taken from the last write time of the meta file).
    /// </summary>
    [JsonIgnore]
    public DateTime LastAccessUtc {
      get {
        return _LastAccessUtc;
      }
      set {
        _LastAccessUtc = value;
      }
    }

    /// <summary>
    /// Number of running content operations, which are reading the data file (pinned entries are never deleted).
    /// </summary>
    [JsonIgnore]
    public int PinCount {
      get {
        return _PinCount;
      }
      set {
        _PinCount = value;
      }
    }

    /// <summary>
    /// The entry was removed from the index while it was pinned - its files are deleted when it is released.
    /// </summary>
    [JsonIgnore]
    public bool IsObsolete {
      get {
        return _IsObsolete;
      }
      set {
        _IsObsolete = value;
      }
    }

  }

}
