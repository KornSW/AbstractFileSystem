
namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Describes a (server-side) FTP/FTPS, SFTP or Git connection. Secrets (password / access token, private key, passphrase,
  /// client certificate) are never returned - the corresponding properties are write-only (empty = keep the current value)
  /// and the 'Has...' flags indicate whether a secret is stored. Enum-like settings are transported as strings
  /// (unknown values are rejected by the server).
  /// </summary>
  public class AfsRemoteConnectionInfo {

    private string _ConnectionId = string.Empty;
    private string _DisplayName = string.Empty;
    private string _Protocol = "ftp";
    private string _Host = string.Empty;
    private int _Port = 0;
    private string _UserName = string.Empty;
    private string _Password = string.Empty;
    private bool _HasPassword = false;
    private bool _ClearPassword = false;
    private int _TimeoutSeconds = 30;
    private int _MaxConnections = 4;

    private string _Encryption = "Explicit";
    private bool _AllowUnencrypted = false;
    private string _DataConnectionMode = "AutoPassive";
    private string _DataChannelProtection = "Private";
    private string _TlsProtocols = "Tls12AndTls13";
    private string _CertificateValidation = "System";
    private string _ServerCertificateThumbprint = string.Empty;
    private bool _AllowInsecureCertificate = false;
    private string _ClientCertificatePfxBase64 = string.Empty;
    private string _ClientCertificatePassword = string.Empty;
    private bool _HasClientCertificate = false;
    private bool _ClearClientCertificate = false;
    private string _ListingParser = "Auto";
    private string _Encoding = "UTF8";

    private string _Authentication = "Password";
    private string _PrivateKey = string.Empty;
    private string _PrivateKeyPassphrase = string.Empty;
    private bool _HasPrivateKey = false;
    private string _HostKeyFingerprint = string.Empty;
    private int _KeepAliveSeconds = 30;

    private string _RepositoryUrl = string.Empty;
    private string _Branch = string.Empty;
    private string _CommitAuthorName = string.Empty;
    private string _CommitAuthorEmail = string.Empty;
    private bool _ReadOnly = false;

    /// <summary>
    /// Unique id (referenced by the 'ConnectionId' setting of 'ftp'/'sftp' mounts). Empty = create a new connection.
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
    /// 'ftp' (FTP/FTPS), 'sftp' or 'git' (any Git smart HTTP server). Cannot be changed for an existing connection.
    /// </summary>
    public string Protocol {
      get {
        return _Protocol;
      }
      set {
        _Protocol = value;
      }
    }

    public string Host {
      get {
        return _Host;
      }
      set {
        _Host = value;
      }
    }

    /// <summary>
    /// 0 = default port of the protocol (21, 990 for implicit FTPS, 22 for SFTP).
    /// </summary>
    public int Port {
      get {
        return _Port;
      }
      set {
        _Port = value;
      }
    }

    public string UserName {
      get {
        return _UserName;
      }
      set {
        _UserName = value;
      }
    }

    /// <summary>
    /// Write-only (empty = keep the stored password).
    /// </summary>
    public string Password {
      get {
        return _Password;
      }
      set {
        _Password = value;
      }
    }

    public bool HasPassword {
      get {
        return _HasPassword;
      }
      set {
        _HasPassword = value;
      }
    }

    /// <summary>
    /// Removes the stored password (e.g. when switching to anonymous FTP or key-only authentication).
    /// </summary>
    public bool ClearPassword {
      get {
        return _ClearPassword;
      }
      set {
        _ClearPassword = value;
      }
    }

    public int TimeoutSeconds {
      get {
        return _TimeoutSeconds;
      }
      set {
        _TimeoutSeconds = value;
      }
    }

    public int MaxConnections {
      get {
        return _MaxConnections;
      }
      set {
        _MaxConnections = value;
      }
    }

    /// <summary>
    /// FTP only: 'Explicit' (default), 'Implicit', 'ExplicitIfAvailable' or 'None'.
    /// </summary>
    public string Encryption {
      get {
        return _Encryption;
      }
      set {
        _Encryption = value;
      }
    }

    /// <summary>
    /// FTP: explicit opt-in for plain FTP / unprotected data channels. Git: explicit opt-in for HTTP repository URLs.
    /// </summary>
    public bool AllowUnencrypted {
      get {
        return _AllowUnencrypted;
      }
      set {
        _AllowUnencrypted = value;
      }
    }

    /// <summary>
    /// FTP only: 'AutoPassive' (default), 'Passive' or 'Active'.
    /// </summary>
    public string DataConnectionMode {
      get {
        return _DataConnectionMode;
      }
      set {
        _DataConnectionMode = value;
      }
    }

    /// <summary>
    /// FTP only: 'Private' (default) or 'Clear'.
    /// </summary>
    public string DataChannelProtection {
      get {
        return _DataChannelProtection;
      }
      set {
        _DataChannelProtection = value;
      }
    }

    /// <summary>
    /// FTP only: 'Tls12AndTls13' (default), 'Tls12' or 'Tls13'.
    /// </summary>
    public string TlsProtocols {
      get {
        return _TlsProtocols;
      }
      set {
        _TlsProtocols = value;
      }
    }

    /// <summary>
    /// FTP only: 'System' (default), 'Pinned' or 'AcceptAny'.
    /// </summary>
    public string CertificateValidation {
      get {
        return _CertificateValidation;
      }
      set {
        _CertificateValidation = value;
      }
    }

    /// <summary>
    /// FTP only: SHA-256 thumbprint of the server certificate (mode 'Pinned').
    /// </summary>
    public string ServerCertificateThumbprint {
      get {
        return _ServerCertificateThumbprint;
      }
      set {
        _ServerCertificateThumbprint = value;
      }
    }

    public bool AllowInsecureCertificate {
      get {
        return _AllowInsecureCertificate;
      }
      set {
        _AllowInsecureCertificate = value;
      }
    }

    /// <summary>
    /// FTP only, write-only: client certificate as PFX (base64). Empty = keep the stored certificate.
    /// </summary>
    public string ClientCertificatePfxBase64 {
      get {
        return _ClientCertificatePfxBase64;
      }
      set {
        _ClientCertificatePfxBase64 = value;
      }
    }

    /// <summary>
    /// FTP only, write-only: password of the PFX (only evaluated together with a new certificate).
    /// </summary>
    public string ClientCertificatePassword {
      get {
        return _ClientCertificatePassword;
      }
      set {
        _ClientCertificatePassword = value;
      }
    }

    public bool HasClientCertificate {
      get {
        return _HasClientCertificate;
      }
      set {
        _HasClientCertificate = value;
      }
    }

    public bool ClearClientCertificate {
      get {
        return _ClearClientCertificate;
      }
      set {
        _ClearClientCertificate = value;
      }
    }

    /// <summary>
    /// FTP only: 'Auto' (default), 'Mlsd', 'Unix' or 'Windows'.
    /// </summary>
    public string ListingParser {
      get {
        return _ListingParser;
      }
      set {
        _ListingParser = value;
      }
    }

    /// <summary>
    /// FTP only: 'UTF8' (default) or 'Latin1'.
    /// </summary>
    public string Encoding {
      get {
        return _Encoding;
      }
      set {
        _Encoding = value;
      }
    }

    /// <summary>
    /// SFTP: 'Password' (default), 'PrivateKey', 'PrivateKeyAndPassword' or 'KeyboardInteractive'.
    /// Git: 'Token' (default - HTTP Basic with the password / access token, the scheme of the Git command line client),
    /// 'Bearer' (the password is sent as bearer token) or 'Anonymous'.
    /// </summary>
    public string Authentication {
      get {
        return _Authentication;
      }
      set {
        _Authentication = value;
      }
    }

    /// <summary>
    /// SFTP only, write-only: private key text (OpenSSH/PEM). Empty = keep the stored key.
    /// </summary>
    public string PrivateKey {
      get {
        return _PrivateKey;
      }
      set {
        _PrivateKey = value;
      }
    }

    /// <summary>
    /// SFTP only, write-only: passphrase of the private key (only evaluated together with a new key).
    /// </summary>
    public string PrivateKeyPassphrase {
      get {
        return _PrivateKeyPassphrase;
      }
      set {
        _PrivateKeyPassphrase = value;
      }
    }

    public bool HasPrivateKey {
      get {
        return _HasPrivateKey;
      }
      set {
        _HasPrivateKey = value;
      }
    }

    /// <summary>
    /// SFTP only (mandatory): expected host key fingerprint 'SHA256:...' (see 'ProbeSftpHostKey').
    /// </summary>
    public string HostKeyFingerprint {
      get {
        return _HostKeyFingerprint;
      }
      set {
        _HostKeyFingerprint = value;
      }
    }

    /// <summary>
    /// SFTP only: keep-alive interval (0 = off).
    /// </summary>
    public int KeepAliveSeconds {
      get {
        return _KeepAliveSeconds;
      }
      set {
        _KeepAliveSeconds = value;
      }
    }

    /// <summary>
    /// Git only: the HTTPS URL of the repository (exactly the URL used for 'git clone', without credentials).
    /// HTTP URLs require 'AllowUnencrypted'.
    /// </summary>
    public string RepositoryUrl {
      get {
        return _RepositoryUrl;
      }
      set {
        _RepositoryUrl = value;
      }
    }

    /// <summary>
    /// Git only: the branch (empty = the default branch of the repository).
    /// </summary>
    public string Branch {
      get {
        return _Branch;
      }
      set {
        _Branch = value;
      }
    }

    /// <summary>
    /// Git only: author name of the commits (empty = connector default).
    /// </summary>
    public string CommitAuthorName {
      get {
        return _CommitAuthorName;
      }
      set {
        _CommitAuthorName = value;
      }
    }

    /// <summary>
    /// Git only: author e-mail of the commits (empty = connector default).
    /// </summary>
    public string CommitAuthorEmail {
      get {
        return _CommitAuthorEmail;
      }
      set {
        _CommitAuthorEmail = value;
      }
    }

    /// <summary>
    /// Git only: no commits / pushes (all write operations are rejected).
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

}
