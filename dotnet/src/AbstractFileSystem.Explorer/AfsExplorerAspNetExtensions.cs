using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Web.UJMW;
using AccessTokenHandling = Security.AccessTokenHandling;

namespace System.IO.Abstraction.Explorer {

	/// <summary>
	/// Options for 'AddAfsExplorer'.
	/// </summary>
	public class AfsExplorerOptions {

		private string _HostKind = "WebService";
		private string _HostDisplayName = "AFS-Explorer";
		private bool _AllowMountConfiguration = true;
		private bool _ExposeRepositoryEndpoint = true;
		private string _RoutePrefix = "afs-explorer";
		private IAfsMountTreeStore _MountTreeStore = null;
		private Func<IServiceProvider, IAfsProfileContext> _ProfileContextFactory = null;
		private IAfsShellConvenienceProvider _ShellProvider = null;
		private Func<string, AfsMountPointDefinition[]> _DefaultMountPointsFactory = null;
		private List<IAfsRepositoryProviderFactory> _ProviderFactories = new List<IAfsRepositoryProviderFactory>();
		private AfsOneDriveConnectionManager _OneDriveConnectionManager = null;
		private AfsRemoteConnectionManager _RemoteConnectionManager = null;
		private AfsBackendAdministrationSettings _BackendAdministration = new AfsBackendAdministrationSettings();
		private AfsMountCacheSettings _MountCache = new AfsMountCacheSettings();

		/// <summary>
		/// Enables the FTP/FTPS, SFTP and Git integration (provider types 'ftp', 'sftp' and 'git' + connection management), if set.
		/// </summary>
		public AfsRemoteConnectionManager RemoteConnectionManager {
			get {
				return _RemoteConnectionManager;
			}
			set {
				_RemoteConnectionManager = value;
			}
		}

		/// <summary>
		/// Enables the OneDrive integration (provider type 'onedrive' + connection management), if set.
		/// </summary>
		public AfsOneDriveConnectionManager OneDriveConnectionManager {
			get {
				return _OneDriveConnectionManager;
			}
			set {
				_OneDriveConnectionManager = value;
			}
		}

		/// <summary>
		/// Controls the backend administration service (disabled by default). If enabled, its methods are published
		/// on the same UJMW route as the IAfsRepository ('{RoutePrefix}/api/repository') and protected via AuthTokenHandling.
		/// </summary>
		public AfsBackendAdministrationSettings BackendAdministration {
			get {
				return _BackendAdministration;
			}
		}

		/// <summary>
		/// Settings for mounts with 'EnableCaching' (cache directory, size limit, time to live).
		/// </summary>
		public AfsMountCacheSettings MountCache {
			get {
				return _MountCache;
			}
		}

		/// <summary>
		/// For example 'WebService' or 'Desktop'.
		/// </summary>
		public string HostKind {
			get {
				return _HostKind;
			}
			set {
				_HostKind = value;
			}
		}

		public string HostDisplayName {
			get {
				return _HostDisplayName;
			}
			set {
				_HostDisplayName = value;
			}
		}

		public bool AllowMountConfiguration {
			get {
				return _AllowMountConfiguration;
			}
			set {
				_AllowMountConfiguration = value;
			}
		}

		/// <summary>
		/// If enabled (default), the AfsAggregationPipe of the current profile (composed from its mount configuration)
		/// is published as regular IAfsRepository UJMW endpoint at '{RoutePrefix}/api/repository'.
		/// This endpoint can be mounted by other hosts (for example via the provider type 'ujmw').
		/// </summary>
		public bool ExposeRepositoryEndpoint {
			get {
				return _ExposeRepositoryEndpoint;
			}
			set {
				_ExposeRepositoryEndpoint = value;
			}
		}

		/// <summary>
		/// The route prefix for the UI, the UJMW services and the content endpoints (without leading/trailing '/').
		/// </summary>
		public string RoutePrefix {
			get {
				return _RoutePrefix;
			}
			set {
				_RoutePrefix = value;
			}
		}

