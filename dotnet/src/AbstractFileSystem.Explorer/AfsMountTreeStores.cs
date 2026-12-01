using Newtonsoft.Json;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Stores the mount points of each profile as JSON file within a directory.
  /// </summary>
  public class AfsJsonFileMountTreeStore : IAfsMountTreeStore {

    private string _Directory;
    private object _SyncRoot = new object();

    public AfsJsonFileMountTreeStore(string directory) {
      _Directory = Environment.ExpandEnvironmentVariables(directory);
    }

    /// <summary>
    /// Loads the mount points of the given profile (null if the profile has never been saved).
    /// </summary>
    public AfsMountPointDefinition[] LoadMountPoints(string profileId) {

      string fileName = this.GetFileName(profileId);

      lock (_SyncRoot) {

        if (!File.Exists(fileName)) {
          return null;
        }

        string json = File.ReadAllText(fileName, Encoding.UTF8);
        AfsMountPointDefinition[] mountPoints = JsonConvert.DeserializeObject<AfsMountPointDefinition[]>(json);
        if (mountPoints == null) {
          return new AfsMountPointDefinition[0];
        }

        return mountPoints;
      }

    }

    /// <summary>
    /// Saves the mount points of the given profile.
    /// </summary>
    public void SaveMountPoints(string profileId, AfsMountPointDefinition[] mountPoints) {

      string fileName = this.GetFileName(profileId);
      string json = JsonConvert.SerializeObject(mountPoints, Formatting.Indented);

      lock (_SyncRoot) {
        Directory.CreateDirectory(_Directory);
        File.WriteAllText(fileName, json, Encoding.UTF8);
      }

    }

    private string GetFileName(string profileId) {

      string safeProfileId = Regex.Replace(profileId ?? string.Empty, "[^A-Za-z0-9_\\-\\.@]", "_");
      if (string.IsNullOrWhiteSpace(safeProfileId)) {
        safeProfileId = "default";
      }

      return Path.Combine(_Directory, "mounts." + safeProfileId + ".json");
    }

  }

  /// <summary>
  /// Non-persistent store (for tests or demo hosts).
  /// </summary>
  public class AfsInMemoryMountTreeStore : IAfsMountTreeStore {

    private Dictionary<string, AfsMountPointDefinition[]> _MountPointsPerProfile = new Dictionary<string, AfsMountPointDefinition[]>(StringComparer.OrdinalIgnoreCase);

    public AfsMountPointDefinition[] LoadMountPoints(string profileId) {

      lock (_MountPointsPerProfile) {

        AfsMountPointDefinition[] mountPoints;
        if (_MountPointsPerProfile.TryGetValue(profileId, out mountPoints)) {
          return mountPoints;
        }

        return null;
      }

    }

    public void SaveMountPoints(string profileId, AfsMountPointDefinition[] mountPoints) {

      lock (_MountPointsPerProfile) {
        _MountPointsPerProfile[profileId] = mountPoints;
      }

    }

  }

}
