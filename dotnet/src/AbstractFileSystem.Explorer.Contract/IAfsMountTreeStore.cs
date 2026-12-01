
namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Persistence of the user-specific mount trees (one tree per profile).
  /// This is NOT a transportable contract - it is implemented within the host.
  /// </summary>
  public interface IAfsMountTreeStore {

    /// <summary>
    /// Loads the mount points of the given profile (returns null if nothing was saved yet, so that defaults can be applied).
    /// </summary>
    AfsMountPointDefinition[] LoadMountPoints(string profileId);

    /// <summary>
    /// Replaces the mount points of the given profile.
    /// </summary>
    void SaveMountPoints(string profileId, AfsMountPointDefinition[] mountPoints);

  }

  /// <summary>
  /// Resolves the profile (= the key for the user-specific mount tree) of the current request.
  /// </summary>
  public interface IAfsProfileContext {

    /// <summary>
    /// Returns the id of the current profile.
    /// </summary>
    string GetCurrentProfileId();

  }

  /// <summary>
  /// A factory which is able to create repository instances for a certain provider type.
  /// </summary>
  public interface IAfsRepositoryProviderFactory {

    /// <summary>
    /// Describes the provider type and its settings.
    /// </summary>
    AfsProviderTypeDescriptor Descriptor { get; }

    /// <summary>
    /// Creates a repository for the given mount point.
    /// </summary>
    IAfsRepository CreateRepository(AfsMountPointDefinition mountPoint);

  }

}