		/// <summary>
		/// The store for the mount points (default: in-memory).
		/// </summary>
		public IAfsMountTreeStore MountTreeStore {
			get {
				return _MountTreeStore;
			}
			set {
				_MountTreeStore = value;
			}
		}

		/// <summary>
		/// Resolves the profile of the current request (default: one fixed profile named 'default').
		/// </summary>
		public Func<IServiceProvider, IAfsProfileContext> ProfileContextFactory {
			get {
				return _ProfileContextFactory;
			}
			set {
				_ProfileContextFactory = value;
			}
		}

		/// <summary>
		/// The shell convenience provider (default: AfsGenericShellConvenienceProvider).
		/// </summary>
		public IAfsShellConvenienceProvider ShellProvider {
			get {
				return _ShellProvider;
			}
			set {
				_ShellProvider = value;
			}
		}

		/// <summary>
		/// Provides the initial mount points for profiles, which have not been configured yet.
		/// </summary>
		public Func<string, AfsMountPointDefinition[]> DefaultMountPointsFactory {
			get {
				return _DefaultMountPointsFactory;
			}
			set {
				_DefaultMountPointsFactory = value;
			}
		}

		/// <summary>
		/// The provider types, which can be mounted (if empty, 'local' (unrestricted) and 'ujmw' are registered).
		/// </summary>
		public List<IAfsRepositoryProviderFactory> ProviderFactories {
			get {
				return _ProviderFactories;
			}
		}

	}

	/// <summary>
	/// ASP.NET Core integration of the AFS-Explorer.
	/// </summary>
	public static class AfsExplorerAspNetExtensions {

		private const string _ResourcePrefix = "AfsExplorerUi/";

		/// <summary>
		/// The (shared) route of the IAfsRepository and the IAfsBackendAdministrationService (below the route prefix).
		/// </summary>
		public const string RepositoryRoute = "/api/repository";

		/// <summary>
		/// Wires AuthTokenHandling as UJMW auth header evaluator (only the administration contract requires a token).
		/// </summary>
		private static void ConfigureTokenValidation(AfsBackendAdministrationSettings settings) {

			AccessTokenHandling.IAccessTokenIntrospector introspector = settings.Introspector;

			AccessTokenHandling.AccessTokenValidator.ConfigureTokenValidation(
				new AfsExplorerAuthRequirementsProvider(settings),
				(string tokenSource, Type contractType, MethodInfo targetMethod, string callingMachine, Func<string> tryReadJwtIssuer) => introspector
			);

			UjmwHostConfiguration.SetAuthHeaderEvaluator(
				(AuthHeaderValidationMethod)AccessTokenHandling.AccessTokenValidator.TryValidateHttpAuthHeader
			);

		}

