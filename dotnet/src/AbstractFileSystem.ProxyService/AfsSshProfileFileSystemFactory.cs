using System.Collections.Generic;
using System.IO.Abstraction.Explorer;
using System.IO.Abstraction.Explorer.Sftp;
using System.IO.Abstraction.Explorer.Ssh;

namespace System.IO.Abstraction.ProxyService {

	/// <summary>
	/// Creates the jailed virtual file system of an authenticated SSH login: the mount tree of its profile
	/// (read-only logins get all mount points read-only).
	/// </summary>
	public class AfsSshProfileFileSystemFactory {

		private IAfsMountTreeStore _Store;
		private AfsRepositoryProviderRegistry _Registry;
		private AfsMountPointDefinition[] _DefaultMountPoints;
		private string _DisplayName;

		public AfsSshProfileFileSystemFactory(
			IAfsMountTreeStore store, AfsRepositoryProviderRegistry registry, AfsMountPointDefinition[] defaultMountPoints, string displayName
		) {
			_Store = store;
			_Registry = registry;
			_DefaultMountPoints = defaultMountPoints;
			_DisplayName = displayName;
		}

		/// <summary>
		/// Creates the file system for the given login.
		/// </summary>
		public AfsSftpFileSystem Create(AfsSshLoginResult login) {

			bool forceReadOnly = login.IsReadOnly;
			AfsMountPointDefinition[] defaults = _DefaultMountPoints;

			AfsExplorerSessionManager sessionManager = new AfsExplorerSessionManager(
				new AfsSshReadOnlyMountTreeStore(_Store, forceReadOnly),
				new AfsFixedProfileContext(login.ProfileId),
				_Registry,
				(string profileId) => CloneMountPoints(defaults, forceReadOnly)
			);

			AfsExplorerService explorer = new AfsExplorerService(
				sessionManager,
				new AfsExplorerApplicationHost("ProxyService.Ssh", _DisplayName, false),
				new AfsGenericShellConvenienceProvider()
			);

			return new AfsSftpFileSystem(explorer);
		}

		internal static AfsMountPointDefinition[] CloneMountPoints(AfsMountPointDefinition[] source, bool forceReadOnly) {

			if (source == null) {
				return null;
			}

			List<AfsMountPointDefinition> result = new List<AfsMountPointDefinition>();

			foreach (AfsMountPointDefinition mountPoint in source) {

				AfsMountPointDefinition clone = new AfsMountPointDefinition();
				clone.MountPath = mountPoint.MountPath;
				clone.ProviderType = mountPoint.ProviderType;
				clone.IsReadOnly = mountPoint.IsReadOnly || forceReadOnly;
				clone.EnableCaching = mountPoint.EnableCaching;
				clone.Settings = new Dictionary<string, string>();

				if (mountPoint.Settings != null) {
					foreach (KeyValuePair<string, string> setting in mountPoint.Settings) {
						clone.Settings[setting.Key] = setting.Value;
					}
				}

				result.Add(clone);

			}

			return result.ToArray();
		}

	}

}
