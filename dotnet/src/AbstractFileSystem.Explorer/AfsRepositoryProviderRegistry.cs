using System.Collections.Generic;
using System.Linq;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Registry of all provider types, which can be used to mount repositories.
  /// </summary>
  public class AfsRepositoryProviderRegistry {

    private Dictionary<string, IAfsRepositoryProviderFactory> _Factories = new Dictionary<string, IAfsRepositoryProviderFactory>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Registers (or replaces) a provider factory.
    /// </summary>
    public void Register(IAfsRepositoryProviderFactory factory) {

      lock (_Factories) {
        _Factories[factory.Descriptor.ProviderType] = factory;
      }

    }

    /// <summary>
    /// Returns the descriptors of all registered provider types.
    /// </summary>
    public AfsProviderTypeDescriptor[] GetDescriptors() {

      lock (_Factories) {
        return _Factories.Values.Select((IAfsRepositoryProviderFactory f) => f.Descriptor).ToArray();
      }

    }

    /// <summary>
    /// Returns true, if a factory for the given provider type is registered.
    /// </summary>
    public bool IsRegistered(string providerType) {

      if (string.IsNullOrWhiteSpace(providerType)) {
        return false;
      }

      lock (_Factories) {
        return _Factories.ContainsKey(providerType);
      }

    }

    /// <summary>
    /// Creates the repository for the given mount point definition.
    /// </summary>
    public IAfsRepository CreateRepository(AfsMountPointDefinition mountPoint) {

      IAfsRepositoryProviderFactory factory;
      lock (_Factories) {
        if (!_Factories.TryGetValue(mountPoint.ProviderType ?? string.Empty, out factory)) {
          throw new InvalidOperationException("The provider type '" + mountPoint.ProviderType + "' is not registered.");
        }
      }

      return factory.CreateRepository(mountPoint);
    }

  }

}