		/// <summary>
		/// Registers the AFS-Explorer services (incl. the UJMW controllers).
		/// Note: 'IMvcBuilder.AddNewtonsoftJson()' should be used by the host.
		/// </summary>
		public static IServiceCollection AddAfsExplorer(this IServiceCollection services, Action<AfsExplorerOptions> configure) {

			AfsExplorerOptions options = new AfsExplorerOptions();
			if (configure != null) {
				configure.Invoke(options);
			}

			if (string.IsNullOrWhiteSpace(options.MountCache.CacheDirectory)) {
				string hostKind = options.HostKind;
				if (string.IsNullOrWhiteSpace(hostKind)) {
					hostKind = "Default";
				}
				options.MountCache.CacheDirectory = Path.Combine(
					Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AFS-Cache", hostKind
				);
			}

			AfsRepositoryProviderRegistry registry = new AfsRepositoryProviderRegistry();
			if (options.ProviderFactories.Count == 0) {
				options.ProviderFactories.Add(new AfsLocalRepositoryProviderFactory(new string[0]));
				options.ProviderFactories.Add(new AfsUjmwRepositoryProviderFactory());
			}
			bool hasOneDriveFactory = options.ProviderFactories.Any(
				(IAfsRepositoryProviderFactory f) => f.Descriptor.ProviderType == AfsOneDriveRepositoryProviderFactory.ProviderTypeName
			);
			if (options.OneDriveConnectionManager != null && !hasOneDriveFactory) {
				options.ProviderFactories.Add(new AfsOneDriveRepositoryProviderFactory(options.OneDriveConnectionManager));
			}
			if (options.RemoteConnectionManager != null) {
				string[] remoteProtocols = new string[] {
					AfsRemoteConnectionManager.ProtocolFtp, AfsRemoteConnectionManager.ProtocolSftp, AfsRemoteConnectionManager.ProtocolGit
				};
				foreach (string protocol in remoteProtocols) {

					bool hasRemoteFactory = options.ProviderFactories.Any(
						(IAfsRepositoryProviderFactory f) => f.Descriptor.ProviderType == protocol
					);
					if (!hasRemoteFactory) {
						options.ProviderFactories.Add(new AfsRemoteRepositoryProviderFactory(options.RemoteConnectionManager, protocol));
					}

				}
			}

			foreach (IAfsRepositoryProviderFactory factory in options.ProviderFactories) {
				registry.Register(factory);
			}

			IAfsMountTreeStore store = options.MountTreeStore;
			if (store == null) {
				store = new AfsInMemoryMountTreeStore();
			}

			IAfsShellConvenienceProvider shellProvider = options.ShellProvider;
			if (shellProvider == null) {
				shellProvider = new AfsGenericShellConvenienceProvider();
			}

			AfsExplorerApplicationHost applicationHost = new AfsExplorerApplicationHost(
				options.HostKind, options.HostDisplayName, options.AllowMountConfiguration
			);

			Func<IServiceProvider, IAfsProfileContext> profileContextFactory = options.ProfileContextFactory;
			if (profileContextFactory == null) {
				AfsFixedProfileContext fixedProfileContext = new AfsFixedProfileContext("default");
				profileContextFactory = (IServiceProvider sp) => fixedProfileContext;
			}

			services.AddSingleton(options);
			services.AddSingleton(registry);
			services.AddSingleton<IAfsMountTreeStore>(store);
			services.AddSingleton<IAfsShellConvenienceProvider>(shellProvider);
			services.AddSingleton<IAfsExplorerApplicationHost>(applicationHost);
			services.AddScoped<IAfsProfileContext>(profileContextFactory);

			// the session manager caches the mount trees -> it must be a singleton,
			// but it has to resolve the profile per request (via IHttpContextAccessor)
			services.AddHttpContextAccessor();
			services.AddSingleton<AfsExplorerSessionManager>((IServiceProvider sp) => {
				IHttpContextAccessor accessor = sp.GetRequiredService<IHttpContextAccessor>();
				AfsExplorerSessionManager sessionManager = new AfsExplorerSessionManager(
					store,
					new AfsRequestProfileContext(accessor),
					registry,
					options.DefaultMountPointsFactory
				);
				sessionManager.MountCache = options.MountCache;

				// after a login/sign-out the cached repositories must be recreated
				if (options.OneDriveConnectionManager != null) {
					options.OneDriveConnectionManager.ConnectionChanged += (string connectionId) => sessionManager.InvalidateAllMountTrees();
				}

				// a changed/deleted FTP/SFTP/Git connection disposes its pool / connectors - the mounts must be recreated
				if (options.RemoteConnectionManager != null) {
					options.RemoteConnectionManager.ConnectionChanged += (string connectionId) => sessionManager.InvalidateAllMountTrees();
				}

				return sessionManager;
			});

			services.AddSingleton<AfsExplorerService>((IServiceProvider sp) => {
				return new AfsExplorerService(
					sp.GetRequiredService<AfsExplorerSessionManager>(),
					applicationHost,
					shellProvider,
					options.BackendAdministration
				);
			});
			services.AddSingleton<IAfsExplorerService>((IServiceProvider sp) => sp.GetRequiredService<AfsExplorerService>());
			services.AddSingleton<IAfsMountConfigurationService, AfsMountConfigurationService>();

			// the whole virtual tree of the current profile (AfsAggregationPipe) as IAfsRepository
			services.AddSingleton<AfsCurrentProfileRepository>((IServiceProvider sp) => {
				return new AfsCurrentProfileRepository(sp.GetRequiredService<AfsExplorerSessionManager>());
			});
			services.AddSingleton<IAfsRepository>((IServiceProvider sp) => sp.GetRequiredService<AfsCurrentProfileRepository>());

			services.AddSingleton(options.BackendAdministration);
			services.AddSingleton<IAfsBackendAdministrationService>((IServiceProvider sp) => {
				return new AfsBackendAdministrationService(
					sp.GetRequiredService<AfsExplorerSessionManager>(),
					applicationHost,
					options.BackendAdministration,
					options.OneDriveConnectionManager,
					options.RemoteConnectionManager
				);
			});

			if (options.OneDriveConnectionManager != null) {
				services.AddSingleton(options.OneDriveConnectionManager);
			}

			if (options.RemoteConnectionManager != null) {
				services.AddSingleton(options.RemoteConnectionManager);
			}

			// remote hosts: the administration methods are protected via AuthTokenHandling (token + scope)
			bool useTokenValidation = (
				options.BackendAdministration.IsEnabled &&
				!options.BackendAdministration.IsTrustedHost &&
				options.BackendAdministration.Introspector != null
			);
			if (useTokenValidation) {
				ConfigureTokenValidation(options.BackendAdministration);
			}

			string prefix = options.RoutePrefix.Trim('/');

			services.AddDynamicUjmwControllers((r) => {

				r.AddControllerFor<IAfsExplorerService>((c) => {
					c.ControllerRoute = prefix + "/api/explorer";
					c.EnableRequestSidechannel = false;
					c.EnableResponseSidechannel = false;
				});

				r.AddControllerFor<IAfsMountConfigurationService>((c) => {
					c.ControllerRoute = prefix + "/api/mounts";
					c.EnableRequestSidechannel = false;
					c.EnableResponseSidechannel = false;
				});

				// the repository and the administration share one route (the UJMW method names are disjoint),
				// so that a mounted 'ujmw' endpoint can also be administrated (if the token has the required scope)
				if (options.ExposeRepositoryEndpoint) {
					r.AddControllerFor<IAfsRepository>((c) => {
						c.ControllerRoute = prefix + RepositoryRoute;
						c.EnableRequestSidechannel = false;
						c.EnableResponseSidechannel = false;
					});
				}

				if (options.BackendAdministration.IsEnabled) {
					r.AddControllerFor<IAfsBackendAdministrationService>((c) => {
						c.ControllerRoute = prefix + RepositoryRoute;
						c.EnableRequestSidechannel = false;
						c.EnableResponseSidechannel = false;
						c.EnableAuthHeaderEvaluatorHook = useTokenValidation;
					});
				}

			});

			return services;
		}

