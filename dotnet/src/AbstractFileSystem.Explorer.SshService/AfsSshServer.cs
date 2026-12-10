using Microsoft.DevTunnels.Ssh;
using Microsoft.DevTunnels.Ssh.Algorithms;
using Microsoft.DevTunnels.Ssh.Events;
using Microsoft.DevTunnels.Ssh.Messages;
using System.Diagnostics;
using System.IO.Abstraction.Explorer.Security;
using System.IO.Abstraction.Explorer.Sftp;
using System.IO.Abstraction.Explorer.Ssh;
using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;

namespace System.IO.Abstraction.Explorer.SshService {

  /// <summary>
  /// The internet-facing SSH server: accepts TCP connections, applies the IP allowlist, bans and session limits
  /// BEFORE the SSH handshake and publishes the mount tree of the authenticated profile via the SFTP subsystem
  /// and SCP ('scp -t/-f' only). There is no shell, no other exec command and no forwarding.
  /// </summary>
  public class AfsSshServer : IDisposable {

    private static readonly TimeSpan _WatchdogInterval = TimeSpan.FromSeconds(5);

    private AfsSshServiceSettings _Settings;
    private AfsClientAllowList _AllowList;
    private AfsSshAuthenticator _Authenticator;
    private AfsSshConnectionGuard _Guard;
    private IKeyPair _HostKey;
    private Func<AfsSshLoginResult, AfsSftpFileSystem> _FileSystemFactory;
    private SshSessionConfiguration _SessionConfiguration;
    private TraceSource _Trace = new TraceSource("AFS-Explorer.SshService", SourceLevels.Warning);

    private TcpListener _Listener = null;
    private Thread _AcceptThread = null;
    private Timer _Watchdog = null;
    private object _SyncRoot = new object();
    private Collections.Generic.List<AfsSshConnection> _Connections = new Collections.Generic.List<AfsSshConnection>();
    private bool _IsStopping = false;

    /// <summary>
    /// Creates the server.
    /// </summary>
    /// <param name="settings">The SSH service settings.</param>
    /// <param name="allowList">The effective IP allowlist.</param>
    /// <param name="authenticator">Validates the logins.</param>
    /// <param name="hostKey">The host key (incl. private key).</param>
    /// <param name="fileSystemFactory">Creates the (jailed) virtual file system for an authenticated login.</param>
    public AfsSshServer(
      AfsSshServiceSettings settings,
      AfsClientAllowList allowList,
      AfsSshAuthenticator authenticator,
      IKeyPair hostKey,
      Func<AfsSshLoginResult, AfsSftpFileSystem> fileSystemFactory
    ) {

      _Settings = settings;
      _AllowList = allowList;
      _Authenticator = authenticator;
      _HostKey = hostKey;
      _FileSystemFactory = fileSystemFactory;
      _Guard = new AfsSshConnectionGuard(settings);
      _SessionConfiguration = CreateSecureConfiguration(settings);

    }

    /// <summary>
    /// The TCP port, which is used (relevant, if port 0 has been configured).
    /// </summary>
    public int LocalPort {
      get {
        return ((IPEndPoint)_Listener.LocalEndpoint).Port;
      }
    }

    public AfsSshConnectionGuard Guard {
      get {
        return _Guard;
      }
    }

