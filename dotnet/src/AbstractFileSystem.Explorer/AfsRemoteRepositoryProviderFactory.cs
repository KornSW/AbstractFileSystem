using System.Collections.Generic;
using System.Linq;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Provider types 'ftp' (FTP/FTPS), 'sftp' and 'git': mount a directory of a remote server / Git repository. The credentials
  /// are NOT part of the mount definition - the mount references a server-side connection (see AfsRemoteConnectionManager).
  /// </summary>
  public class AfsRemoteRepositoryProviderFactory : IAfsRepositoryProviderFactory {

    public const string ConnectionIdSetting = "ConnectionId";

    public const string RootPathSetting = "RootPath";

    private AfsRemoteConnectionManager _ConnectionManager;
    private string _Protocol;

    /// <summary>
    /// Creates the factory for one protocol ('ftp', 'sftp' or 'git', see AfsRemoteConnectionManager.Protocol...).
    /// </summary>
    public AfsRemoteRepositoryProviderFactory(AfsRemoteConnectionManager connectionManager, string protocol) {

      if (connectionManager == null) {
        throw new ArgumentNullException(nameof(connectionManager));
      }

      bool isKnownProtocol = (
        protocol == AfsRemoteConnectionManager.ProtocolFtp ||
        protocol == AfsRemoteConnectionManager.ProtocolSftp ||
        protocol == AfsRemoteConnectionManager.ProtocolGit
      );

      if (!isKnownProtocol) {
        throw new ArgumentException("The protocol must be 'ftp', 'sftp' or 'git'.", nameof(protocol));
      }

      _ConnectionManager = connectionManager;
      _Protocol = protocol;
    }

    public AfsRemoteConnectionManager ConnectionManager {
      get {
        return _ConnectionManager;
      }
    }

    public AfsProviderTypeDescriptor Descriptor {
      get {

        // the (technical) connection id is chosen via combobox, which shows the display names
        AfsProviderSettingOption[] connectionOptions = _ConnectionManager.GetConnections(_Protocol).Select(
          (AfsRemoteConnectionInfo c) => this.CreateOption(c)
        ).ToArray();

        string displayName = "FTP / FTPS server";
        string description = (
          "Mounts a directory of an FTP or FTPS server (explicit/implicit TLS). Connection: a server-side FTP connection " +
          "(see 'Provider setup'). RootPath: optional directory on the server."
        );

        string rootPathDescription = "Optional directory on the server";
        AfsProviderFolderIcon rootFolderIcon = AfsBuiltInFolderIcons.NetworkDriveRoot;
        AfsProviderFolderIcon subFolderIcon = null;

        if (_Protocol == AfsRemoteConnectionManager.ProtocolSftp) {
          displayName = "SFTP server (SSH)";
          description = (
            "Mounts a directory of an SFTP server (SSH file transfer). Connection: a server-side SFTP connection " +
            "(see 'Provider setup'). RootPath: optional directory on the server."
          );
        }
        else if (_Protocol == AfsRemoteConnectionManager.ProtocolGit) {
          displayName = "Git repository";
          description = (
            "Mounts a directory of a branch of a Git repository (GitHub, Azure DevOps, GitLab, Gitea, ... - via the Git " +
            "smart HTTP protocol, without a local clone). Every change is committed and pushed immediately. Connection: a " +
            "server-side Git connection (see 'Provider setup'). RootPath: optional directory within the repository."
          );
          rootPathDescription = "Optional directory within the repository";
          rootFolderIcon = AfsBuiltInFolderIcons.GitOverlay;
          subFolderIcon = AfsBuiltInFolderIcons.GitOverlay;
        }

        return new AfsProviderTypeDescriptor {
          ProviderType = _Protocol,
          DisplayName = displayName,
          Description = description,
          RootFolderIcon = rootFolderIcon,
          SubFolderIcon = subFolderIcon,
          SettingNames = new string[] { ConnectionIdSetting, RootPathSetting },
          Settings = new AfsProviderSettingDescriptor[] {
            new AfsProviderSettingDescriptor {
              Name = ConnectionIdSetting,
              Description = "Connection (configured in the provider setup below)",
              Options = connectionOptions
            },
            new AfsProviderSettingDescriptor {
              Name = RootPathSetting,
              Description = rootPathDescription,
              Placeholder = "/"
            }
          }
        };

      }
    }

    private AfsProviderSettingOption CreateOption(AfsRemoteConnectionInfo connection) {

      string label = connection.DisplayName;
      if (string.IsNullOrWhiteSpace(label)) {
        label = connection.ConnectionId;
      }

      return new AfsProviderSettingOption {
        Value = connection.ConnectionId,
        Label = label
      };
    }

    /// <summary>
    /// Creates the connector for the referenced connection (without any network access).
    /// </summary>
    public IAfsRepository CreateRepository(AfsMountPointDefinition mountPoint) {

      Dictionary<string, string> settings = mountPoint.Settings;
      if (settings == null) {
        settings = new Dictionary<string, string>();
      }

      string connectionId = GetSetting(settings, ConnectionIdSetting);
      if (string.IsNullOrWhiteSpace(connectionId)) {
        throw new ArgumentException("The setting '" + ConnectionIdSetting + "' is required.");
      }

      if (!_ConnectionManager.ConnectionExists(connectionId, _Protocol)) {
        throw new ArgumentException("The " + _Protocol.ToUpperInvariant() + " connection '" + connectionId + "' does not exist on this backend.");
      }

      string rootPath = GetSetting(settings, RootPathSetting);

      if (_Protocol == AfsRemoteConnectionManager.ProtocolSftp) {
        return _ConnectionManager.CreateSftpRepository(connectionId, rootPath);
      }

      if (_Protocol == AfsRemoteConnectionManager.ProtocolGit) {
        return _ConnectionManager.CreateGitRepository(connectionId, rootPath);
      }

      return _ConnectionManager.CreateFtpRepository(connectionId, rootPath);
    }

    private static string GetSetting(Dictionary<string, string> settings, string name) {

      string value;
      if (!settings.TryGetValue(name, out value) || value == null) {
        return string.Empty;
      }

      return value.Trim();
    }

  }

}
