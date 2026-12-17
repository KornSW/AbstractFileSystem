namespace System.IO.Abstraction.Git {

  /// <summary>
  /// Provides the HTTP 'Authorization' header for the Git smart HTTP requests.
  /// Only generic HTTP authentication schemes are used - the connector has no knowledge about specific Git hosting
  /// platforms. Examples:
  /// GitHub (personal access token, fine-grained token, GitHub App installation token) and Azure DevOps (personal
  /// access token) accept 'Basic' with the token as password ('AfsGitBasicCredentialSource');
  /// Azure DevOps (Microsoft Entra access token) accepts 'Bearer' ('AfsGitBearerCredentialSource').
  /// </summary>
  public interface IAfsGitCredentialSource {

    /// <summary>
    /// Returns the complete value of the 'Authorization' header (like 'Basic dXNlcjpwYXNz') or null for anonymous access.
    /// This is called for every request, so implementations can renew expiring tokens transparently.
    /// </summary>
    /// <param name="repositoryUrl">The URL of the repository (allows one source to serve several repositories).</param>
    string GetAuthorizationHeaderValue(Uri repositoryUrl);

  }

}
