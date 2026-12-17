using System.Collections.Generic;
using System.IO.Abstraction.Explorer;

namespace System.IO.Abstraction.ProxyService {

	/// <summary>
	/// Wraps the mount tree store: the SSH service never modifies the mount configuration
	/// and enforces read-only mount points for read-only logins.
	/// </summary>
	public class AfsSshReadOnlyMountTreeStore : IAfsMountTreeStore {

		private IAfsMountTreeStore _Inner;
		private bool _ForceReadOnly;

		public AfsSshReadOnlyMountTreeStore(IAfsMountTreeStore inner, bool forceReadOnly) {
			_Inner = inner;
			_ForceReadOnly = forceReadOnly;
		}

		public AfsMountPointDefinition[] LoadMountPoints(string profileId) {

			return AfsSshProfileFileSystemFactory.CloneMountPoints(_Inner.LoadMountPoints(profileId), _ForceReadOnly);
		}

		public void SaveMountPoints(string profileId, AfsMountPointDefinition[] mountPoints) {

			throw new UnauthorizedAccessException("The mount configuration cannot be changed via SSH.");
		}

	}

}
