using Security.AccessTokenHandling;

namespace System.IO.Abstraction.Explorer.Ssh {

  /// <summary>
  /// A configured SSH user (section 'AfsExplorer:SshService:Users').
  /// </summary>
  public class AfsSshUserDefinition {

    private string _UserName = string.Empty;
    private string _PasswordHash = string.Empty;
    private string[] _AuthorizedKeys = new string[0];
    private string _Profile = string.Empty;
    private bool _ReadOnly = false;

    /// <summary>
    /// The login name (compared case insensitive).
    /// </summary>
    public string UserName {
      get {
        return _UserName;
      }
      set {
        _UserName = value;
      }
    }

    /// <summary>
    /// The password hash ('SHA256$&lt;hex&gt;' or 'PBKDF2-SHA256$...'). Empty disables the password login of this user.
    /// </summary>
    public string PasswordHash {
      get {
        return _PasswordHash;
      }
      set {
        _PasswordHash = value;
      }
    }

    /// <summary>
    /// Public keys in the 'authorized_keys' line format (for example 'ecdsa-sha2-nistp256 AAAA... comment').
    /// </summary>
    public string[] AuthorizedKeys {
      get {
        return _AuthorizedKeys;
      }
      set {
        _AuthorizedKeys = value;
      }
    }

    /// <summary>
    /// The profile, whose mount tree is visible for the user (default: the user name).
    /// </summary>
    public string Profile {
      get {
        return _Profile;
      }
      set {
        _Profile = value;
      }
    }

    /// <summary>
    /// True, if the user must not modify anything (all mount points are published read-only).
    /// </summary>
    public bool ReadOnly {
      get {
        return _ReadOnly;
      }
      set {
        _ReadOnly = value;
      }
    }

  }

  /// <summary>
  /// Settings of the SSH service (section 'AfsExplorer:SshService').
  /// </summary>
  public class AfsSshServiceSettings {

    /// <summary>
    /// The default api permission, which is required for the 'bearer' login (scope 'API:AfsSftpAccess').
    /// </summary>
    public const string DefaultBearerRequiredApiPermission = "AfsSftpAccess";

    private bool _Enabled = true;
    private string _ListenAddress = "0.0.0.0";
    private int _Port = 22;
    private string _HostKeyFile = string.Empty;
    private string _AllowedClients = string.Empty;
    private int _MaxSessions = 50;
    private int _MaxSessionsPerIp = 5;
    private int _MaxAuthAttempts = 3;
    private int _LoginGraceSeconds = 30;
    private int _IdleTimeoutSeconds = 600;
    private int _BanAfterFailures = 10;
    private int _BanMinutes = 15;
    private string _Banner = string.Empty;
    private AfsSshUserDefinition[] _Users = new AfsSshUserDefinition[0];
    private bool _AllowBearerLogin = false;
    private string _BearerRequiredApiPermission = DefaultBearerRequiredApiPermission;
    private bool _BearerReadOnly = false;
    private AuthTokenConfig _TokenValidation = null;

    public bool Enabled {
      get {
        return _Enabled;
      }
      set {
        _Enabled = value;
      }
    }

    public string ListenAddress {
      get {
        return _ListenAddress;
      }
      set {
        _ListenAddress = value;
      }
    }

    /// <summary>
    /// The TCP port (0 = any free port, used by tests).
    /// </summary>
    public int Port {
      get {
        return _Port;
      }
      set {
        _Port = value;
      }
    }

    /// <summary>
    /// The host key file. Empty: '&lt;SecretStoreDirectory&gt;\ssh_host_ecdsa_key' (generated protected on the first start).
    /// </summary>
    public string HostKeyFile {
      get {
        return _HostKeyFile;
      }
      set {
        _HostKeyFile = value;
      }
    }

    /// <summary>
    /// IP allowlist of the SSH service. Empty: the shared 'AfsExplorer:AllowedClients' is used.
    /// </summary>
    public string AllowedClients {
      get {
        return _AllowedClients;
      }
      set {
        _AllowedClients = value;
      }
    }

    public int MaxSessions {
      get {
        return _MaxSessions;
      }
      set {
        _MaxSessions = value;
      }
    }

    public int MaxSessionsPerIp {
      get {
        return _MaxSessionsPerIp;
      }
      set {
        _MaxSessionsPerIp = value;
      }
    }

    public int MaxAuthAttempts {
      get {
        return _MaxAuthAttempts;
      }
      set {
        _MaxAuthAttempts = value;
      }
    }

    public int LoginGraceSeconds {
      get {
        return _LoginGraceSeconds;
      }
      set {
        _LoginGraceSeconds = value;
      }
    }

    public int IdleTimeoutSeconds {
      get {
        return _IdleTimeoutSeconds;
      }
      set {
        _IdleTimeoutSeconds = value;
      }
    }

    /// <summary>
    /// Number of failed logins (within 15 minutes) after which the client IP is banned temporarily.
    /// </summary>
    public int BanAfterFailures {
      get {
        return _BanAfterFailures;
      }
      set {
        _BanAfterFailures = value;
      }
    }

    public int BanMinutes {
      get {
        return _BanMinutes;
      }
      set {
        _BanMinutes = value;
      }
    }

    /// <summary>
    /// Reserved (the SSH transport library does not support user authentication banners).
    /// </summary>
    public string Banner {
      get {
        return _Banner;
      }
      set {
        _Banner = value;
      }
    }

    public AfsSshUserDefinition[] Users {
      get {
        return _Users;
      }
      set {
        _Users = value;
      }
    }

    /// <summary>
    /// True, if the user name 'bearer' with an access token as password is accepted.
    /// </summary>
    public bool AllowBearerLogin {
      get {
        return _AllowBearerLogin;
      }
      set {
        _AllowBearerLogin = value;
      }
    }

    /// <summary>
    /// The api permission (without the 'API:' prefix), which the bearer token must contain.
    /// </summary>
    public string BearerRequiredApiPermission {
      get {
        return _BearerRequiredApiPermission;
      }
      set {
        _BearerRequiredApiPermission = value;
      }
    }

    /// <summary>
    /// True, if bearer logins get read-only access only.
    /// </summary>
    public bool BearerReadOnly {
      get {
        return _BearerReadOnly;
      }
      set {
        _BearerReadOnly = value;
      }
    }

    /// <summary>
    /// The token validation (AuthTokenHandling) for the bearer login.
    /// </summary>
    public AuthTokenConfig TokenValidation {
      get {
        return _TokenValidation;
      }
      set {
        _TokenValidation = value;
      }
    }

  }

}
