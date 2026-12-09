using System.Collections.Generic;
using System.Linq;
using System.Web.UJMW;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Provider type 'local': mounts a directory of the local file system (via AfsLocalRepository).
  /// </summary>
  public class AfsLocalRepositoryProviderFactory : IAfsRepositoryProviderFactory {

    public const string ProviderTypeName = "local";

    public const string RootDirectorySetting = "RootDirectory";

    private string[] _AllowedRoots;

    /// <summary>
    /// Creates the factory.
    /// </summary>
    /// <param name="allowedRoots">
    /// If not empty, only directories below one of these roots can be mounted (recommended for WebServices).
    /// </param>
    public AfsLocalRepositoryProviderFactory(string[] allowedRoots) {

      if (allowedRoots == null) {
        allowedRoots = new string[0];
      }

      _AllowedRoots = allowedRoots.Where(
        (string r) => !string.IsNullOrWhiteSpace(r)
      ).Select(
        (string r) => Path.GetFullPath(Environment.ExpandEnvironmentVariables(r))
      ).ToArray();

    }

    public AfsProviderTypeDescriptor Descriptor {
      get {
        return new AfsProviderTypeDescriptor {
          ProviderType = ProviderTypeName,
          DisplayName = "Local Directory",
          Description = "Mounts a directory of the local file system (environment variables like %USERPROFILE% are supported).",
          SettingNames = new string[] { RootDirectorySetting }
        };
      }
    }

    /// <summary>
    /// Creates an AfsLocalRepository for the configured root directory.
    /// </summary>
    public IAfsRepository CreateRepository(AfsMountPointDefinition mountPoint) {

      string rootDirectory;
      if (mountPoint.Settings == null || !mountPoint.Settings.TryGetValue(RootDirectorySetting, out rootDirectory) || string.IsNullOrWhiteSpace(rootDirectory)) {
        throw new ArgumentException("The setting '" + RootDirectorySetting + "' is required.");
      }

      string fullRootDirectory = Path.GetFullPath(Environment.ExpandEnvironmentVariables(rootDirectory));

      if (_AllowedRoots.Length > 0) {

        bool isAllowed = _AllowedRoots.Any(
          (string allowedRoot) => this.IsSameOrBelow(fullRootDirectory, allowedRoot)
        );

        if (!isAllowed) {
          throw new UnauthorizedAccessException("The directory '" + rootDirectory + "' is not within the allowed roots of this host.");
        }

      }

      if (!Directory.Exists(fullRootDirectory)) {
        throw new DirectoryNotFoundException("The directory '" + fullRootDirectory + "' does not exist.");
      }

      return new AfsLocalRepository(fullRootDirectory);
    }

    private bool IsSameOrBelow(string path, string basePath) {

      string normalizedPath = path.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
      string normalizedBasePath = basePath.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

      return normalizedPath.StartsWith(normalizedBasePath, StringComparison.OrdinalIgnoreCase);
    }

  }

  /// <summary>
  /// Provider type 'ujmw': mounts a remote IAfsRepository, which is exposed via UJMW (for example by the AFS-Explorer WebService).
  /// </summary>
  public class AfsUjmwRepositoryProviderFactory : IAfsRepositoryProviderFactory {

    public const string ProviderTypeName = "ujmw";

    public const string UrlSetting = "Url";

    public const string AuthorizationHeaderSetting = "AuthorizationHeader";

    public AfsProviderTypeDescriptor Descriptor {
      get {
        return new AfsProviderTypeDescriptor {
          ProviderType = ProviderTypeName,
          DisplayName = "Remote Repository (UJMW)",
          Description = "Mounts a remote IAfsRepository UJMW endpoint (for another AFS-Explorer host: 'http://server:port/afs-explorer/api/repository').",
          SettingNames = new string[] { UrlSetting, AuthorizationHeaderSetting }
        };
      }
    }

    /// <summary>
    /// Creates a dynamic UJMW client for the configured URL.
    /// </summary>
    public IAfsRepository CreateRepository(AfsMountPointDefinition mountPoint) {

      string url;
      if (mountPoint.Settings == null || !mountPoint.Settings.TryGetValue(UrlSetting, out url) || string.IsNullOrWhiteSpace(url)) {
        throw new ArgumentException("The setting '" + UrlSetting + "' is required.");
      }

      string authorizationHeader;
      if (!mountPoint.Settings.TryGetValue(AuthorizationHeaderSetting, out authorizationHeader)) {
        authorizationHeader = string.Empty;
      }

      string effectiveUrl = url.Trim();
      string effectiveAuthorizationHeader = authorizationHeader;

      return DynamicClientFactory.CreateInstance<IAfsRepository>(
        () => effectiveUrl,
        () => effectiveAuthorizationHeader
      );
    }

  }

}