		/// <summary>
		/// Maps the embedded UI and the content endpoints (download, upload, icons).
		/// </summary>
		public static IEndpointRouteBuilder MapAfsExplorer(this IEndpointRouteBuilder endpoints) {

			AfsExplorerOptions options = endpoints.ServiceProvider.GetRequiredService<AfsExplorerOptions>();
			string prefix = "/" + options.RoutePrefix.Trim('/');

			endpoints.MapGet(prefix, (HttpContext context) => {
				//endpoint routing ignores a trailing slash, so "/prefix/" also lands here
				string requestPath = context.Request.Path.Value;
				if (requestPath != null && requestPath.EndsWith("/")) {
					return HandleUiResource(context);
				}
				context.Response.Redirect(context.Request.PathBase + prefix + "/" + context.Request.QueryString);
				return Threading.Tasks.Task.CompletedTask;
			});

			endpoints.MapGet(prefix + "/content/download", (RequestDelegate)HandleDownload);
			endpoints.MapPost(prefix + "/content/upload", (RequestDelegate)HandleUpload);
			endpoints.MapGet(prefix + "/content/icon", (RequestDelegate)HandleIcon);
			endpoints.MapPost(prefix + "/mount-admin/{method}", (RequestDelegate)HandleMountAdminForwarding);

			endpoints.MapGet(prefix + "/{**file}", (RequestDelegate)HandleUiResource);

			return endpoints;
		}

