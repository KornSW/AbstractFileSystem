
namespace System.IO.Abstraction.Ftp {

  /// <summary>
  /// IAfsRepository for FTP and FTPS (explicit/implicit) servers.
  /// </summary>
  public class AfsFtpConnector : AfsRemoteRepositoryBase {

    private string _OriginIdentity;

    /// <summary>
    /// Creates the connector on top of an (externally owned) session pool (see 'CreateSessionPool').
    /// </summary>
    public AfsFtpConnector(AfsRemoteSessionPool pool, AfsFtpConnectionSettings settings, string rootPath) : base(pool, rootPath) {

      if (settings == null) {
        throw new ArgumentNullException(nameof(settings));
      }

      string scheme = "ftp";
      if (settings.Encryption != AfsFtpEncryptionMode.None) {
        scheme = "ftps";
      }

      _OriginIdentity = scheme + "://" + settings.Host.Trim() + ":" + settings.GetEffectivePort().ToString() + this.RootPath;
    }

    public override string GetOriginIdentity() {
      return _OriginIdentity;
    }

    /// <summary>
    /// Creates a session pool for the given settings (no connection is established until the first access).
    /// </summary>
    public static AfsRemoteSessionPool CreateSessionPool(AfsFtpConnectionSettings settings) {

      if (settings == null) {
        throw new ArgumentNullException(nameof(settings));
      }

      string validationError = settings.Validate();
      if (validationError.Length > 0) {
        throw new ArgumentException(validationError);
      }

      return new AfsRemoteSessionPool(
        () => new AfsFtpFileSession(settings),
        settings.MaxConnections,
        TimeSpan.FromSeconds(settings.TimeoutSeconds * 2)
      );
    }

    /// <summary>
    /// Connects, lists the root path and returns a description of the server (throws on failure).
    /// </summary>
    public static string Test(AfsFtpConnectionSettings settings, string rootPath) {

      string normalizedRoot = NormalizeKey(rootPath);

      using (AfsFtpFileSession session = new AfsFtpFileSession(settings)) {

        AfsRemoteEntry[] entries = session.ListDirectory(normalizedRoot);
        if (entries == null) {
          throw new DirectoryNotFoundException("The directory '" + normalizedRoot + "' does not exist on the server.");
        }

        return session.DescribeServer() + " - '" + normalizedRoot + "' contains " + entries.Length.ToString() + " entries";
      }

    }

  }

}
