using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;

namespace System.IO.Abstraction {

  /// <summary>
  /// The result of a successful token request against the Microsoft identity platform.
  /// </summary>
  public class AfsOAuthTokenResult {

    private string _AccessToken = string.Empty;
    private string _RefreshToken = string.Empty;
    private DateTime _ExpiresUtc = DateTime.MinValue;
    private string _Scope = string.Empty;
    private string _IdToken = string.Empty;

    public string AccessToken {
      get {
        return _AccessToken;
      }
      set {
        _AccessToken = value;
      }
    }

    /// <summary>
    /// The (rotating) refresh token. Empty for app-only tokens or if 'offline_access' was not requested.
    /// </summary>
    public string RefreshToken {
      get {
        return _RefreshToken;
      }
      set {
        _RefreshToken = value;
      }
    }

    public DateTime ExpiresUtc {
      get {
        return _ExpiresUtc;
      }
      set {
        _ExpiresUtc = value;
      }
    }

    public string Scope {
      get {
        return _Scope;
      }
      set {
        _Scope = value;
      }
    }

    public string IdToken {
      get {
        return _IdToken;
      }
      set {
        _IdToken = value;
      }
    }

  }

  /// <summary>
  /// The challenge of a device code flow, which has to be shown to the user.
  /// </summary>
  public class AfsOAuthDeviceCodeResult {

    private string _DeviceCode = string.Empty;
    private string _UserCode = string.Empty;
    private string _VerificationUrl = string.Empty;
    private string _Message = string.Empty;
    private DateTime _ExpiresUtc = DateTime.MinValue;
    private int _IntervalSeconds = 5;

