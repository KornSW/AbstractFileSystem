using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Messages.Transport;
using Renci.SshNet.Sftp;
using System.Collections.Generic;
using System.Text;

namespace System.IO.Abstraction.Ftp {

  /// <summary>
  /// IAfsRemoteFileSession on top of SSH.NET (SFTP). The host key is ALWAYS verified against the configured fingerprint.
  /// </summary>
  public class AfsSftpFileSession : IAfsRemoteFileSession {

    private AfsSftpConnectionSettings _Settings;
    private SftpClient _Client;

    /// <summary>
    /// Creates and connects the session (throws on failure).
    /// </summary>
    public AfsSftpFileSession(AfsSftpConnectionSettings settings) {

      if (settings == null) {
        throw new ArgumentNullException(nameof(settings));
      }

      string validationError = settings.Validate();
      if (validationError.Length > 0) {
        throw new ArgumentException(validationError);
      }

      _Settings = settings;

      ConnectionInfo connectionInfo = new ConnectionInfo(
        settings.Host.Trim(), settings.GetEffectivePort(), settings.UserName, this.CreateAuthenticationMethods()
      );
      connectionInfo.Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds);

      _Client = new SftpClient(connectionInfo);
      _Client.OperationTimeout = TimeSpan.FromSeconds(settings.TimeoutSeconds);

      if (settings.KeepAliveSeconds > 0) {
        _Client.KeepAliveInterval = TimeSpan.FromSeconds(settings.KeepAliveSeconds);
      }

      string expectedFingerprint = AfsSftpConnectionSettings.NormalizeFingerprint(settings.HostKeyFingerprint);
      _Client.HostKeyReceived += (object sender, HostKeyEventArgs e) => {
        string actualFingerprint = AfsSftpConnectionSettings.NormalizeFingerprint(e.FingerPrintSHA256);
        e.CanTrust = string.Equals(actualFingerprint, expectedFingerprint, StringComparison.Ordinal);
      };

      try {
        _Client.Connect();
      }
      catch (SshConnectionException ex) when (ex.DisconnectReason == DisconnectReason.HostKeyNotVerifiable) {
        _Client.Dispose();
        throw new UnauthorizedAccessException("The host key of the SFTP server does not match the configured fingerprint.", ex);
      }
      catch {
        _Client.Dispose();
        throw;
      }

    }

    private AuthenticationMethod[] CreateAuthenticationMethods() {

      List<AuthenticationMethod> methods = new List<AuthenticationMethod>();
      string userName = _Settings.UserName;

      bool usePrivateKey = (
        _Settings.Authentication == AfsSftpAuthenticationMode.PrivateKey ||
        _Settings.Authentication == AfsSftpAuthenticationMode.PrivateKeyAndPassword
      );

      if (usePrivateKey) {
        methods.Add(new PrivateKeyAuthenticationMethod(userName, LoadPrivateKey(_Settings.PrivateKey, _Settings.PrivateKeyPassphrase)));
      }

      bool usePassword = (
        _Settings.Authentication == AfsSftpAuthenticationMode.Password ||
        _Settings.Authentication == AfsSftpAuthenticationMode.PrivateKeyAndPassword
      );

      if (usePassword) {
        methods.Add(new PasswordAuthenticationMethod(userName, _Settings.Password));
      }

      if (_Settings.Authentication == AfsSftpAuthenticationMode.KeyboardInteractive) {

        string password = _Settings.Password;
        KeyboardInteractiveAuthenticationMethod keyboardInteractive = new KeyboardInteractiveAuthenticationMethod(userName);
        keyboardInteractive.AuthenticationPrompt += (object sender, AuthenticationPromptEventArgs e) => {
          foreach (AuthenticationPrompt prompt in e.Prompts) {
            prompt.Response = password;
          }
        };
        methods.Add(keyboardInteractive);

      }

      return methods.ToArray();
    }

    /// <summary>
    /// Loads a private key (OpenSSH or PEM format) from its text representation.
    /// </summary>
    public static PrivateKeyFile LoadPrivateKey(string privateKeyText, string passphrase) {

      // keys pasted into a single-line input field may contain literal '\n' sequences
      string normalizedText = privateKeyText.Replace("\\n", "\n").Replace("\r\n", "\n").Trim() + "\n";

      using (MemoryStream keyStream = new MemoryStream(Encoding.ASCII.GetBytes(normalizedText))) {

        if (string.IsNullOrEmpty(passphrase)) {
          return new PrivateKeyFile(keyStream);
        }

        return new PrivateKeyFile(keyStream, passphrase);
      }

    }

    public bool IsConnected {
      get {
        return _Client.IsConnected;
      }
    }

    public AfsRemoteEntry[] ListDirectory(string path) {

      try {

        ISftpFile directory = _Client.Get(path);
        if (!directory.IsDirectory) {
          return null;
        }

      }
      catch (SftpPathNotFoundException) {
        return null;
      }

      List<AfsRemoteEntry> result = new List<AfsRemoteEntry>();

      foreach (ISftpFile file in _Client.ListDirectory(path)) {

        if (file.Name == "." || file.Name == "..") {
          continue;
        }

        bool isDirectory = file.IsDirectory;
        long size = file.Length;
        DateTime lastWriteUtc = file.LastWriteTimeUtc;

        if (file.IsSymbolicLink) {

          try {
            ISftpFile target = _Client.Get(file.FullName);
            isDirectory = target.IsDirectory;
            size = target.Length;
            lastWriteUtc = target.LastWriteTimeUtc;
          }
          catch (SftpPathNotFoundException) {
            continue; // dangling link
          }

        }
        else if (!isDirectory && !file.IsRegularFile) {
          continue; // devices, sockets, pipes, ...
        }

        AfsRemoteEntry entry = new AfsRemoteEntry();
        entry.Name = file.Name;
        entry.IsDirectory = isDirectory;
        entry.Size = Math.Max(0, size);
        entry.LastWriteUtc = DateTime.SpecifyKind(lastWriteUtc, DateTimeKind.Utc);

        result.Add(entry);
      }

      return result.ToArray();
    }

    public Stream OpenRead(string path, long offset) {

      SftpFileStream stream = _Client.OpenRead(path);

      if (offset > 0) {
        stream.Seek(offset, SeekOrigin.Begin);
      }

      return stream;
    }

    public void Upload(Stream content, string path, bool append) {

      if (!append) {
        _Client.UploadFile(content, path, true);
        return;
      }

      using (SftpFileStream target = _Client.Open(path, FileMode.Append, FileAccess.Write)) {
        content.CopyTo(target);
      }

    }

    public void CreateDirectory(string path) {

      _Client.CreateDirectory(path);
    }

    public void DeleteFile(string path) {

      _Client.DeleteFile(path);
    }

    public void DeleteDirectory(string path) {

      _Client.DeleteDirectory(path);
    }

    /// <summary>
    /// Uses the POSIX rename extension (if supported), otherwise the standard rename (which fails if the target exists).
    /// </summary>
    public void Rename(string fromPath, string toPath) {

      _Client.RenameFile(fromPath, toPath, false);
    }

    public string DescribeServer() {

      string serverVersion = _Client.ConnectionInfo.ServerVersion;
      if (string.IsNullOrWhiteSpace(serverVersion)) {
        serverVersion = "SSH server";
      }

      return serverVersion + ", SFTP v" + _Client.ProtocolVersion.ToString();
    }

    public void Dispose() {

      _Client.Dispose();
    }

  }

}
