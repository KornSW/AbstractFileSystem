
namespace System.IO.Abstraction.Ftp {

  /// <summary>
  /// Supported FTP encryption modes (see epic 'FTP-Connector, SSH/SFTP bridge host and IP allowlist').
  /// </summary>
  public enum AfsFtpEncryptionMode {

    /// <summary>
    /// Plain FTP (only allowed with the explicit opt-in 'AllowUnencrypted=true').
    /// </summary>
    None = 0,

    /// <summary>
    /// FTPS explicit ('AUTH TLS', RFC 4217) - default.
    /// </summary>
    Explicit = 1,

    /// <summary>
    /// FTPS implicit (TLS from the first byte, usually port 990).
    /// </summary>
    Implicit = 2,

    /// <summary>
    /// FTPS explicit if offered by the server (falls back to plain FTP only with 'AllowUnencrypted=true').
    /// </summary>
    ExplicitIfAvailable = 3

  }

}
