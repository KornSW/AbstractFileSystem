using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Security.AccessTokenHandling;
using System.IO.Abstraction.Explorer;
using System.IO.Abstraction.Explorer.Security;
using System.IO.Abstraction.Explorer.Ssh;

namespace System.IO.Abstraction.ProxyService {

	// Program.cs = application specific half of the Program (the hosting half lives in 'Program.Main.cs').
	//
	// The AFS-ProxyService publishes the configured AFS mount trees
	//  - via UJMW (HTTP/HTTPS, route '/afs-explorer/api/...'), incl. the token protected backend administration
	//    (mounts, OneDrive / FTP / SFTP / Git connections), which is used by the AFS-Explorer Desktop ('ujmw' mount)
	//  - via SSH (SFTP subsystem + SCP), see 'AfsSftpHostedService'.
	// The security configuration (allowlists, token validation, SSH users, certificates) is ONLY read from the
	// appsettings.json - it can never be changed remotely.

	public static partial class Program {

		private const string _LogLabel = "AFS-ProxyService: ";

		static partial void OnConfigureServices(IServiceCollection services, IConfiguration config) {

			string mountStoreDirectory = config.GetValue<string>("AfsExplorer:MountStoreDirectory");
			if (string.IsNullOrWhiteSpace(mountStoreDirectory)) {
				mountStoreDirectory = Path.Combine(AppContext.BaseDirectory, "MountTrees");
			}
			mountStoreDirectory = Environment.ExpandEnvironmentVariables(mountStoreDirectory);

			string secretStoreDirectory = config.GetValue<string>("AfsExplorer:SecretStoreDirectory");
			if (string.IsNullOrWhiteSpace(secretStoreDirectory)) {
				secretStoreDirectory = Path.Combine(mountStoreDirectory, "Secrets");
			}
			secretStoreDirectory = Environment.ExpandEnvironmentVariables(secretStoreDirectory);

			string[] allowedLocalRoots = config.GetSection("AfsExplorer:AllowedLocalRoots").Get<string[]>();
			if (allowedLocalRoots == null) {
				allowedLocalRoots = new string[0];
			}

			AfsMountPointDefinition[] defaultMountPoints = config.GetSection("AfsExplorer:DefaultMountPoints").Get<AfsMountPointDefinition[]>();
			if (defaultMountPoints == null) {
				defaultMountPoints = new AfsMountPointDefinition[0];
			}

			string displayName = config.GetValue<string>("AfsExplorer:DisplayName");
			if (string.IsNullOrWhiteSpace(displayName)) {
				displayName = "AFS-ProxyService";
			}

			// internet-facing: an invalid allowlist must fail at startup (fail closed)
			AfsClientAllowList httpAllowList = AfsClientAllowList.Parse(config.GetValue<string>("AfsExplorer:AllowedClients"));
			if (!httpAllowList.IsUnrestricted) {
				Console.WriteLine(_LogLabel + "only the following HTTP clients are allowed: " + httpAllowList.Definition);
			}
			// handed over to 'OnRunApplication' via DI (the SSH endpoint has its own allowlist instance)
			services.AddSingleton<AfsClientAllowList>(httpAllowList);

			// secrets (client secrets, refresh tokens, SSH host key) are encrypted with a persistent key ring - the same
			// application name as the WebService, so that an existing secret store can be taken over
			DirectoryInfo keyRingDirectory = new DirectoryInfo(Path.Combine(secretStoreDirectory, "KeyRing"));
			keyRingDirectory.Create();
			IDataProtectionProvider dataProtectionProvider = DataProtectionProvider.Create(keyRingDirectory, (IDataProtectionBuilder b) => {
				b.SetApplicationName("KornSW.AFS.Explorer.WebService");
				if (OperatingSystem.IsWindows()) {
					b.ProtectKeysWithDpapi(true);
				}
			});

			AfsOneDriveConnectionManager oneDriveConnectionManager = null;
			if (config.GetValue<bool>("AfsExplorer:EnableOneDrive", true)) {
				oneDriveConnectionManager = new AfsOneDriveConnectionManager(
					secretStoreDirectory, new AfsDataProtectionSecretProtector(dataProtectionProvider)
				);
			}

			AfsRemoteConnectionManager remoteConnectionManager = null;
			if (config.GetValue<bool>("AfsExplorer:EnableFtp", true)) {
				remoteConnectionManager = new AfsRemoteConnectionManager(
					secretStoreDirectory, new AfsDataProtectionSecretProtector(dataProtectionProvider)
				);
			}

			// the remote administration (mounts + connections) is only reachable with a validated token (fail closed)
			bool enableAdministration = config.GetValue<bool>("AfsExplorer:Administration:Enabled", true);
			string requiredApiPermission = config.GetValue<string>("AfsExplorer:Administration:RequiredApiPermission");
			if (string.IsNullOrWhiteSpace(requiredApiPermission)) {
				requiredApiPermission = AfsBackendAdministrationSettings.DefaultRequiredApiPermission;
			}
			AuthTokenConfig authTokenConfig = config.GetSection("AfsExplorer:Administration:TokenValidation").Get<AuthTokenConfig>();
			IAccessTokenIntrospector administrationIntrospector = AfsBackendAdministrationIntrospection.CreateFromConfig(authTokenConfig);
			if (enableAdministration && administrationIntrospector == null) {
				Console.WriteLine(
					_LogLabel + "the backend administration is disabled, because no token validation " +
					"('AfsExplorer:Administration:TokenValidation' with ValidationMode 'LOCAL_JWT_VALIDATION' or 'OAUTH_INTROSPECTION_ENDPOINT') is configured."
				);
				enableAdministration = false;
			}

			services.AddControllers().AddNewtonsoftJson();

			services.AddAfsExplorer((AfsExplorerOptions options) => {

				options.HostKind = "ProxyService";
				options.HostDisplayName = displayName;

				// the unprotected mount configuration route is off by default - mounts are changed via the
				// token protected backend administration (e.g. from the AFS-Explorer Desktop)
				options.AllowMountConfiguration = config.GetValue<bool>("AfsExplorer:AllowMountConfiguration", false);

				options.MountTreeStore = new AfsJsonFileMountTreeStore(mountStoreDirectory);
				options.ProfileContextFactory = (IServiceProvider sp) => new AfsHttpProfileContext(sp.GetRequiredService<IHttpContextAccessor>());
				options.DefaultMountPointsFactory = (string profileId) => AfsSshProfileFileSystemFactory.CloneMountPoints(defaultMountPoints, false);

				// a service must restrict the local file system access (if roots are configured)
				options.ProviderFactories.Add(new AfsLocalRepositoryProviderFactory(allowedLocalRoots));
				options.ProviderFactories.Add(new AfsUjmwRepositoryProviderFactory());

				options.OneDriveConnectionManager = oneDriveConnectionManager;
				options.RemoteConnectionManager = remoteConnectionManager;

				options.BackendAdministration.IsEnabled = enableAdministration;
				options.BackendAdministration.IsTrustedHost = false;
				options.BackendAdministration.RequiredApiPermission = requiredApiPermission;
				options.BackendAdministration.Introspector = administrationIntrospector;

			});

			if (enableAdministration) {
				Console.WriteLine(
					_LogLabel + "the backend administration is enabled (" + authTokenConfig.ValidationMode + ") on the UJMW route " +
					"'/afs-explorer" + AfsExplorerAspNetExtensions.RepositoryRoute + "' and requires the scope 'API:" + requiredApiPermission + "'."
				);
			}

			AfsSshServiceSettings sshSettings = config.GetSection("AfsExplorer:SshService").Get<AfsSshServiceSettings>();
			if (sshSettings == null) {
				sshSettings = new AfsSshServiceSettings();
			}

			if (!sshSettings.Enabled) {
				Console.WriteLine(_LogLabel + "the SSH endpoint is disabled ('AfsExplorer:SshService:Enabled').");
				return;
			}

			// internet-facing: an invalid allowlist must fail at startup (fail closed)
			string sshAllowedClients = sshSettings.AllowedClients;
			if (string.IsNullOrWhiteSpace(sshAllowedClients)) {
				sshAllowedClients = config.GetValue<string>("AfsExplorer:AllowedClients");
			}
			AfsClientAllowList sshAllowList = AfsClientAllowList.Parse(sshAllowedClients);

			services.AddHostedService<AfsSftpHostedService>((IServiceProvider sp) => {

				// the same store + registry (incl. the connection managers) as the UJMW endpoints,
				// so that mounts / connections changed via the administration are effective for new SSH logins
				AfsSshProfileFileSystemFactory fileSystemFactory = new AfsSshProfileFileSystemFactory(
					sp.GetRequiredService<IAfsMountTreeStore>(),
					sp.GetRequiredService<AfsRepositoryProviderRegistry>(),
					defaultMountPoints,
					displayName + " (SSH)"
				);

				return new AfsSftpHostedService(
					sshSettings,
					sshAllowList,
					dataProtectionProvider,
					secretStoreDirectory,
					fileSystemFactory,
					sp.GetRequiredService<ILoggerFactory>().CreateLogger("AFS-ProxyService.Ssh")
				);
			});

		}

		static partial void OnRunApplication(
			WebApplication app,
			IConfiguration config,
			IServiceProvider services,
			IWebHostEnvironment environment,
			IHostApplicationLifetime lifetime
		) {

			app.UseAmbientFieldAdapterMiddleware();

			app.UseAfsClientAllowList(services.GetRequiredService<AfsClientAllowList>());

			app.MapControllers();
			app.MapAfsExplorer();

			app.MapGet("/", (HttpContext context) => {
				context.Response.Redirect("/afs-explorer/");
				return Threading.Tasks.Task.CompletedTask;
			});

		}

	}

}
