using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Security.AccessTokenHandling;
using System.Collections.Generic;
using System.IO.Abstraction.Explorer.Security;

namespace System.IO.Abstraction.Explorer.WebService {

  /// <summary>
  /// Stand-alone WebService host for the AFS-Explorer.
  /// </summary>
  public static class Program {

    /// <summary>
    /// Entry point.
    /// </summary>
    public static void Main(string[] args) {

      WebApplicationBuilder builder = WebApplication.CreateBuilder(args);
      IConfiguration config = builder.Configuration;

      string mountStoreDirectory = config.GetValue<string>("AfsExplorer:MountStoreDirectory");
      if (string.IsNullOrWhiteSpace(mountStoreDirectory)) {
        mountStoreDirectory = Path.Combine(AppContext.BaseDirectory, "MountTrees");
      }

      string[] allowedLocalRoots = config.GetSection("AfsExplorer:AllowedLocalRoots").Get<string[]>();
      if (allowedLocalRoots == null) {
        allowedLocalRoots = new string[0];
      }

      AfsMountPointDefinition[] defaultMountPoints = config.GetSection("AfsExplorer:DefaultMountPoints").Get<AfsMountPointDefinition[]>();
      if (defaultMountPoints == null) {
        defaultMountPoints = new AfsMountPointDefinition[0];
      }

      // internet-facing: an invalid allowlist must fail at startup (fail closed)
      AfsClientAllowList allowList = AfsClientAllowList.Parse(config.GetValue<string>("AfsExplorer:AllowedClients"));
      if (!allowList.IsUnrestricted) {
        Console.WriteLine("AFS-Explorer: only the following clients are allowed: " + allowList.Definition);
      }

      builder.Services.AddControllers().AddNewtonsoftJson();

      // secrets (client secrets, refresh tokens) are encrypted with a persistent key ring,
      // otherwise they could not be decrypted anymore after a restart
      string secretStoreDirectory = config.GetValue<string>("AfsExplorer:SecretStoreDirectory");
      if (string.IsNullOrWhiteSpace(secretStoreDirectory)) {
        secretStoreDirectory = Path.Combine(mountStoreDirectory, "Secrets");
      }
      secretStoreDirectory = Environment.ExpandEnvironmentVariables(secretStoreDirectory);

      DirectoryInfo keyRingDirectory = new DirectoryInfo(Path.Combine(secretStoreDirectory, "KeyRing"));
      keyRingDirectory.Create();

      bool enableOneDrive = config.GetValue<bool>("AfsExplorer:EnableOneDrive", true);
      bool enableRemoteConnections = config.GetValue<bool>("AfsExplorer:EnableFtp", true);

      bool enableAdministration = config.GetValue<bool>("AfsExplorer:Administration:Enabled", true);
      string requiredApiPermission = config.GetValue<string>("AfsExplorer:Administration:RequiredApiPermission");
      if (string.IsNullOrWhiteSpace(requiredApiPermission)) {
        requiredApiPermission = AfsBackendAdministrationSettings.DefaultRequiredApiPermission;
      }

      // the administration is only reachable with a validated token (fail closed, if not configured)
      AuthTokenConfig authTokenConfig = config.GetSection("AfsExplorer:Administration:TokenValidation").Get<AuthTokenConfig>();
      IAccessTokenIntrospector administrationIntrospector = AfsBackendAdministrationIntrospection.CreateFromConfig(authTokenConfig);
      if (enableAdministration && administrationIntrospector == null) {
        Console.WriteLine(
          "AFS-Explorer: the backend administration is disabled, because no token validation " +
          "('AfsExplorer:Administration:TokenValidation' with ValidationMode 'LOCAL_JWT_VALIDATION' or 'OAUTH_INTROSPECTION_ENDPOINT') is configured."
        );
        enableAdministration = false;
      }

      // the connection manager needs the data protection provider before the DI container is built
      IDataProtectionProvider dataProtectionProvider = DataProtectionProvider.Create(keyRingDirectory, (IDataProtectionBuilder b) => {
        b.SetApplicationName("KornSW.AFS.Explorer.WebService");
        if (OperatingSystem.IsWindows()) {
          b.ProtectKeysWithDpapi(protectToLocalMachine: true);
        }
      });

      AfsOneDriveConnectionManager oneDriveConnectionManager = null;
      if (enableOneDrive) {
        oneDriveConnectionManager = new AfsOneDriveConnectionManager(
          secretStoreDirectory, new AfsDataProtectionSecretProtector(dataProtectionProvider)
        );
      }

      AfsRemoteConnectionManager remoteConnectionManager = null;
      if (enableRemoteConnections) {
        remoteConnectionManager = new AfsRemoteConnectionManager(
          secretStoreDirectory, new AfsDataProtectionSecretProtector(dataProtectionProvider)
        );
      }

      builder.Services.AddAfsExplorer((AfsExplorerOptions options) => {

        options.HostKind = "WebService";
        string displayName = config.GetValue<string>("AfsExplorer:DisplayName");
        if (string.IsNullOrWhiteSpace(displayName)) {
          displayName = "AFS-Explorer (WebService)";
        }

        options.HostDisplayName = displayName;
        options.AllowMountConfiguration = config.GetValue<bool>("AfsExplorer:AllowMountConfiguration", true);
        options.MountTreeStore = new AfsJsonFileMountTreeStore(mountStoreDirectory);
        options.ProfileContextFactory = (IServiceProvider sp) => new AfsHttpProfileContext(sp.GetRequiredService<IHttpContextAccessor>());
        options.DefaultMountPointsFactory = (string profileId) => CloneMountPoints(defaultMountPoints);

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
          "AFS-Explorer: the backend administration is enabled (" + authTokenConfig.ValidationMode + ") on the UJMW route " +
          "'/afs-explorer" + AfsExplorerAspNetExtensions.RepositoryRoute + "' and requires the scope 'API:" + requiredApiPermission + "'."
        );
      }

      WebApplication app = builder.Build();

      app.UseAfsClientAllowList(allowList);
      app.MapControllers();
      app.MapAfsExplorer();
      app.MapGet("/", (HttpContext context) => {
        context.Response.Redirect("/afs-explorer/");
        return Threading.Tasks.Task.CompletedTask;
      });

      app.Run();

    }

    private static AfsMountPointDefinition[] CloneMountPoints(AfsMountPointDefinition[] source) {

      List<AfsMountPointDefinition> result = new List<AfsMountPointDefinition>();

      foreach (AfsMountPointDefinition mountPoint in source) {

        AfsMountPointDefinition clone = new AfsMountPointDefinition();
        clone.MountPath = mountPoint.MountPath;
        clone.ProviderType = mountPoint.ProviderType;
        clone.IsReadOnly = mountPoint.IsReadOnly;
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
  /// Uses the authenticated user name as profile (otherwise 'default').
  /// </summary>
  public class AfsHttpProfileContext : IAfsProfileContext {

    private IHttpContextAccessor _Accessor;

    public AfsHttpProfileContext(IHttpContextAccessor accessor) {
      _Accessor = accessor;
    }

    /// <summary>
    /// Returns the name of the authenticated user or 'default'.
    /// </summary>
    public string GetCurrentProfileId() {

      HttpContext context = _Accessor.HttpContext;

      if (context != null && context.User != null && context.User.Identity != null && context.User.Identity.IsAuthenticated) {
        return context.User.Identity.Name;
      }

      return "default";
    }

  }

}
