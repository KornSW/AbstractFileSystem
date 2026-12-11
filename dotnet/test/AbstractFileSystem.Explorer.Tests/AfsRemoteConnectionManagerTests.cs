using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.IO.Abstraction.Ftp;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Tests the FTP/SFTP connection management (validation, secret handling, provider factories) without network access.
  /// </summary>
  [TestClass]
  public class AfsRemoteConnectionManagerTests {

    private const string _Fingerprint = "SHA256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private static AfsRemoteConnectionInfo CreateFtpConnection() {

      AfsRemoteConnectionInfo connection = new AfsRemoteConnectionInfo();
      connection.DisplayName = "Test FTP";
      connection.Protocol = "ftp";
      connection.Host = "ftp.example.com";
      connection.UserName = "user";
      connection.Password = "secret";

      return connection;
    }

    private static AfsRemoteConnectionInfo CreateSftpConnection() {

      AfsRemoteConnectionInfo connection = new AfsRemoteConnectionInfo();
      connection.DisplayName = "Test SFTP";
      connection.Protocol = "sftp";
      connection.Host = "sftp.example.com";
      connection.UserName = "user";
      connection.Password = "secret";
      connection.HostKeyFingerprint = _Fingerprint;

      return connection;
    }

    /// <summary>
    /// A valid FTPS connection is stored and secrets are never returned.
    /// </summary>
    [TestMethod]
    public void SaveConnection_ValidFtps_StoresWithoutReturningSecrets() {

      AfsRemoteConnectionManager manager = new AfsRemoteConnectionManager(null, new AfsPlainTextSecretProtector());

      string error = manager.SaveConnection(CreateFtpConnection());

      Assert.AreEqual(string.Empty, error);

      AfsRemoteConnectionInfo[] connections = manager.GetConnections();
      Assert.AreEqual(1, connections.Length);
      Assert.AreEqual(string.Empty, connections[0].Password);
      Assert.IsTrue(connections[0].HasPassword);
      Assert.AreEqual(32, connections[0].ConnectionId.Length);

    }

    /// <summary>
    /// Plain FTP requires the explicit opt-in.
    /// </summary>
    [TestMethod]
    public void SaveConnection_UnencryptedWithoutOptIn_IsRejected() {

      AfsRemoteConnectionManager manager = new AfsRemoteConnectionManager(null, new AfsPlainTextSecretProtector());
      AfsRemoteConnectionInfo connection = CreateFtpConnection();
      connection.Encryption = "None";

      string error = manager.SaveConnection(connection);

      Assert.AreNotEqual(string.Empty, error);
      Assert.AreEqual(0, manager.GetConnections().Length);

      connection.AllowUnencrypted = true;
      Assert.AreEqual(string.Empty, manager.SaveConnection(connection));

    }

    /// <summary>
    /// Unknown enum values are rejected (no silent fallback to insecure defaults).
    /// </summary>
    [TestMethod]
    public void SaveConnection_UnknownEncryption_IsRejected() {

      AfsRemoteConnectionManager manager = new AfsRemoteConnectionManager(null, new AfsPlainTextSecretProtector());
      AfsRemoteConnectionInfo connection = CreateFtpConnection();
      connection.Encryption = "Whatever";

      string error = manager.SaveConnection(connection);

      Assert.AreNotEqual(string.Empty, error);

    }

    /// <summary>
    /// SFTP connections require a pinned host key.
    /// </summary>
    [TestMethod]
    public void SaveConnection_SftpWithoutHostKey_IsRejected() {

      AfsRemoteConnectionManager manager = new AfsRemoteConnectionManager(null, new AfsPlainTextSecretProtector());
      AfsRemoteConnectionInfo connection = CreateSftpConnection();
      connection.HostKeyFingerprint = string.Empty;

      Assert.AreNotEqual(string.Empty, manager.SaveConnection(connection));

      connection.HostKeyFingerprint = _Fingerprint;
      Assert.AreEqual(string.Empty, manager.SaveConnection(connection));

    }

    /// <summary>
    /// An empty password keeps the stored one, 'ClearPassword' removes it.
    /// </summary>
    [TestMethod]
    public void SaveConnection_EmptyPassword_KeepsStoredSecret() {

      AfsRemoteConnectionManager manager = new AfsRemoteConnectionManager(null, new AfsPlainTextSecretProtector());
      manager.SaveConnection(CreateFtpConnection());

      AfsRemoteConnectionInfo update = manager.GetConnections()[0];
      update.DisplayName = "Renamed";

      Assert.AreEqual(string.Empty, manager.SaveConnection(update));
      Assert.IsTrue(manager.GetConnections()[0].HasPassword);
      Assert.AreEqual("Renamed", manager.GetConnections()[0].DisplayName);

      update.ClearPassword = true;
      Assert.AreEqual(string.Empty, manager.SaveConnection(update));
      Assert.IsFalse(manager.GetConnections()[0].HasPassword);

    }

    /// <summary>
    /// The protocol of an existing connection is immutable.
    /// </summary>
    [TestMethod]
    public void SaveConnection_ChangedProtocol_IsRejected() {

      AfsRemoteConnectionManager manager = new AfsRemoteConnectionManager(null, new AfsPlainTextSecretProtector());
      manager.SaveConnection(CreateFtpConnection());

      AfsRemoteConnectionInfo update = manager.GetConnections()[0];
      update.Protocol = "sftp";
      update.HostKeyFingerprint = _Fingerprint;

      Assert.AreNotEqual(string.Empty, manager.SaveConnection(update));

    }

    /// <summary>
    /// Connections are persisted (secrets protected) and reloaded by a new manager instance.
    /// </summary>
    [TestMethod]
    public void SaveConnection_Persisted_IsReloaded() {

      string directory = Path.Combine(Path.GetTempPath(), "afs-remote-tests-" + Guid.NewGuid().ToString("N"));

      try {

        AfsRemoteConnectionManager manager = new AfsRemoteConnectionManager(directory, new AfsPlainTextSecretProtector());
        Assert.AreEqual(string.Empty, manager.SaveConnection(CreateSftpConnection()));

        AfsRemoteConnectionManager reloaded = new AfsRemoteConnectionManager(directory, new AfsPlainTextSecretProtector());
        AfsRemoteConnectionInfo[] connections = reloaded.GetConnections();

        Assert.AreEqual(1, connections.Length);
        Assert.AreEqual("sftp", connections[0].Protocol);
        Assert.AreEqual(_Fingerprint, connections[0].HostKeyFingerprint);
        Assert.IsTrue(connections[0].HasPassword);

      }
      finally {

        if (Directory.Exists(directory)) {
          Directory.Delete(directory, true);
        }

      }

    }

    /// <summary>
    /// The provider factories only offer the connections of their protocol and create repositories without network access.
    /// </summary>
    [TestMethod]
    public void ProviderFactories_CreateRepositories_WithoutNetworkAccess() {

      AfsRemoteConnectionManager manager = new AfsRemoteConnectionManager(null, new AfsPlainTextSecretProtector());
      manager.SaveConnection(CreateFtpConnection());
      manager.SaveConnection(CreateSftpConnection());

      AfsRemoteRepositoryProviderFactory ftpFactory = new AfsRemoteRepositoryProviderFactory(manager, AfsRemoteConnectionManager.ProtocolFtp);
      AfsRemoteRepositoryProviderFactory sftpFactory = new AfsRemoteRepositoryProviderFactory(manager, AfsRemoteConnectionManager.ProtocolSftp);

      Assert.AreEqual("ftp", ftpFactory.Descriptor.ProviderType);
      Assert.AreEqual("sftp", sftpFactory.Descriptor.ProviderType);
      Assert.AreEqual(1, ftpFactory.Descriptor.Settings[0].Options.Length);
      Assert.AreEqual(1, sftpFactory.Descriptor.Settings[0].Options.Length);

      AfsMountPointDefinition mount = new AfsMountPointDefinition();
      mount.Settings = new Dictionary<string, string>();
      mount.Settings[AfsRemoteRepositoryProviderFactory.ConnectionIdSetting] = ftpFactory.Descriptor.Settings[0].Options[0].Value;
      mount.Settings[AfsRemoteRepositoryProviderFactory.RootPathSetting] = "/data";

      IAfsRepository repository = ftpFactory.CreateRepository(mount);

      Assert.IsInstanceOfType(repository, typeof(AfsFtpConnector));
      Assert.ThrowsException<ArgumentException>(() => sftpFactory.CreateRepository(mount));

      manager.Dispose();

    }

  }

}
