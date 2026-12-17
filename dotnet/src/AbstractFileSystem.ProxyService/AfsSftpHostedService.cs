using Microsoft.AspNetCore.DataProtection;
using Microsoft.DevTunnels.Ssh.Algorithms;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Security.AccessTokenHandling;
using System.IO.Abstraction.Explorer;
using System.IO.Abstraction.Explorer.Security;
using System.IO.Abstraction.Explorer.Ssh;
using System.Threading;
using System.Threading.Tasks;

namespace System.IO.Abstraction.ProxyService {

  /// <summary>
  /// Runs the SSH server (SFTP subsystem + SCP) within the lifetime of the ASP.NET Core host,
  /// so that it is started / stopped together with the UJMW endpoints (console, IIS-less self hosting
  /// or Windows service). It uses the same mount tree store and the same provider registry
  /// (incl. the OneDrive / FTP / SFTP / Git connections) as the UJMW endpoints, so changes made
  /// via the backend administration are effective for new SSH logins immediately.
  /// </summary>
  public class AfsSftpHostedService : IHostedService, IDisposable {

    private AfsSshServiceSettings _Settings;
    private AfsClientAllowList _AllowList;
    private IDataProtectionProvider _DataProtectionProvider;
    private string _SecretStoreDirectory;
    private AfsSshProfileFileSystemFactory _FileSystemFactory;
    private ILogger _Logger;
    private AfsSshServer _Server = null;

    /// <summary>
    /// Creates the hosted service.
    /// </summary>
    /// <param name="settings">The SSH settings (section 'AfsExplorer:SshService').</param>
    /// <param name="allowList">The effective IP allowlist of the SSH endpoint.</param>
    /// <param name="dataProtectionProvider">Protects the host key.</param>
    /// <param name="secretStoreDirectory">The directory of the default host key file.</param>
    /// <param name="fileSystemFactory">Creates the (jailed) virtual file system for an authenticated login.</param>
    /// <param name="logger">The logger.</param>
    public AfsSftpHostedService(
      AfsSshServiceSettings settings,
      AfsClientAllowList allowList,
      IDataProtectionProvider dataProtectionProvider,
      string secretStoreDirectory,
      AfsSshProfileFileSystemFactory fileSystemFactory,
      ILogger logger
    ) {

      _Settings = settings;
      _AllowList = allowList;
      _DataProtectionProvider = dataProtectionProvider;
      _SecretStoreDirectory = secretStoreDirectory;
      _FileSystemFactory = fileSystemFactory;
      _Logger = logger;

    }

    /// <summary>
    /// The SSH server (null before the start / after the stop).
    /// </summary>
    public AfsSshServer Server {
      get {
        return _Server;
      }
    }

    /// <summary>
    /// Loads (or creates) the host key and starts listening. Failures are not swallowed:
    /// a configured but non-functional SSH endpoint must stop the host (fail closed / visible).
    /// </summary>
    public Task StartAsync(CancellationToken cancellationToken) {

      string hostKeyFile = _Settings.HostKeyFile;
      if (string.IsNullOrWhiteSpace(hostKeyFile)) {
        hostKeyFile = Path.Combine(_SecretStoreDirectory, "ssh_host_ecdsa_key");
      }
      hostKeyFile = Environment.ExpandEnvironmentVariables(hostKeyFile);

      IKeyPair hostKey = AfsSshHostKeyStore.LoadOrCreate(hostKeyFile, _DataProtectionProvider);
      _Logger.LogInformation(
        "SSH host key {Algorithm} {Fingerprint}", hostKey.KeyAlgorithmName, AfsSshHostKeyStore.GetFingerprint(hostKey)
      );

      IAccessTokenIntrospector bearerIntrospector = null;
      if (_Settings.AllowBearerLogin) {
        bearerIntrospector = AfsBackendAdministrationIntrospection.CreateFromConfig(_Settings.TokenValidation);
        if (bearerIntrospector == null) {
          _Logger.LogWarning(
            "The SSH 'bearer' login is disabled, because no token validation " +
            "('AfsExplorer:SshService:TokenValidation' with a validating ValidationMode) is configured."
          );
        }
      }

      if (!_AllowList.IsUnrestricted) {
        _Logger.LogInformation("SSH: only the following clients are allowed: {AllowedClients}", _AllowList.Definition);
      }

      AfsSshAuthenticator authenticator = new AfsSshAuthenticator(_Settings, bearerIntrospector);

      AfsSshServer server = new AfsSshServer(_Settings, _AllowList, authenticator, hostKey, _FileSystemFactory.Create);
      try {
        server.Start();
      }
      catch (Exception ex) {
        _Logger.LogError(ex, "The SSH server could not be started on {Address}:{Port}.", _Settings.ListenAddress, _Settings.Port);
        server.Dispose();
        throw;
      }

      _Server = server;
      _Logger.LogInformation("SSH: listening on {Address}:{Port} (SFTP + SCP).", _Settings.ListenAddress, server.LocalPort);

      return Task.CompletedTask;
    }

    /// <summary>
    /// Stops listening and closes all SSH sessions.
    /// </summary>
    public Task StopAsync(CancellationToken cancellationToken) {

      this.Dispose();

      return Task.CompletedTask;
    }

    /// <summary>
    /// Disposes the SSH server (idempotent).
    /// </summary>
    public void Dispose() {

      AfsSshServer server = _Server;
      _Server = null;

      if (server != null) {
        _Logger.LogInformation("SSH: stopping...");
        server.Dispose();
      }

    }

  }

}
