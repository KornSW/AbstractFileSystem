using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.IO.Abstraction.Git;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Tests the Git connection management (validation, secret handling, provider factory) without network access.
  /// </summary>
  [TestClass]
  public class AfsRemoteConnectionManagerGitTests {

    private static AfsRemoteConnectionInfo CreateGitConnection() {

      AfsRemoteConnectionInfo connection = new AfsRemoteConnectionInfo();
      connection.DisplayName = "Test Git";
      connection.Protocol = "git";
      connection.RepositoryUrl = "https://git.example.com/org/repo.git";
      connection.Branch = "main";
      connection.Authentication = "Token";
      connection.Password = "pat-secret";

      return connection;
    }

    private static AfsMountPointDefinition CreateMount(string connectionId, string rootPath) {

      AfsMountPointDefinition mountPoint = new AfsMountPointDefinition();
      mountPoint.ProviderType = AfsRemoteConnectionManager.ProtocolGit;
      mountPoint.Settings = new Dictionary<string, string>();
      mountPoint.Settings[AfsRemoteRepositoryProviderFactory.ConnectionIdSetting] = connectionId;
      mountPoint.Settings[AfsRemoteRepositoryProviderFactory.RootPathSetting] = rootPath;

      return mountPoint;
    }

    /// <summary>
    /// A valid Git connection is stored, the token is never returned and the host is derived from the URL.
    /// </summary>
    [TestMethod]
    public void SaveConnection_ValidGit_StoresWithoutReturningToken() {

      AfsRemoteConnectionManager manager = new AfsRemoteConnectionManager(null, new AfsPlainTextSecretProtector());

      Assert.AreEqual(string.Empty, manager.SaveConnection(CreateGitConnection()));

      AfsRemoteConnectionInfo[] connections = manager.GetConnections(AfsRemoteConnectionManager.ProtocolGit);
      Assert.AreEqual(1, connections.Length);
      Assert.AreEqual(string.Empty, connections[0].Password);
      Assert.IsTrue(connections[0].HasPassword);
      Assert.AreEqual("git.example.com", connections[0].Host);
      Assert.AreEqual("https://git.example.com/org/repo.git", connections[0].RepositoryUrl);
      Assert.AreEqual("main", connections[0].Branch);
      Assert.AreEqual("Token", connections[0].Authentication);

    }

    /// <summary>
    /// The DTO default authentication ('Password') is mapped to 'Token', unknown values are rejected.
    /// </summary>
    [TestMethod]
    public void SaveConnection_Authentication_IsNormalizedAndValidated() {

      AfsRemoteConnectionManager manager = new AfsRemoteConnectionManager(null, new AfsPlainTextSecretProtector());

      AfsRemoteConnectionInfo connection = CreateGitConnection();
      connection.Authentication = "Password";
      Assert.AreEqual(string.Empty, manager.SaveConnection(connection));
      Assert.AreEqual("Token", manager.GetConnections()[0].Authentication);

      AfsRemoteConnectionInfo invalid = CreateGitConnection();
      invalid.Authentication = "OAuthMagic";
      Assert.AreNotEqual(string.Empty, manager.SaveConnection(invalid));
      Assert.AreEqual(1, manager.GetConnections().Length);

    }

    /// <summary>
    /// 'Token' and 'Bearer' require a secret - 'Anonymous' does not.
    /// </summary>
    [TestMethod]
    public void SaveConnection_TokenRequiredUnlessAnonymous() {

      AfsRemoteConnectionManager manager = new AfsRemoteConnectionManager(null, new AfsPlainTextSecretProtector());

      AfsRemoteConnectionInfo connection = CreateGitConnection();
      connection.Password = string.Empty;
      Assert.AreNotEqual(string.Empty, manager.SaveConnection(connection));

      connection.Authentication = "Bearer";
      Assert.AreNotEqual(string.Empty, manager.SaveConnection(connection));

      connection.Authentication = "Anonymous";
      Assert.AreEqual(string.Empty, manager.SaveConnection(connection));

    }

    /// <summary>
    /// HTTP repository URLs require the explicit opt-in, URLs with credentials are always rejected.
    /// </summary>
    [TestMethod]
    public void SaveConnection_InsecureUrls_AreRejected() {

      AfsRemoteConnectionManager manager = new AfsRemoteConnectionManager(null, new AfsPlainTextSecretProtector());

      AfsRemoteConnectionInfo connection = CreateGitConnection();
      connection.RepositoryUrl = "http://git.example.com/org/repo.git";
      Assert.AreNotEqual(string.Empty, manager.SaveConnection(connection));

      connection.AllowUnencrypted = true;
      Assert.AreEqual(string.Empty, manager.SaveConnection(connection));

      AfsRemoteConnectionInfo withCredentials = CreateGitConnection();
      withCredentials.RepositoryUrl = "https://user:pat@git.example.com/org/repo.git";
      Assert.AreNotEqual(string.Empty, manager.SaveConnection(withCredentials));

      AfsRemoteConnectionInfo ssh = CreateGitConnection();
      ssh.RepositoryUrl = "ssh://git@git.example.com/org/repo.git";
      Assert.AreNotEqual(string.Empty, manager.SaveConnection(ssh));

    }

    /// <summary>
    /// The protocol of an existing connection cannot be changed (e.g. from 'ftp' to 'git').
    /// </summary>
    [TestMethod]
    public void SaveConnection_ProtocolChange_IsRejected() {

      AfsRemoteConnectionManager manager = new AfsRemoteConnectionManager(null, new AfsPlainTextSecretProtector());

      AfsRemoteConnectionInfo ftp = new AfsRemoteConnectionInfo();
      ftp.ConnectionId = "shared-id";
      ftp.DisplayName = "FTP";
      ftp.Protocol = "ftp";
      ftp.Host = "ftp.example.com";
      ftp.UserName = "user";
      ftp.Password = "secret";
      Assert.AreEqual(string.Empty, manager.SaveConnection(ftp));

      AfsRemoteConnectionInfo git = CreateGitConnection();
      git.ConnectionId = "shared-id";
      Assert.AreNotEqual(string.Empty, manager.SaveConnection(git));

    }

    /// <summary>
    /// The provider factory creates (without network access) one shared connector per connection and root path,
    /// which is replaced after the connection was changed.
    /// </summary>
    [TestMethod]
    public void ProviderFactory_CreatesSharedGitConnector_RecreatedAfterChange() {

      AfsRemoteConnectionManager manager = new AfsRemoteConnectionManager(null, new AfsPlainTextSecretProtector());
      Assert.AreEqual(string.Empty, manager.SaveConnection(CreateGitConnection()));
      AfsRemoteConnectionInfo stored = manager.GetConnections()[0];

      AfsRemoteRepositoryProviderFactory factory = new AfsRemoteRepositoryProviderFactory(manager, AfsRemoteConnectionManager.ProtocolGit);
      Assert.AreEqual("git", factory.Descriptor.ProviderType);
      Assert.AreEqual(1, factory.Descriptor.Settings[0].Options.Length);
      Assert.AreEqual(stored.ConnectionId, factory.Descriptor.Settings[0].Options[0].Value);

      IAfsRepository first = factory.CreateRepository(CreateMount(stored.ConnectionId, "/docs"));
      IAfsRepository second = factory.CreateRepository(CreateMount(stored.ConnectionId, "docs/"));
      IAfsRepository other = factory.CreateRepository(CreateMount(stored.ConnectionId, "/"));

      Assert.IsInstanceOfType(first, typeof(AfsGitConnector));
      Assert.AreSame(first, second);
      Assert.AreNotSame(first, other);
      Assert.AreEqual("git:https://git.example.com/org/repo.git#main/docs", first.GetOriginIdentity());

      string changedConnectionId = null;
      manager.ConnectionChanged += (string connectionId) => changedConnectionId = connectionId;

      stored.Branch = "develop";
      Assert.AreEqual(string.Empty, manager.SaveConnection(stored));
      Assert.AreEqual(stored.ConnectionId, changedConnectionId);

      IAfsRepository afterChange = factory.CreateRepository(CreateMount(stored.ConnectionId, "/docs"));
      Assert.AreNotSame(first, afterChange);
      Assert.AreEqual("git:https://git.example.com/org/repo.git#develop/docs", afterChange.GetOriginIdentity());

      manager.Dispose();

    }

    /// <summary>
    /// The 'ftp'/'sftp' factories do not offer Git connections and vice versa.
    /// </summary>
    [TestMethod]
    public void ProviderFactories_OfferOnlyTheirProtocol() {

      AfsRemoteConnectionManager manager = new AfsRemoteConnectionManager(null, new AfsPlainTextSecretProtector());
      Assert.AreEqual(string.Empty, manager.SaveConnection(CreateGitConnection()));
      string connectionId = manager.GetConnections()[0].ConnectionId;

      AfsRemoteRepositoryProviderFactory ftpFactory = new AfsRemoteRepositoryProviderFactory(manager, AfsRemoteConnectionManager.ProtocolFtp);
      Assert.AreEqual(0, ftpFactory.Descriptor.Settings[0].Options.Length);

      AfsMountPointDefinition ftpMount = CreateMount(connectionId, "/");
      ftpMount.ProviderType = AfsRemoteConnectionManager.ProtocolFtp;
      Assert.ThrowsException<ArgumentException>(() => ftpFactory.CreateRepository(ftpMount));

    }

  }

}
