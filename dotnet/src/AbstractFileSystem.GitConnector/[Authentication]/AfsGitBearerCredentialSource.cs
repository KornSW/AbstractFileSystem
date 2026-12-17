namespace System.IO.Abstraction.Git {

  /// <summary>
  /// HTTP 'Bearer' authentication with an (OAuth2 / OpenID Connect) access token, which is requested from the given
  /// token provider for every request (so the provider can cache and renew it).
  /// </summary>
  public class AfsGitBearerCredentialSource : IAfsGitCredentialSource {

    private Func<string> _AccessTokenProvider;

    /// <summary>
    /// Creates the credential source.
    /// </summary>
    /// <param name="accessTokenProvider">Returns the current access token (without the 'Bearer ' prefix).</param>
    public AfsGitBearerCredentialSource(Func<string> accessTokenProvider) {

      if (accessTokenProvider == null) {
        throw new ArgumentNullException(nameof(accessTokenProvider));
      }

      _AccessTokenProvider = accessTokenProvider;
    }

    /// <summary>
    /// Returns the 'Bearer' header value (null, if the provider returns no token).
    /// </summary>
    public string GetAuthorizationHeaderValue(Uri repositoryUrl) {

      string accessToken = _AccessTokenProvider.Invoke();
      if (string.IsNullOrWhiteSpace(accessToken)) {
        return null;
      }

      return "Bearer " + accessToken.Trim();
    }

  }

}
