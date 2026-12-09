using System.Net.Http;

namespace System.IO.Abstraction {

  /// <summary>
  /// Provides bearer access tokens for Microsoft Graph. Implementations must be thread-safe and
  /// are responsible for caching and renewing the tokens (the connector requests a token per Graph call).
  /// </summary>
  public interface IAfsOneDriveAccessTokenSource {

    /// <summary>
    /// Returns a valid access token (throws, if no token can be provided - for example if an interactive login is required).
    /// </summary>
    string GetAccessToken();

    /// <summary>
    /// Discards the cached access token (called by the connector after a '401 Unauthorized').
    /// </summary>
    void InvalidateAccessToken();

  }

  /// <summary>
  /// A token source which returns a fixed token (for tests or tokens which are managed externally).
  /// </summary>
  public class AfsStaticAccessTokenSource : IAfsOneDriveAccessTokenSource {

    private string _AccessToken;

    public AfsStaticAccessTokenSource(string accessToken) {
      _AccessToken = accessToken;
    }

    /// <summary>
    /// Returns the fixed token.
    /// </summary>
    public string GetAccessToken() {
      return _AccessToken;
    }

    /// <summary>
    /// Has no effect.
    /// </summary>
    public void InvalidateAccessToken() {
    }

  }

  /// <summary>
  /// A token source which wraps a delegate (for integrations with existing token infrastructures).
  /// </summary>
  public class AfsDelegateAccessTokenSource : IAfsOneDriveAccessTokenSource {

    private Func<string> _GetAccessToken;
    private Action _InvalidateAccessToken;

    public AfsDelegateAccessTokenSource(Func<string> getAccessToken, Action invalidateAccessToken) {

      if (getAccessToken == null) {
        throw new ArgumentNullException(nameof(getAccessToken));
      }

      _GetAccessToken = getAccessToken;
      _InvalidateAccessToken = invalidateAccessToken;
    }

    /// <summary>
    /// Invokes the delegate.
    /// </summary>
    public string GetAccessToken() {
      return _GetAccessToken.Invoke();
    }

    /// <summary>
    /// Invokes the optional invalidation delegate.
    /// </summary>
    public void InvalidateAccessToken() {

      if (_InvalidateAccessToken != null) {
        _InvalidateAccessToken.Invoke();
      }

    }

  }

  /// <summary>
  /// Base class for token sources which are caching an access token until shortly before its expiration.
  /// </summary>
  public abstract class AfsCachingAccessTokenSource : IAfsOneDriveAccessTokenSource {

    /// <summary>
    /// Safety margin, to avoid that a token expires during a running request.
    /// </summary>
    private static readonly TimeSpan _RenewalMargin = TimeSpan.FromMinutes(5);

    private object _SyncRoot = new object();
    private string _CachedAccessToken = null;
    private DateTime _CachedExpiresUtc = DateTime.MinValue;

    /// <summary>
    /// Returns the cached token or acquires a new one.
    /// </summary>
    public string GetAccessToken() {

      lock (_SyncRoot) {

        if (_CachedAccessToken != null && DateTime.UtcNow < _CachedExpiresUtc - _RenewalMargin) {
          return _CachedAccessToken;
        }

        AfsOAuthTokenResult tokens = this.AcquireNewToken();
        _CachedAccessToken = tokens.AccessToken;
        _CachedExpiresUtc = tokens.ExpiresUtc;

        return _CachedAccessToken;
      }

    }

    /// <summary>
    /// Discards the cached token.
    /// </summary>
    public void InvalidateAccessToken() {

      lock (_SyncRoot) {
        _CachedAccessToken = null;
        _CachedExpiresUtc = DateTime.MinValue;
      }

    }

    /// <summary>
    /// Acquires a new token (called within a lock).
    /// </summary>
    protected abstract AfsOAuthTokenResult AcquireNewToken();

  }

  /// <summary>
  /// Delegated access (on behalf of a user) based on a persisted refresh token. Because the identity platform
  /// rotates refresh tokens, every new refresh token is handed over to 'saveRefreshToken' for persistence.
  /// The initial refresh token is usually acquired via a device code flow (see AfsMicrosoftIdentityClient).
  /// </summary>
  public class AfsRefreshTokenAccessTokenSource : AfsCachingAccessTokenSource {

    private AfsMicrosoftIdentityClient _IdentityClient;
    private string _Scopes;
    private Func<string> _LoadRefreshToken;
    private Action<string> _SaveRefreshToken;

    /// <summary>
    /// Creates the token source.
    /// </summary>
    /// <param name="identityClient">The client for the identity platform.</param>
    /// <param name="scopes">Empty for AfsMicrosoftIdentityClient.DefaultDelegatedScopes.</param>
    /// <param name="loadRefreshToken">Loads the current refresh token from the (protected) store.</param>
    /// <param name="saveRefreshToken">Persists a rotated refresh token into the (protected) store.</param>
    public AfsRefreshTokenAccessTokenSource(
      AfsMicrosoftIdentityClient identityClient, string scopes, Func<string> loadRefreshToken, Action<string> saveRefreshToken
    ) {

      if (identityClient == null) {
        throw new ArgumentNullException(nameof(identityClient));
      }
      if (loadRefreshToken == null) {
        throw new ArgumentNullException(nameof(loadRefreshToken));
      }
      if (saveRefreshToken == null) {
        throw new ArgumentNullException(nameof(saveRefreshToken));
      }

      _IdentityClient = identityClient;
      _Scopes = scopes;
      _LoadRefreshToken = loadRefreshToken;
      _SaveRefreshToken = saveRefreshToken;
    }

    /// <summary>
    /// Redeems the current refresh token and persists the rotated one.
    /// </summary>
    protected override AfsOAuthTokenResult AcquireNewToken() {

      string refreshToken = _LoadRefreshToken.Invoke();

      AfsOAuthTokenResult tokens = _IdentityClient.RedeemRefreshToken(refreshToken, _Scopes);

      if (!string.Equals(tokens.RefreshToken, refreshToken, StringComparison.Ordinal)) {
        _SaveRefreshToken.Invoke(tokens.RefreshToken);
      }

      return tokens;
    }

  }

  /// <summary>
  /// App-only access via client credentials (work/school tenants only; requires the application
  /// permission 'Files.ReadWrite.All' with admin consent). No interactive login is required.
  /// </summary>
  public class AfsClientCredentialsAccessTokenSource : AfsCachingAccessTokenSource {

    private AfsMicrosoftIdentityClient _IdentityClient;

    public AfsClientCredentialsAccessTokenSource(AfsMicrosoftIdentityClient identityClient) {

      if (identityClient == null) {
        throw new ArgumentNullException(nameof(identityClient));
      }

      _IdentityClient = identityClient;
    }

    /// <summary>
    /// Acquires a new app-only token.
    /// </summary>
    protected override AfsOAuthTokenResult AcquireNewToken() {
      return _IdentityClient.AcquireAppOnlyToken();
    }

  }

}