		private static Net.Http.HttpClient _ForwardingHttpClient = CreateForwardingHttpClient();

		private static Net.Http.HttpClient CreateForwardingHttpClient() {

			Net.Http.HttpClient client = new Net.Http.HttpClient();
			client.Timeout = TimeSpan.FromSeconds(100);

			return client;
		}

		/// <summary>
		/// Returns the 'ujmw' mount of the given mount path (or null).
		/// </summary>
		private static AfsMountPointDefinition FindUjmwMount(AfsMountPointDefinition[] mountPoints, string mountPath) {

			if (mountPoints == null || string.IsNullOrWhiteSpace(mountPath)) {
				return null;
			}

			foreach (AfsMountPointDefinition mountPoint in mountPoints) {

				bool isUjmw = string.Equals(mountPoint.ProviderType, AfsUjmwRepositoryProviderFactory.ProviderTypeName, StringComparison.OrdinalIgnoreCase);
				if (isUjmw && string.Equals(mountPoint.MountPath, mountPath, StringComparison.OrdinalIgnoreCase)) {
					return mountPoint;
				}

			}

			return null;
		}

		/// <summary>
		/// Forwards an administration call of the UI to the UJMW endpoint of a 'ujmw' mount of the current profile.
		/// The administration shares its route with the repository, so the mount url is used as it is
		/// (together with the authorization header of the mount, which never leaves the server).
		/// </summary>
		private static async Threading.Tasks.Task HandleMountAdminForwarding(HttpContext context) {

			string method = context.Request.RouteValues["method"] as string;
			string mountPath = context.Request.Query["mountPath"];

			// only methods of the administration contract can be forwarded (no path injection into the target url)
			bool isAdministrationMethod = typeof(IAfsBackendAdministrationService).GetMethods().Any(
				(MethodInfo m) => string.Equals(m.Name, method, StringComparison.Ordinal)
			);
			if (!isAdministrationMethod) {
				context.Response.StatusCode = 400;
				await context.Response.WriteAsync("Unknown administration method.");
				return;
			}

			AfsExplorerSessionManager sessionManager = context.RequestServices.GetRequiredService<AfsExplorerSessionManager>();
			AfsMountPointDefinition mount = FindUjmwMount(sessionManager.GetCurrentMountPoints(), mountPath);

			string url = null;
			if (mount != null && mount.Settings != null) {
				mount.Settings.TryGetValue(AfsUjmwRepositoryProviderFactory.UrlSetting, out url);
			}

			if (string.IsNullOrWhiteSpace(url)) {
				context.Response.StatusCode = 404;
				await context.Response.WriteAsync("There is no 'ujmw' mount at '" + mountPath + "'.");
				return;
			}

			string authorizationHeader = null;
			mount.Settings.TryGetValue(AfsUjmwRepositoryProviderFactory.AuthorizationHeaderSetting, out authorizationHeader);

			string body;
			using (StreamReader reader = new StreamReader(context.Request.Body, Text.Encoding.UTF8)) {
				body = await reader.ReadToEndAsync();
			}

			string targetUrl = url.Trim().TrimEnd('/') + "/" + method;

			using (Net.Http.HttpRequestMessage request = new Net.Http.HttpRequestMessage(Net.Http.HttpMethod.Post, targetUrl)) {

				request.Content = new Net.Http.StringContent(body, Text.Encoding.UTF8, "application/json");
				if (!string.IsNullOrWhiteSpace(authorizationHeader)) {
					request.Headers.TryAddWithoutValidation("Authorization", authorizationHeader.Trim());
				}

				Net.Http.HttpResponseMessage response;
				try {
					response = await _ForwardingHttpClient.SendAsync(request);
				}
				catch (Net.Http.HttpRequestException ex) {
					context.Response.StatusCode = 502;
					await context.Response.WriteAsync("The endpoint '" + url + "' is not reachable: " + ex.Message);
					return;
				}
				catch (Threading.Tasks.TaskCanceledException) {
					context.Response.StatusCode = 504;
					await context.Response.WriteAsync("The endpoint '" + url + "' did not respond in time.");
					return;
				}

				using (response) {

					byte[] responseBody = await response.Content.ReadAsByteArrayAsync();
					context.Response.StatusCode = (int)response.StatusCode;

					// failures often come without a body (e.g. 401/403 of the auth header evaluator)
					// -> make them transparent for the UI (target url and reason phrase)
					if (!response.IsSuccessStatusCode) {
						string detail = Text.Encoding.UTF8.GetString(responseBody);
						string message = "'" + targetUrl + "' responded " + (int)response.StatusCode + " (" + response.ReasonPhrase + ")";
						if (!string.IsNullOrWhiteSpace(detail)) {
							message = message + ": " + detail;
						}
						context.Response.ContentType = "text/plain; charset=utf-8";
						await context.Response.WriteAsync(message);
						return;
					}

					context.Response.ContentType = "application/json";
					if (response.Content.Headers.ContentType != null) {
						context.Response.ContentType = response.Content.Headers.ContentType.ToString();
					}
					await context.Response.Body.WriteAsync(responseBody, 0, responseBody.Length);

				}

			}

		}

