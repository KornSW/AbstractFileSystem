using Renci.SshNet;
using Renci.SshNet.Common;

namespace System.IO.Abstraction.Ftp {

  /// <summary>
  /// IAfsRepository for SFTP servers (SSH File Transfer Protocol).
  /// </summary>
  public class AfsSftpConnector : AfsRemoteRepositoryBase {

    private string _OriginIdentity;

    /// <summary>
    /// Creates the connector on top of an (externally owned) session pool (see 'CreateSessionPool').
    /// </summary>
    public AfsSftpConnector(AfsRemoteSessionPool pool, AfsSftpConnectionSettings settings, string rootPath) : base(pool, rootPath) {

      if (settings == null) {
        throw new ArgumentNullException(nameof(settings));
      }

      _OriginIdentity = "sftp://" + settings.Host.Trim() + ":" + settings.GetEffectivePort().ToString() + this.RootPath;
    }

    public override string GetOriginIdentity() {
      return _OriginIdentity;
    }

    /// <summary>
    /// Creates a session pool for the given settings (no connection is established until the first access).
    /// </summary>
    public static AfsRemoteSessionPool CreateSessionPool(AfsSftpConnectionSettings settings) {

      if (settings == null) {
        throw new ArgumentNullException(nameof(settings));
      }

      string validationError = settings.Validate();
      if (validationError.Length > 0) {
        throw new ArgumentException(validationError);
      }

      return new AfsRemoteSessionPool(
        () => new AfsSftpFileSession(settings),
        settings.MaxConnections,
        TimeSpan.FromSeconds(settings.TimeoutSeconds * 2)
      );
    }

    /// <summary>
    /// Connects, lists the root path and returns a description of the server (throws on failure).
    /// </summary>
    public static string Test(AfsSftpConnectionSettings settings, string rootPath) {

      string normalizedRoot = NormalizeKey(rootPath);

      using (AfsSftpFileSession session = new AfsSftpFileSession(settings)) {

        AfsRemoteEntry[] entries = session.ListDirectory(normalizedRoot);
        if (entries == null) {
          throw new DirectoryNotFoundException("The directory '" + normalizedRoot + "' does not exist on the server.");
        }

        return session.DescribeServer() + " - '" + normalizedRoot + "' contains " + entries.Length.ToString() + " entries";
      }

    }

    /// <summary>
    /// Connects to an SSH server WITHOUT authenticating and returns its host key fingerprint ('SHA256:...').
    /// The result has to be confirmed by the user (out-of-band) before it is stored as 'HostKeyFingerprint'.
    /// </summary>
    public static string ProbeHostKey(string host, int port, int timeoutSeconds) {

      if (string.IsNullOrWhiteSpace(host)) {
        throw new ArgumentException("The host is required.");
      }

      if (port <= 0) {
        port = 22;
      }

      if (timeoutSeconds <= 0) {
        timeoutSeconds = 15;
      }

      string fingerprint = string.Empty;

      // a dummy authentication is never reached, because the host key is rejected
      ConnectionInfo connectionInfo = new ConnectionInfo(
        host.Trim(), port, "afs-host-key-probe", new PasswordAuthenticationMethod("afs-host-key-probe", string.Empty)
      );
      connectionInfo.Timeout = TimeSpan.FromSeconds(timeoutSeconds);

      using (SshClient client = new SshClient(connectionInfo)) {

        client.HostKeyReceived += (object sender, HostKeyEventArgs e) => {
          fingerprint = AfsSftpConnectionSettings.NormalizeFingerprint(e.FingerPrintSHA256);
          e.CanTrust = false;
        };

        try {
          client.Connect();
        }
        catch (SshConnectionException) when (fingerprint.Length > 0) {
          // expected: the host key was intentionally rejected
        }

      }

      if (fingerprint.Length == 0) {
        throw new IOException("The SSH server did not present a host key.");
      }

      return fingerprint;
    }

  }

}
