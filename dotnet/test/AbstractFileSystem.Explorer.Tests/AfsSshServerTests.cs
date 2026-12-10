using Microsoft.DevTunnels.Ssh;
using Microsoft.DevTunnels.Ssh.Algorithms;
using Microsoft.DevTunnels.Ssh.Events;
using Microsoft.DevTunnels.Ssh.Messages;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.IO.Abstraction.Explorer.Security;
using System.IO.Abstraction.Explorer.Sftp;
using System.IO.Abstraction.Explorer.Ssh;
using System.IO.Abstraction.Explorer.SshService;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// End-to-end tests of the SSH service: real TCP connection, SSH handshake, login, SFTP subsystem and SCP.
  /// </summary>
  [TestClass]
  public class AfsSshServerTests {

    private const string _UserName = "backup";
    private const string _Password = "S3cret!";

    private string _TempRoot;
    private string _DirA;
    private AfsSshServer _Server;

    [TestInitialize]
    public void Setup() {

      _TempRoot = Path.Combine(Path.GetTempPath(), "AfsSshTests", Guid.NewGuid().ToString("N"));
      _DirA = Path.Combine(_TempRoot, "A");
      Directory.CreateDirectory(_DirA);
      File.WriteAllText(Path.Combine(_DirA, "hello.txt"), "Hello World");

    }

    [TestCleanup]
    public void Cleanup() {

      if (_Server != null) {
        _Server.Stop();
      }

      if (Directory.Exists(_TempRoot)) {
        Directory.Delete(_TempRoot, true);
      }

    }

    private void StartServer(string allowedClients) {

      AfsSshUserDefinition user = new AfsSshUserDefinition();
      user.UserName = _UserName;
      user.PasswordHash = AfsPasswordHash.CreateSha256(_Password);

      AfsSshServiceSettings settings = new AfsSshServiceSettings();
      settings.ListenAddress = "127.0.0.1";
      settings.Port = 0;
      settings.Users = new AfsSshUserDefinition[] { user };

      IKeyPair hostKey = new Microsoft.DevTunnels.Ssh.Algorithms.ECDsa.KeyPair(
        global::System.Security.Cryptography.ECDsa.Create(global::System.Security.Cryptography.ECCurve.NamedCurves.nistP256)
      );

      string dirA = _DirA;

      _Server = new AfsSshServer(
        settings,
        AfsClientAllowList.Parse(allowedClients),
        new AfsSshAuthenticator(settings, null),
        hostKey,
        (AfsSshLoginResult login) => CreateFileSystem(dirA)
      );

      _Server.Start();

    }

    private static AfsSftpFileSystem CreateFileSystem(string dirA) {

      AfsMountPointDefinition mountPoint = new AfsMountPointDefinition();
      mountPoint.MountPath = "/Data";
      mountPoint.ProviderType = AfsLocalRepositoryProviderFactory.ProviderTypeName;
      mountPoint.Settings = new Dictionary<string, string>();
      mountPoint.Settings[AfsLocalRepositoryProviderFactory.RootDirectorySetting] = dirA;

      AfsRepositoryProviderRegistry registry = new AfsRepositoryProviderRegistry();
      registry.Register(new AfsLocalRepositoryProviderFactory(new string[0]));

      AfsInMemoryMountTreeStore store = new AfsInMemoryMountTreeStore();
      store.SaveMountPoints("default", new AfsMountPointDefinition[] { mountPoint });

      AfsExplorerService explorer = new AfsExplorerService(
        new AfsExplorerSessionManager(store, new AfsFixedProfileContext("default"), registry, null),
        new AfsExplorerApplicationHost("Test", "Test", false),
        new AfsGenericShellConvenienceProvider()
      );

      return new AfsSftpFileSystem(explorer);
    }

    #region " Client Helpers "

    private SshClientSession Connect() {

      TcpClient tcpClient = new TcpClient();
      tcpClient.Connect("127.0.0.1", _Server.LocalPort);

      SshClientSession session = new SshClientSession(AfsSshServer.CreateSecureConfiguration(new AfsSshServiceSettings()), new global::System.Diagnostics.TraceSource("AfsSshTestClient", global::System.Diagnostics.SourceLevels.Warning));
      session.Authenticating += (object sender, SshAuthenticatingEventArgs e) => {
        // the host key is accepted within the tests
        e.AuthenticationTask = Task.FromResult(new ClaimsPrincipal());
      };

      session.ConnectAsync(tcpClient.GetStream(), CancellationToken.None).GetAwaiter().GetResult();

      return session;
    }

    private SshClientSession ConnectAndLogin(string password) {

      SshClientSession session = this.Connect();

      bool authenticated = session.AuthenticateAsync(new SshClientCredentials(_UserName, password), CancellationToken.None).GetAwaiter().GetResult();
      Assert.IsTrue(authenticated, "login failed");

      return session;
    }

    private static SshChannel OpenChannelWithRequest(SshClientSession session, ChannelRequestMessage request, out bool accepted) {

      SshChannel channel = session.OpenChannelAsync("session", CancellationToken.None).GetAwaiter().GetResult();
      request.WantReply = true;
      accepted = channel.RequestAsync(request, CancellationToken.None).GetAwaiter().GetResult();

      return channel;
    }

    private static byte[] SftpRequest(Stream stream, AfsSftpPacketWriter writer) {

      AfsSftpServer.WritePacket(stream, writer.ToArray());

      return AfsSftpServer.ReadPacket(stream);
    }

    #endregion

    [TestMethod]
    public void SftpSubsystem_ListsAndReadsVirtualTree() {

      this.StartServer("");

      using (SshClientSession session = this.ConnectAndLogin(_Password)) {

        AfsSubsystemRequestMessage request = new AfsSubsystemRequestMessage();
        request.RequestType = "subsystem";
        request.SubsystemName = "sftp";

        bool accepted;
        SshChannel channel = OpenChannelWithRequest(session, request, out accepted);
        Assert.IsTrue(accepted);

        using (SshStream stream = new SshStream(channel)) {

          AfsSftpPacketWriter init = new AfsSftpPacketWriter();
          init.WriteByte(AfsSftpConstants.SSH_FXP_INIT);
          init.WriteUInt32(3);
          byte[] version = SftpRequest(stream, init);
          Assert.AreEqual(AfsSftpConstants.SSH_FXP_VERSION, version[0]);

          AfsSftpPacketWriter stat = new AfsSftpPacketWriter();
          stat.WriteByte(AfsSftpConstants.SSH_FXP_STAT);
          stat.WriteUInt32(1);
          stat.WriteString("/Data/hello.txt");
          AfsSftpPacketReader statReader = new AfsSftpPacketReader(SftpRequest(stream, stat));
          Assert.AreEqual(AfsSftpConstants.SSH_FXP_ATTRS, statReader.ReadByte());
          Assert.AreEqual(1u, statReader.ReadUInt32());
          Assert.AreEqual(11ul, statReader.ReadAttributes().Size);

          // the path jail keeps '..' inside the virtual tree
          AfsSftpPacketWriter realPath = new AfsSftpPacketWriter();
          realPath.WriteByte(AfsSftpConstants.SSH_FXP_REALPATH);
          realPath.WriteUInt32(2);
          realPath.WriteString("/../../Windows");
          AfsSftpPacketReader realPathReader = new AfsSftpPacketReader(SftpRequest(stream, realPath));
          Assert.AreEqual(AfsSftpConstants.SSH_FXP_NAME, realPathReader.ReadByte());
          Assert.AreEqual(2u, realPathReader.ReadUInt32());
          Assert.AreEqual(1u, realPathReader.ReadUInt32());
          Assert.AreEqual("/Windows", realPathReader.ReadString());

        }

      }

    }

    [TestMethod]
    public void ScpSink_UploadsFile() {

      this.StartServer("");

      using (SshClientSession session = this.ConnectAndLogin(_Password)) {

        bool accepted;
        SshChannel channel = OpenChannelWithRequest(session, new CommandRequestMessage("scp -t /Data/upload.txt"), out accepted);
        Assert.IsTrue(accepted);

        using (SshStream stream = new SshStream(channel)) {

          Assert.AreEqual(0, stream.ReadByte());

          byte[] content = Encoding.UTF8.GetBytes("uploaded");
          byte[] header = Encoding.UTF8.GetBytes("C0644 " + content.Length + " upload.txt\n");
          stream.Write(header, 0, header.Length);
          Assert.AreEqual(0, stream.ReadByte());

          stream.Write(content, 0, content.Length);
          stream.WriteByte(0);
          stream.Flush();
          Assert.AreEqual(0, stream.ReadByte());

        }

      }

      Assert.AreEqual("uploaded", File.ReadAllText(Path.Combine(_DirA, "upload.txt")));

    }

    [TestMethod]
    public void ScpSource_DownloadsFile() {

      this.StartServer("");

      using (SshClientSession session = this.ConnectAndLogin(_Password)) {

        bool accepted;
        SshChannel channel = OpenChannelWithRequest(session, new CommandRequestMessage("scp -f /Data/hello.txt"), out accepted);
        Assert.IsTrue(accepted);

        using (SshStream stream = new SshStream(channel)) {

          stream.WriteByte(0);
          stream.Flush();

          StringBuilder header = new StringBuilder();
          int b;
          while ((b = stream.ReadByte()) != '\n') {
            Assert.IsTrue(b >= 0);
            header.Append((char)b);
          }
          Assert.AreEqual("C0644 11 hello.txt", header.ToString());

          stream.WriteByte(0);
          stream.Flush();

          byte[] content = new byte[11];
          int total = 0;
          while (total < content.Length) {
            int read = stream.Read(content, total, content.Length - total);
            Assert.IsTrue(read > 0);
            total += read;
          }
          Assert.AreEqual("Hello World", Encoding.UTF8.GetString(content));
          Assert.AreEqual(0, stream.ReadByte());

        }

      }

    }

    [TestMethod]
    public void ShellAndOtherExecCommands_AreRejected() {

      this.StartServer("");

      using (SshClientSession session = this.ConnectAndLogin(_Password)) {

        bool accepted;

        ChannelRequestMessage shellRequest = new ChannelRequestMessage();
        shellRequest.RequestType = ChannelRequestTypes.Shell;
        OpenChannelWithRequest(session, shellRequest, out accepted);
        Assert.IsFalse(accepted);

        OpenChannelWithRequest(session, new CommandRequestMessage("cmd.exe /c dir"), out accepted);
        Assert.IsFalse(accepted);

        OpenChannelWithRequest(session, new CommandRequestMessage("scp -t /Data/x; rm -rf /"), out accepted);
        Assert.IsFalse(accepted);

      }

    }

    [TestMethod]
    public void WrongPassword_IsRejected() {

      this.StartServer("");

      using (SshClientSession session = this.Connect()) {

        bool authenticated = session.AuthenticateAsync(new SshClientCredentials(_UserName, "wrong"), CancellationToken.None).GetAwaiter().GetResult();
        Assert.IsFalse(authenticated);

      }

    }

    [TestMethod]
    public void ClientOutsideAllowList_IsDisconnectedBeforeHandshake() {

      this.StartServer("10.250.0.0/16");

      bool failed = false;
      try {
        using (SshClientSession session = this.Connect()) {
        }
      }
      catch (Exception) {
        failed = true;
      }

      Assert.IsTrue(failed);

    }

  }

}
