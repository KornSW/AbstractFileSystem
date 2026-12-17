using AccessTokenHandling = Security.AccessTokenHandling;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Describes, how the backend administration is exposed by a host.
  /// </summary>
  public class AfsBackendAdministrationSettings {

    /// <summary>
    /// The default api permission, which is required to call the administration methods.
    /// Note: AuthTokenHandling prepends its api permission prefix (default: 'API:'), so that the
    /// token has to contain the scope 'API:AfsAdministration'.
    /// </summary>
    public const string DefaultRequiredApiPermission = "AfsAdministration";

    private bool _IsEnabled = false;
    private bool _IsTrustedHost = false;
    private string _RequiredApiPermission = DefaultRequiredApiPermission;
    private string _TokenSourceIdentifier = string.Empty;
    private AccessTokenHandling.IAccessTokenIntrospector _Introspector = null;

    /// <summary>
    /// True, if the administration methods are published (on the same UJMW route as the IAfsRepository).
    /// </summary>
    public bool IsEnabled {
      get {
        return _IsEnabled;
      }
      set {
        _IsEnabled = value;
      }
    }

    /// <summary>
    /// True ONLY for hosts without network access (like the in-memory desktop pipeline):
    /// the administration is permitted without any token.
    /// </summary>
    public bool IsTrustedHost {
      get {
        return _IsTrustedHost;
      }
      set {
        _IsTrustedHost = value;
      }
    }

    /// <summary>
    /// The api permission (scope without the 'API:' prefix), which is required for the administration.
    /// </summary>
    public string RequiredApiPermission {
      get {
        return _RequiredApiPermission;
      }
      set {
        _RequiredApiPermission = value;
      }
    }

    /// <summary>
    /// Optional identifier of the token source (passed to the introspector lookup).
    /// </summary>
    public string TokenSourceIdentifier {
      get {
        return _TokenSourceIdentifier;
      }
      set {
        _TokenSourceIdentifier = value;
      }
    }

    /// <summary>
    /// The introspector (AuthTokenHandling), which validates the tokens of the administration calls.
    /// If no introspector is configured (and the host is not trusted), the administration is denied (fail closed).
    /// </summary>
    public AccessTokenHandling.IAccessTokenIntrospector Introspector {
      get {
        return _Introspector;
      }
      set {
        _Introspector = value;
      }
    }

  }

  /// <summary>
  /// Default implementation of IAfsBackendAdministrationService.
  /// The token and scope validation is done by AuthTokenHandling (via the UJMW auth header evaluator),
  /// this class only adds a fail-closed guard for misconfigured hosts.
  /// </summary>
  public class AfsBackendAdministrationService : IAfsBackendAdministrationService {

    private AfsExplorerSessionManager _SessionManager;
    private IAfsExplorerApplicationHost _ApplicationHost;
    private AfsBackendAdministrationSettings _Settings;
    private AfsOneDriveConnectionManager _ConnectionManager;
    private AfsRemoteConnectionManager _RemoteConnectionManager;

    /// <summary>
    /// Creates the service (without FTP/SFTP integration).
    /// </summary>
    /// <param name="connectionManager">Can be null, if the OneDrive integration is not enabled.</param>
    public AfsBackendAdministrationService(
      AfsExplorerSessionManager sessionManager,
      IAfsExplorerApplicationHost applicationHost,
      AfsBackendAdministrationSettings settings,
      AfsOneDriveConnectionManager connectionManager
    ) : this(sessionManager, applicationHost, settings, connectionManager, null) {
    }

    /// <summary>
    /// Creates the service.
    /// </summary>
    /// <param name="connectionManager">Can be null, if the OneDrive integration is not enabled.</param>
    /// <param name="remoteConnectionManager">Can be null, if the FTP/SFTP integration is not enabled.</param>
    public AfsBackendAdministrationService(
      AfsExplorerSessionManager sessionManager,
      IAfsExplorerApplicationHost applicationHost,
      AfsBackendAdministrationSettings settings,
      AfsOneDriveConnectionManager connectionManager,
      AfsRemoteConnectionManager remoteConnectionManager
    ) {
      _SessionManager = sessionManager;
      _ApplicationHost = applicationHost;
      _Settings = settings;
      _ConnectionManager = connectionManager;
      _RemoteConnectionManager = remoteConnectionManager;
    }

    /// <summary>
    /// Throws, if the administration is disabled or no token validation is configured (fail closed).
    /// </summary>
    private void EnsureAuthorized() {

      if (!_Settings.IsEnabled) {
        throw new UnauthorizedAccessException("The backend administration is disabled on this host.");
      }

      if (!_Settings.IsTrustedHost && _Settings.Introspector == null) {
        throw new UnauthorizedAccessException("The backend administration requires a configured token validation.");
      }

    }

    private AfsOneDriveConnectionManager RequireConnectionManager() {

      if (_ConnectionManager == null) {
        throw new InvalidOperationException("The OneDrive integration is not enabled on this backend.");
      }

      return _ConnectionManager;
    }

    public string GetBackendDisplayName() {

      this.EnsureAuthorized();

      return _ApplicationHost.HostDisplayName;
    }

    public AfsProviderTypeDescriptor[] GetProviderTypes() {

      this.EnsureAuthorized();

      return _SessionManager.Registry.GetDescriptors();
    }

    public AfsMountPointDefinition[] GetMountPoints(string profileId) {

      this.EnsureAuthorized();

      return _SessionManager.GetMountPoints(profileId);
    }

    public string SaveMountPoints(string profileId, AfsMountPointDefinition[] mountPoints) {

      this.EnsureAuthorized();

      return _SessionManager.SaveMountPoints(profileId, mountPoints);
    }

    public AfsOneDriveConnectionInfo[] GetOneDriveConnections() {

      this.EnsureAuthorized();

      if (_ConnectionManager == null) {
        return new AfsOneDriveConnectionInfo[0];
      }

      return _ConnectionManager.GetConnections();
    }

    public string SaveOneDriveConnection(AfsOneDriveConnectionInfo connection) {

      this.EnsureAuthorized();

      return this.RequireConnectionManager().SaveConnection(connection);
    }

    public string DeleteOneDriveConnection(string connectionId) {

      this.EnsureAuthorized();

      return this.RequireConnectionManager().DeleteConnection(connectionId);
    }

    public AfsDeviceLoginState BeginOneDriveDeviceLogin(string connectionId) {

      this.EnsureAuthorized();

      return this.RequireConnectionManager().BeginDeviceLogin(connectionId);
    }

    public AfsDeviceLoginState PollOneDriveDeviceLogin(string connectionId) {

      this.EnsureAuthorized();

      return this.RequireConnectionManager().PollDeviceLogin(connectionId);
    }

    public string SignOutOneDriveConnection(string connectionId) {

      this.EnsureAuthorized();

      return this.RequireConnectionManager().SignOut(connectionId);
    }

    public string TestOneDriveConnection(string connectionId, string driveSelector) {

      this.EnsureAuthorized();

      AfsOneDriveConnectionManager connectionManager = this.RequireConnectionManager();
      IAfsOneDriveAccessTokenSource tokenSource = connectionManager.GetTokenSource(connectionId);

      AfsOneDriveConnector connector = new AfsOneDriveConnector(tokenSource, driveSelector, string.Empty, null, null);

      return connector.GetDriveDescription();
    }

    private AfsRemoteConnectionManager RequireRemoteConnectionManager() {

      if (_RemoteConnectionManager == null) {
        throw new InvalidOperationException("The FTP/SFTP/Git integration is not enabled on this backend.");
      }

      return _RemoteConnectionManager;
    }

    public AfsRemoteConnectionInfo[] GetRemoteConnections() {

      this.EnsureAuthorized();

      if (_RemoteConnectionManager == null) {
        return new AfsRemoteConnectionInfo[0];
      }

      return _RemoteConnectionManager.GetConnections();
    }

    public string SaveRemoteConnection(AfsRemoteConnectionInfo connection) {

      this.EnsureAuthorized();

      return this.RequireRemoteConnectionManager().SaveConnection(connection);
    }

    public string DeleteRemoteConnection(string connectionId) {

      this.EnsureAuthorized();

      return this.RequireRemoteConnectionManager().DeleteConnection(connectionId);
    }

    public string TestRemoteConnection(string connectionId, string rootPath) {

      this.EnsureAuthorized();

      return this.RequireRemoteConnectionManager().TestConnection(connectionId, rootPath);
    }

    public string ProbeSftpHostKey(string host, int port) {

      this.EnsureAuthorized();
      this.RequireRemoteConnectionManager();

      return Ftp.AfsSftpConnector.ProbeHostKey(host, port, 15);
    }

  }

  /// <summary>
  /// AuthTokenHandling requirements: only the methods of IAfsBackendAdministrationService require a token
  /// containing the configured administration permission (all other contracts are not affected).
  /// </summary>
  public class AfsExplorerAuthRequirementsProvider : AccessTokenHandling.IAuthRequirementsProvider {

    private AfsBackendAdministrationSettings _Settings;

    public AfsExplorerAuthRequirementsProvider(AfsBackendAdministrationSettings settings) {
      _Settings = settings;
    }

    /// <summary>
    /// Returns true (incl. the required api permission) for the administration contract.
    /// </summary>
    public bool IsAuthtokenRequired(
      Type contractType,
      Reflection.MethodInfo method,
      out string tokenSourceIdentifier,
      out string[] explicitelyRequiredApiPermissions
    ) {

      tokenSourceIdentifier = _Settings.TokenSourceIdentifier;

      if (contractType != typeof(IAfsBackendAdministrationService)) {
        explicitelyRequiredApiPermissions = new string[0];
        return false;
      }

      string requiredPermission = _Settings.RequiredApiPermission;
      if (string.IsNullOrWhiteSpace(requiredPermission)) {
        requiredPermission = AfsBackendAdministrationSettings.DefaultRequiredApiPermission;
      }

      explicitelyRequiredApiPermissions = new string[] { requiredPermission };

      return true;
    }

  }

  /// <summary>
  /// Creates the introspector for the backend administration from an AuthTokenHandling configuration.
  /// </summary>
  public static class AfsBackendAdministrationIntrospection {

    /// <summary>
    /// Creates an introspector, which really validates tokens (local JWT validation or OAuth introspection endpoint).
    /// Returns null for missing configurations or validation modes which would accept any token
    /// (like 'IMPLICIT_WHEN_USED'), so that the administration stays closed.
    /// </summary>
    public static AccessTokenHandling.IAccessTokenIntrospector CreateFromConfig(
      AccessTokenHandling.AuthTokenConfig config
    ) {

      if (config == null || string.IsNullOrWhiteSpace(config.ValidationMode)) {
        return null;
      }

      bool isValidatingMode = (
        config.ValidationMode.Equals(AccessTokenHandling.WellknownValidationModes.LOCAL_JWT_VALIDATION, StringComparison.OrdinalIgnoreCase) ||
        config.ValidationMode.Equals(AccessTokenHandling.WellknownValidationModes.OAUTH_INTROSPECTION_ENDPOINT, StringComparison.OrdinalIgnoreCase) ||
        config.ValidationMode.Equals(AccessTokenHandling.WellknownValidationModes.OAUTH_INTROSPECTION_ENDPOINT_HTTPGETONLY, StringComparison.OrdinalIgnoreCase)
      );

      if (!isValidatingMode) {
        return null;
      }

      return AccessTokenHandling.IntrospectorFactory.CreateFromConfig(config);
    }

  }

}