    /// <summary>
    /// Only modern algorithms (no CBC, no SHA-1, no 'ssh-rsa'), only password/public key authentication.
    /// </summary>
    public static SshSessionConfiguration CreateSecureConfiguration(AfsSshServiceSettings settings) {

      SshSessionConfiguration config = new SshSessionConfiguration(true, false, false);

      config.KeyExchangeAlgorithms.Clear();
      config.KeyExchangeAlgorithms.Add(SshAlgorithms.KeyExchange.EcdhNistp384);
      config.KeyExchangeAlgorithms.Add(SshAlgorithms.KeyExchange.EcdhNistp256);
      config.KeyExchangeAlgorithms.Add(SshAlgorithms.KeyExchange.DHGroup16Sha512);

      config.PublicKeyAlgorithms.Clear();
      config.PublicKeyAlgorithms.Add(SshAlgorithms.PublicKey.ECDsaSha2Nistp256);
      config.PublicKeyAlgorithms.Add(SshAlgorithms.PublicKey.ECDsaSha2Nistp384);
      config.PublicKeyAlgorithms.Add(SshAlgorithms.PublicKey.ECDsaSha2Nistp521);
      config.PublicKeyAlgorithms.Add(SshAlgorithms.PublicKey.RsaWithSha512);
      config.PublicKeyAlgorithms.Add(SshAlgorithms.PublicKey.RsaWithSha256);

      config.EncryptionAlgorithms.Clear();
      config.EncryptionAlgorithms.Add(SshAlgorithms.Encryption.Aes256Gcm);
      config.EncryptionAlgorithms.Add(SshAlgorithms.Encryption.Aes256Ctr);

      config.HmacAlgorithms.Clear();
      config.HmacAlgorithms.Add(SshAlgorithms.Hmac.HmacSha512Etm);
      config.HmacAlgorithms.Add(SshAlgorithms.Hmac.HmacSha256Etm);

      config.AuthenticationMethods.Clear();
      config.AuthenticationMethods.Add(AuthenticationMethods.PublicKey);
      config.AuthenticationMethods.Add(AuthenticationMethods.Password);

      config.MaxClientAuthenticationAttempts = Math.Max(1, settings.MaxAuthAttempts);

      return config;
    }

    #region " Accept Loop "

    /// <summary>
    /// Starts listening (non blocking).
    /// </summary>
    public void Start() {

      IPAddress listenAddress = IPAddress.Any;
      if (!string.IsNullOrWhiteSpace(_Settings.ListenAddress)) {
        listenAddress = IPAddress.Parse(_Settings.ListenAddress.Trim());
      }

      _Listener = new TcpListener(listenAddress, _Settings.Port);
      _Listener.Start();

      _AcceptThread = new Thread(this.AcceptLoop);
      _AcceptThread.IsBackground = true;
      _AcceptThread.Name = "AFS SSH accept loop";
      _AcceptThread.Start();

      _Watchdog = new Timer((object state) => this.CheckTimeouts(), null, _WatchdogInterval, _WatchdogInterval);

    }

    /// <summary>
    /// Stops listening and closes all sessions.
    /// </summary>
    public void Stop() {

      _IsStopping = true;

      if (_Watchdog != null) {
        _Watchdog.Dispose();
        _Watchdog = null;
      }

      if (_Listener != null) {
        _Listener.Stop();
      }

      AfsSshConnection[] connections;
      lock (_SyncRoot) {
        connections = _Connections.ToArray();
      }

      foreach (AfsSshConnection connection in connections) {
        connection.Close(SshDisconnectReason.ByApplication, "The server is shutting down.");
      }

    }

    public void Dispose() {
      this.Stop();
    }

    private void AcceptLoop() {

      while (!_IsStopping) {

        TcpClient client;
        try {
          client = _Listener.AcceptTcpClient();
        }
        catch (SocketException) {

          if (_IsStopping) {
            return;
          }

          continue;
        }
        catch (ObjectDisposedException) {
          return;
        }

        try {
          this.HandleNewClient(client);
        }
        catch (Exception ex) {
          Console.Error.WriteLine("AFS-Explorer.SshService: a connection could not be initialized: " + ex.Message);
          client.Dispose();
        }

      }

    }

