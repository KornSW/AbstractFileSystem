using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Generic;
using System.Reflection;
using System.Web.UJMW;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Options for 'AddAfsExplorer'.
  /// </summary>
  public class AfsExplorerOptions {

    private string _HostKind = "WebService";
    private string _HostDisplayName = "AFS-Explorer";
    private bool _AllowMountConfiguration = true;
    private string _RoutePrefix = "afs-explorer";
    private IAfsMountTreeStore _MountTreeStore = null;
    private Func<IServiceProvider, IAfsProfileContext> _ProfileContextFactory = null;
    private IAfsShellConvenienceProvider _ShellProvider = null;
    private Func<string, AfsMountPointDefinition[]> _DefaultMountPointsFactory = null;
    private List<IAfsRepositoryProviderFactory> _ProviderFactories = new List<IAfsRepositoryProviderFactory>();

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
    /// Registers the AFS-Explorer services (incl. the UJMW controllers).
    /// Note: 'IMvcBuilder.AddNewtonsoftJson()' should be used by the host.
    /// </summary>
    public static IServiceCollection AddAfsExplorer(this IServiceCollection services, Action<AfsExplorerOptions> configure) {

      AfsExplorerOptions options = new AfsExplorerOptions();
      if (configure != null) {
        configure.Invoke(options);
      }

      AfsRepositoryProviderRegistry registry = new AfsRepositoryProviderRegistry();
      if (options.ProviderFactories.Count == 0) {
        options.ProviderFactories.Add(new AfsLocalRepositoryProviderFactory(new string[0]));
        options.ProviderFactories.Add(new AfsUjmwRepositoryProviderFactory());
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
        return new AfsExplorerSessionManager(
          store,
          new AfsRequestProfileContext(accessor),
          registry,
          options.DefaultMountPointsFactory
        );
      });

      services.AddSingleton<AfsExplorerService>();
      services.AddSingleton<IAfsExplorerService>((IServiceProvider sp) => sp.GetRequiredService<AfsExplorerService>());
      services.AddSingleton<IAfsMountConfigurationService, AfsMountConfigurationService>();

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

      endpoints.MapGet(prefix + "/{**file}", (RequestDelegate)HandleUiResource);

      return endpoints;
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
