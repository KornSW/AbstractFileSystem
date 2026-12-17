using System.Collections.Generic;
using System.Linq;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Caches the mount tree of each profile and provides the mount configuration.
  /// </summary>
  public class AfsExplorerSessionManager {

    private IAfsMountTreeStore _Store;
    private IAfsProfileContext _ProfileContext;
    private AfsRepositoryProviderRegistry _Registry;
    private Func<string, AfsMountPointDefinition[]> _DefaultMountPointsFactory;
    private AfsMountCacheSettings _MountCache = new AfsMountCacheSettings();
    private object _SyncRoot = new object();
    private Dictionary<string, AfsAggregationPipe> _RepositoriesPerProfile = new Dictionary<string, AfsAggregationPipe>(StringComparer.OrdinalIgnoreCase);
    private Runtime.CompilerServices.ConditionalWeakTable<AfsAggregationPipe.AfsAggregationMountpoint, string> _ProviderTypesPerMountpoint = (
      new Runtime.CompilerServices.ConditionalWeakTable<AfsAggregationPipe.AfsAggregationMountpoint, string>()
    );

    /// <summary>
    /// Creates the session manager.
    /// </summary>
    /// <param name="store">Persistence of the mount points.</param>
    /// <param name="profileContext">Resolves the profile of the current request.</param>
    /// <param name="registry">The registered provider types.</param>
    /// <param name="defaultMountPointsFactory">
    /// Provides the initial mount points for profiles, which have not been configured yet (can be null).
    /// </param>
    public AfsExplorerSessionManager(
      IAfsMountTreeStore store,
      IAfsProfileContext profileContext,
      AfsRepositoryProviderRegistry registry,
      Func<string, AfsMountPointDefinition[]> defaultMountPointsFactory
    ) {
      _Store = store;
      _ProfileContext = profileContext;
      _Registry = registry;
      _DefaultMountPointsFactory = defaultMountPointsFactory;
    }

    public AfsRepositoryProviderRegistry Registry {
      get {
        return _Registry;
      }
    }

    /// <summary>
    /// Settings for mounts with 'EnableCaching'.
    /// </summary>
    public AfsMountCacheSettings MountCache {
      get {
        return _MountCache;
      }
      set {
        if (value == null) {
          value = new AfsMountCacheSettings();
        }
        _MountCache = value;
      }
    }

    /// <summary>
    /// Returns the id of the current profile.
    /// </summary>
    public string GetCurrentProfileId() {

      string profileId = _ProfileContext.GetCurrentProfileId();
      if (string.IsNullOrWhiteSpace(profileId)) {
        return "default";
      }

      return profileId;
    }

    /// <summary>
    /// Returns the mount points of the current profile (or the defaults).
    /// </summary>
    public AfsMountPointDefinition[] GetCurrentMountPoints() {

      return this.GetMountPoints(this.GetCurrentProfileId());
    }

    /// <summary>
    /// Returns the mount points of the given profile (or the defaults).
    /// </summary>
    public AfsMountPointDefinition[] GetMountPoints(string profileId) {

      if (string.IsNullOrWhiteSpace(profileId)) {
        profileId = "default";
      }

      AfsMountPointDefinition[] mountPoints = _Store.LoadMountPoints(profileId);
      if (mountPoints == null && _DefaultMountPointsFactory != null) {
        mountPoints = _DefaultMountPointsFactory.Invoke(profileId);
      }
      if (mountPoints == null) {
        mountPoints = new AfsMountPointDefinition[0];
      }

      return mountPoints;
    }

    /// <summary>
    /// Returns the (cached) AfsAggregationPipe of the current profile, which is composed from the configured
    /// mount points and represents the whole virtual tree as one IAfsRepository (for example to expose it as endpoint).
    /// </summary>
    public AfsAggregationPipe GetCurrentRepository() {

      string profileId = this.GetCurrentProfileId();

      lock (_SyncRoot) {

        AfsAggregationPipe repository;
        if (!_RepositoriesPerProfile.TryGetValue(profileId, out repository)) {
          repository = this.CreateAggregationPipe(this.GetCurrentMountPoints());
          _RepositoriesPerProfile[profileId] = repository;
        }

        return repository;
      }

    }

    /// <summary>
    /// Creates an AfsAggregationPipe from the given mount point definitions (the source repositories are created lazily).
    /// </summary>
    public AfsAggregationPipe CreateAggregationPipe(AfsMountPointDefinition[] mountPoints) {

      if (mountPoints == null) {
        mountPoints = new AfsMountPointDefinition[0];
      }

      List<AfsAggregationPipe.AfsAggregationMountpoint> aggregationMountpoints = new List<AfsAggregationPipe.AfsAggregationMountpoint>();

      foreach (AfsMountPointDefinition mountPoint in mountPoints) {

        AfsMountPointDefinition definition = mountPoint;

        AfsAggregationPipe.AfsAggregationMountpoint aggregationMountpoint = new AfsAggregationPipe.AfsAggregationMountpoint(
          () => this.CreateMountRepository(definition),
          definition.MountPath,
          definition.IsReadOnly
        );

        _ProviderTypesPerMountpoint.AddOrUpdate(aggregationMountpoint, definition.ProviderType ?? string.Empty);
        aggregationMountpoints.Add(aggregationMountpoint);

      }

      return new AfsAggregationPipe(aggregationMountpoints.ToArray());
    }

    /// <summary>
    /// Returns the provider type of a mount point, which was created by 'CreateAggregationPipe' (otherwise an empty string).
    /// </summary>
    public string GetProviderTypeOf(AfsAggregationPipe.AfsAggregationMountpoint mountPoint) {

      if (mountPoint == null) {
        return string.Empty;
      }

      string providerType;
      if (!_ProviderTypesPerMountpoint.TryGetValue(mountPoint, out providerType)) {
        return string.Empty;
      }

      return providerType;
    }

    /// <summary>
    /// Creates the repository of one mount point - wrapped into an 'AfsCachingPipe', if 'EnableCaching' is set.
    /// </summary>
    public IAfsRepository CreateMountRepository(AfsMountPointDefinition definition) {

      IAfsRepository repository = _Registry.CreateRepository(definition);

      AfsMountCacheSettings settings = _MountCache;
      if (!definition.EnableCaching || settings.MaxSizeBytesPerMount <= 0) {
        return repository;
      }

      string identity;
      try {
        identity = repository.GetOriginIdentity();
      }
      catch (Exception) {
        identity = null;
      }
      if (string.IsNullOrWhiteSpace(identity)) {
        identity = BuildDefinitionIdentity(definition);
      }

      AfsCachingPipe cachingPipe = new AfsCachingPipe(
        repository,
        AfsCachingPipe.BuildIdentityRelatedCacheDir(identity, settings.CacheDirectory),
        settings.MaxSizeBytesPerMount
      );
      cachingPipe.MetadataTimeToLive = settings.MetadataTimeToLive;
      cachingPipe.UnstampedContentTimeToLive = settings.UnstampedContentTimeToLive;

      return cachingPipe;
    }

    private static string BuildDefinitionIdentity(AfsMountPointDefinition definition) {

      List<string> parts = new List<string>();
      parts.Add(definition.ProviderType);

      if (definition.Settings != null) {
        foreach (KeyValuePair<string, string> setting in definition.Settings.OrderBy((KeyValuePair<string, string> s) => s.Key, StringComparer.Ordinal)) {
          parts.Add(setting.Key + "=" + setting.Value);
        }
      }

      return string.Join("\n", parts);
    }

    /// <summary>
    /// Validates and saves the mount points of the current profile. Returns an empty string on success, otherwise an error message.
    /// </summary>
    public string SaveCurrentMountPoints(AfsMountPointDefinition[] mountPoints) {

      return this.SaveMountPoints(this.GetCurrentProfileId(), mountPoints);
    }

    /// <summary>
    /// Validates and saves the mount points of the given profile. Returns an empty string on success, otherwise an error message.
    /// </summary>
    public string SaveMountPoints(string profileId, AfsMountPointDefinition[] mountPoints) {

      if (string.IsNullOrWhiteSpace(profileId)) {
        profileId = "default";
      }

      if (mountPoints == null) {
        mountPoints = new AfsMountPointDefinition[0];
      }

      List<string> usedPaths = new List<string>();

      foreach (AfsMountPointDefinition mountPoint in mountPoints) {

        if (mountPoint == null) {
          return "Empty mount point definitions are not allowed.";
        }

        string normalizedPath;
        try {
          normalizedPath = AfsPathUtil.Normalize(mountPoint.MountPath);
        }
        catch (ArgumentException ex) {
          return "Invalid mount path '" + mountPoint.MountPath + "': " + ex.Message;
        }

        if (normalizedPath == "/") {
          return "A repository cannot be mounted at the root ('/').";
        }
        if (usedPaths.Contains(normalizedPath, StringComparer.OrdinalIgnoreCase)) {
          return "The mount path '" + normalizedPath + "' is used more than once.";
        }
        if (!_Registry.IsRegistered(mountPoint.ProviderType)) {
          return "The provider type '" + mountPoint.ProviderType + "' is not available.";
        }

        try {
          _Registry.CreateRepository(mountPoint);
        }
        catch (Exception ex) {
          return "The mount '" + normalizedPath + "' is invalid: " + ex.Message;
        }

        mountPoint.MountPath = normalizedPath;
        if (mountPoint.Settings == null) {
          mountPoint.Settings = new Dictionary<string, string>();
        }
        usedPaths.Add(normalizedPath);

      }

      _Store.SaveMountPoints(profileId, mountPoints);

      lock (_SyncRoot) {
        _RepositoriesPerProfile.Remove(profileId);
      }

      return string.Empty;
    }

    /// <summary>
    /// Discards all cached mount trees (for example after the credentials of a connection have changed).
    /// </summary>
    public void InvalidateAllMountTrees() {

      lock (_SyncRoot) {
        _RepositoriesPerProfile.Clear();
      }

    }

  }

  /// <summary>
  /// Default implementation of IAfsMountConfigurationService.
  /// </summary>
  public class AfsMountConfigurationService : IAfsMountConfigurationService {

    private AfsExplorerSessionManager _SessionManager;
    private IAfsExplorerApplicationHost _ApplicationHost;

    public AfsMountConfigurationService(AfsExplorerSessionManager sessionManager, IAfsExplorerApplicationHost applicationHost) {
      _SessionManager = sessionManager;
      _ApplicationHost = applicationHost;
    }

    public AfsProviderTypeDescriptor[] GetProviderTypes() {
      return _SessionManager.Registry.GetDescriptors();
    }

    public AfsMountPointDefinition[] GetMountPoints() {
      return _SessionManager.GetCurrentMountPoints();
    }

    public string SaveMountPoints(AfsMountPointDefinition[] mountPoints) {

      if (!_ApplicationHost.AllowMountConfiguration) {
        return "The mount configuration is not allowed on this host.";
      }

      return _SessionManager.SaveCurrentMountPoints(mountPoints);
    }

  }

  /// <summary>
  /// A profile context, which always returns the same profile id (for single-user hosts like the desktop application).
  /// </summary>
  public class AfsFixedProfileContext : IAfsProfileContext {

    private string _ProfileId;

    public AfsFixedProfileContext(string profileId) {
      _ProfileId = profileId;
    }

    public string GetCurrentProfileId() {
      return _ProfileId;
    }

  }

}
