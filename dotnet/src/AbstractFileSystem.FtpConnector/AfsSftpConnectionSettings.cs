
namespace System.IO.Abstraction.Ftp {

  /// <summary>
  /// All settings of an outbound SFTP connection (including the secrets in plain text -
  /// persisting them is the responsibility of the caller, see 'AfsFtpConnectionManager').
  /// </summary>
  public class AfsSftpConnectionSettings {

    private string _Host = string.Empty;
    private int _Port = 22;
    private string _UserName = string.Empty;
    private AfsSftpAuthenticationMode _Authentication = AfsSftpAuthenticationMode.Password;
    private string _Password = string.Empty;
    private string _PrivateKey = string.Empty;
    private string _PrivateKeyPassphrase = string.Empty;
    private string _HostKeyFingerprint = string.Empty;
    private int _KeepAliveSeconds = 30;
    private int _TimeoutSeconds = 30;
    private int _MaxConnections = 4;

    public string Host {
      get {
        return _Host;
      }
      set {
        _Host = value;
      }
    }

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

    public AfsSftpAuthenticationMode Authentication {
      get {
        return _Authentication;
      }
      set {
        _Authentication = value;
      }
    }

    public string Password {
      get {
        return _Password;
      }
      set {
        _Password = value;
      }
    }

    /// <summary>
    /// The private key as text (OpenSSH or PEM format).
    /// </summary>
    public string PrivateKey {
      get {
        return _PrivateKey;
      }
      set {
        _PrivateKey = value;
      }
    }

    public string PrivateKeyPassphrase {
      get {
        return _PrivateKeyPassphrase;
      }
      set {
        _PrivateKeyPassphrase = value;
      }
    }

    /// <summary>
    /// The expected host key fingerprint in OpenSSH notation ('SHA256:base64'). MANDATORY - there is no 'trust on first use'
    /// at runtime (use 'AfsSftpConnector.ProbeHostKey' to determine it once and let the user confirm it).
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
    /// 0 = no keep-alive.
    /// </summary>
    public int KeepAliveSeconds {
      get {
        return _KeepAliveSeconds;
      }
      set {
        _KeepAliveSeconds = value;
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
    /// Returns the effective port (22 if not set).
    /// </summary>
    public int GetEffectivePort() {

      if (_Port > 0) {
        return _Port;
      }

      return 22;
    }

    /// <summary>
    /// Validates the settings. Returns an empty string or an error message.
    /// </summary>
    public string Validate() {

      if (string.IsNullOrWhiteSpace(_Host)) {
        return "The host is required.";
      }

      if (_Host.Trim().IndexOfAny(new char[] { ' ', '/', '\\', '@' }) >= 0) {
        return "The host must be a plain host name or IP address.";
      }

      if (_Port < 0 || _Port > 65535) {
        return "The port must be between 1 and 65535.";
      }

      if (string.IsNullOrWhiteSpace(_UserName)) {
        return "The user name is required.";
      }

      bool requiresPassword = (
        _Authentication == AfsSftpAuthenticationMode.Password ||
        _Authentication == AfsSftpAuthenticationMode.KeyboardInteractive ||
        _Authentication == AfsSftpAuthenticationMode.PrivateKeyAndPassword
      );
      if (requiresPassword && string.IsNullOrEmpty(_Password)) {
        return "The password is required for the authentication mode '" + _Authentication.ToString() + "'.";
      }

      bool requiresPrivateKey = (
        _Authentication == AfsSftpAuthenticationMode.PrivateKey ||
        _Authentication == AfsSftpAuthenticationMode.PrivateKeyAndPassword
      );
      if (requiresPrivateKey && string.IsNullOrWhiteSpace(_PrivateKey)) {
        return "The private key is required for the authentication mode '" + _Authentication.ToString() + "'.";
      }

      if (NormalizeFingerprint(_HostKeyFingerprint).Length == 0) {
        return "The host key fingerprint ('SHA256:...') is required (use 'Probe host key' to determine it).";
      }

      if (_KeepAliveSeconds < 0 || _KeepAliveSeconds > 3600) {
        return "The keep-alive interval must be between 0 and 3600 seconds.";
      }

      if (_TimeoutSeconds < 1 || _TimeoutSeconds > 3600) {
        return "The timeout must be between 1 and 3600 seconds.";
      }

      if (_MaxConnections < 1 || _MaxConnections > 32) {
        return "The maximum number of connections must be between 1 and 32.";
      }

      return string.Empty;
    }

    /// <summary>
    /// Normalizes a fingerprint to 'SHA256:base64' without padding (or empty, if it is not a SHA-256 fingerprint).
    /// </summary>
    public static string NormalizeFingerprint(string fingerprint) {

      if (string.IsNullOrWhiteSpace(fingerprint)) {
        return string.Empty;
      }

      string value = fingerprint.Trim();
      if (value.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase)) {
        value = value.Substring(7);
      }

      value = value.TrimEnd('=').Trim();
      if (value.Length == 0) {
        return string.Empty;
      }

      return "SHA256:" + value;
    }

  }

}
