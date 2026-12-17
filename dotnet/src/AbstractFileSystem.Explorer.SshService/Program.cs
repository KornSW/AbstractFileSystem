using Microsoft.AspNetCore.DataProtection;
using Microsoft.DevTunnels.Ssh.Algorithms;
using Microsoft.Extensions.Configuration;
using Security.AccessTokenHandling;
using System.Collections.Generic;
using System.IO.Abstraction.Explorer.Security;
using System.IO.Abstraction.Explorer.Sftp;
using System.IO.Abstraction.Explorer.Ssh;
using System.Text;
using System.Threading;

namespace System.IO.Abstraction.Explorer.SshService {

	/// <summary>
	/// Command-line host, which publishes the configured AFS mount trees via SSH (SFTP subsystem and SCP).
	/// It is deployed next to the WebService and reads the same configuration (section 'AfsExplorer').
	/// </summary>
	public static class Program {

		/// <summary>
		/// Entry point. 'hash-password [--pbkdf2] [password]' creates a value for 'PasswordHash',
		/// without arguments the SSH service is started.
		/// </summary>
		public static int Main(string[] args) {

			if (args.Length >= 1 && string.Equals(args[0], "hash-password", StringComparison.OrdinalIgnoreCase)) {
				return HashPassword(args);
			}

			IConfiguration config = new ConfigurationBuilder()
				.SetBasePath(AppContext.BaseDirectory)
				.AddJsonFile("appsettings.json", true, false)
				.AddEnvironmentVariables()
				.AddCommandLine(args)
				.Build();

			AfsSshServiceSettings settings = config.GetSection("AfsExplorer:SshService").Get<AfsSshServiceSettings>();
			if (settings == null) {
				settings = new AfsSshServiceSettings();
			}

			if (!settings.Enabled) {
				Console.WriteLine("AFS-Explorer.SshService: the SSH service is disabled ('AfsExplorer:SshService:Enabled').");
				return 0;
			}

			string mountStoreDirectory = config.GetValue<string>("AfsExplorer:MountStoreDirectory");
			if (string.IsNullOrWhiteSpace(mountStoreDirectory)) {
				mountStoreDirectory = Path.Combine(AppContext.BaseDirectory, "MountTrees");
			}

			string secretStoreDirectory = config.GetValue<string>("AfsExplorer:SecretStoreDirectory");
			if (string.IsNullOrWhiteSpace(secretStoreDirectory)) {
				secretStoreDirectory = Path.Combine(mountStoreDirectory, "Secrets");
			}
			secretStoreDirectory = Environment.ExpandEnvironmentVariables(secretStoreDirectory);

			// internet-facing: an invalid allowlist must fail at startup (fail closed)
			string allowedClients = settings.AllowedClients;
			if (string.IsNullOrWhiteSpace(allowedClients)) {
				allowedClients = config.GetValue<string>("AfsExplorer:AllowedClients");
			}
			AfsClientAllowList allowList = AfsClientAllowList.Parse(allowedClients);
			if (!allowList.IsUnrestricted) {
				Console.WriteLine("AFS-Explorer.SshService: only the following clients are allowed: " + allowList.Definition);
			}

			// the same key ring as the WebService, so that the secrets (OneDrive) can be decrypted
			DirectoryInfo keyRingDirectory = new DirectoryInfo(Path.Combine(secretStoreDirectory, "KeyRing"));
			keyRingDirectory.Create();
			IDataProtectionProvider dataProtectionProvider = DataProtectionProvider.Create(keyRingDirectory, (IDataProtectionBuilder b) => {
				b.SetApplicationName("KornSW.AFS.Explorer.WebService");
				if (OperatingSystem.IsWindows()) {
					b.ProtectKeysWithDpapi(true);
				}
			});

			string hostKeyFile = settings.HostKeyFile;
			if (string.IsNullOrWhiteSpace(hostKeyFile)) {
				hostKeyFile = Path.Combine(secretStoreDirectory, "ssh_host_ecdsa_key");
			}
			hostKeyFile = Environment.ExpandEnvironmentVariables(hostKeyFile);

			IKeyPair hostKey = AfsSshHostKeyStore.LoadOrCreate(hostKeyFile, dataProtectionProvider);
			Console.WriteLine("AFS-Explorer.SshService: host key " + hostKey.KeyAlgorithmName + " " + AfsSshHostKeyStore.GetFingerprint(hostKey));

			IAccessTokenIntrospector bearerIntrospector = null;
			if (settings.AllowBearerLogin) {
				bearerIntrospector = AfsBackendAdministrationIntrospection.CreateFromConfig(settings.TokenValidation);
				if (bearerIntrospector == null) {
					Console.WriteLine(
						"AFS-Explorer.SshService: the 'bearer' login is disabled, because no token validation " +
						"('AfsExplorer:SshService:TokenValidation' with a validating ValidationMode) is configured."
					);
				}
			}

			AfsSshAuthenticator authenticator = new AfsSshAuthenticator(settings, bearerIntrospector);
			AfsSshProfileFileSystemFactory fileSystemFactory = CreateFileSystemFactory(config, mountStoreDirectory, secretStoreDirectory, dataProtectionProvider);

			using (AfsSshServer server = new AfsSshServer(settings, allowList, authenticator, hostKey, fileSystemFactory.Create)) {

				server.Start();
				Console.WriteLine("AFS-Explorer.SshService: listening on " + settings.ListenAddress + ":" + server.LocalPort + " (SFTP + SCP). Press Ctrl+C to stop.");

				ManualResetEvent stopSignal = new ManualResetEvent(false);
				Console.CancelKeyPress += (object sender, ConsoleCancelEventArgs e) => {
					e.Cancel = true;
					stopSignal.Set();
				};
				AppDomain.CurrentDomain.ProcessExit += (object sender, EventArgs e) => stopSignal.Set();

				stopSignal.WaitOne();

				Console.WriteLine("AFS-Explorer.SshService: stopping...");

			}

			return 0;
		}