    private static Threading.Tasks.Task HandleDownload(HttpContext context) {

      AfsExplorerService service = context.RequestServices.GetRequiredService<AfsExplorerService>();
      string path = context.Request.Query["path"];
      bool inline = (context.Request.Query["inline"] == "1");

      IAfsRepository repository;
      string fileKey;
      try {
        service.ResolveFile(path, out repository, out fileKey);
      }
      catch (Exception ex) {
        context.Response.StatusCode = 404;
        return context.Response.WriteAsync(ex.Message);
      }

      string fileName = AfsPathUtil.GetName(path);
      context.Response.ContentType = AfsMimeTypes.GetMimeTypeByFileName(fileName);

      string disposition = "attachment";
      if (inline) {
        disposition = "inline";
      }
      context.Response.Headers["Content-Disposition"] = disposition + "; filename*=UTF-8''" + Uri.EscapeDataString(fileName);

      // the repository API is synchronous -> buffer into a temp file stream to avoid sync IO on the response
      return WriteRepositoryFileToResponse(context, repository, fileKey);
    }

    private static async Threading.Tasks.Task WriteRepositoryFileToResponse(HttpContext context, IAfsRepository repository, string fileKey) {

      string tempFile = Path.GetTempFileName();

      try {

        using (FileStream tempStream = new FileStream(tempFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None)) {

          AfsContentTransfer.ReadFileToStream(repository, fileKey, tempStream);
          tempStream.Position = 0;
          context.Response.ContentLength = tempStream.Length;
          await tempStream.CopyToAsync(context.Response.Body);

        }

      }
      finally {
        File.Delete(tempFile);
      }

    }

