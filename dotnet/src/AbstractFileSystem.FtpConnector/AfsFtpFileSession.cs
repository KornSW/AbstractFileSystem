using FluentFTP;
using System.Collections.Generic;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace System.IO.Abstraction.Ftp {

  /// <summary>
  /// IAfsRemoteFileSession on top of FluentFTP (FTP, FTPS explicit/implicit).
  /// </summary>
  public class AfsFtpFileSession : IAfsRemoteFileSession {

    private AfsFtpConnectionSettings _Settings;
    private FtpClient _Client;

    /// <summary>
    /// Creates and connects the session (throws on failure).
    /// </summary>
    public AfsFtpFileSession(AfsFtpConnectionSettings settings) {

      if (settings == null) {
        throw new ArgumentNullException(nameof(settings));
      }

      string validationError = settings.Validate();
      if (validationError.Length > 0) {
        throw new ArgumentException(validationError);
      }

      _Settings = settings;
      _Client = this.CreateClient();

      try {
        _Client.Connect();
        this.EnsureEncryptionPolicy();
      }
      catch {
        _Client.Dispose();
        throw;
      }

    }

    private FtpClient CreateClient() {

      string userName = _Settings.UserName;
      string password = _Settings.Password;
      if (string.IsNullOrWhiteSpace(userName)) {
        userName = "anonymous";
        if (string.IsNullOrEmpty(password)) {
          password = "anonymous@";
        }
      }

      FtpClient client = new FtpClient(_Settings.Host.Trim(), userName, password, _Settings.GetEffectivePort());

      client.Config.EncryptionMode = this.MapEncryptionMode();
      client.Config.DataConnectionType = this.MapDataConnectionType();
      client.Config.DataConnectionEncryption = (_Settings.DataChannelProtection == AfsFtpDataChannelProtection.Private);
      client.Config.SslProtocols = this.MapSslProtocols();

      int timeoutMs = _Settings.TimeoutSeconds * 1000;
      client.Config.ConnectTimeout = timeoutMs;
      client.Config.ReadTimeout = timeoutMs;
      client.Config.DataConnectionConnectTimeout = timeoutMs;
      client.Config.DataConnectionReadTimeout = timeoutMs;

      client.Config.ListingParser = this.MapListingParser();

      if (string.Equals(_Settings.Encoding, "Latin1", StringComparison.OrdinalIgnoreCase)) {
        client.Encoding = Encoding.Latin1;
      }
      else {
        client.Encoding = Encoding.UTF8;
      }

      if (_Settings.CertificateValidation == AfsFtpCertificateValidationMode.AcceptAny) {
        client.Config.ValidateAnyCertificate = true;
      }
      else {
        client.Config.ValidateAnyCertificate = false;
        client.ValidateCertificate += (control, e) => {
          e.Accept = this.IsServerCertificateAccepted(e.Certificate, e.PolicyErrors);
        };
      }

      if (!string.IsNullOrWhiteSpace(_Settings.ClientCertificatePfxBase64)) {

        X509Certificate2 clientCertificate = X509CertificateLoader.LoadPkcs12(
          Convert.FromBase64String(_Settings.ClientCertificatePfxBase64.Trim()), _Settings.ClientCertificatePassword
        );
        client.Config.ClientCertificates.Add(clientCertificate);

      }

      return client;
    }

    private FtpEncryptionMode MapEncryptionMode() {

      if (_Settings.Encryption == AfsFtpEncryptionMode.None) {
        return FtpEncryptionMode.None;
      }

      if (_Settings.Encryption == AfsFtpEncryptionMode.Implicit) {
        return FtpEncryptionMode.Implicit;
      }

      // the opportunistic mode may only fall back to plain FTP with the explicit opt-in
      if (_Settings.Encryption == AfsFtpEncryptionMode.ExplicitIfAvailable && _Settings.AllowUnencrypted) {
        return FtpEncryptionMode.Auto;
      }

      return FtpEncryptionMode.Explicit;
    }

    private FtpDataConnectionType MapDataConnectionType() {

      if (_Settings.DataConnectionMode == AfsFtpDataConnectionMode.Passive) {
        return FtpDataConnectionType.PASV;
      }

      if (_Settings.DataConnectionMode == AfsFtpDataConnectionMode.Active) {
        return FtpDataConnectionType.AutoActive;
      }

      return FtpDataConnectionType.AutoPassive;
    }

    private SslProtocols MapSslProtocols() {

      if (_Settings.TlsProtocols == AfsFtpTlsProtocols.Tls12) {
        return SslProtocols.Tls12;
      }

      if (_Settings.TlsProtocols == AfsFtpTlsProtocols.Tls13) {
        return SslProtocols.Tls13;
      }

      return SslProtocols.Tls12 | SslProtocols.Tls13;
    }

    private FtpParser MapListingParser() {

      if (_Settings.ListingParser == AfsFtpListingParser.Mlsd) {
        return FtpParser.Machine;
      }

      if (_Settings.ListingParser == AfsFtpListingParser.Unix) {
        return FtpParser.Unix;
      }

      if (_Settings.ListingParser == AfsFtpListingParser.Windows) {
        return FtpParser.Windows;
      }

      return FtpParser.Auto;
    }

    /// <summary>
    /// Validates the server certificate (control AND data connections) according to the configured mode.
    /// </summary>
    private bool IsServerCertificateAccepted(X509Certificate certificate, SslPolicyErrors policyErrors) {

      if (_Settings.CertificateValidation == AfsFtpCertificateValidationMode.AcceptAny) {
        return true;
      }

      if (_Settings.CertificateValidation == AfsFtpCertificateValidationMode.Pinned) {

        if (certificate == null) {
          return false;
        }

        string actualThumbprint = GetSha256Thumbprint(certificate);
        string expectedThumbprint = AfsFtpConnectionSettings.NormalizeThumbprint(_Settings.ServerCertificateThumbprint);

        return string.Equals(actualThumbprint, expectedThumbprint, StringComparison.Ordinal);
      }

      return (policyErrors == SslPolicyErrors.None);
    }

    /// <summary>
    /// Returns the SHA-256 thumbprint of a certificate (upper case hex without separators).
    /// </summary>
    public static string GetSha256Thumbprint(X509Certificate certificate) {

      byte[] hash = SHA256.HashData(certificate.GetRawCertData());

      return Convert.ToHexString(hash);
    }

    /// <summary>
    /// Fail closed: a connection without TLS is only accepted with the explicit opt-in.
    /// </summary>
    private void EnsureEncryptionPolicy() {

      if (_Settings.Encryption == AfsFtpEncryptionMode.None) {
        return;
      }

      if (!_Client.IsEncrypted && !_Settings.AllowUnencrypted) {
        throw new AuthenticationException("The FTP server did not establish an encrypted (TLS) connection.");
      }

    }

    public bool IsConnected {
      get {
        return _Client.IsConnected;
      }
    }

    public AfsRemoteEntry[] ListDirectory(string path) {

      if (path != "/" && !_Client.DirectoryExists(path)) {
        return null;
      }

      FtpListOption options = FtpListOption.Auto;
      if (_Settings.ListingParser == AfsFtpListingParser.Unix || _Settings.ListingParser == AfsFtpListingParser.Windows) {
        options = FtpListOption.ForceList;
      }

      FtpListItem[] items = _Client.GetListing(path, options);
      List<AfsRemoteEntry> result = new List<AfsRemoteEntry>();

      foreach (FtpListItem rawItem in items) {

        if (rawItem.Name == "." || rawItem.Name == ".." || string.IsNullOrEmpty(rawItem.Name)) {
          continue;
        }

        AfsRemoteEntry entry = new AfsRemoteEntry();
        entry.Name = rawItem.Name;
        entry.IsDirectory = (rawItem.Type == FtpObjectType.Directory);
        entry.Size = Math.Max(0, rawItem.Size);
        entry.LastWriteUtc = ToUtc(rawItem.Modified);
        entry.CreatedUtc = ToUtc(rawItem.Created);

        if (rawItem.Type == FtpObjectType.Link) {

          // symbolic links are resolved by the server, when the link path is accessed
          string linkPath = path.TrimEnd('/') + "/" + rawItem.Name;
          if (_Client.DirectoryExists(linkPath)) {
            entry.IsDirectory = true;
            entry.Size = 0;
          }
          else {

            long linkTargetSize = _Client.GetFileSize(linkPath, -1);
            if (linkTargetSize < 0) {
              continue; // dangling link
            }

            entry.Size = linkTargetSize;
          }

        }

        result.Add(entry);
      }

      return result.ToArray();
    }

    private static DateTime ToUtc(DateTime value) {

      if (value == DateTime.MinValue) {
        return DateTime.MinValue;
      }

      if (value.Kind == DateTimeKind.Local) {
        return value.ToUniversalTime();
      }

      return DateTime.SpecifyKind(value, DateTimeKind.Utc);
    }

    public Stream OpenRead(string path, long offset) {

      // FluentFTP reads the final server reply itself, when the returned data stream is disposed
      return _Client.OpenRead(path, FtpDataType.Binary, offset, false);
    }

    public void Upload(Stream content, string path, bool append) {

      FtpRemoteExists existsMode = FtpRemoteExists.Overwrite;
      if (append) {
        existsMode = FtpRemoteExists.AddToEnd;
      }

      FtpStatus status = _Client.UploadStream(content, path, existsMode, false);
      if (status != FtpStatus.Success) {
        throw new IOException("The upload of '" + path + "' failed.");
      }

    }

    public void CreateDirectory(string path) {

      _Client.CreateDirectory(path, false);
    }

    public void DeleteFile(string path) {

      _Client.DeleteFile(path);
    }

    /// <summary>
    /// Uses 'RMD' directly, because FluentFTP's 'DeleteDirectory' deletes recursively.
    /// </summary>
    public void DeleteDirectory(string path) {

      FtpReply reply = _Client.Execute("RMD " + path);
      if (!reply.Success) {
        throw new IOException("The directory '" + path + "' could not be deleted: " + reply.Message);
      }

    }

    public void Rename(string fromPath, string toPath) {

      _Client.Rename(fromPath, toPath);
    }

    public string DescribeServer() {

      string encryption = "unencrypted";
      if (_Client.IsEncrypted) {
        encryption = "TLS";
      }

      return _Client.ServerType.ToString() + " (" + _Client.SystemType + "), " + encryption;
    }

    public void Dispose() {

      _Client.Dispose();
    }

  }

}
