namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Settings for the optional caching of mounts (see 'AfsMountPointDefinition.EnableCaching'),
  /// which wraps a mounted repository into an 'AfsCachingPipe'.
  /// </summary>
  public class AfsMountCacheSettings {

    private string _CacheDirectory = null;
    private long _MaxSizeBytesPerMount = 512L * 1024 * 1024;
    private TimeSpan _MetadataTimeToLive = TimeSpan.FromSeconds(30);
    private TimeSpan _UnstampedContentTimeToLive = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The base directory of the disk cache (one sub directory per mounted repository).
    /// Null = '%LOCALAPPDATA%\AFS-Cache\{HostKind}'.
    /// </summary>
    public string CacheDirectory {
      get {
        return _CacheDirectory;
      }
      set {
        _CacheDirectory = value;
      }
    }

    /// <summary>
    /// The size limit of the disk cache of each mounted repository (default: 512 MB).
    /// Files, which are larger, are always accessed in real time.
    /// </summary>
    public long MaxSizeBytesPerMount {
      get {
        return _MaxSizeBytesPerMount;
      }
      set {
        _MaxSizeBytesPerMount = value;
      }
    }

    /// <summary>
    /// How long metadata (listings, attributes, ...) is cached in memory (default: 30 seconds).
    /// Changes, which are made directly at the source, become visible after this time.
    /// </summary>
    public TimeSpan MetadataTimeToLive {
      get {
        return _MetadataTimeToLive;
      }
      set {
        _MetadataTimeToLive = value;
      }
    }

    /// <summary>
    /// How long contents are cached for sources, which do not provide a 'TimeOfLastWrite' (like Git), default: 5 minutes.
    /// </summary>
    public TimeSpan UnstampedContentTimeToLive {
      get {
        return _UnstampedContentTimeToLive;
      }
      set {
        _UnstampedContentTimeToLive = value;
      }
    }

  }

}
