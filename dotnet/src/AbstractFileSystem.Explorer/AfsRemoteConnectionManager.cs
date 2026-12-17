using Newtonsoft.Json;
using System.Collections.Generic;
using System.IO.Abstraction.Ftp;
using System.IO.Abstraction.Git;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// The persisted form of an FTP/FTPS, SFTP or Git connection (secrets are stored protected).
  /// </summary>
  public class AfsRemoteConnectionRecord {

    private AfsRemoteConnectionInfo _Settings = new AfsRemoteConnectionInfo();
    private string _ProtectedPassword = string.Empty;
    private string _ProtectedPrivateKey = string.Empty;
    private string _ProtectedPrivateKeyPassphrase = string.Empty;
    private string _ProtectedClientCertificatePfxBase64 = string.Empty;
    private string _ProtectedClientCertificatePassword = string.Empty;

    /// <summary>
    /// The non-secret settings (all write-only secret properties of this object are always empty).
    /// </summary>
    public AfsRemoteConnectionInfo Settings {
      get {
        return _Settings;
      }
      set {
        _Settings = value;
      }
    }

    public string ProtectedPassword {
      get {
        return _ProtectedPassword;
      }
      set {
        _ProtectedPassword = value;
      }
    }

    public string ProtectedPrivateKey {
      get {
        return _ProtectedPrivateKey;
      }
      set {
        _ProtectedPrivateKey = value;
      }
    }

    public string ProtectedPrivateKeyPassphrase {
      get {
        return _ProtectedPrivateKeyPassphrase;
      }
      set {
        _ProtectedPrivateKeyPassphrase = value;
      }
    }

    public string ProtectedClientCertificatePfxBase64 {
      get {
        return _ProtectedClientCertificatePfxBase64;
      }
      set {
        _ProtectedClientCertificatePfxBase64 = value;
      }
    }

    public string ProtectedClientCertificatePassword {
      get {
        return _ProtectedClientCertificatePassword;
      }
      set {
        _ProtectedClientCertificatePassword = value;
      }
    }

  }

  /// <summary>
  /// Manages the FTP/FTPS, SFTP and Git connections of a backend: persistence (secrets protected via IAfsSecretProtector),
  /// validation (incl. the security opt-ins) and one shared session pool (Git: one connector per root path) per connection
  /// (no network access happens before the first repository operation).
  /// </summary>
  public class AfsRemoteConnectionManager : IDisposable {

    public const string ProtocolFtp = "ftp";

    public const string ProtocolSftp = "sftp";

    /// <summary>
    /// Any Git smart HTTP server (GitHub, Azure DevOps, GitLab, Gitea, ...) - see AfsGitConnector.
    /// </summary>
    public const string ProtocolGit = "git";

    private const string _FileName = "remote-connections.json";

    private string _Directory;
    private IAfsSecretProtector _Protector;
    private object _SyncRoot = new object();
    private List<AfsRemoteConnectionRecord> _Records = null;
    private Dictionary<string, AfsRemoteSessionPool> _Pools = new Dictionary<string, AfsRemoteSessionPool>(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, AfsGitConnector> _GitConnectors = new Dictionary<string, AfsGitConnector>(StringComparer.Ordinal);

    /// <summary>
    /// Raised after a connection was changed or deleted.
    /// </summary>
    public event Action<string> ConnectionChanged;

    /// <summary>
    /// Creates the manager.
    /// </summary>
    /// <param name="directory">Directory for the connection file (null = in-memory only, for tests).</param>
    /// <param name="protector">Protects the persisted secrets.</param>
    public AfsRemoteConnectionManager(string directory, IAfsSecretProtector protector) {

      if (protector == null) {
        throw new ArgumentNullException(nameof(protector));
      }

      if (!string.IsNullOrWhiteSpace(directory)) {
        _Directory = Environment.ExpandEnvironmentVariables(directory);
      }

      _Protector = protector;
    }

    #region " persistence "

    private string FilePath {
      get {
        return Path.Combine(_Directory, _FileName);
      }
    }

    /// <summary>
    /// Must be called within the lock.
    /// </summary>
    private List<AfsRemoteConnectionRecord> GetRecords() {

      if (_Records != null) {
        return _Records;
      }

      _Records = new List<AfsRemoteConnectionRecord>();

      if (_Directory != null && File.Exists(this.FilePath)) {

        string json = File.ReadAllText(this.FilePath, Encoding.UTF8);
        AfsRemoteConnectionRecord[] loaded = JsonConvert.DeserializeObject<AfsRemoteConnectionRecord[]>(json);

        if (loaded != null) {
          _Records.AddRange(loaded.Where((AfsRemoteConnectionRecord r) => r != null && r.Settings != null));
        }

      }

      return _Records;
    }

    /// <summary>
    /// Must be called within the lock. Writes atomically (temp file + replace).
    /// </summary>
    private void Persist() {

      if (_Directory == null) {
        return;
      }

      Directory.CreateDirectory(_Directory);

      string json = JsonConvert.SerializeObject(_Records.ToArray(), Formatting.Indented);
      string tempFile = this.FilePath + ".tmp";

      File.WriteAllText(tempFile, json, Encoding.UTF8);
      File.Move(tempFile, this.FilePath, true);

    }

    private AfsRemoteConnectionRecord FindRecord(string connectionId) {

      if (string.IsNullOrWhiteSpace(connectionId)) {
        return null;
      }

      return this.GetRecords().FirstOrDefault(
        (AfsRemoteConnectionRecord r) => string.Equals(r.Settings.ConnectionId, connectionId.Trim(), StringComparison.OrdinalIgnoreCase)
      );
    }

    #endregion

    #region " CRUD "

    /// <summary>
    /// Returns true, if a connection with the given id (and protocol, if given) exists.
    /// </summary>
    public bool ConnectionExists(string connectionId, string protocol) {

      lock (_SyncRoot) {

        AfsRemoteConnectionRecord record = this.FindRecord(connectionId);
        if (record == null) {
          return false;
        }

        if (string.IsNullOrWhiteSpace(protocol)) {
          return true;
        }

        return string.Equals(record.Settings.Protocol, protocol, StringComparison.OrdinalIgnoreCase);
      }

    }

    /// <summary>
    /// Returns all connections (without secrets).
    /// </summary>
    public AfsRemoteConnectionInfo[] GetConnections() {

      lock (_SyncRoot) {
        return this.GetRecords().Select((AfsRemoteConnectionRecord r) => this.ToInfo(r)).ToArray();
      }

    }

    /// <summary>
    /// Returns the connections of one protocol (without secrets).
    /// </summary>
    public AfsRemoteConnectionInfo[] GetConnections(string protocol) {

      return this.GetConnections().Where(
        (AfsRemoteConnectionInfo c) => string.Equals(c.Protocol, protocol, StringComparison.OrdinalIgnoreCase)
      ).ToArray();
    }

    private AfsRemoteConnectionInfo ToInfo(AfsRemoteConnectionRecord record) {

      AfsRemoteConnectionInfo info = CloneWithoutSecrets(record.Settings);
      info.HasPassword = !string.IsNullOrEmpty(record.ProtectedPassword);
      info.HasPrivateKey = !string.IsNullOrEmpty(record.ProtectedPrivateKey);
      info.HasClientCertificate = !string.IsNullOrEmpty(record.ProtectedClientCertificatePfxBase64);

      return info;
    }

    private static AfsRemoteConnectionInfo CloneWithoutSecrets(AfsRemoteConnectionInfo source) {

      AfsRemoteConnectionInfo target = new AfsRemoteConnectionInfo();
      target.ConnectionId = source.ConnectionId;
      target.DisplayName = source.DisplayName;
      target.Protocol = source.Protocol;
      target.Host = source.Host;
      target.Port = source.Port;
      target.UserName = source.UserName;
      target.TimeoutSeconds = source.TimeoutSeconds;
      target.MaxConnections = source.MaxConnections;

      target.Encryption = source.Encryption;
      target.AllowUnencrypted = source.AllowUnencrypted;
      target.DataConnectionMode = source.DataConnectionMode;
      target.DataChannelProtection = source.DataChannelProtection;
      target.TlsProtocols = source.TlsProtocols;
      target.CertificateValidation = source.CertificateValidation;
      target.ServerCertificateThumbprint = source.ServerCertificateThumbprint;
      target.AllowInsecureCertificate = source.AllowInsecureCertificate;
      target.ListingParser = source.ListingParser;
      target.Encoding = source.Encoding;

      target.Authentication = source.Authentication;
      target.HostKeyFingerprint = source.HostKeyFingerprint;
      target.KeepAliveSeconds = source.KeepAliveSeconds;

      target.RepositoryUrl = source.RepositoryUrl;
      target.Branch = source.Branch;
      target.CommitAuthorName = source.CommitAuthorName;
      target.CommitAuthorEmail = source.CommitAuthorEmail;
      target.ReadOnly = source.ReadOnly;

      return target;
    }

    /// <summary>
    /// Creates or updates a connection. Empty secrets keep the stored ones ('Clear...' flags remove them).
    /// Returns an empty string on success, otherwise an error message.
    /// </summary>
    public string SaveConnection(AfsRemoteConnectionInfo connection) {

      if (connection == null) {
        return "No connection was given.";
      }

      string connectionId = connection.ConnectionId;
      if (connectionId == null) {
        connectionId = string.Empty;
      }
      connectionId = connectionId.Trim();

      if (string.IsNullOrWhiteSpace(connection.DisplayName) && connectionId.Length == 0) {
        return "A display name is required.";
      }

      // new connections get a technical id (the user only sees and chooses the display name)
      if (connectionId.Length == 0) {
        connectionId = Guid.NewGuid().ToString("N");
      }

      if (!Regex.IsMatch(connectionId, "^[A-Za-z0-9_\\-\\.]{1,64}$")) {
        return "The connection id must consist of 1-64 letters, digits, '_', '-' or '.'.";
      }

      string protocol = TrimOrEmpty(connection.Protocol).ToLowerInvariant();
      if (protocol != ProtocolFtp && protocol != ProtocolSftp && protocol != ProtocolGit) {
        return "The protocol must be '" + ProtocolFtp + "', '" + ProtocolSftp + "' or '" + ProtocolGit + "'.";
      }

      lock (_SyncRoot) {

        AfsRemoteConnectionRecord existing = this.FindRecord(connectionId);
        if (existing != null && !string.Equals(existing.Settings.Protocol, protocol, StringComparison.OrdinalIgnoreCase)) {
          return "The protocol of an existing connection cannot be changed.";
        }

        // the candidate is validated completely BEFORE anything is changed
        AfsRemoteConnectionRecord candidate = new AfsRemoteConnectionRecord();
        candidate.Settings = CloneWithoutSecrets(connection);
        candidate.Settings.ConnectionId = connectionId;
        candidate.Settings.Protocol = protocol;
        candidate.Settings.Host = TrimOrEmpty(connection.Host);
        candidate.Settings.UserName = TrimOrEmpty(connection.UserName);

        if (protocol == ProtocolGit) {
          candidate.Settings.RepositoryUrl = TrimOrEmpty(connection.RepositoryUrl);
          candidate.Settings.Branch = TrimOrEmpty(connection.Branch);
          candidate.Settings.Host = GetHostOfUrl(candidate.Settings.RepositoryUrl);
          candidate.Settings.Authentication = NormalizeGitAuthentication(connection.Authentication);
        }

        if (string.IsNullOrWhiteSpace(candidate.Settings.DisplayName)) {
          candidate.Settings.DisplayName = candidate.Settings.Host;
        }

        if (protocol == ProtocolSftp) {
          candidate.Settings.HostKeyFingerprint = AfsSftpConnectionSettings.NormalizeFingerprint(connection.HostKeyFingerprint);
        }
        else if (protocol == ProtocolFtp) {
          candidate.Settings.ServerCertificateThumbprint = AfsFtpConnectionSettings.NormalizeThumbprint(connection.ServerCertificateThumbprint);
        }

        this.MergeSecrets(candidate, existing, connection);

        string validationError = this.ValidateRecord(candidate);
        if (validationError.Length > 0) {
          return validationError;
        }

        if (existing != null) {
          this.GetRecords().Remove(existing);
        }

        this.GetRecords().Add(candidate);
        this.DropPool(connectionId);
        this.Persist();

      }

      this.OnConnectionChanged(connectionId);

      return string.Empty;
    }

    private void MergeSecrets(AfsRemoteConnectionRecord candidate, AfsRemoteConnectionRecord existing, AfsRemoteConnectionInfo connection) {

      if (existing != null) {
        candidate.ProtectedPassword = existing.ProtectedPassword;
        candidate.ProtectedPrivateKey = existing.ProtectedPrivateKey;
        candidate.ProtectedPrivateKeyPassphrase = existing.ProtectedPrivateKeyPassphrase;
        candidate.ProtectedClientCertificatePfxBase64 = existing.ProtectedClientCertificatePfxBase64;
        candidate.ProtectedClientCertificatePassword = existing.ProtectedClientCertificatePassword;
      }

      if (connection.ClearPassword) {
        candidate.ProtectedPassword = string.Empty;
      }
      if (!string.IsNullOrEmpty(connection.Password)) {
        candidate.ProtectedPassword = _Protector.Protect(connection.Password);
      }

      if (!string.IsNullOrWhiteSpace(connection.PrivateKey)) {
        candidate.ProtectedPrivateKey = _Protector.Protect(connection.PrivateKey);
        candidate.ProtectedPrivateKeyPassphrase = _Protector.Protect(connection.PrivateKeyPassphrase);
      }

      if (connection.ClearClientCertificate) {
        candidate.ProtectedClientCertificatePfxBase64 = string.Empty;
        candidate.ProtectedClientCertificatePassword = string.Empty;
      }
      if (!string.IsNullOrWhiteSpace(connection.ClientCertificatePfxBase64)) {
        candidate.ProtectedClientCertificatePfxBase64 = _Protector.Protect(connection.ClientCertificatePfxBase64.Trim());
        candidate.ProtectedClientCertificatePassword = _Protector.Protect(connection.ClientCertificatePassword);
      }

    }

    /// <summary>
    /// Validates a record by converting it into the connector settings (incl. enum parsing and security opt-ins).
    /// </summary>
    private string ValidateRecord(AfsRemoteConnectionRecord record) {

      try {

        if (record.Settings.Protocol == ProtocolSftp) {
          return this.CreateSftpSettings(record).Validate();
        }

        if (record.Settings.Protocol == ProtocolGit) {
          return this.ValidateGitRecord(record);
        }

        AfsFtpConnectionSettings ftpSettings = this.CreateFtpSettings(record);
        string validationError = ftpSettings.Validate();
        if (validationError.Length > 0) {
          return validationError;
        }

        if (!string.IsNullOrEmpty(ftpSettings.ClientCertificatePfxBase64)) {

          byte[] pfx;
          try {
            pfx = Convert.FromBase64String(ftpSettings.ClientCertificatePfxBase64);
          }
          catch (FormatException) {
            return "The client certificate must be a base64 encoded PFX file.";
          }

          if (pfx.Length == 0) {
            return "The client certificate is empty.";
          }

        }

        return string.Empty;
      }
      catch (ArgumentException ex) {
        return ex.Message;
      }

    }

    /// <summary>
    /// Deletes a connection including its secrets.
    /// </summary>
    public string DeleteConnection(string connectionId) {

      lock (_SyncRoot) {

        AfsRemoteConnectionRecord record = this.FindRecord(connectionId);
        if (record == null) {
          return "The connection '" + connectionId + "' does not exist.";
        }

        this.GetRecords().Remove(record);
        this.DropPool(record.Settings.ConnectionId);
        this.Persist();

      }

      this.OnConnectionChanged(connectionId);

      return string.Empty;
    }

    private void OnConnectionChanged(string connectionId) {

      Action<string> handler = this.ConnectionChanged;
      if (handler != null) {
        handler.Invoke(connectionId);
      }

    }

    #endregion

    #region " settings conversion "

    private static string TrimOrEmpty(string value) {

      if (value == null) {
        return string.Empty;
      }

      return value.Trim();
    }

    private static TEnum ParseEnum<TEnum>(string value, TEnum defaultValue, string settingName) where TEnum : struct {

      if (string.IsNullOrWhiteSpace(value)) {
        return defaultValue;
      }

      TEnum result;
      bool isDefined = (
        Enum.TryParse<TEnum>(value.Trim(), true, out result) &&
        Enum.IsDefined(typeof(TEnum), result) &&
        !value.Trim().All((char c) => char.IsDigit(c))
      );

      if (!isDefined) {
        throw new ArgumentException(
          "The value '" + value + "' is not valid for '" + settingName + "' (allowed: " + string.Join(", ", Enum.GetNames(typeof(TEnum))) + ")."
        );
      }

      return result;
    }

    /// <summary>
    /// Must be called within the lock (or with a record, which is not yet shared).
    /// </summary>
    private AfsFtpConnectionSettings CreateFtpSettings(AfsRemoteConnectionRecord record) {

      AfsRemoteConnectionInfo info = record.Settings;
      AfsFtpConnectionSettings settings = new AfsFtpConnectionSettings();

      settings.Host = info.Host;
      settings.Port = info.Port;
      settings.UserName = info.UserName;
      settings.Password = _Protector.Unprotect(record.ProtectedPassword);
      settings.Encryption = ParseEnum<AfsFtpEncryptionMode>(info.Encryption, AfsFtpEncryptionMode.Explicit, "Encryption");
      settings.AllowUnencrypted = info.AllowUnencrypted;
      settings.DataConnectionMode = ParseEnum<AfsFtpDataConnectionMode>(info.DataConnectionMode, AfsFtpDataConnectionMode.AutoPassive, "DataConnectionMode");
      settings.DataChannelProtection = ParseEnum<AfsFtpDataChannelProtection>(info.DataChannelProtection, AfsFtpDataChannelProtection.Private, "DataChannelProtection");
      settings.TlsProtocols = ParseEnum<AfsFtpTlsProtocols>(info.TlsProtocols, AfsFtpTlsProtocols.Tls12AndTls13, "TlsProtocols");
      settings.CertificateValidation = ParseEnum<AfsFtpCertificateValidationMode>(info.CertificateValidation, AfsFtpCertificateValidationMode.System, "CertificateValidation");
      settings.ServerCertificateThumbprint = info.ServerCertificateThumbprint;
      settings.AllowInsecureCertificate = info.AllowInsecureCertificate;
      settings.ClientCertificatePfxBase64 = _Protector.Unprotect(record.ProtectedClientCertificatePfxBase64);
      settings.ClientCertificatePassword = _Protector.Unprotect(record.ProtectedClientCertificatePassword);
      settings.ListingParser = ParseEnum<AfsFtpListingParser>(info.ListingParser, AfsFtpListingParser.Auto, "ListingParser");
      settings.Encoding = info.Encoding;
      settings.TimeoutSeconds = info.TimeoutSeconds;
      settings.MaxConnections = info.MaxConnections;

      return settings;
    }

    /// <summary>
    /// Must be called within the lock (or with a record, which is not yet shared).
    /// </summary>
    private AfsSftpConnectionSettings CreateSftpSettings(AfsRemoteConnectionRecord record) {

      AfsRemoteConnectionInfo info = record.Settings;
      AfsSftpConnectionSettings settings = new AfsSftpConnectionSettings();

      settings.Host = info.Host;
      settings.Port = info.Port;
      if (settings.Port == 0) {
        settings.Port = 22;
      }
      settings.UserName = info.UserName;
      settings.Authentication = ParseEnum<AfsSftpAuthenticationMode>(info.Authentication, AfsSftpAuthenticationMode.Password, "Authentication");
      settings.Password = _Protector.Unprotect(record.ProtectedPassword);
      settings.PrivateKey = _Protector.Unprotect(record.ProtectedPrivateKey);
      settings.PrivateKeyPassphrase = _Protector.Unprotect(record.ProtectedPrivateKeyPassphrase);
      settings.HostKeyFingerprint = info.HostKeyFingerprint;
      settings.KeepAliveSeconds = info.KeepAliveSeconds;
      settings.TimeoutSeconds = info.TimeoutSeconds;
      settings.MaxConnections = info.MaxConnections;

      return settings;
    }

    #region " git "

    /// <summary>
    /// Git authentication: HTTP Basic with the stored password / access token (default, works with every Git server).
    /// </summary>
    public const string GitAuthenticationToken = "Token";

    /// <summary>
    /// Git authentication: the stored password / access token is sent as 'Bearer' token.
    /// </summary>
    public const string GitAuthenticationBearer = "Bearer";

    /// <summary>
    /// Git authentication: none (public repositories, read access).
    /// </summary>
    public const string GitAuthenticationAnonymous = "Anonymous";

    private static string GetHostOfUrl(string url) {

      Uri uri;
      if (Uri.TryCreate(url, UriKind.Absolute, out uri)) {
        return uri.Host;
      }

      return string.Empty;
    }

    /// <summary>
    /// Maps the authentication to its canonical spelling (empty or the DTO default 'Password' = 'Token').
    /// Unknown values are returned unchanged (they are rejected by the validation).
    /// </summary>
    private static string NormalizeGitAuthentication(string authentication) {

      string value = TrimOrEmpty(authentication);

      if (value.Length == 0 || string.Equals(value, "Password", StringComparison.OrdinalIgnoreCase)) {
        return GitAuthenticationToken;
      }

      foreach (string known in new string[] { GitAuthenticationToken, GitAuthenticationBearer, GitAuthenticationAnonymous }) {
        if (string.Equals(value, known, StringComparison.OrdinalIgnoreCase)) {
          return known;
        }
      }

      return value;
    }

    private static string NormalizeRootPathKey(string rootPath) {

      string path = TrimOrEmpty(rootPath).Replace('\\', '/').Trim('/');

      return "/" + path;
    }

    private string ValidateGitRecord(AfsRemoteConnectionRecord record) {

      AfsGitConnectionSettings settings = this.CreateGitSettings(record);

      string validationError = settings.Validate();
      if (validationError.Length > 0) {
        return validationError;
      }

      string authentication = record.Settings.Authentication;
      bool isKnownAuthentication = (
        authentication == GitAuthenticationToken ||
        authentication == GitAuthenticationBearer ||
        authentication == GitAuthenticationAnonymous
      );

      if (!isKnownAuthentication) {
        return (
          "The value '" + authentication + "' is not valid for 'Authentication' (allowed: " +
          GitAuthenticationToken + ", " + GitAuthenticationBearer + ", " + GitAuthenticationAnonymous + ")."
        );
      }

      if (authentication != GitAuthenticationAnonymous && string.IsNullOrEmpty(record.ProtectedPassword)) {
        return "An access token (or password) is required for the authentication '" + authentication + "'.";
      }

      Uri uri = new Uri(settings.GetNormalizedRepositoryUrl());
      if (uri.Scheme != Uri.UriSchemeHttps && !record.Settings.AllowUnencrypted) {
        return "Unencrypted HTTP repository URLs require the explicit opt-in 'AllowUnencrypted' (insecure!).";
      }

      // throws an ArgumentException for invalid user names
      this.CreateGitCredentialSource(record);

      return string.Empty;
    }

    /// <summary>
    /// Must be called within the lock (or with a record, which is not yet shared).
    /// </summary>
    private AfsGitConnectionSettings CreateGitSettings(AfsRemoteConnectionRecord record) {

      AfsRemoteConnectionInfo info = record.Settings;
      AfsGitConnectionSettings settings = new AfsGitConnectionSettings();

      settings.RepositoryUrl = info.RepositoryUrl;
      settings.Branch = info.Branch;
      settings.ReadOnly = info.ReadOnly;
      settings.TimeoutSeconds = info.TimeoutSeconds;
      settings.MaxConnections = info.MaxConnections;

      if (!string.IsNullOrWhiteSpace(info.CommitAuthorName)) {
        settings.CommitAuthorName = info.CommitAuthorName.Trim();
      }

      if (!string.IsNullOrWhiteSpace(info.CommitAuthorEmail)) {
        settings.CommitAuthorEmail = info.CommitAuthorEmail.Trim();
      }

      return settings;
    }

    /// <summary>
    /// Returns null for anonymous access. Must be called within the lock (or with a record, which is not yet shared).
    /// </summary>
    private IAfsGitCredentialSource CreateGitCredentialSource(AfsRemoteConnectionRecord record) {

      string authentication = record.Settings.Authentication;
      if (authentication == GitAuthenticationAnonymous) {
        return null;
      }

      string token = _Protector.Unprotect(record.ProtectedPassword);

      if (authentication == GitAuthenticationBearer) {
        return new AfsGitBearerCredentialSource(() => token);
      }

      return new AfsGitBasicCredentialSource(record.Settings.UserName, token);
    }

    #endregion

    private AfsRemoteConnectionRecord RequireRecord(string connectionId, string protocol) {

      AfsRemoteConnectionRecord record = this.FindRecord(connectionId);
      if (record == null) {
        throw new ArgumentException("The connection '" + connectionId + "' does not exist on this backend.");
      }

      if (!string.Equals(record.Settings.Protocol, protocol, StringComparison.OrdinalIgnoreCase)) {
        throw new ArgumentException("The connection '" + connectionId + "' is not a '" + protocol + "' connection.");
      }

      return record;
    }

    #endregion

    #region " repositories & pools "

    /// <summary>
    /// Creates a repository for an FTP/FTPS connection (no network access, the pool is shared per connection).
    /// </summary>
    public AfsFtpConnector CreateFtpRepository(string connectionId, string rootPath) {

      lock (_SyncRoot) {

        AfsRemoteConnectionRecord record = this.RequireRecord(connectionId, ProtocolFtp);
        AfsFtpConnectionSettings settings = this.CreateFtpSettings(record);

        AfsRemoteSessionPool pool;
        if (!_Pools.TryGetValue(record.Settings.ConnectionId, out pool)) {
          pool = AfsFtpConnector.CreateSessionPool(settings);
          _Pools[record.Settings.ConnectionId] = pool;
        }

        return new AfsFtpConnector(pool, settings, rootPath);
      }

    }

    /// <summary>
    /// Creates a repository for an SFTP connection (no network access, the pool is shared per connection).
    /// </summary>
    public AfsSftpConnector CreateSftpRepository(string connectionId, string rootPath) {

      lock (_SyncRoot) {

        AfsRemoteConnectionRecord record = this.RequireRecord(connectionId, ProtocolSftp);
        AfsSftpConnectionSettings settings = this.CreateSftpSettings(record);

        AfsRemoteSessionPool pool;
        if (!_Pools.TryGetValue(record.Settings.ConnectionId, out pool)) {
          pool = AfsSftpConnector.CreateSessionPool(settings);
          _Pools[record.Settings.ConnectionId] = pool;
        }

        return new AfsSftpConnector(pool, settings, rootPath);
      }

    }

    /// <summary>
    /// Creates (or returns the already created) repository for a Git connection and root path. The connector is shared,
    /// because it caches the snapshot of the branch (no network access happens here).
    /// </summary>
    public AfsGitConnector CreateGitRepository(string connectionId, string rootPath) {

      lock (_SyncRoot) {

        AfsRemoteConnectionRecord record = this.RequireRecord(connectionId, ProtocolGit);
        string key = record.Settings.ConnectionId + "|" + NormalizeRootPathKey(rootPath);

        AfsGitConnector connector;
        if (!_GitConnectors.TryGetValue(key, out connector)) {
          connector = new AfsGitConnector(this.CreateGitSettings(record), this.CreateGitCredentialSource(record), rootPath);
          _GitConnectors[key] = connector;
        }

        return connector;
      }

    }

    /// <summary>
    /// Tests a stored connection by listing the given directory (uses a dedicated session, not the pool).
    /// </summary>
    public string TestConnection(string connectionId, string rootPath) {

      AfsFtpConnectionSettings ftpSettings = null;
      AfsSftpConnectionSettings sftpSettings = null;
      AfsGitConnectionSettings gitSettings = null;
      IAfsGitCredentialSource gitCredentialSource = null;

      lock (_SyncRoot) {

        AfsRemoteConnectionRecord record = this.FindRecord(connectionId);
        if (record == null) {
          throw new ArgumentException("The connection '" + connectionId + "' does not exist on this backend.");
        }

        if (record.Settings.Protocol == ProtocolSftp) {
          sftpSettings = this.CreateSftpSettings(record);
        }
        else if (record.Settings.Protocol == ProtocolGit) {
          gitSettings = this.CreateGitSettings(record);
          gitCredentialSource = this.CreateGitCredentialSource(record);
        }
        else {
          ftpSettings = this.CreateFtpSettings(record);
        }

      }

      if (sftpSettings != null) {
        return AfsSftpConnector.Test(sftpSettings, rootPath);
      }

      if (gitSettings != null) {
        return AfsGitConnector.Test(gitSettings, gitCredentialSource, rootPath);
      }

      return AfsFtpConnector.Test(ftpSettings, rootPath);
    }

    /// <summary>
    /// Must be called within the lock.
    /// </summary>
    private void DropPool(string connectionId) {

      AfsRemoteSessionPool pool;
      if (_Pools.TryGetValue(connectionId, out pool)) {
        _Pools.Remove(connectionId);
        pool.Dispose();
      }

      string keyPrefix = connectionId + "|";
      string[] gitKeys = _GitConnectors.Keys.Where(
        (string k) => k.StartsWith(keyPrefix, StringComparison.OrdinalIgnoreCase)
      ).ToArray();

      foreach (string gitKey in gitKeys) {
        AfsGitConnector connector = _GitConnectors[gitKey];
        _GitConnectors.Remove(gitKey);
        connector.Dispose();
      }

    }

    /// <summary>
    /// Closes all pooled sessions.
    /// </summary>
    public void Dispose() {

      lock (_SyncRoot) {

        foreach (AfsRemoteSessionPool pool in _Pools.Values) {
          pool.Dispose();
        }

        _Pools.Clear();

        foreach (AfsGitConnector connector in _GitConnectors.Values) {
          connector.Dispose();
        }

        _GitConnectors.Clear();
      }

    }

    #endregion

  }

}
