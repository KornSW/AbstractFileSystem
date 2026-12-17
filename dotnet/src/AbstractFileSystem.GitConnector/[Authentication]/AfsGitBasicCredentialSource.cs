using System.Text;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// HTTP 'Basic' authentication with a user name and a password or (much more common) an access token as password.
  /// This is the scheme which every Git smart HTTP server supports (it is the one used by the Git command line client).
  /// </summary>
  public class AfsGitBasicCredentialSource : IAfsGitCredentialSource {

    private const string _DefaultUserName = "git";

    private string _HeaderValue;

    /// <summary>
    /// Creates the credential source.
    /// </summary>
    /// <param name="userName">
    /// The user name. Most servers ignore it when a token is used as password - if it is empty, a neutral
    /// placeholder is sent (some servers reject empty user names).
    /// </param>
    /// <param name="passwordOrToken">The password or (recommended) an access token.</param>
    public AfsGitBasicCredentialSource(string userName, string passwordOrToken) {

      if (string.IsNullOrEmpty(passwordOrToken)) {
        throw new ArgumentException("A password or token is required.", nameof(passwordOrToken));
      }

      if (string.IsNullOrWhiteSpace(userName)) {
        userName = _DefaultUserName;
      }

      if (userName.Contains(":")) {
        throw new ArgumentException("The user name must not contain a colon.", nameof(userName));
      }

      byte[] credentialBytes = Encoding.UTF8.GetBytes(userName + ":" + passwordOrToken);
      _HeaderValue = "Basic " + Convert.ToBase64String(credentialBytes);
    }

    /// <summary>
    /// Returns the 'Basic' header value.
    /// </summary>
    public string GetAuthorizationHeaderValue(Uri repositoryUrl) {
      return _HeaderValue;
    }

  }

}
