using Security.AccessTokenHandling;
using System.Collections.Generic;
using System.Globalization;
using System.IO.Abstraction.Explorer.Security;
using System.Linq;
using System.Security.Cryptography;

namespace System.IO.Abstraction.Explorer.Ssh {

  /// <summary>
  /// The result of a successful SSH login.
  /// </summary>
  public class AfsSshLoginResult {

    private string _UserName = string.Empty;
    private string _ProfileId = "default";
    private bool _IsReadOnly = false;
    private DateTime _ExpiresUtc = DateTime.MaxValue;

    public AfsSshLoginResult(string userName, string profileId, bool isReadOnly, DateTime expiresUtc) {
      _UserName = userName;
      _ProfileId = profileId;
      _IsReadOnly = isReadOnly;
      _ExpiresUtc = expiresUtc;
    }

    /// <summary>
    /// The login name (for bearer logins: 'bearer:&lt;subject&gt;').
    /// </summary>
    public string UserName {
      get {
        return _UserName;
      }
    }

    /// <summary>
    /// The profile, whose mount tree is published within the session.
    /// </summary>
    public string ProfileId {
      get {
        return _ProfileId;
      }
    }

    public bool IsReadOnly {
      get {
        return _IsReadOnly;
      }
    }

    /// <summary>
    /// The session has to be closed at this time (token expiry, DateTime.MaxValue for user logins).
    /// </summary>
    public DateTime ExpiresUtc {
      get {
        return _ExpiresUtc;
      }
    }

  }

  /// <summary>
  /// Validates the SSH logins (configured users with password or public key, user 'bearer' with an access token).
  /// It is independent from the SSH transport library: public keys are compared by their SSH wire format blob.
  /// </summary>
  public class AfsSshAuthenticator {

    /// <summary>
    /// The user name, which indicates a login with an access token as password.
    /// </summary>
    public const string BearerUserName = "bearer";

    /// <summary>
    /// The prefix, which AuthTokenHandling prepends to api permissions within the 'scope' claim.
    /// </summary>
    public const string ApiPermissionPrefix = "API:";

    private AfsSshServiceSettings _Settings;
    private IAccessTokenIntrospector _BearerIntrospector;

    /// <summary>
    /// Creates the authenticator.
    /// </summary>
    /// <param name="settings">The SSH service settings (users, bearer options).</param>
    /// <param name="bearerIntrospector">Validates bearer tokens (null disables the bearer login - fail closed).</param>
    public AfsSshAuthenticator(AfsSshServiceSettings settings, IAccessTokenIntrospector bearerIntrospector) {

      if (settings == null) {
        throw new ArgumentNullException(nameof(settings));
      }

      _Settings = settings;
      _BearerIntrospector = bearerIntrospector;

    }

    /// <summary>
    /// True, if bearer logins are possible (enabled and a validating introspector is configured).
    /// </summary>
    public bool IsBearerLoginAvailable {
      get {
        return _Settings.AllowBearerLogin && _BearerIntrospector != null;
      }
    }

    /// <summary>
    /// Validates a password login. Returns null, if the login is rejected.
    /// </summary>
    public AfsSshLoginResult AuthenticatePassword(string userName, string password) {

      if (string.IsNullOrWhiteSpace(userName) || password == null) {
        AfsPasswordHash.VerifyDummy(password);
        return null;
      }

      if (string.Equals(userName, BearerUserName, StringComparison.OrdinalIgnoreCase)) {
        return this.AuthenticateBearer(password);
      }

      AfsSshUserDefinition user = this.FindUser(userName);
      if (user == null || string.IsNullOrWhiteSpace(user.PasswordHash)) {

        // equal timing for unknown users (no user enumeration)
        AfsPasswordHash.VerifyDummy(password);

        return null;
      }

      if (!AfsPasswordHash.Verify(password, user.PasswordHash)) {
        return null;
      }

      return CreateUserResult(user);
    }

    /// <summary>
    /// Validates a public key login (the signature has already been verified by the transport).
    /// 'publicKeyBlob' is the SSH wire format of the public key (string type + key data).
    /// Returns null, if the key is not authorized for the user.
    /// </summary>
    public AfsSshLoginResult AuthenticatePublicKey(string userName, byte[] publicKeyBlob) {

      if (string.IsNullOrWhiteSpace(userName) || publicKeyBlob == null || publicKeyBlob.Length == 0) {
        return null;
      }

      AfsSshUserDefinition user = this.FindUser(userName);
      if (user == null || user.AuthorizedKeys == null) {
        return null;
      }

      foreach (string authorizedKeyLine in user.AuthorizedKeys) {

        byte[] authorizedBlob = ParseAuthorizedKeyBlob(authorizedKeyLine);
        if (authorizedBlob == null || authorizedBlob.Length != publicKeyBlob.Length) {
          continue;
        }

        if (CryptographicOperations.FixedTimeEquals(authorizedBlob, publicKeyBlob)) {
          return CreateUserResult(user);
        }

      }

      return null;
    }

