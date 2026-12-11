using Microsoft.AspNetCore.DataProtection;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Protects secrets (client secrets, refresh tokens, admin keys) before they are persisted.
  /// </summary>
  public interface IAfsSecretProtector {

    string Protect(string plainText);

    string Unprotect(string protectedText);

  }

  /// <summary>
  /// Uses the ASP.NET Core Data Protection API (keys are managed by the host, see 'PersistKeysToFileSystem').
  /// </summary>
  public class AfsDataProtectionSecretProtector : IAfsSecretProtector {

    private const string _Purpose = "KornSW.AFS.Explorer.Secrets.v1";

    private IDataProtector _Protector;

    public AfsDataProtectionSecretProtector(IDataProtectionProvider provider) {

      if (provider == null) {
        throw new ArgumentNullException(nameof(provider));
      }

      _Protector = provider.CreateProtector(_Purpose);
    }

    /// <summary>
    /// Creates a protector, which stores its keys within the given directory (for hosts without DI).
    /// </summary>
    public static AfsDataProtectionSecretProtector CreateForDirectory(string keyDirectory, string applicationName) {

      DirectoryInfo directory = new DirectoryInfo(Environment.ExpandEnvironmentVariables(keyDirectory));
      directory.Create();

      IDataProtectionProvider provider = DataProtectionProvider.Create(directory, (IDataProtectionBuilder builder) => {
        builder.SetApplicationName(applicationName);
      });

      return new AfsDataProtectionSecretProtector(provider);
    }

    /// <summary>
    /// Encrypts the given text (empty stays empty).
    /// </summary>
    public string Protect(string plainText) {

      if (string.IsNullOrEmpty(plainText)) {
        return string.Empty;
      }

      return _Protector.Protect(plainText);
    }

    /// <summary>
    /// Decrypts the given text (empty stays empty).
    /// </summary>
    public string Unprotect(string protectedText) {

      if (string.IsNullOrEmpty(protectedText)) {
        return string.Empty;
      }

      return _Protector.Unprotect(protectedText);
    }

  }

  /// <summary>
  /// NO protection (for unit tests only).
  /// </summary>
  public class AfsPlainTextSecretProtector : IAfsSecretProtector {

    public string Protect(string plainText) {

      if (plainText == null) {
        return string.Empty;
      }

      return plainText;
    }

    public string Unprotect(string protectedText) {

      if (protectedText == null) {
        return string.Empty;
      }

      return protectedText;
    }

  }

  /// <summary>
  /// The persisted form of a OneDrive connection (secrets are stored protected).
  /// </summary>
  public class AfsOneDriveConnectionRecord {

    private string _ConnectionId = string.Empty;
    private string _DisplayName = string.Empty;
    private string _AuthMode = AfsOneDriveConnectionManager.AuthModeDelegated;
    private string _TenantId = AfsMicrosoftIdentityClient.DefaultTenantId;
    private string _ClientId = string.Empty;
    private string _ProtectedClientSecret = string.Empty;
    private string _Scopes = string.Empty;
    private string _ProtectedRefreshToken = string.Empty;
    private string _AccountName = string.Empty;
    private string _LastAuthorizedUtc = string.Empty;
    private string _LastError = string.Empty;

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

    public string AuthMode {
      get {
        return _AuthMode;
      }
      set {
        _AuthMode = value;
      }
    }

    public string TenantId {
      get {
        return _TenantId;
      }
      set {
        _TenantId = value;
      }
    }

    public string ClientId {
      get {
        return _ClientId;
      }
      set {
        _ClientId = value;
      }
    }

    public string ProtectedClientSecret {
      get {
        return _ProtectedClientSecret;
      }
      set {
        _ProtectedClientSecret = value;
      }
    }

    public string Scopes {
      get {
        return _Scopes;
      }
      set {
        _Scopes = value;
      }
    }

    public string ProtectedRefreshToken {
      get {
        return _ProtectedRefreshToken;
      }
      set {
        _ProtectedRefreshToken = value;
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

    public string LastAuthorizedUtc {
      get {
        return _LastAuthorizedUtc;
      }
      set {
        _LastAuthorizedUtc = value;
      }
    }

    public string LastError {
      get {
        return _LastError;
      }
      set {
        _LastError = value;
      }
    }

  }

  /// <summary>
  /// Manages the OneDrive connections of a backend: persistence (secrets protected), access tokens
  /// (cached, refresh token rotation is persisted automatically) and interactive device code logins.
  /// Once a delegated connection was authorized, the backend works without any further user interaction
  /// (as long as the refresh token is used at least every 90 days and not revoked).
  /// </summary>
  public class AfsOneDriveConnectionManager {

    public const string AuthModeDelegated = "Delegated";

    public const string AuthModeAppOnly = "AppOnly";

    private const string _FileName = "onedrive-connections.json";

    #region " nested types "

    private class PendingDeviceLogin {

      private AfsOAuthDeviceCodeResult _Challenge;
      private DateTime _NextPollUtc;
      private int _IntervalSeconds;
      private AfsDeviceLoginState _LastState;

      public PendingDeviceLogin(AfsOAuthDeviceCodeResult challenge) {
        _Challenge = challenge;
        _IntervalSeconds = Math.Max(1, challenge.IntervalSeconds);
        _NextPollUtc = DateTime.UtcNow.AddSeconds(_IntervalSeconds);
      }

      public AfsOAuthDeviceCodeResult Challenge {
        get {
          return _Challenge;
        }
      }

      public DateTime NextPollUtc {
        get {
          return _NextPollUtc;
        }
        set {
          _NextPollUtc = value;
        }
      }

      public int IntervalSeconds {
        get {
          return _IntervalSeconds;
        }
        set {
          _IntervalSeconds = value;
        }
      }

      public AfsDeviceLoginState LastState {
        get {
          return _LastState;
        }
        set {
          _LastState = value;
        }
      }

    }

    #endregion

    private string _Directory;
    private IAfsSecretProtector _Protector;
    private Func<AfsOneDriveConnectionRecord, AfsMicrosoftIdentityClient> _IdentityClientFactory;
    private object _SyncRoot = new object();
    private List<AfsOneDriveConnectionRecord> _Records = null;
    private Dictionary<string, IAfsOneDriveAccessTokenSource> _InnerTokenSources = new Dictionary<string, IAfsOneDriveAccessTokenSource>(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, PendingDeviceLogin> _PendingLogins = new Dictionary<string, PendingDeviceLogin>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Raised after the credentials of a connection have changed (login, sign-out, update, delete).
    /// </summary>
    public event Action<string> ConnectionChanged;

    /// <summary>
    /// Creates the manager.
    /// </summary>
    /// <param name="directory">Directory for the connection file (null = in-memory only, for tests).</param>
    /// <param name="protector">Protects the persisted secrets.</param>
    public AfsOneDriveConnectionManager(string directory, IAfsSecretProtector protector) : this(directory, protector, null) {
    }

    /// <summary>
    /// Creates the manager with a custom factory for the identity client (for tests).
    /// </summary>
    public AfsOneDriveConnectionManager(
      string directory, IAfsSecretProtector protector,
      Func<AfsOneDriveConnectionRecord, AfsMicrosoftIdentityClient> identityClientFactory
    ) {

      if (protector == null) {
        throw new ArgumentNullException(nameof(protector));
      }

      if (!string.IsNullOrWhiteSpace(directory)) {
        _Directory = Environment.ExpandEnvironmentVariables(directory);
      }

      _Protector = protector;

      if (identityClientFactory == null) {
        _IdentityClientFactory = this.CreateDefaultIdentityClient;
      }
      else {
        _IdentityClientFactory = identityClientFactory;
      }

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
    private List<AfsOneDriveConnectionRecord> GetRecords() {

      if (_Records != null) {
        return _Records;
      }

      _Records = new List<AfsOneDriveConnectionRecord>();

      if (_Directory != null && File.Exists(this.FilePath)) {

        string json = File.ReadAllText(this.FilePath, Encoding.UTF8);
        AfsOneDriveConnectionRecord[] loaded = JsonConvert.DeserializeObject<AfsOneDriveConnectionRecord[]>(json);

        if (loaded != null) {
          _Records.AddRange(loaded.Where((AfsOneDriveConnectionRecord r) => r != null));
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

    private AfsOneDriveConnectionRecord FindRecord(string connectionId) {

      if (string.IsNullOrWhiteSpace(connectionId)) {
        return null;
      }

      return this.GetRecords().FirstOrDefault(
        (AfsOneDriveConnectionRecord r) => string.Equals(r.ConnectionId, connectionId.Trim(), StringComparison.OrdinalIgnoreCase)
      );
    }

    #endregion

    #region " connection CRUD "

    /// <summary>
    /// Returns true, if a connection with the given id exists.
    /// </summary>
    public bool ConnectionExists(string connectionId) {

      lock (_SyncRoot) {
        return (this.FindRecord(connectionId) != null);
      }

    }

    /// <summary>
    /// Returns all connections (without secrets).
    /// </summary>
    public AfsOneDriveConnectionInfo[] GetConnections() {

      lock (_SyncRoot) {

        List<AfsOneDriveConnectionInfo> result = new List<AfsOneDriveConnectionInfo>();

        foreach (AfsOneDriveConnectionRecord record in this.GetRecords()) {
          result.Add(this.ToInfo(record));
        }

        return result.ToArray();
      }

    }

    /// <summary>
    /// Returns a connection (without secrets) or null.
    /// </summary>
    public AfsOneDriveConnectionInfo GetConnection(string connectionId) {

      lock (_SyncRoot) {

        AfsOneDriveConnectionRecord record = this.FindRecord(connectionId);
        if (record == null) {
          return null;
        }

        return this.ToInfo(record);
      }

    }

    private AfsOneDriveConnectionInfo ToInfo(AfsOneDriveConnectionRecord record) {

      AfsOneDriveConnectionInfo info = new AfsOneDriveConnectionInfo();
      info.ConnectionId = record.ConnectionId;
      info.DisplayName = record.DisplayName;
      info.AuthMode = record.AuthMode;
      info.TenantId = record.TenantId;
      info.ClientId = record.ClientId;
      info.ClientSecret = string.Empty;
      info.HasClientSecret = !string.IsNullOrEmpty(record.ProtectedClientSecret);
      info.Scopes = record.Scopes;
      info.AccountName = record.AccountName;
      info.LastAuthorizedUtc = record.LastAuthorizedUtc;

      PendingDeviceLogin pending;
      bool isLoginPending = (
        _PendingLogins.TryGetValue(record.ConnectionId, out pending) &&
        pending.Challenge.ExpiresUtc > DateTime.UtcNow
      );

      if (isLoginPending) {
        info.Status = "LoginPending";
        info.StatusMessage = "Waiting for the user to enter the code " + pending.Challenge.UserCode + ".";
      }
      else if (!string.IsNullOrEmpty(record.LastError)) {
        info.Status = "Error";
        info.StatusMessage = record.LastError;
      }
      else if (record.AuthMode == AuthModeAppOnly) {

        if (info.HasClientSecret) {
          info.Status = "Authorized";
          info.StatusMessage = "App-only access (client credentials).";
        }
        else {
          info.Status = "NotAuthorized";
          info.StatusMessage = "A client secret is required.";
        }

      }
      else if (!string.IsNullOrEmpty(record.ProtectedRefreshToken)) {
        info.Status = "Authorized";
        info.StatusMessage = "Authorized as " + record.AccountName + ".";
      }
      else {
        info.Status = "NotAuthorized";
        info.StatusMessage = "An interactive login (device code) is required.";
      }

      return info;
    }

    /// <summary>
    /// Creates or updates a connection. An empty 'ClientSecret' keeps the current secret.
    /// Returns an empty string on success, otherwise an error message.
    /// </summary>
    public string SaveConnection(AfsOneDriveConnectionInfo connection) {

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

      if (string.IsNullOrWhiteSpace(connection.ClientId)) {
        return "The client id (application id of the Entra app registration) is required.";
      }

      Guid parsedClientId;
      if (!Guid.TryParse(connection.ClientId.Trim(), out parsedClientId)) {
        return "The client id must be a GUID.";
      }

      string authMode = AuthModeDelegated;
      if (string.Equals(connection.AuthMode, AuthModeAppOnly, StringComparison.OrdinalIgnoreCase)) {
        authMode = AuthModeAppOnly;
      }
      else if (!string.IsNullOrWhiteSpace(connection.AuthMode) && !string.Equals(connection.AuthMode, AuthModeDelegated, StringComparison.OrdinalIgnoreCase)) {
        return "The auth mode must be '" + AuthModeDelegated + "' or '" + AuthModeAppOnly + "'.";
      }

      string tenantId = connection.TenantId;
      if (string.IsNullOrWhiteSpace(tenantId)) {
        tenantId = AfsMicrosoftIdentityClient.DefaultTenantId;
      }
      tenantId = tenantId.Trim();

      if (!Regex.IsMatch(tenantId, "^[A-Za-z0-9_\\-\\.]{1,128}$")) {
        return "The tenant id contains invalid characters.";
      }

      bool isGenericTenant = (
        string.Equals(tenantId, "common", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(tenantId, "organizations", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(tenantId, "consumers", StringComparison.OrdinalIgnoreCase)
      );

      if (authMode == AuthModeAppOnly && isGenericTenant) {
        return "The app-only mode requires a concrete tenant id (GUID or domain).";
      }

      lock (_SyncRoot) {

        AfsOneDriveConnectionRecord record = this.FindRecord(connectionId);
        bool credentialsChanged = false;

        if (record == null) {
          record = new AfsOneDriveConnectionRecord();
          record.ConnectionId = connectionId;
          this.GetRecords().Add(record);
          credentialsChanged = true;
        }
        else {

          // a changed identity invalidates the existing refresh token
          bool identityChanged = (
            !string.Equals(record.ClientId, connection.ClientId.Trim(), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(record.TenantId, tenantId, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(record.AuthMode, authMode, StringComparison.Ordinal)
          );

          if (identityChanged) {
            record.ProtectedRefreshToken = string.Empty;
            record.AccountName = string.Empty;
            record.LastAuthorizedUtc = string.Empty;
            credentialsChanged = true;
          }

        }

        record.DisplayName = connection.DisplayName;
        if (string.IsNullOrWhiteSpace(record.DisplayName)) {
          record.DisplayName = connectionId;
        }

        record.AuthMode = authMode;
        record.TenantId = tenantId;
        record.ClientId = connection.ClientId.Trim();

        // empty scopes are equivalent to the default scopes (no new login required, if only the default was made explicit)
        string scopes = connection.Scopes;
        if (string.IsNullOrWhiteSpace(scopes)) {
          scopes = AfsMicrosoftIdentityClient.DefaultDelegatedScopes;
        }
        string currentScopes = record.Scopes;
        if (string.IsNullOrWhiteSpace(currentScopes)) {
          currentScopes = AfsMicrosoftIdentityClient.DefaultDelegatedScopes;
        }
        if (!string.Equals(currentScopes, scopes.Trim(), StringComparison.Ordinal)) {
          credentialsChanged = true;
        }
        record.Scopes = scopes.Trim();

        if (!string.IsNullOrEmpty(connection.ClientSecret)) {
          record.ProtectedClientSecret = _Protector.Protect(connection.ClientSecret);
          credentialsChanged = true;
        }

        if (credentialsChanged) {
          record.LastError = string.Empty;
          _InnerTokenSources.Remove(connectionId);
          _PendingLogins.Remove(connectionId);
        }

        this.Persist();

      }

      this.OnConnectionChanged(connectionId);

      return string.Empty;
    }

    /// <summary>
    /// Deletes a connection including its secrets.
    /// </summary>
    public string DeleteConnection(string connectionId) {

      lock (_SyncRoot) {

        AfsOneDriveConnectionRecord record = this.FindRecord(connectionId);
        if (record == null) {
          return "The connection '" + connectionId + "' does not exist.";
        }

        this.GetRecords().Remove(record);
        _InnerTokenSources.Remove(record.ConnectionId);
        _PendingLogins.Remove(record.ConnectionId);
        this.Persist();

      }

      this.OnConnectionChanged(connectionId);

      return string.Empty;
    }

    /// <summary>
    /// Discards the refresh token of a connection (a new login is required afterwards).
    /// </summary>
    public string SignOut(string connectionId) {

      lock (_SyncRoot) {

        AfsOneDriveConnectionRecord record = this.FindRecord(connectionId);
        if (record == null) {
          return "The connection '" + connectionId + "' does not exist.";
        }

        record.ProtectedRefreshToken = string.Empty;
        record.AccountName = string.Empty;
        record.LastAuthorizedUtc = string.Empty;
        record.LastError = string.Empty;
        _InnerTokenSources.Remove(record.ConnectionId);
        _PendingLogins.Remove(record.ConnectionId);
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

    #region " device code login "

    /// <summary>
    /// Starts an interactive device code login for a delegated connection.
    /// </summary>
    public AfsDeviceLoginState BeginDeviceLogin(string connectionId) {

      AfsOneDriveConnectionRecord snapshot = this.GetRecordSnapshot(connectionId);

      AfsDeviceLoginState state = new AfsDeviceLoginState();
      state.ConnectionId = connectionId;

      if (snapshot == null) {
        state.State = "Failed";
        state.Message = "The connection '" + connectionId + "' does not exist.";
        return state;
      }

      if (snapshot.AuthMode != AuthModeDelegated) {
        state.State = "Failed";
        state.Message = "An interactive login is only required for delegated connections (app-only uses the client secret).";
        return state;
      }

      AfsOAuthDeviceCodeResult challenge;
      try {
        AfsMicrosoftIdentityClient identityClient = _IdentityClientFactory.Invoke(snapshot);
        challenge = identityClient.StartDeviceCodeFlow(snapshot.Scopes);
      }
      catch (AfsOAuthException ex) {
        state.State = "Failed";
        state.Message = ex.Message;
        return state;
      }

      PendingDeviceLogin pending = new PendingDeviceLogin(challenge);

      state.State = "Pending";
      state.UserCode = challenge.UserCode;
      state.VerificationUrl = challenge.VerificationUrl;
      state.Message = challenge.Message;
      state.ExpiresUtc = challenge.ExpiresUtc.ToString("O");
      state.IntervalSeconds = pending.IntervalSeconds;
      pending.LastState = state;

      lock (_SyncRoot) {
        _PendingLogins[snapshot.ConnectionId] = pending;
      }

      return state;
    }

    /// <summary>
    /// Polls a running device code login (at most once per interval, otherwise the last state is returned).
    /// On success the refresh token is persisted.
    /// </summary>
    public AfsDeviceLoginState PollDeviceLogin(string connectionId) {

      AfsOneDriveConnectionRecord snapshot = this.GetRecordSnapshot(connectionId);

      PendingDeviceLogin pending = null;
      lock (_SyncRoot) {
        if (snapshot != null) {
          _PendingLogins.TryGetValue(snapshot.ConnectionId, out pending);
        }
      }

      if (snapshot == null || pending == null) {
        AfsDeviceLoginState notStarted = new AfsDeviceLoginState();
        notStarted.ConnectionId = connectionId;
        notStarted.State = "NotStarted";
        notStarted.Message = "No login is running for this connection.";
        return notStarted;
      }

      if (DateTime.UtcNow > pending.Challenge.ExpiresUtc) {
        return this.FinishPendingLogin(snapshot.ConnectionId, pending, "Expired", "The code has expired - please start a new login.");
      }

      // respect the poll interval (otherwise the identity platform answers with 'slow_down')
      if (DateTime.UtcNow < pending.NextPollUtc) {
        return pending.LastState;
      }

      AfsMicrosoftIdentityClient identityClient = _IdentityClientFactory.Invoke(snapshot);

      AfsOAuthTokenResult tokens;
      string errorDescription;
      AfsOAuthPollState pollState = identityClient.PollDeviceCodeFlow(pending.Challenge.DeviceCode, out tokens, out errorDescription);

      if (pollState == AfsOAuthPollState.Pending) {
        pending.NextPollUtc = DateTime.UtcNow.AddSeconds(pending.IntervalSeconds);
        return pending.LastState;
      }

      if (pollState == AfsOAuthPollState.SlowDown) {
        pending.IntervalSeconds = pending.IntervalSeconds + 5;
        pending.NextPollUtc = DateTime.UtcNow.AddSeconds(pending.IntervalSeconds);
        pending.LastState.IntervalSeconds = pending.IntervalSeconds;
        return pending.LastState;
      }

      if (pollState == AfsOAuthPollState.Declined) {
        return this.FinishPendingLogin(snapshot.ConnectionId, pending, "Declined", "The login was declined.");
      }

      if (pollState == AfsOAuthPollState.Expired) {
        return this.FinishPendingLogin(snapshot.ConnectionId, pending, "Expired", "The code has expired - please start a new login.");
      }

      if (pollState == AfsOAuthPollState.Failed) {
        return this.FinishPendingLogin(snapshot.ConnectionId, pending, "Failed", errorDescription);
      }

      if (string.IsNullOrEmpty(tokens.RefreshToken)) {
        return this.FinishPendingLogin(
          snapshot.ConnectionId, pending, "Failed",
          "No refresh token was issued - the scope 'offline_access' is required for a permanent server-side access."
        );
      }

      string accountName = AfsMicrosoftIdentityClient.GetAccountNameFromIdToken(tokens.IdToken);

      lock (_SyncRoot) {

        AfsOneDriveConnectionRecord record = this.FindRecord(snapshot.ConnectionId);
        if (record != null) {
          record.ProtectedRefreshToken = _Protector.Protect(tokens.RefreshToken);
          record.AccountName = accountName;
          record.LastAuthorizedUtc = DateTime.UtcNow.ToString("O");
          record.LastError = string.Empty;
          _InnerTokenSources.Remove(record.ConnectionId);
          this.Persist();
        }

      }

      AfsDeviceLoginState result = this.FinishPendingLogin(snapshot.ConnectionId, pending, "Succeeded", "Authorized as " + accountName + ".");
      result.AccountName = accountName;

      this.OnConnectionChanged(snapshot.ConnectionId);

      return result;
    }

    private AfsDeviceLoginState FinishPendingLogin(string connectionId, PendingDeviceLogin pending, string state, string message) {

      lock (_SyncRoot) {
        _PendingLogins.Remove(connectionId);
      }

      AfsDeviceLoginState result = new AfsDeviceLoginState();
      result.ConnectionId = connectionId;
      result.State = state;
      result.Message = message;
      result.UserCode = pending.Challenge.UserCode;
      result.VerificationUrl = pending.Challenge.VerificationUrl;
      result.ExpiresUtc = pending.Challenge.ExpiresUtc.ToString("O");
      result.IntervalSeconds = pending.IntervalSeconds;

      return result;
    }

    #endregion

    #region " access tokens "

    /// <summary>
    /// Returns a stable token source for the connection (survives re-logins and credential updates).
    /// </summary>
    public IAfsOneDriveAccessTokenSource GetTokenSource(string connectionId) {

      if (!this.ConnectionExists(connectionId)) {
        throw new ArgumentException("The OneDrive connection '" + connectionId + "' does not exist.");
      }

      string effectiveConnectionId = connectionId.Trim();

      return new AfsDelegateAccessTokenSource(
        () => this.GetAccessToken(effectiveConnectionId),
        () => this.InvalidateAccessToken(effectiveConnectionId)
      );
    }

    /// <summary>
    /// Returns a valid access token for the connection (throws, if the connection is not authorized).
    /// </summary>
    public string GetAccessToken(string connectionId) {

      IAfsOneDriveAccessTokenSource inner = this.GetOrCreateInnerTokenSource(connectionId);

      try {

        // must not be called within the lock (the refresh token callback acquires it)
        string accessToken = inner.GetAccessToken();
        this.SetLastError(connectionId, string.Empty);

        return accessToken;
      }
      catch (AfsOAuthException ex) {

        string message = ex.Message;
        if (ex.RequiresInteractiveLogin) {
          message = "The authorization has expired or was revoked - a new login is required (" + ex.Message + ").";
        }

        this.SetLastError(connectionId, message);

        throw new UnauthorizedAccessException("OneDrive connection '" + connectionId + "': " + message, ex);
      }

    }

    /// <summary>
    /// Discards the cached access token of the connection.
    /// </summary>
    public void InvalidateAccessToken(string connectionId) {

      IAfsOneDriveAccessTokenSource inner = null;

      lock (_SyncRoot) {
        _InnerTokenSources.TryGetValue(connectionId, out inner);
      }

      if (inner != null) {
        inner.InvalidateAccessToken();
      }

    }

    private IAfsOneDriveAccessTokenSource GetOrCreateInnerTokenSource(string connectionId) {

      lock (_SyncRoot) {

        IAfsOneDriveAccessTokenSource existing;
        if (_InnerTokenSources.TryGetValue(connectionId, out existing)) {
          return existing;
        }

        AfsOneDriveConnectionRecord record = this.FindRecord(connectionId);
        if (record == null) {
          throw new UnauthorizedAccessException("The OneDrive connection '" + connectionId + "' does not exist (anymore).");
        }

        AfsMicrosoftIdentityClient identityClient = _IdentityClientFactory.Invoke(this.CloneRecord(record));
        IAfsOneDriveAccessTokenSource created;

        if (record.AuthMode == AuthModeAppOnly) {
          created = new AfsClientCredentialsAccessTokenSource(identityClient);
        }
        else {
          string effectiveConnectionId = record.ConnectionId;
          created = new AfsRefreshTokenAccessTokenSource(
            identityClient,
            record.Scopes,
            () => this.LoadRefreshToken(effectiveConnectionId),
            (string newRefreshToken) => this.StoreRotatedRefreshToken(effectiveConnectionId, newRefreshToken)
          );
        }

        _InnerTokenSources[record.ConnectionId] = created;

        return created;
      }

    }

    private string LoadRefreshToken(string connectionId) {

      lock (_SyncRoot) {

        AfsOneDriveConnectionRecord record = this.FindRecord(connectionId);
        if (record == null) {
          return string.Empty;
        }

        return _Protector.Unprotect(record.ProtectedRefreshToken);
      }

    }

    private void StoreRotatedRefreshToken(string connectionId, string refreshToken) {

      lock (_SyncRoot) {

        AfsOneDriveConnectionRecord record = this.FindRecord(connectionId);
        if (record == null) {
          return;
        }

        record.ProtectedRefreshToken = _Protector.Protect(refreshToken);
        this.Persist();

      }

    }

    private void SetLastError(string connectionId, string message) {

      lock (_SyncRoot) {

        AfsOneDriveConnectionRecord record = this.FindRecord(connectionId);
        if (record == null || string.Equals(record.LastError, message, StringComparison.Ordinal)) {
          return;
        }

        record.LastError = message;
        this.Persist();

      }

    }

    #endregion

    private AfsOneDriveConnectionRecord GetRecordSnapshot(string connectionId) {

      lock (_SyncRoot) {

        AfsOneDriveConnectionRecord record = this.FindRecord(connectionId);
        if (record == null) {
          return null;
        }

        return this.CloneRecord(record);
      }

    }

    private AfsOneDriveConnectionRecord CloneRecord(AfsOneDriveConnectionRecord record) {
      return JsonConvert.DeserializeObject<AfsOneDriveConnectionRecord>(JsonConvert.SerializeObject(record));
    }

    private AfsMicrosoftIdentityClient CreateDefaultIdentityClient(AfsOneDriveConnectionRecord record) {

      string clientSecret = null;
      if (record.AuthMode == AuthModeAppOnly) {
        clientSecret = _Protector.Unprotect(record.ProtectedClientSecret);
      }

      return new AfsMicrosoftIdentityClient(null, record.TenantId, record.ClientId, clientSecret, null);
    }

  }

}
