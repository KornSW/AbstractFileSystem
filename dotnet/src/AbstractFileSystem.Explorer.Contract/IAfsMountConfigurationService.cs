
namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// UJMW-exposable service to configure the user-specific mount tree of the AFS-Explorer.
  /// </summary>
  public interface IAfsMountConfigurationService {

    /// <summary>
    /// Returns all provider types which can be used to mount repositories.
    /// </summary>
    AfsProviderTypeDescriptor[] GetProviderTypes();

    /// <summary>
    /// Returns the mount points of the current profile.
    /// </summary>
    AfsMountPointDefinition[] GetMountPoints();

    /// <summary>
    /// Replaces all mount points of the current profile.
    /// Returns an empty string on success, otherwise an error message.
    /// </summary>
    string SaveMountPoints(AfsMountPointDefinition[] mountPoints);

  }

}