    private static async Threading.Tasks.Task HandleUpload(HttpContext context) {

      AfsExplorerService service = context.RequestServices.GetRequiredService<AfsExplorerService>();
      string directory = context.Request.Query["directory"];
      string fileName = context.Request.Query["name"];
      bool overwrite = (context.Request.Query["overwrite"] == "1");

      string tempFile = Path.GetTempFileName();

      try {

        using (FileStream tempStream = new FileStream(tempFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None)) {

          // buffer asynchronously, because the repository API is synchronous
          await context.Request.Body.CopyToAsync(tempStream);
          tempStream.Position = 0;

          string resultingPath = service.UploadFile(directory, fileName, context.Request.ContentType, tempStream, overwrite);
          context.Response.ContentType = "application/json";
          await context.Response.WriteAsync(Newtonsoft.Json.JsonConvert.SerializeObject(new { path = resultingPath }));

        }

      }
      catch (Exception ex) {
        context.Response.StatusCode = 409;
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(Newtonsoft.Json.JsonConvert.SerializeObject(new { error = ex.Message }));
      }
      finally {
        File.Delete(tempFile);
      }

    }

    private static Threading.Tasks.Task HandleIcon(HttpContext context) {

      IAfsShellConvenienceProvider shellProvider = context.RequestServices.GetRequiredService<IAfsShellConvenienceProvider>();
      string iconKey = context.Request.Query["key"];

      int sizePx;
      if (!int.TryParse(context.Request.Query["size"], out sizePx) || sizePx < 8 || sizePx > 256) {
        sizePx = 16;
      }

      byte[] png = null;
      if (!string.IsNullOrEmpty(iconKey)) {
        png = shellProvider.LoadIconPng(iconKey, sizePx);
      }

      if (png == null) {
        context.Response.StatusCode = 404;
        return Threading.Tasks.Task.CompletedTask;
      }

      context.Response.ContentType = "image/png";
      context.Response.Headers["Cache-Control"] = "max-age=3600";

      return context.Response.Body.WriteAsync(png, 0, png.Length);
    }

    private static Threading.Tasks.Task HandleUiResource(HttpContext context) {

      string file = context.Request.RouteValues["file"] as string;
      if (string.IsNullOrEmpty(file)) {
        file = "index.html";
      }

      if (file.Contains("..")) {
        context.Response.StatusCode = 400;
        return Threading.Tasks.Task.CompletedTask;
      }

      Assembly assembly = typeof(AfsExplorerAspNetExtensions).Assembly;
      Stream resourceStream = assembly.GetManifestResourceStream(_ResourcePrefix + file.Replace('\\', '/'));
      if (resourceStream == null) {
        context.Response.StatusCode = 404;
        return Threading.Tasks.Task.CompletedTask;
      }

      context.Response.ContentType = GetUiContentType(file);
      context.Response.Headers["Cache-Control"] = "no-cache";

      return CopyAndDispose(resourceStream, context.Response.Body);
    }

    private static async Threading.Tasks.Task CopyAndDispose(Stream source, Stream target) {

      using (source) {
        await source.CopyToAsync(target);
      }

    }

    private static string GetUiContentType(string file) {

      string extension = Path.GetExtension(file).ToLowerInvariant();

      if (extension == ".html") {
        return "text/html; charset=utf-8";
      }
      if (extension == ".js") {
        return "text/javascript; charset=utf-8";
      }
      if (extension == ".css") {
        return "text/css; charset=utf-8";
      }
      if (extension == ".svg") {
        return "image/svg+xml";
      }

      return AfsMimeTypes.GetMimeTypeByFileName(file);
    }

  }

  /// <summary>
  /// Resolves the profile via the IAfsProfileContext, which is registered (scoped) for the current request.
  /// </summary>
  internal class AfsRequestProfileContext : IAfsProfileContext {

    private IHttpContextAccessor _Accessor;

    public AfsRequestProfileContext(IHttpContextAccessor accessor) {
      _Accessor = accessor;
    }

    public string GetCurrentProfileId() {

      HttpContext context = _Accessor.HttpContext;
      if (context == null) {
        return "default";
      }

      IAfsProfileContext scopedContext = context.RequestServices.GetRequiredService<IAfsProfileContext>();

      return scopedContext.GetCurrentProfileId();
    }

  }

}