    /// <summary>
    /// The (secret) code, which is used by the server to poll for the tokens.
    /// </summary>
    public string DeviceCode {
      get {
        return _DeviceCode;
      }
      set {
        _DeviceCode = value;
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

    public DateTime ExpiresUtc {
      get {
        return _ExpiresUtc;
      }
      set {
        _ExpiresUtc = value;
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

  }

  /// <summary>
  /// State of a device code flow poll.
  /// </summary>
  public enum AfsOAuthPollState {
    Pending = 0,
    SlowDown = 1,
    Succeeded = 2,
    Declined = 3,
    Expired = 4,
    Failed = 5
  }

  /// <summary>
  /// Thrown, if the Microsoft identity platform rejects a token request.
  /// </summary>
  public class AfsOAuthException : Exception {

    private string _ErrorCode;

    public AfsOAuthException(string errorCode, string message) : base(message) {
      _ErrorCode = errorCode;
    }

    /// <summary>
    /// The OAuth error code (for example 'invalid_grant' if the refresh token is expired or revoked).
    /// </summary>
    public string ErrorCode {
      get {
        return _ErrorCode;
      }
    }

    /// <summary>
    /// True, if a new interactive login is required to recover.
    /// </summary>
    public bool RequiresInteractiveLogin {
      get {
        return (_ErrorCode == "invalid_grant" || _ErrorCode == "interaction_required" || _ErrorCode == "consent_required");
      }
    }

  }

  /// <summary>
  /// Minimal (synchronous) client for the OAuth 2.0 endpoints of the Microsoft identity platform (v2.0).
  /// Supports the device code flow (delegated, works without a reachable redirect URI and is therefore
  /// suitable to authorize a server-side service), refresh token redemption and client credentials (app-only).
  /// </summary>
  public class AfsMicrosoftIdentityClient {

    public const string DefaultAuthorityHost = "https://login.microsoftonline.com";

    public const string DefaultTenantId = "common";

    /// <summary>
    /// Delegated scopes for OneDrive access including a refresh token ('offline_access').
    /// </summary>
    public const string DefaultDelegatedScopes = "Files.ReadWrite.All User.Read offline_access";

    /// <summary>
    /// Scope for the client credentials flow (uses the application permissions granted by an admin).
    /// </summary>
    public const string AppOnlyScope = "https://graph.microsoft.com/.default";

    private static HttpClient _SharedHttpClient = new HttpClient();

    private HttpClient _HttpClient;
    private string _AuthorityHost;
    private string _TenantId;
    private string _ClientId;
    private string _ClientSecret;

    /// <summary>
    /// Creates the client.
    /// </summary>
    /// <param name="authorityHost">Empty for 'https://login.microsoftonline.com' (national clouds can use other hosts).</param>
    /// <param name="tenantId">Empty for 'common' (personal and work/school accounts).</param>
    /// <param name="clientId">The application (client) id of the Entra app registration.</param>
    /// <param name="clientSecret">Optional (required for the client credentials flow).</param>
    /// <param name="httpHandler">Optional (for tests).</param>
    public AfsMicrosoftIdentityClient(string authorityHost, string tenantId, string clientId, string clientSecret, HttpMessageHandler httpHandler) {

      if (string.IsNullOrWhiteSpace(clientId)) {
        throw new ArgumentException("A client id (application id of the Entra app registration) is required.");
      }

      if (string.IsNullOrWhiteSpace(authorityHost)) {
        authorityHost = DefaultAuthorityHost;
      }

      if (string.IsNullOrWhiteSpace(tenantId)) {
        tenantId = DefaultTenantId;
      }

      _AuthorityHost = authorityHost.Trim().TrimEnd('/');
      _TenantId = tenantId.Trim();
      _ClientId = clientId.Trim();
      _ClientSecret = clientSecret;

      if (httpHandler == null) {
        _HttpClient = _SharedHttpClient;
      }
      else {
        _HttpClient = new HttpClient(httpHandler);
      }

    }

    public string TenantId {
      get {
        return _TenantId;
      }
    }

    public string ClientId {
      get {
        return _ClientId;
      }
    }

    /// <summary>
    /// Starts a device code flow. The returned user code and verification URL must be presented to the user.
    /// </summary>
    public AfsOAuthDeviceCodeResult StartDeviceCodeFlow(string scopes) {

      if (string.IsNullOrWhiteSpace(scopes)) {
        scopes = DefaultDelegatedScopes;
      }

      Dictionary<string, string> form = new Dictionary<string, string>();
      form["client_id"] = _ClientId;
      form["scope"] = scopes;

      JObject response;
      HttpStatusCode statusCode = this.PostForm("devicecode", form, out response);

      if (statusCode != HttpStatusCode.OK) {
        throw this.CreateException(response, "The device code flow could not be started (HTTP " + ((int)statusCode).ToString() + ").");
      }

      AfsOAuthDeviceCodeResult result = new AfsOAuthDeviceCodeResult();
      result.DeviceCode = GetString(response, "device_code");
      result.UserCode = GetString(response, "user_code");
      result.VerificationUrl = GetString(response, "verification_uri");
      result.Message = GetString(response, "message");
      result.ExpiresUtc = DateTime.UtcNow.AddSeconds(GetInt(response, "expires_in", 900));
      result.IntervalSeconds = GetInt(response, "interval", 5);

      return result;
    }

    /// <summary>
    /// Polls the token endpoint once for a pending device code flow.
    /// </summary>
    public AfsOAuthPollState PollDeviceCodeFlow(string deviceCode, out AfsOAuthTokenResult tokens, out string errorDescription) {

      tokens = null;
      errorDescription = string.Empty;

      Dictionary<string, string> form = new Dictionary<string, string>();
      form["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code";
      form["client_id"] = _ClientId;
      form["device_code"] = deviceCode;

      JObject response;
      HttpStatusCode statusCode = this.PostForm("token", form, out response);

      if (statusCode == HttpStatusCode.OK) {
        tokens = this.ParseTokens(response);
        return AfsOAuthPollState.Succeeded;
      }

      string error = GetString(response, "error");
      errorDescription = GetString(response, "error_description");

      if (error == "authorization_pending") {
        return AfsOAuthPollState.Pending;
      }
      if (error == "slow_down") {
        return AfsOAuthPollState.SlowDown;
      }
      if (error == "authorization_declined" || error == "access_denied") {
        return AfsOAuthPollState.Declined;
      }
      if (error == "expired_token" || error == "code_expired") {
        return AfsOAuthPollState.Expired;
      }

      if (string.IsNullOrEmpty(errorDescription)) {
        errorDescription = "HTTP " + ((int)statusCode).ToString() + " " + error;
      }

      return AfsOAuthPollState.Failed;
    }

    /// <summary>
    /// Redeems a refresh token. Note: the result contains a NEW refresh token, which must be persisted (rotation).
    /// </summary>
    public AfsOAuthTokenResult RedeemRefreshToken(string refreshToken, string scopes) {

      if (string.IsNullOrWhiteSpace(refreshToken)) {
        throw new AfsOAuthException("invalid_grant", "No refresh token is available - an interactive login is required.");
      }

      if (string.IsNullOrWhiteSpace(scopes)) {
        scopes = DefaultDelegatedScopes;
      }

      Dictionary<string, string> form = new Dictionary<string, string>();
      form["grant_type"] = "refresh_token";
      form["client_id"] = _ClientId;
      form["refresh_token"] = refreshToken;
      form["scope"] = scopes;

      JObject response;
      HttpStatusCode statusCode = this.PostForm("token", form, out response);

      if (statusCode != HttpStatusCode.OK) {
        throw this.CreateException(response, "The refresh token could not be redeemed (HTTP " + ((int)statusCode).ToString() + ").");
      }

      AfsOAuthTokenResult tokens = this.ParseTokens(response);
      if (string.IsNullOrEmpty(tokens.RefreshToken)) {
        // the identity platform did not rotate the token -> keep the current one
        tokens.RefreshToken = refreshToken;
      }

      return tokens;
    }

    /// <summary>
    /// Acquires an app-only token via client credentials (requires a client secret and admin-consented application permissions).
    /// </summary>
    public AfsOAuthTokenResult AcquireAppOnlyToken() {

      if (string.IsNullOrWhiteSpace(_ClientSecret)) {
        throw new AfsOAuthException("invalid_client", "A client secret is required for the client credentials flow.");
      }

      if (string.Equals(_TenantId, "common", StringComparison.OrdinalIgnoreCase) || string.Equals(_TenantId, "consumers", StringComparison.OrdinalIgnoreCase)) {
        throw new AfsOAuthException("invalid_request", "The client credentials flow requires a concrete tenant id (not 'common'/'consumers').");
      }

      Dictionary<string, string> form = new Dictionary<string, string>();
      form["grant_type"] = "client_credentials";
      form["client_id"] = _ClientId;
      form["client_secret"] = _ClientSecret;
      form["scope"] = AppOnlyScope;

      JObject response;
      HttpStatusCode statusCode = this.PostForm("token", form, out response);

      if (statusCode != HttpStatusCode.OK) {
        throw this.CreateException(response, "The app-only token could not be acquired (HTTP " + ((int)statusCode).ToString() + ").");
      }

      return this.ParseTokens(response);
    }

    /// <summary>
    /// Extracts a display name (preferred_username / name) from an id token (without signature validation,
    /// the value is used for display purposes only).
    /// </summary>
    public static string GetAccountNameFromIdToken(string idToken) {

      if (string.IsNullOrWhiteSpace(idToken)) {
        return string.Empty;
      }

      string[] parts = idToken.Split('.');
      if (parts.Length < 2) {
        return string.Empty;
      }

      try {

        string payload = parts[1].Replace('-', '+').Replace('_', '/');
        while (payload.Length % 4 != 0) {
          payload = payload + "=";
        }

        string json = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
        JObject claims = JObject.Parse(json);

        string accountName = GetString(claims, "preferred_username");
        if (string.IsNullOrEmpty(accountName)) {
          accountName = GetString(claims, "email");
        }
        if (string.IsNullOrEmpty(accountName)) {
          accountName = GetString(claims, "name");
        }

        return accountName;
      }
      catch (FormatException) {
        return string.Empty;
      }
      catch (Newtonsoft.Json.JsonException) {
        return string.Empty;
      }

    }

    private HttpStatusCode PostForm(string endpoint, Dictionary<string, string> form, out JObject response) {

      string url = _AuthorityHost + "/" + Uri.EscapeDataString(_TenantId) + "/oauth2/v2.0/" + endpoint;

      using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, url)) {

        request.Content = new FormUrlEncodedContent(form);

        using (HttpResponseMessage httpResponse = _HttpClient.Send(request)) {

          string body;
          using (StreamReader reader = new StreamReader(httpResponse.Content.ReadAsStream(), Encoding.UTF8)) {
            body = reader.ReadToEnd();
          }

          response = ParseJsonOrEmpty(body);

          return httpResponse.StatusCode;
        }

      }

    }

    private AfsOAuthTokenResult ParseTokens(JObject response) {

      AfsOAuthTokenResult tokens = new AfsOAuthTokenResult();
      tokens.AccessToken = GetString(response, "access_token");
      tokens.RefreshToken = GetString(response, "refresh_token");
      tokens.Scope = GetString(response, "scope");
      tokens.IdToken = GetString(response, "id_token");
      tokens.ExpiresUtc = DateTime.UtcNow.AddSeconds(GetInt(response, "expires_in", 3600));

      if (string.IsNullOrEmpty(tokens.AccessToken)) {
        throw new AfsOAuthException("invalid_response", "The token response did not contain an access token.");
      }

      return tokens;
    }

    private AfsOAuthException CreateException(JObject response, string fallbackMessage) {

      string error = GetString(response, "error");
      string description = GetString(response, "error_description");

      if (string.IsNullOrEmpty(description)) {
        description = fallbackMessage;
      }
      if (string.IsNullOrEmpty(error)) {
        error = "request_failed";
      }

      return new AfsOAuthException(error, description);
    }

    internal static JObject ParseJsonOrEmpty(string json) {

      if (string.IsNullOrWhiteSpace(json)) {
        return new JObject();
      }

      try {

        // dates must stay raw strings (otherwise Newtonsoft converts them into culture specific formats)
        using (StringReader stringReader = new StringReader(json)) {
          using (Newtonsoft.Json.JsonTextReader jsonReader = new Newtonsoft.Json.JsonTextReader(stringReader)) {

            jsonReader.DateParseHandling = Newtonsoft.Json.DateParseHandling.None;
            JToken token = JToken.ReadFrom(jsonReader);

            JObject result = token as JObject;
            if (result == null) {
              return new JObject();
            }

            return result;
          }
        }

      }
      catch (Newtonsoft.Json.JsonException) {
        return new JObject();
      }

    }

    internal static string GetString(JObject source, string propertyName) {

      if (source == null) {
        return string.Empty;
      }

      JToken value = source[propertyName];
      if (value == null || value.Type == JTokenType.Null) {
        return string.Empty;
      }

      return value.ToString();
    }

    internal static int GetInt(JObject source, string propertyName, int defaultValue) {

      string raw = GetString(source, propertyName);

      int result;
      if (int.TryParse(raw, out result)) {
        return result;
      }

      return defaultValue;
    }

  }

}
