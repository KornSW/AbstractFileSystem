
namespace System.IO.Abstraction.Ftp {

  /// <summary>
  /// All settings of an outbound FTP/FTPS connection (including the secrets in plain text -
  /// persisting them is the responsibility of the caller, see 'AfsFtpConnectionManager').
  /// </summary>
  public class AfsFtpConnectionSettings {

    private string _Host = string.Empty;
    private int _Port = 0;
    private string _UserName = string.Empty;
    private string _Password = string.Empty;
    private AfsFtpEncryptionMode _Encryption = AfsFtpEncryptionMode.Explicit;
    private bool _AllowUnencrypted = false;
    private AfsFtpDataConnectionMode _DataConnectionMode = AfsFtpDataConnectionMode.AutoPassive;
    private AfsFtpDataChannelProtection _DataChannelProtection = AfsFtpDataChannelProtection.Private;
    private AfsFtpTlsProtocols _TlsProtocols = AfsFtpTlsProtocols.Tls12AndTls13;
    private AfsFtpCertificateValidationMode _CertificateValidation = AfsFtpCertificateValidationMode.System;
    private string _ServerCertificateThumbprint = string.Empty;
    private bool _AllowInsecureCertificate = false;
    private string _ClientCertificatePfxBase64 = string.Empty;
    private string _ClientCertificatePassword = string.Empty;
    private AfsFtpListingParser _ListingParser = AfsFtpListingParser.Auto;
    private string _Encoding = "UTF8";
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

    /// <summary>
    /// 0 = default port (990 for 'Implicit', otherwise 21).
    /// </summary>
    public int Port {
      get {
        return _Port;
      }
      set {
        _Port = value;
      }
    }

    /// <summary>
    /// Empty = anonymous login.
    /// </summary>
    public string UserName {
      get {
        return _UserName;
      }
      set {
        _UserName = value;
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

    public AfsFtpEncryptionMode Encryption {
      get {
        return _Encryption;
      }
      set {
        _Encryption = value;
      }
    }

    /// <summary>
    /// Explicit opt-in for plain FTP, an unprotected data channel or the fallback of 'ExplicitIfAvailable'.
    /// </summary>
    public bool AllowUnencrypted {
      get {
        return _AllowUnencrypted;
      }
      set {
        _AllowUnencrypted = value;
      }
    }

    public AfsFtpDataConnectionMode DataConnectionMode {
      get {
        return _DataConnectionMode;
      }
      set {
        _DataConnectionMode = value;
      }
    }

    public AfsFtpDataChannelProtection DataChannelProtection {
      get {
        return _DataChannelProtection;
      }
      set {
        _DataChannelProtection = value;
      }
    }

    public AfsFtpTlsProtocols TlsProtocols {
      get {
        return _TlsProtocols;
      }
      set {
        _TlsProtocols = value;
      }
    }

    public AfsFtpCertificateValidationMode CertificateValidation {
      get {
        return _CertificateValidation;
      }
      set {
        _CertificateValidation = value;
      }
    }

    /// <summary>
    /// SHA-256 thumbprint (hex, separators are ignored) of the accepted server certificate (mode 'Pinned').
    /// </summary>
    public string ServerCertificateThumbprint {
      get {
        return _ServerCertificateThumbprint;
      }
      set {
        _ServerCertificateThumbprint = value;
      }
    }

    /// <summary>
    /// Explicit opt-in for the certificate validation mode 'AcceptAny'.
    /// </summary>
    public bool AllowInsecureCertificate {
      get {
        return _AllowInsecureCertificate;
      }
      set {
        _AllowInsecureCertificate = value;
      }
    }

    /// <summary>
    /// Optional client certificate (PFX/PKCS#12 as base64) for servers requiring TLS client authentication.
    /// </summary>
    public string ClientCertificatePfxBase64 {
      get {
        return _ClientCertificatePfxBase64;
      }
      set {
        _ClientCertificatePfxBase64 = value;
      }
    }

    public string ClientCertificatePassword {
      get {
        return _ClientCertificatePassword;
      }
      set {
        _ClientCertificatePassword = value;
      }
    }

    public AfsFtpListingParser ListingParser {
      get {
        return _ListingParser;
      }
      set {
        _ListingParser = value;
      }
    }

    /// <summary>
    /// Encoding of file names: 'UTF8' (default) or 'Latin1'.
    /// </summary>
    public string Encoding {
      get {
        return _Encoding;
      }
      set {
        _Encoding = value;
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

    /// <summary>
    /// Maximum number of parallel connections (sessions) to the server.
    /// </summary>
    public int MaxConnections {
      get {
        return _MaxConnections;
      }
      set {
        _MaxConnections = value;
      }
    }

    /// <summary>
    /// Returns the effective port (resolves the default port).
    /// </summary>
    public int GetEffectivePort() {

      if (_Port > 0) {
        return _Port;
      }

      if (_Encryption == AfsFtpEncryptionMode.Implicit) {
        return 990;
      }

      return 21;
    }

    /// <summary>
    /// Validates the settings (incl. the security opt-ins). Returns an empty string or an error message.
    /// </summary>
    public string Validate() {

      if (string.IsNullOrWhiteSpace(_Host)) {
        return "The host is required.";
      }

      if (_Host.Trim().IndexOfAny(new char[] { ' ', '/', '\\', '@' }) >= 0) {
        return "The host must be a plain host name or IP address.";
      }

      if (_Port < 0 || _Port > 65535) {
        return "The port must be between 1 and 65535 (0 = default).";
      }

      if (_Encryption == AfsFtpEncryptionMode.None && !_AllowUnencrypted) {
        return "Plain FTP (no encryption) requires the explicit opt-in 'AllowUnencrypted'.";
      }

      bool isTlsPossible = (_Encryption != AfsFtpEncryptionMode.None);
      if (isTlsPossible && _DataChannelProtection == AfsFtpDataChannelProtection.Clear && !_AllowUnencrypted) {
        return "An unprotected data channel ('Clear') requires the explicit opt-in 'AllowUnencrypted'.";
      }

      if (_CertificateValidation == AfsFtpCertificateValidationMode.AcceptAny && !_AllowInsecureCertificate) {
        return "Accepting any server certificate requires the explicit opt-in 'AllowInsecureCertificate'.";
      }

      if (_CertificateValidation == AfsFtpCertificateValidationMode.Pinned) {

        string thumbprint = NormalizeThumbprint(_ServerCertificateThumbprint);
        if (thumbprint.Length != 64) {
          return "The pinned server certificate thumbprint must be a SHA-256 hash (64 hex characters).";
        }

      }

      if (!string.IsNullOrWhiteSpace(_Encoding)) {

        bool isKnownEncoding = (
          string.Equals(_Encoding.Trim(), "UTF8", StringComparison.OrdinalIgnoreCase) ||
          string.Equals(_Encoding.Trim(), "Latin1", StringComparison.OrdinalIgnoreCase)
        );
        if (!isKnownEncoding) {
          return "The encoding must be 'UTF8' or 'Latin1'.";
        }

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
    /// Removes separators (':', ' ', '-') and converts to upper case.
    /// </summary>
    public static string NormalizeThumbprint(string thumbprint) {

      if (thumbprint == null) {
        return string.Empty;
      }

      return thumbprint.Replace(":", "").Replace(" ", "").Replace("-", "").Trim().ToUpperInvariant();
    }

  }

}
