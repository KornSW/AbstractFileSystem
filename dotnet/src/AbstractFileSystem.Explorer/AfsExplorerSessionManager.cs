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
    private Dictionary<string, AfsMountTree> _MountTreesPerProfile = new Dictionary<string, AfsMountTree>(StringComparer.OrdinalIgnoreCase);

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

      string profileId = this.GetCurrentProfileId();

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
    /// Returns the (cached) mount tree of the current profile.
    /// </summary>
    public AfsMountTree GetCurrentMountTree() {

      string profileId = this.GetCurrentProfileId();

      lock (_MountTreesPerProfile) {

        AfsMountTree mountTree;
        if (!_MountTreesPerProfile.TryGetValue(profileId, out mountTree)) {
          mountTree = new AfsMountTree(this.GetCurrentMountPoints(), _Registry);
          _MountTreesPerProfile[profileId] = mountTree;
        }

        return mountTree;
      }

    }

    /// <summary>
    /// Validates and saves the mount points of the current profile. Returns an empty string on success, otherwise an error message.
    /// </summary>
    public string SaveCurrentMountPoints(AfsMountPointDefinition[] mountPoints) {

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

      string profileId = this.GetCurrentProfileId();
      _Store.SaveMountPoints(profileId, mountPoints);

      lock (_MountTreesPerProfile) {
        _MountTreesPerProfile.Remove(profileId);
      }

      return string.Empty;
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