    /// <summary>
    /// Validates an access token (user name 'bearer'): the token must be active, must contain the scope
    /// 'API:&lt;BearerRequiredApiPermission&gt;' and must not be expired. The profile is taken from the subject ('sub').
    /// Returns null, if the token is rejected.
    /// </summary>
    public AfsSshLoginResult AuthenticateBearer(string rawToken) {

      if (!this.IsBearerLoginAvailable || string.IsNullOrWhiteSpace(rawToken)) {
        return null;
      }

      bool isActive;
      Dictionary<string, object> claims;
      try {
        _BearerIntrospector.IntrospectAccessToken(rawToken.Trim(), out isActive, out claims);
      }
      catch (Exception ex) {
        Console.Error.WriteLine("AFS-Explorer.SshService: the token introspection failed: " + ex.Message);
        return null;
      }

      if (!isActive || claims == null) {
        return null;
      }

      string requiredPermission = _Settings.BearerRequiredApiPermission;
      if (string.IsNullOrWhiteSpace(requiredPermission)) {
        requiredPermission = AfsSshServiceSettings.DefaultBearerRequiredApiPermission;
      }
      if (!requiredPermission.StartsWith(ApiPermissionPrefix, StringComparison.Ordinal)) {
        requiredPermission = ApiPermissionPrefix + requiredPermission;
      }

      string[] scopes = GetClaimText(claims, "scope").Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
      if (!scopes.Contains(requiredPermission, StringComparer.Ordinal)) {
        return null;
      }

      DateTime expiresUtc = DateTime.MaxValue;
      string expText = GetClaimText(claims, "exp");
      if (!string.IsNullOrWhiteSpace(expText)) {

        long exp;
        if (!long.TryParse(expText, NumberStyles.Integer, CultureInfo.InvariantCulture, out exp)) {
          return null;
        }

        expiresUtc = DateTimeOffset.FromUnixTimeSeconds(exp).UtcDateTime;
        if (expiresUtc <= DateTime.UtcNow) {
          return null;
        }

      }

      string subject = GetClaimText(claims, "sub");
      if (string.IsNullOrWhiteSpace(subject)) {
        return null;
      }

      return new AfsSshLoginResult(BearerUserName + ":" + subject, subject, _Settings.BearerReadOnly, expiresUtc);
    }

    /// <summary>
    /// Extracts the key blob from an 'authorized_keys' line ('[options] type base64 [comment]').
    /// Returns null for invalid lines.
    /// </summary>
    public static byte[] ParseAuthorizedKeyBlob(string authorizedKeyLine) {

      if (string.IsNullOrWhiteSpace(authorizedKeyLine)) {
        return null;
      }

      string[] parts = authorizedKeyLine.Trim().Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

      // the base64 part follows the key type (options in front of the key type are tolerated, but not evaluated)
      for (int i = 0; i < parts.Length - 1; i++) {

        if (!IsKeyTypeName(parts[i])) {
          continue;
        }

        try {
          return Convert.FromBase64String(parts[i + 1]);
        }
        catch (FormatException) {
          return null;
        }

      }

      return null;
    }

    private static bool IsKeyTypeName(string text) {

      return (
        text.StartsWith("ssh-", StringComparison.Ordinal) ||
        text.StartsWith("ecdsa-sha2-", StringComparison.Ordinal) ||
        text.StartsWith("rsa-sha2-", StringComparison.Ordinal) ||
        text.StartsWith("sk-", StringComparison.Ordinal)
      );
    }

    private AfsSshUserDefinition FindUser(string userName) {

      if (_Settings.Users == null) {
        return null;
      }

      return _Settings.Users.FirstOrDefault(
        (AfsSshUserDefinition u) => u != null && string.Equals(u.UserName, userName, StringComparison.OrdinalIgnoreCase)
      );
    }

    private static AfsSshLoginResult CreateUserResult(AfsSshUserDefinition user) {

      string profileId = user.Profile;
      if (string.IsNullOrWhiteSpace(profileId)) {
        profileId = user.UserName;
      }

      return new AfsSshLoginResult(user.UserName, profileId, user.ReadOnly, DateTime.MaxValue);
    }

    private static string GetClaimText(Dictionary<string, object> claims, string claimName) {

      object value;
      if (!claims.TryGetValue(claimName, out value) || value == null) {
        return string.Empty;
      }

      if (value is string) {
        return (string)value;
      }

      // some token formats provide the scopes as array
      if (value is Collections.IEnumerable) {

        List<string> items = new List<string>();
        foreach (object item in (Collections.IEnumerable)value) {
          items.Add(Convert.ToString(item, CultureInfo.InvariantCulture));
        }

        return string.Join(" ", items);
      }

      return Convert.ToString(value, CultureInfo.InvariantCulture);
    }

  }

}
