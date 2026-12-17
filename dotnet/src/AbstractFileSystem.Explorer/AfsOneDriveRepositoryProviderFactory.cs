using System.Collections.Generic;
using System.Linq;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Provider type 'onedrive': mounts a OneDrive / OneDrive for Business / SharePoint drive via Microsoft Graph.
  /// The credentials are NOT part of the mount definition - the mount references a server-side connection
  /// (see AfsOneDriveConnectionManager), which holds the protected refresh token or client secret.
  /// </summary>
  public class AfsOneDriveRepositoryProviderFactory : IAfsRepositoryProviderFactory {

    public const string ProviderTypeName = "onedrive";

    public const string ConnectionIdSetting = "ConnectionId";

    public const string DriveSelectorSetting = "DriveSelector";

    public const string RootPathSetting = "RootPath";

    private AfsOneDriveConnectionManager _ConnectionManager;

    public AfsOneDriveRepositoryProviderFactory(AfsOneDriveConnectionManager connectionManager) {

      if (connectionManager == null) {
        throw new ArgumentNullException(nameof(connectionManager));
      }

      _ConnectionManager = connectionManager;
    }

    public AfsOneDriveConnectionManager ConnectionManager {
      get {
        return _ConnectionManager;
      }
    }

    public AfsProviderTypeDescriptor Descriptor {
      get {

        // the (technical) connection id is chosen via combobox, which shows the display names
        AfsProviderSettingOption[] connectionOptions = _ConnectionManager.GetConnections().Select(
          (AfsOneDriveConnectionInfo c) => new AfsProviderSettingOption {
            Value = c.ConnectionId,
            Label = string.IsNullOrWhiteSpace(c.DisplayName) ? c.ConnectionId : c.DisplayName
          }
        ).ToArray();

        return new AfsProviderTypeDescriptor {
          ProviderType = ProviderTypeName,
          DisplayName = "OneDrive / SharePoint (Microsoft Graph)",
          Description = (
            "Mounts a drive via Microsoft Graph. Connection: a server-side OneDrive connection (see 'Provider setup'). " +
            "DriveSelector: 'me/drive' (default), 'users/{upn}/drive', 'drives/{id}' or 'sites/{id}/drive'. " +
            "RootPath: optional folder within the drive."
          ),
          RootFolderIcon = AfsBuiltInFolderIcons.OneDriveRoot,
          SettingNames = new string[] { ConnectionIdSetting, DriveSelectorSetting, RootPathSetting },
          Settings = new AfsProviderSettingDescriptor[] {
            new AfsProviderSettingDescriptor {
              Name = ConnectionIdSetting,
              Description = "Connection (configured in the provider setup below)",
              Options = connectionOptions
            },
            new AfsProviderSettingDescriptor {
              Name = DriveSelectorSetting,
              Description = "'me/drive' (default), 'users/{upn}/drive', 'drives/{id}' or 'sites/{id}/drive'",
              Placeholder = AfsOneDriveConnector.DefaultDriveSelector
            },
            new AfsProviderSettingDescriptor {
              Name = RootPathSetting,
              Description = "Optional folder within the drive",
              Placeholder = "/"
            }
          }
        };

      }
    }

    /// <summary>
    /// Creates an AfsOneDriveConnector for the referenced connection.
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

      if (!_ConnectionManager.ConnectionExists(connectionId)) {
        throw new ArgumentException("The OneDrive connection '" + connectionId + "' does not exist on this backend.");
      }

      string driveSelector = GetSetting(settings, DriveSelectorSetting);
      string rootPath = GetSetting(settings, RootPathSetting);

      IAfsOneDriveAccessTokenSource tokenSource = _ConnectionManager.GetTokenSource(connectionId);

      return new AfsOneDriveConnector(tokenSource, driveSelector, rootPath, null, null);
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