    private void HandleNewClient(TcpClient client) {

      IPAddress remoteAddress = ((IPEndPoint)client.Client.RemoteEndPoint).Address;
      if (remoteAddress.IsIPv4MappedToIPv6) {
        remoteAddress = remoteAddress.MapToIPv4();
      }
      string clientIp = remoteAddress.ToString();

      // S4: the allowlist (and bans/limits) are checked BEFORE the SSH handshake -> no banner for rejected clients
      if (!_AllowList.IsAllowed(remoteAddress)) {
        client.Dispose();
        return;
      }

      string rejectReason;
      if (!_Guard.TryAcquireConnection(clientIp, out rejectReason)) {
        client.Dispose();
        return;
      }

      client.NoDelay = true;

      AfsSshConnection connection = new AfsSshConnection(this, client, clientIp);
      lock (_SyncRoot) {
        _Connections.Add(connection);
      }

      connection.Start();

    }

    internal void OnConnectionClosed(AfsSshConnection connection) {

      lock (_SyncRoot) {
        _Connections.Remove(connection);
      }

      _Guard.ReleaseConnection(connection.ClientIp);

    }

    private void CheckTimeouts() {

      AfsSshConnection[] connections;
      lock (_SyncRoot) {
        connections = _Connections.ToArray();
      }

      DateTime now = DateTime.UtcNow;

      foreach (AfsSshConnection connection in connections) {
        connection.CheckTimeouts(now, _Settings);
      }

    }

    #endregion

    #region " Connection "

    /// <summary>
    /// One TCP connection incl. its SSH session.
    /// </summary>
    internal class AfsSshConnection {

      private AfsSshServer _Server;
      private TcpClient _Client;
      private string _ClientIp;
      private SshServerSession _Session;
      private DateTime _ConnectedUtc = DateTime.UtcNow;
      private long _LastActivityTicks = DateTime.UtcNow.Ticks;
      private AfsSshLoginResult _PendingLogin = null;
      private AfsSshLoginResult _Login = null;
      private int _IsClosed = 0;

      public AfsSshConnection(AfsSshServer server, TcpClient client, string clientIp) {
        _Server = server;
        _Client = client;
        _ClientIp = clientIp;
      }

      public string ClientIp {
        get {
          return _ClientIp;
        }
      }

      public void Start() {

        _Session = new SshServerSession(_Server._SessionConfiguration, _Server._Trace);
        _Session.Credentials = new SshServerCredentials(new IKeyPair[] { _Server._HostKey });

        _Session.Authenticating += this.OnAuthenticating;
        _Session.ClientAuthenticated += this.OnClientAuthenticated;
        _Session.ChannelOpening += this.OnChannelOpening;
        _Session.Request += this.OnSessionRequest;
        _Session.Closed += (object sender, SshSessionClosedEventArgs e) => this.Cleanup();

        Task connectTask = _Session.ConnectAsync(_Client.GetStream(), CancellationToken.None);
        connectTask.ContinueWith(
          (Task t) => {
            if (t.IsFaulted || t.IsCanceled) {
              this.Close(SshDisconnectReason.ProtocolError, "The handshake failed.");
            }
          },
          TaskScheduler.Default
        );

      }

      #region " Authentication "

      private void OnAuthenticating(object sender, SshAuthenticatingEventArgs e) {

        if (e.AuthenticationType == SshAuthenticationType.ClientPassword) {

          AfsSshLoginResult login = _Server._Authenticator.AuthenticatePassword(e.Username, e.Password);
          e.AuthenticationTask = this.CompleteAuthentication(login, true);

          return;
        }

        if (e.AuthenticationType == SshAuthenticationType.ClientPublicKeyQuery || e.AuthenticationType == SshAuthenticationType.ClientPublicKey) {

          byte[] blob = null;
          if (e.PublicKey != null) {
            blob = e.PublicKey.GetPublicKeyBytes(e.PublicKey.KeyAlgorithmName).ToArray();
          }

          AfsSshLoginResult login = _Server._Authenticator.AuthenticatePublicKey(e.Username, blob);

          // a key query is no real login attempt (the client asks, which keys are acceptable)
          bool isRealAttempt = (e.AuthenticationType == SshAuthenticationType.ClientPublicKey);
          e.AuthenticationTask = this.CompleteAuthentication(login, isRealAttempt);

          return;
        }

        // 'none', host based and keyboard interactive logins are not supported
        e.AuthenticationTask = Task.FromResult<ClaimsPrincipal>(null);

      }