		private static AfsSshProfileFileSystemFactory CreateFileSystemFactory(
			IConfiguration config, string mountStoreDirectory, string secretStoreDirectory, IDataProtectionProvider dataProtectionProvider
		) {

			string[] allowedLocalRoots = config.GetSection("AfsExplorer:AllowedLocalRoots").Get<string[]>();
			if (allowedLocalRoots == null) {
				allowedLocalRoots = new string[0];
			}

			AfsMountPointDefinition[] defaultMountPoints = config.GetSection("AfsExplorer:DefaultMountPoints").Get<AfsMountPointDefinition[]>();
			if (defaultMountPoints == null) {
				defaultMountPoints = new AfsMountPointDefinition[0];
			}

			AfsRepositoryProviderRegistry registry = new AfsRepositoryProviderRegistry();
			registry.Register(new AfsLocalRepositoryProviderFactory(allowedLocalRoots));
			registry.Register(new AfsUjmwRepositoryProviderFactory());

			if (config.GetValue<bool>("AfsExplorer:EnableOneDrive", true)) {
				AfsOneDriveConnectionManager oneDriveConnectionManager = new AfsOneDriveConnectionManager(
					secretStoreDirectory, new AfsDataProtectionSecretProtector(dataProtectionProvider)
				);
				registry.Register(new AfsOneDriveRepositoryProviderFactory(oneDriveConnectionManager));
			}

			if (config.GetValue<bool>("AfsExplorer:EnableFtp", true)) {
				AfsRemoteConnectionManager remoteConnectionManager = new AfsRemoteConnectionManager(
					secretStoreDirectory, new AfsDataProtectionSecretProtector(dataProtectionProvider)
				);
				registry.Register(new AfsRemoteRepositoryProviderFactory(remoteConnectionManager, AfsRemoteConnectionManager.ProtocolFtp));
				registry.Register(new AfsRemoteRepositoryProviderFactory(remoteConnectionManager, AfsRemoteConnectionManager.ProtocolSftp));
				registry.Register(new AfsRemoteRepositoryProviderFactory(remoteConnectionManager, AfsRemoteConnectionManager.ProtocolGit));
			}

			string displayName = config.GetValue<string>("AfsExplorer:DisplayName");
			if (string.IsNullOrWhiteSpace(displayName)) {
				displayName = "AFS-Explorer";
			}

			return new AfsSshProfileFileSystemFactory(
				new AfsJsonFileMountTreeStore(mountStoreDirectory), registry, defaultMountPoints, displayName + " (SSH)"
			);
		}

		/// <summary>
		/// Creates a password hash for the configuration ('--pbkdf2' for the PBKDF2 format).
		/// The password is read from the console without echo, if it is not passed as argument.
		/// </summary>
		private static int HashPassword(string[] args) {

			bool usePbkdf2 = false;
			string password = null;

			for (int i = 1; i < args.Length; i++) {

				if (string.Equals(args[i], "--pbkdf2", StringComparison.OrdinalIgnoreCase)) {
					usePbkdf2 = true;
				}
				else {
					password = args[i];
				}

			}

			if (password == null) {

				Console.Write("Password: ");
				password = ReadHiddenLine();
				Console.Write("Repeat password: ");
				string repeated = ReadHiddenLine();

				if (!string.Equals(password, repeated, StringComparison.Ordinal)) {
					Console.Error.WriteLine("The passwords do not match.");
					return 1;
				}

			}

			if (string.IsNullOrEmpty(password)) {
				Console.Error.WriteLine("The password must not be empty.");
				return 1;
			}

			if (usePbkdf2) {
				Console.WriteLine(AfsPasswordHash.CreatePbkdf2(password, AfsPasswordHash.DefaultPbkdf2Iterations));
			}
			else {
				Console.WriteLine(AfsPasswordHash.CreateSha256(password));
			}

			return 0;
		}

		private static string ReadHiddenLine() {

			if (Console.IsInputRedirected) {
				return Console.ReadLine();
			}

			StringBuilder input = new StringBuilder();

			while (true) {

				ConsoleKeyInfo key = Console.ReadKey(true);

				if (key.Key == ConsoleKey.Enter) {
					Console.WriteLine();
					break;
				}

				if (key.Key == ConsoleKey.Backspace) {
					if (input.Length > 0) {
						input.Length = input.Length - 1;
					}
					continue;
				}

				input.Append(key.KeyChar);

			}

			return input.ToString();
		}

	}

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
				new AfsExplorerApplicationHost("SshService", _DisplayName, false),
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
