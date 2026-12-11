
namespace System.IO.Abstraction.Ftp {

  /// <summary>
  /// How the FTP data connection is established.
  /// </summary>
  public enum AfsFtpDataConnectionMode {

    /// <summary>
    /// Passive mode, EPSV with fallback to PASV (default, works behind client side NAT/firewalls).
    /// </summary>
    AutoPassive = 0,

    /// <summary>
    /// Passive mode, PASV only (for old servers which do not understand EPSV).
    /// </summary>
    Passive = 1,

    /// <summary>
    /// Active mode (EPRT with fallback to PORT) - the server connects back to the client.
    /// </summary>
    Active = 2

  }

  /// <summary>
  /// Protection of the FTPS data channel ('PROT' command).
  /// </summary>
  public enum AfsFtpDataChannelProtection {

    /// <summary>
    /// 'PROT P': the data channel is encrypted as well (default).
    /// </summary>
    Private = 0,

    /// <summary>
    /// 'PROT C': only the control channel is encrypted (only allowed with 'AllowUnencrypted=true').
    /// </summary>
    Clear = 1

  }

  /// <summary>
  /// Allowed TLS versions for FTPS (TLS 1.0/1.1 and SSL are not supported).
  /// </summary>
  public enum AfsFtpTlsProtocols {

    /// <summary>
    /// TLS 1.2 and TLS 1.3 (default).
    /// </summary>
    Tls12AndTls13 = 0,

    /// <summary>
    /// TLS 1.2 only.
    /// </summary>
    Tls12 = 1,

    /// <summary>
    /// TLS 1.3 only.
    /// </summary>
    Tls13 = 2

  }

  /// <summary>
  /// How the TLS certificate of an FTPS server is validated.
  /// </summary>
  public enum AfsFtpCertificateValidationMode {

    /// <summary>
    /// Certificate chain and host name are validated by the operating system (default).
    /// </summary>
    System = 0,

    /// <summary>
    /// Only the certificate with the configured SHA-256 thumbprint is accepted (for self-signed certificates).
    /// </summary>
    Pinned = 1,

    /// <summary>
    /// Every certificate is accepted (only allowed with 'AllowInsecureCertificate=true', intended for tests).
    /// </summary>
    AcceptAny = 2

  }

  /// <summary>
  /// How FTP directory listings are requested and parsed.
  /// </summary>
  public enum AfsFtpListingParser {

    /// <summary>
    /// MLSD if supported by the server, otherwise LIST with automatic detection of the format (default).
    /// </summary>
    Auto = 0,

    /// <summary>
    /// Machine readable listings (MLSD) only.
    /// </summary>
    Mlsd = 1,

    /// <summary>
    /// LIST with the Unix ('ls -l') parser.
    /// </summary>
    Unix = 2,

    /// <summary>
    /// LIST with the Windows/IIS parser.
    /// </summary>
    Windows = 3

  }

  /// <summary>
  /// How the SFTP client authenticates.
  /// </summary>
  public enum AfsSftpAuthenticationMode {

    /// <summary>
    /// User name and password (default).
    /// </summary>
    Password = 0,

    /// <summary>
    /// User name and private key (optionally protected with a passphrase).
    /// </summary>
    PrivateKey = 1,

    /// <summary>
    /// Private key AND password (servers which require both, 'AuthenticationMethods publickey,password').
    /// </summary>
    PrivateKeyAndPassword = 2,

    /// <summary>
    /// Keyboard-interactive (the password is used as answer for the password prompt).
    /// </summary>
    KeyboardInteractive = 3

  }

}