      private Task<ClaimsPrincipal> CompleteAuthentication(AfsSshLoginResult login, bool isRealAttempt) {

        if (login != null) {

          if (isRealAttempt) {
            _PendingLogin = login;
            _Server._Guard.RegisterSuccess(_ClientIp);
          }

          ClaimsIdentity identity = new ClaimsIdentity(new Claim[] { new Claim(ClaimTypes.Name, login.UserName) }, "ssh");

          return Task.FromResult(new ClaimsPrincipal(identity));
        }

        if (!isRealAttempt) {
          return Task.FromResult<ClaimsPrincipal>(null);
        }

        // S5: exponential back-off per IP (and temporary ban after too many failures)
        TimeSpan delay = _Server._Guard.RegisterFailure(_ClientIp);
        Console.WriteLine("AFS-Explorer.SshService: login failed from " + _ClientIp + ".");

        if (_Server._Guard.IsBanned(_ClientIp)) {
          Console.WriteLine("AFS-Explorer.SshService: the client " + _ClientIp + " has been banned temporarily.");
          this.Close(SshDisconnectReason.NoMoreAuthMethodsAvailable, "Too many failed logins.");
        }

        return Task.Delay(delay).ContinueWith((Task t) => (ClaimsPrincipal)null, TaskScheduler.Default);
      }

      private void OnClientAuthenticated(object sender, EventArgs e) {

        _Login = _PendingLogin;
        this.Touch();

        if (_Login != null) {
          Console.WriteLine("AFS-Explorer.SshService: '" + _Login.UserName + "' logged in from " + _ClientIp + " (profile '" + _Login.ProfileId + "').");
        }

      }

      #endregion

      #region " Channels and Requests "

      private void OnSessionRequest(object sender, SshRequestEventArgs<SessionRequestMessage> e) {

        // S1: no port forwarding or other global requests
        e.IsAuthorized = false;

      }

      private void OnChannelOpening(object sender, SshChannelOpeningEventArgs e) {

        if (_Login == null || !string.Equals(e.Request.ChannelType, "session", StringComparison.Ordinal)) {
          e.FailureReason = SshChannelOpenFailureReason.AdministrativelyProhibited;
          e.FailureDescription = "Only session channels are supported.";
          return;
        }

        SshChannel channel = e.Channel;
        int started = 0;

        channel.Request += (object s, SshRequestEventArgs<ChannelRequestMessage> requestArgs) => {
          this.OnChannelRequest(channel, requestArgs, ref started);
        };

        this.Touch();

      }

      private void OnChannelRequest(SshChannel channel, SshRequestEventArgs<ChannelRequestMessage> e, ref int started) {

        this.Touch();

        string requestType = e.RequestType;

        if (requestType == "subsystem") {

          AfsSubsystemRequestMessage subsystemRequest = e.Request.ConvertTo<AfsSubsystemRequestMessage>(false);
          if (!string.Equals(subsystemRequest.SubsystemName, "sftp", StringComparison.Ordinal)) {
            e.IsAuthorized = false;
            return;
          }

          if (Interlocked.Exchange(ref started, 1) == 1) {
            e.IsAuthorized = false;
            return;
          }

          Stream stream = new AfsActivityTrackingStream(new SshStream(channel), this.Touch);
          e.IsAuthorized = true;
          Task.Run(() => this.RunSftp(channel, stream));

          return;
        }

        if (requestType == ChannelRequestTypes.Command) {

          CommandRequestMessage commandRequest = e.Request.ConvertTo<CommandRequestMessage>(false);
          AfsScpCommand scpCommand = AfsScpCommand.TryParse(commandRequest.Command);

          // S1: only 'scp -t/-f' is accepted, it is never passed to an OS shell
          if (scpCommand == null) {
            Console.WriteLine("AFS-Explorer.SshService: rejected exec request from " + _ClientIp + ".");
            e.IsAuthorized = false;
            return;
          }

          if (Interlocked.Exchange(ref started, 1) == 1) {
            e.IsAuthorized = false;
            return;
          }

          Stream stream = new AfsActivityTrackingStream(new SshStream(channel), this.Touch);
          e.IsAuthorized = true;
          Task.Run(() => this.RunScp(channel, stream, scpCommand));

          return;
        }

        // shell, pty, x11, agent forwarding, env, ... are not supported
        e.IsAuthorized = false;

      }

