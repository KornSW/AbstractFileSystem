
namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Describes a (server-side) OneDrive connection. Secrets (client secret, refresh token) are never returned -
  /// the 'ClientSecret' property is only used to SET a new secret (write-only).
  /// </summary>
  public class AfsOneDriveConnectionInfo {

    private string _ConnectionId = string.Empty;
    private string _DisplayName = string.Empty;
    private string _AuthMode = "Delegated";
    private string _TenantId = "common";
    private string _ClientId = string.Empty;
    private string _ClientSecret = string.Empty;
    private bool _HasClientSecret = false;
    private string _Scopes = string.Empty;
    private string _AccountName = string.Empty;
    private string _Status = string.Empty;
    private string _StatusMessage = string.Empty;
    private string _LastAuthorizedUtc = string.Empty;

    /// <summary>
    /// Unique id (referenced by the 'ConnectionId' setting of 'onedrive' mounts).
    /// </summary>
    public string ConnectionId {
      get {
        return _ConnectionId;
      }
      set {
        _ConnectionId = value;
      }
    }

    public string DisplayName {
      get {
        return _DisplayName;
      }
      set {
        _DisplayName = value;
      }
    }

    /// <summary>
    /// 'Delegated' (device code login of a user, refresh token is kept by the server) or
    /// 'AppOnly' (client credentials, work/school tenants only).
    /// </summary>
    public string AuthMode {
      get {
        return _AuthMode;
      }
      set {
        _AuthMode = value;
      }
    }

    /// <summary>
    /// 'common', 'organizations', 'consumers' or a concrete tenant id/domain.
    /// </summary>
    public string TenantId {
      get {
        return _TenantId;
      }
      set {
        _TenantId = value;
      }
    }

    /// <summary>
    /// The application (client) id of the Entra app registration.
    /// </summary>
    public string ClientId {
      get {
        return _ClientId;
      }
      set {
        _ClientId = value;
      }
    }

    /// <summary>
    /// WRITE-ONLY: a new client secret (empty = keep the current secret). Never returned by the server.
    /// </summary>
    public string ClientSecret {
      get {
        return _ClientSecret;
      }
      set {
        _ClientSecret = value;
      }
    }

    /// <summary>
    /// True, if a client secret is stored on the server.
    /// </summary>
    public bool HasClientSecret {
      get {
        return _HasClientSecret;
      }
      set {
        _HasClientSecret = value;
      }
    }

    /// <summary>
    /// Delegated scopes (empty = 'Files.ReadWrite.All User.Read offline_access').
    /// </summary>
    public string Scopes {
      get {
        return _Scopes;
      }
      set {
        _Scopes = value;
      }
    }

    /// <summary>
    /// The account, which has authorized the connection (delegated mode, read-only).
    /// </summary>
    public string AccountName {
      get {
        return _AccountName;
      }
      set {
        _AccountName = value;
      }
    }

    /// <summary>
    /// 'NotAuthorized', 'LoginPending', 'Authorized' or 'Error' (read-only).
    /// </summary>
    public string Status {
      get {
        return _Status;
      }
      set {
        _Status = value;
      }
    }

    public string StatusMessage {
      get {
        return _StatusMessage;
      }
      set {
        _StatusMessage = value;
      }
    }

    /// <summary>
    /// ISO-8601 timestamp of the last successful login (read-only).
    /// </summary>
    public string LastAuthorizedUtc {
      get {
        return _LastAuthorizedUtc;
      }
      set {
        _LastAuthorizedUtc = value;
      }
    }

  }

  /// <summary>
  /// The state of an interactive device code login, which is processed by the server.
  /// </summary>
  public class AfsDeviceLoginState {

    private string _ConnectionId = string.Empty;
    private string _State = "NotStarted";
    private string _UserCode = string.Empty;
    private string _VerificationUrl = string.Empty;
    private string _Message = string.Empty;
    private string _ExpiresUtc = string.Empty;
    private int _IntervalSeconds = 5;
    private string _AccountName = string.Empty;

    public string ConnectionId {
      get {
        return _ConnectionId;
      }
      set {
        _ConnectionId = value;
      }
    }

    /// <summary>
    /// 'NotStarted', 'Pending', 'Succeeded', 'Declined', 'Expired' or 'Failed'.
    /// </summary>
    public string State {
      get {
        return _State;
      }
      set {
        _State = value;
      }
    }

    /// <summary>
    /// The code, which has to be entered by the user on the verification page.
    /// </summary>
    public string UserCode {
      get {
        return _UserCode;
      }
      set {
        _UserCode = value;
      }
    }

    public string VerificationUrl {
      get {
        return _VerificationUrl;
      }
      set {
        _VerificationUrl = value;
      }
    }

    public string Message {
      get {
        return _Message;
      }
      set {
        _Message = value;
      }
    }

    public string ExpiresUtc {
      get {
        return _ExpiresUtc;
      }
      set {
        _ExpiresUtc = value;
      }
    }

    /// <summary>
    /// The recommended poll interval.
    /// </summary>
    public int IntervalSeconds {
      get {
        return _IntervalSeconds;
      }
      set {
        _IntervalSeconds = value;
      }
    }

    public string AccountName {
      get {
        return _AccountName;
      }
      set {
        _AccountName = value;
      }
    }

  }

  /// <summary>
  /// UJMW-exposable service to administrate a whole AFS-Explorer backend (mount trees of all profiles,
  /// OneDrive connections including the interactive OAuth device code login).
  /// Published on the same UJMW route as the IAfsRepository (disjoint method names) and protected via
  /// AuthTokenHandling: the bearer token must contain the administration scope (default 'API:AfsAdministration').
  /// </summary>
  public interface IAfsBackendAdministrationService {

    /// <summary>
    /// Returns the display name of the backend (can be used to check the connectivity and the administration permission).
    /// </summary>
    string GetBackendDisplayName();

    /// <summary>
    /// Returns all provider types which can be used to mount repositories.
    /// </summary>
    AfsProviderTypeDescriptor[] GetProviderTypes();

    /// <summary>
    /// Returns the mount points of the given profile (or the defaults, if the profile was never configured).
    /// </summary>
    AfsMountPointDefinition[] GetMountPoints(string profileId);

    /// <summary>
    /// Replaces all mount points of the given profile. Returns an empty string on success, otherwise an error message.
    /// </summary>
    string SaveMountPoints(string profileId, AfsMountPointDefinition[] mountPoints);

    /// <summary>
    /// Returns all OneDrive connections (without secrets).
    /// </summary>
    AfsOneDriveConnectionInfo[] GetOneDriveConnections();

    /// <summary>
    /// Creates or updates a OneDrive connection. Returns an empty string on success, otherwise an error message.
    /// </summary>
    string SaveOneDriveConnection(AfsOneDriveConnectionInfo connection);

    /// <summary>
    /// Deletes a OneDrive connection (including its tokens). Returns an empty string on success, otherwise an error message.
    /// </summary>
    string DeleteOneDriveConnection(string connectionId);

    /// <summary>
    /// Starts an interactive device code login for a (delegated) connection. The returned user code has to be
    /// entered on the verification page - afterwards 'PollOneDriveDeviceLogin' has to be called until the login is completed.
    /// </summary>
    AfsDeviceLoginState BeginOneDriveDeviceLogin(string connectionId);

    /// <summary>
    /// Checks the state of a running device code login (the server stores the refresh token on success).
    /// </summary>
    AfsDeviceLoginState PollOneDriveDeviceLogin(string connectionId);

    /// <summary>
    /// Discards the tokens of a connection (a new login is required afterwards).
    /// </summary>
    string SignOutOneDriveConnection(string connectionId);

    /// <summary>
    /// Tests a connection by accessing the drive. Returns a description of the drive (throws on failure).
    /// </summary>
    string TestOneDriveConnection(string connectionId, string driveSelector);

    /// <summary>
    /// Returns all FTP/FTPS and SFTP connections (without secrets).
    /// </summary>
    AfsRemoteConnectionInfo[] GetRemoteConnections();

    /// <summary>
    /// Creates or updates an FTP/FTPS or SFTP connection (empty secrets keep the stored ones).
    /// Returns an empty string on success, otherwise an error message.
    /// </summary>
    string SaveRemoteConnection(AfsRemoteConnectionInfo connection);

    /// <summary>
    /// Deletes an FTP/FTPS or SFTP connection (including its secrets). Returns an empty string on success, otherwise an error message.
    /// </summary>
    string DeleteRemoteConnection(string connectionId);

    /// <summary>
    /// Tests a stored connection by listing the given directory. Returns a description of the server (throws on failure).
    /// </summary>
    string TestRemoteConnection(string connectionId, string rootPath);

    /// <summary>
    /// Connects to an SSH server WITHOUT authentication and returns its host key fingerprint ('SHA256:...').
    /// The fingerprint has to be confirmed by the user before it is saved as 'HostKeyFingerprint'.
    /// </summary>
    string ProbeSftpHostKey(string host, int port);

  }

}