      private void RunSftp(SshChannel channel, Stream stream) {

        uint exitStatus = 0;

        try {

          AfsSftpFileSystem fileSystem = _Server._FileSystemFactory.Invoke(_Login);
          AfsSftpServer sftpServer = new AfsSftpServer(fileSystem);
          sftpServer.Run(stream, stream);

        }
        catch (Exception ex) {
          exitStatus = 1;
          Console.Error.WriteLine("AFS-Explorer.SshService: SFTP session of '" + _Login.UserName + "' ended with an error: " + ex.Message);
        }

        this.CloseChannel(channel, exitStatus);

      }

      private void RunScp(SshChannel channel, Stream stream, AfsScpCommand command) {

        uint exitStatus = 1;

        try {

          AfsSftpFileSystem fileSystem = _Server._FileSystemFactory.Invoke(_Login);
          AfsScpServer scpServer = new AfsScpServer(fileSystem, command);
          exitStatus = (uint)scpServer.Run(stream, stream);

        }
        catch (Exception ex) {
          Console.Error.WriteLine("AFS-Explorer.SshService: SCP transfer of '" + _Login.UserName + "' failed: " + ex.Message);
        }

        this.CloseChannel(channel, exitStatus);

      }

      private void CloseChannel(SshChannel channel, uint exitStatus) {

        try {
          channel.CloseAsync(exitStatus, CancellationToken.None).Wait(TimeSpan.FromSeconds(10));
        }
        catch (Exception) {
          // the channel or session is already closed
        }

      }

      #endregion

      #region " Timeouts and Cleanup "

      private void Touch() {
        Interlocked.Exchange(ref _LastActivityTicks, DateTime.UtcNow.Ticks);
      }

      /// <summary>
      /// Closes the connection, if the login grace time, the idle timeout or the token lifetime is exceeded.
      /// </summary>
      public void CheckTimeouts(DateTime nowUtc, AfsSshServiceSettings settings) {

        if (_Login == null) {

          if (settings.LoginGraceSeconds > 0 && nowUtc - _ConnectedUtc > TimeSpan.FromSeconds(settings.LoginGraceSeconds)) {
            this.Close(SshDisconnectReason.ByApplication, "Login grace time exceeded.");
          }

          return;
        }

        if (nowUtc >= _Login.ExpiresUtc) {
          this.Close(SshDisconnectReason.ByApplication, "The access token has expired.");
          return;
        }

        DateTime lastActivity = new DateTime(Interlocked.Read(ref _LastActivityTicks), DateTimeKind.Utc);
        if (settings.IdleTimeoutSeconds > 0 && nowUtc - lastActivity > TimeSpan.FromSeconds(settings.IdleTimeoutSeconds)) {
          this.Close(SshDisconnectReason.ByApplication, "Idle timeout.");
        }

      }

      public void Close(SshDisconnectReason reason, string message) {

        if (_Session != null) {

          try {
            _Session.CloseAsync(reason, message).Wait(TimeSpan.FromSeconds(5));
          }
          catch (Exception) {
            // the transport is already broken
          }

        }

        this.Cleanup();

      }

      private void Cleanup() {

        if (Interlocked.Exchange(ref _IsClosed, 1) == 1) {
          return;
        }

        if (_Session != null) {
          _Session.Dispose();
        }

        _Client.Dispose();
        _Server.OnConnectionClosed(this);

      }

      #endregion

    }

    #endregion

  }

}
