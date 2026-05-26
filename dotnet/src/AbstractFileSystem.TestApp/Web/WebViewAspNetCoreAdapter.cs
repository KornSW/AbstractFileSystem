using Logging.SmartStandards;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices.JavaScript;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using static System.Windows.Forms.VisualStyles.VisualStyleElement;
using static System.Windows.Forms.VisualStyles.VisualStyleElement.Tab;

namespace AFS.TestApp {

  public sealed class ConfigureServiceArguments {

    public ConfigureServiceArguments(
      //WebHostBuilderContext webHostBuilderContext,
      IServiceCollection services, 
      IConfiguration configuration
    ) {
      //this.WebHostBuilderContext = webHostBuilderContext;
      this.Services = services;
      this.Configuration = configuration;
    }

    //public WebHostBuilderContext WebHostBuilderContext { get; private set; }
    public IServiceCollection Services { get; private set; }
    public IConfiguration Configuration { get; private set; }

  }

  public sealed class RunApplicationArguments {

    public RunApplicationArguments(
      IApplicationBuilder applicationBuilder,
      IServiceProvider services,
      IConfiguration configuration,
      IHostApplicationLifetime hostApplicationLifetime,
      IWebHostEnvironment webHostEnvironment,
      ILoggerFactory loggerFactory
    ) {

      this.ApplicationBuilder = applicationBuilder;
      this.Services = services;
      this.Configuration = configuration;
      this.HostApplicationLifetime = hostApplicationLifetime;
      this.WebHostEnvironment = webHostEnvironment;
      this.LoggerFactory = loggerFactory;
    }

    public IApplicationBuilder ApplicationBuilder { get; private set; }
    public IServiceProvider Services { get; private set; }
    public IConfiguration Configuration { get; private set; }
    public IHostApplicationLifetime HostApplicationLifetime { get; private set; }
    public IWebHostEnvironment WebHostEnvironment { get; private set; }
    public ILoggerFactory LoggerFactory { get; private set; }

  }


  /// <summary>
  /// Hosts the shared ASP.NET Core pipeline in-memory and bridges WebView2 requests into it.
  /// </summary>
  public sealed class WebViewAspNetCoreAdapter : IDisposable {

    private readonly CancellationTokenSource _HostCancellationTokenSource = new CancellationTokenSource();
    private IHost _Host;
    private bool _IsDisposed;




    //private string _BaseAddress = "https://localhost";
    //private string _BaseAddress = "https://" + Guid.NewGuid().ToString().Substring(0,8) + ".localhost";


    private string _BaseAddress = "https://app.local";
    //private string _BaseAddress = "app://local";

    private Func<HttpClient> _HttpClientFactory;

    private readonly bool _ForceKeepingOriginalWindow = true;

    public Func<HttpClient> VirtualHttpClientFactory {
      get {
        return _HttpClientFactory; 
      }
    }

    /// <summary>
    /// Creates a new WebView adapter with an in-memory ASP.NET Core host.
    /// </summary>
    public WebViewAspNetCoreAdapter(
      Assembly primaryAspApplicationAssembly,
      Action<ConfigureServiceArguments> onConfigureServices,
      Action<RunApplicationArguments> onRunApplication
    ) {

      //WAY 1 - LOW LAYER - NO ACCESS TO CONFIGURATION
      //IHostBuilder lowLayerHostBuilder = Host.CreateDefaultBuilder();
      //IConfiguration noWayToGetAConfigurationHere = null;
      //lowLayerHostBuilder.ConfigureWebHostDefaults(
      //  (IWebHostBuilder webBuilder) => WebHostDefaultsConfigurator(
      //    webBuilder, onCunfigureServices, onRunApplication, noWayToGetAConfigurationHere
      //  )
      //);
      //IHost lowLayerHost = lowLayerHostBuilder.Start();


      WebApplicationOptions options = new WebApplicationOptions {
        EnvironmentName = Environments.Development,
        //WebRootPath = "im dateisystem",
        //Args
        ApplicationName = primaryAspApplicationAssembly.FullName
      };

      //WAY 2 - HIGH LAYER (alias 'MinimalHosting')
      WebApplicationBuilder builder = WebApplication.CreateBuilder(options);
      IWebHostBuilder fromAsp = builder.WebHost;
      IConfiguration config = builder.Configuration;
      WebHostDefaultsConfigurator(
        fromAsp, onConfigureServices, onRunApplication, config
      );
      //IWebHost webHost = builder.WebHost.Start();
      WebApplication application = builder.Build();




    //  application.MapGet("/__ping", () => "pong"); //TEMP


      onRunApplication(new RunApplicationArguments(
        application,
        application.Services,
        config,
        application.Lifetime,
        application.Environment,
        application.Services.GetRequiredService<ILoggerFactory>()
      ));

      Thread hostThread = new Thread(
      //Task.Run(
        () => {
          Thread.CurrentThread.IsBackground = true;
          Thread.CurrentThread.SetApartmentState(ApartmentState.MTA);
          SynchronizationContext.SetSynchronizationContext(null);

          application.Start();
          IHost host = application;
          _Host = host;

          //TestServer testServer = (TestServer)_Host.Services.GetRequiredService<IServer>();
          //testServer.AllowSynchronousIO = true;

          _HttpClientFactory = () => {
            HttpClient newClient;
            //newClient = application.GetTestClient();
            newClient =  _Host.GetTestClient();

            //HttpMessageHandler handler = testServer.CreateHandler();
            //newClient = new HttpClient(handler);

            newClient.BaseAddress = new Uri(_BaseAddress);

            //newClient.BaseAddress = new Uri("https://app.local/");

            newClient.Timeout = TimeSpan.FromSeconds(30);
            return newClient;
          };

          //host.RunAsync(_HostCancellationTokenSource.Token);
          //_Host.Run();

          application.Run();
        }//, _HostCancellationTokenSource.Token
      );

      hostThread.IsBackground = true;
      hostThread.SetApartmentState(ApartmentState.MTA);
      hostThread.Start();

    }

    private static void WebHostDefaultsConfigurator(
      IWebHostBuilder webBuilder,
      Action<ConfigureServiceArguments> onConfigureServices,
      Action<RunApplicationArguments> onRunApplication,
      IConfiguration config
    ) {

        webBuilder.UseTestServer();

        webBuilder.ConfigureServices(
          (WebHostBuilderContext context, IServiceCollection services)=>
            onConfigureServices(new ConfigureServiceArguments(services, config))
        );

        //webBuilder.Configure(
        //  (WebHostBuilderContext context, IApplicationBuilder applicationBuilder) => {

        //    IServiceProvider services = applicationBuilder.ApplicationServices;
        //    IWebHostEnvironment hostingEnvironment = context.HostingEnvironment;

        //    IHostApplicationLifetime applicationLifetime = services.GetRequiredService<IHostApplicationLifetime>();
        //    ILoggerFactory loggerFactory = services.GetRequiredService<ILoggerFactory>();

        //    onRunApplication(new RunApplicationArguments(
        //      applicationBuilder,
        //      services,
        //      config,
        //      applicationLifetime,
        //      hostingEnvironment,
        //      loggerFactory
        //    ));

        //  }
        //);
    }

    private static List<Microsoft.Web.WebView2.WinForms.WebView2> _AttachedWebviews = new List<Microsoft.Web.WebView2.WinForms.WebView2>();
    private static Dictionary<CoreWebView2, System.Windows.Forms.Form> _FormsPerCoreWebview = new Dictionary<CoreWebView2, Form>();


    public void Attach(Microsoft.Web.WebView2.WinForms.WebView2 webView2, string navigateTo = "/") {

      lock (_AttachedWebviews) {
        if (_AttachedWebviews.Contains(webView2)) {
          return;
        }
        _AttachedWebviews.Add(webView2);
      }

      Form parentForm = webView2.FindForm();

      if (webView2.CoreWebView2 == null) {

        webView2.CoreWebView2InitializationCompleted += (object sender, CoreWebView2InitializationCompletedEventArgs e) => {
          if (!e.IsSuccess) {
            throw new InvalidOperationException("WebView2 initialization failed.", e.InitializationException);
          }
          this.Attach(webView2.CoreWebView2, parentForm, navigateTo);
        };

        string scheme = _BaseAddress.Substring(0, _BaseAddress.IndexOf(':'));

        if (
          !scheme.Equals("https", StringComparison.CurrentCultureIgnoreCase) &&
          !scheme.Equals("http", StringComparison.CurrentCultureIgnoreCase)
         ) {

          //when using custom schemes (like 'app:') we need to initialize an dedicated 'environment' supporting this...

          string userDataFolder = Path.Combine(
            Path.GetTempPath(), "WebView2-Profile-" + scheme + Guid.NewGuid().ToString("N")
          );

          CoreWebView2CustomSchemeRegistration registration = new CoreWebView2CustomSchemeRegistration(scheme);
          registration.HasAuthorityComponent = true;
          registration.TreatAsSecure = true;

          List<CoreWebView2CustomSchemeRegistration> registrations = new List<CoreWebView2CustomSchemeRegistration>();
          registrations.Add(registration);

          CoreWebView2EnvironmentOptions options = new CoreWebView2EnvironmentOptions(customSchemeRegistrations: registrations);

          CoreWebView2Environment environment = CoreWebView2Environment.CreateAsync(
            options: options, userDataFolder: userDataFolder
          ).GetAwaiter().GetResult();

          webView2.EnsureCoreWebView2Async(environment); 
        }
        else {
          webView2.EnsureCoreWebView2Async();
        }

        //task has startet, but we dont wait to avoid blocking whe messageloop
        //-> the event handler will be called once initialization is complete
        return;
      }

      this.Attach(webView2.CoreWebView2, parentForm, navigateTo);
    }

    /// <summary>
    /// Connects the adapter to a WebView2 instance.
    /// </summary>
    private void Attach(CoreWebView2 coreWebView2 , Form parentForm, string navigateTo = "/") {

      if (coreWebView2 == null) {
        throw new ArgumentNullException(nameof(coreWebView2));
      }

      lock (_FormsPerCoreWebview) {
        _FormsPerCoreWebview[coreWebView2] = parentForm;
      }

      this.ConfigureNewWindow(coreWebView2);

      if (!string.IsNullOrWhiteSpace(navigateTo)) {

        if (
          !navigateTo.StartsWith("http://", StringComparison.CurrentCultureIgnoreCase) &&
          !navigateTo.StartsWith("https://", StringComparison.CurrentCultureIgnoreCase)
        ) {
          if (navigateTo.StartsWith("/")) {
            navigateTo = _BaseAddress + navigateTo.Substring(1);
          }
          else {
            navigateTo = _BaseAddress + navigateTo;
          }
        }

        coreWebView2.Navigate(navigateTo);
      }

    }

    private void OnNewWindowRequested(
      object sender,
      CoreWebView2NewWindowRequestedEventArgs e
    ) {
      if (_ForceKeepingOriginalWindow) {

        CoreWebView2 coreWebView2 = (CoreWebView2)sender;
        
        e.Handled = true;
        if (!string.IsNullOrWhiteSpace(e.Uri)) {
          coreWebView2.Navigate(e.Uri);
        }

      }
      else {
        //GEHT NICHT SAUBER WEIL NewWindow==null - factory gibts keine!
        this.ConfigureNewWindow(e.NewWindow);

      }
    }

    private void ConfigureNewWindow(CoreWebView2 coreWebView2) {

      coreWebView2.Settings.AreDevToolsEnabled = true;
      coreWebView2.Settings.IsWebMessageEnabled = true;
      coreWebView2.Settings.AreDefaultContextMenusEnabled = true;
      //coreWebView2.Settings.AreBrowserAcceleratorKeysEnabled
      coreWebView2.Settings.AreDefaultScriptDialogsEnabled = true;
      coreWebView2.Settings.AreHostObjectsAllowed = true;
      //coreWebView2.Settings.IsPasswordAutosaveEnabled
      coreWebView2.Settings.IsBuiltInErrorPageEnabled = false;
      // coreWebView2.Settings.IsNonClientRegionSupportEnabled = true;
      coreWebView2.Settings.IsStatusBarEnabled = true;
      //coreWebView2.Settings.IsScriptEnabled
      coreWebView2.Settings.IsReputationCheckingRequired = false;
      //coreWebView2.Profile.CookieManager.AddOrUpdateCookie
      // coreWebView2.Profile.DefaultDownloadFolderPath
      // coreWebView2.Profile.AddBrowserExtensionAsync
      // coreWebView2.Profile.ProfileName
       coreWebView2.Profile.IsPasswordAutosaveEnabled = false;
      // coreWebView2.Profile.PreferredColorScheme = CoreWebView2PreferredColorScheme.Light;
      coreWebView2.Settings.UserAgent = $"WebViewAspNetCoreAdapter/{typeof(WebViewAspNetCoreAdapter).Assembly.GetName().Version} ({coreWebView2.Settings.UserAgent})";
      
      //coreWebView2.LaunchingExternalUriScheme += (object sender, CoreWebView2LaunchingExternalUriSchemeEventArgs e) => {
      //  //sowas wie onenote:// etc.
      //  DevLogger.LogTrace($"Launching external URI scheme: {e.Uri} from origin {e.InitiatingOrigin}");
      //};

      //coreWebView2.DocumentTitleChanged += (object sender, object e) => {
      //  DevLogger.LogTrace($"Document title changed: {coreWebView2.DocumentTitle}");
      //};

      //coreWebView2.NavigationCompleted += (object sender, CoreWebView2NavigationCompletedEventArgs e) => {
      //  DevLogger.LogTrace($"Navigation to {coreWebView2.Source} completed with status code: {e.HttpStatusCode}");
      //};
      // coreWebView2.Environment.BrowserProcessExited += (sender, e) => { }
      //coreWebView2.SetVirtualHostNameToFolderMapping("app.local", "wwwroot", CoreWebView2HostResourceAccessKind.Allow);

      //coreWebView2.BasicAuthenticationRequested += (object sender, CoreWebView2BasicAuthenticationRequestedEventArgs e) => {
      //  DevLogger.LogTrace($"Basic auth requested for {e.Uri}");
      //};
      //coreWebView2.NotificationReceived += (object sender, CoreWebView2NotificationReceivedEventArgs e) => {
      //  DevLogger.LogTrace($"Notification received: {e.Notification.Title}");
      //};
      //coreWebView2.ProcessFailed += (object sender, CoreWebView2ProcessFailedEventArgs e) => {
      //  DevLogger.LogError($"WebView2 process failed with reason: {e.ProcessFailedKind}");
      //};
      //coreWebView2.ServerCertificateErrorDetected += (object sender, CoreWebView2ServerCertificateErrorDetectedEventArgs e) => {
      //  DevLogger.LogError($"Certificate error detected for {e.RequestUri} with error: {e.ErrorStatus}");
      //};
      //coreWebView2.WebMessageReceived += (object sender, CoreWebView2WebMessageReceivedEventArgs e) => {
      //  DevLogger.LogTrace($"Web message received: {e.WebMessageAsJson}");
      //};

      if (!_BaseAddress.EndsWith("/")) {
        _BaseAddress = _BaseAddress + "/";
      }

      //coreWebView2.AddHostObjectToScript
      //coreWebView2.AddScriptToExecuteOnDocumentCreatedAsync



      coreWebView2.AddWebResourceRequestedFilter(
        _BaseAddress + "*",
        CoreWebView2WebResourceContext.All
      );
      //coreWebView2.AddWebResourceRequestedFilter(
      //   "app://app.local/*",
      //  CoreWebView2WebResourceContext.All
      //);

      coreWebView2.NewWindowRequested += this.OnNewWindowRequested;
      coreWebView2.NavigationStarting += this.OnNavigationStarting;
      coreWebView2.WebResourceRequested += this.OnWebResourceRequested;
      coreWebView2.WindowCloseRequested += this.UnwireWindow;

    }

    private void UnwireWindow(object sender, object e) {
      CoreWebView2 coreWebView2 = (CoreWebView2)sender;

      coreWebView2.NewWindowRequested -= this.OnNewWindowRequested;
      coreWebView2.NavigationStarting -= this.OnNavigationStarting;
      coreWebView2.WebResourceRequested -= this.OnWebResourceRequested;
      coreWebView2.WindowCloseRequested -= this.UnwireWindow;
    }

    /// <summary>
    /// Intercepts top-level navigations before WebView2 tries real DNS resolution.
    /// </summary>
    //private void OnNavigationStarting(
    //  object sender,
    //  CoreWebView2NavigationStartingEventArgs e
    //) {
    //  Uri uri;

    //  if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out uri)) {
    //    return;
    //  }

    //  if (!string.Equals(uri.Host, "app.local", StringComparison.OrdinalIgnoreCase)) {
    //    return;
    //  }

    //  e.Cancel = true;

    //  CoreWebView2 coreWebView2 = (CoreWebView2)sender;

    //  try {

    //    HttpRequestMessage requestMessage = new HttpRequestMessage(HttpMethod.Get, uri);



    //    Task<HttpResponseMessage> responseAwaitingTaks;

    //  DevLogger.LogTrace($"{DateTime.Now.Second} GetTestClient()");
    //  using (HttpClient client = _HttpClientFactory()) {

    //    //Task<HttpResponseMessage> responseAwaitingTaks = this._HttpClient.SendAsync(requestMessage);
    //    DevLogger.LogTrace($"{DateTime.Now.Second} REQUEST (SendAsync): {requestMessage.RequestUri}");
    //    responseAwaitingTaks = _Host.GetTestClient().SendAsync(requestMessage);

    //    while (!responseAwaitingTaks.IsCompleted) {
    //      Application.DoEvents();
    //      Thread.Sleep(1);
    //    }

    //  }

    //  HttpResponseMessage responseMessage = responseAwaitingTaks.Result;
    //  DevLogger.LogTrace($"{DateTime.Now.Second} RESPONSE '{responseMessage.ReasonPhrase}' from: {requestMessage.RequestUri}");

    //  //Action stepBack = () => {

    //  Stream responseStream = responseMessage.Content.ReadAsStream();
    //  string responseHeaders = this.BuildResponseHeaderString(responseMessage);



    //    byte[] responseBytes =  responseMessage.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();

    //    string html =  Encoding.UTF8.GetString(responseBytes);

    //    coreWebView2.NavigateToString(html);
    //  }
    //  catch (Exception ex) {
    //    DevLogger.LogError(ex);

    //    coreWebView2.NavigateToString(
    //      "<html><body><h1>Navigation failed</h1></body></html>"
    //    );
    //  }
    //}




    //private async void OnWebResourceRequested(
    //  object sender,
    //  CoreWebView2WebResourceRequestedEventArgs e
    //) {
    //  CoreWebView2 coreWebView = (CoreWebView2)sender;
    //  CoreWebView2Deferral deferral = e.GetDeferral();
    //  HttpClient client = _HttpClientFactory();
    //  try {

    //    HttpRequestMessage requestMessage = this.CreateRequestMessage(e.Request);

    //    HttpResponseMessage responseMessage = await client.SendAsync(requestMessage);

    //    byte[] responseBytes = await responseMessage.Content.ReadAsByteArrayAsync();

    //    MemoryStream responseStream = new MemoryStream(responseBytes);

    //    string responseHeaders = this.BuildResponseHeaderString(responseMessage);

    //    e.Response = coreWebView.Environment.CreateWebResourceResponse(
    //      responseStream,
    //      (int)responseMessage.StatusCode,
    //      responseMessage.ReasonPhrase,
    //      responseHeaders
    //    );

    //  }
    //  catch (Exception ex) {
    //    DevLogger.LogError(ex);

    //    byte[] errorBytes = Encoding.UTF8.GetBytes(
    //      "Internal WebView ASP.NET Core adapter error."
    //    );

    //    MemoryStream errorStream = new MemoryStream(errorBytes);

    //    e.Response = coreWebView.Environment.CreateWebResourceResponse(
    //      errorStream,
    //      500,
    //      "Internal Server Error",
    //      "Content-Type: text/plain\r\n"
    //    );
    //  }
    //  finally {
    //    deferral.Complete();
    //    client.Dispose();
    //  }
    //}

    private AsyncLocal<string> _Navigating = new AsyncLocal<string>();

    private void OnNavigationStarting(
      object sender,
      CoreWebView2NavigationStartingEventArgs e
    ) {
      CoreWebView2 coreWebView2 = (CoreWebView2)sender;

      DevLogger.LogTrace($"Navigating to: {e.Uri}");
      return;

      if (e.Uri.StartsWith(_BaseAddress)) {
        string appUriInsteadOfHttps = "app:" + e.Uri.Substring(6);

        e.Cancel = true;


        string escapedUri2 = Newtonsoft.Json.JsonConvert.SerializeObject(e.Uri.Replace("http", "app"));
        string script2 =
          "(function() {" +
          "  var target = " + escapedUri2 + ";" +
          "  if (window.location.href != target) {" +
          "    window.location.href = target;" +
          "  }" +
          "})();";

        coreWebView2.ExecuteScriptAsync(script2);

        return;
      }

      //if (!e.Uri.StartsWith("https://")) {
      //  e.Cancel = true;
      //  coreWebView2.Navigate("app:" + e.Uri.Substring(6));
      //  return;
      //}


      if (!e.Uri.StartsWith(_BaseAddress)) {
        return;
      }





    
      return;
      //WORKARROUND FOR: https://github.com/MicrosoftEdge/WebView2Feedback/issues/2381?utm_source=chatgpt.com

      if(_Navigating.Value == e.Uri) {
        return;
      }

      // string encodedHtml = Convert.ToBase64String(Encoding.UTF8.GetBytes(html));
      // string script = "window.location.href = 'data:text/html;base64," + encodedHtml + "';";


      e.Cancel = true;
      _Navigating.Value = e.Uri;

      //coreWebView2.ExecuteScriptAsync($"window.location.href = '{e.Uri}'");

      string escapedUri = Newtonsoft.Json.JsonConvert.SerializeObject(e.Uri.Replace("http","app"));

      string script =
        "(function() {" +
        "  var target = " + escapedUri + ";" +
        "  if (window.location.href != target) {" +
        "    window.location.href = target;" +
        "  }" +
        "})();";

      coreWebView2.ExecuteScriptAsync(script);


      return;

      try {
        Func<Uri, HttpResponseMessage> sendWithRedirects = (Uri initialUri) => {
          const int MaxRedirectCount = 20;

          Uri currentUri = initialUri;
          HttpResponseMessage responseMessage = null;

          for (int redirectIndex = 0; redirectIndex < MaxRedirectCount; redirectIndex++) {
            HttpRequestMessage requestMessage = new HttpRequestMessage(HttpMethod.Get, currentUri);

            DevLogger.LogTrace($"{DateTime.Now.Second} GetTestClient()");

            using (HttpClient client = _HttpClientFactory()) {
              DevLogger.LogTrace($"{DateTime.Now.Second} REQUEST (SendAsync): {requestMessage.RequestUri}");

              Task<HttpResponseMessage> responseAwaitingTaks =
                client.SendAsync(requestMessage);

              while (!responseAwaitingTaks.IsCompleted) {
                Application.DoEvents();
                Thread.Sleep(1);
              }

              responseMessage = responseAwaitingTaks.Result;
            }

            DevLogger.LogTrace($"{DateTime.Now.Second} RESPONSE '{responseMessage.ReasonPhrase}' from: {requestMessage.RequestUri}");

            int statusCode = (int)responseMessage.StatusCode;

            bool isRedirect = false;

            if (statusCode == 301) {
              isRedirect = true;
            }

            if (statusCode == 302) {
              isRedirect = true;
            }

            if (statusCode == 303) {
              isRedirect = true;
            }

            if (statusCode == 307) {
              isRedirect = true;
            }

            if (statusCode == 308) {
              isRedirect = true;
            }

            if (!isRedirect) {
              return responseMessage;
            }

            if (responseMessage.Headers.Location == null) {
              return responseMessage;
            }

            Uri redirectUri = responseMessage.Headers.Location;

            if (!redirectUri.IsAbsoluteUri) {
              redirectUri = new Uri(currentUri, redirectUri);
            }

            DevLogger.LogTrace($"{DateTime.Now.Second} REDIRECT: {currentUri} -> {redirectUri}");

            responseMessage.Dispose();

            currentUri = redirectUri;
          }

          throw new InvalidOperationException("The maximum redirect count was exceeded.");
        };

        HttpResponseMessage responseMessage = sendWithRedirects(new Uri(e.Uri));

        byte[] responseBytes =
          responseMessage.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();

        string html = Encoding.UTF8.GetString(responseBytes);

       

        //CoreWebView2WebResourceRequest request =
        //  coreWebView2.Environment.CreateWebResourceRequest(
        //    "https://app.local/docs",
        //    "GET",
        //    null,
        //    "Accept: text/html\r\n"
        //  );
        //coreWebView2.NavigateWithWebResourceRequest(request);

        coreWebView2.NavigateToString(html);


      }
      catch (Exception ex) {
        DevLogger.LogError(ex);

        coreWebView2.NavigateToString(
          "<html><body><h1>Navigation failed</h1></body></html>"
        );
      }
    }

    private void OnWebResourceRequested(object sender, CoreWebView2WebResourceRequestedEventArgs e) {
      CoreWebView2 coreWebView = (CoreWebView2)sender;

      DevLogger.LogTrace($"{DateTime.Now.Second} OnWebResourceRequested: {e.Request.Uri}");

      System.Windows.Forms.Form parentForm = null;
      lock (_FormsPerCoreWebview) {
        _FormsPerCoreWebview.TryGetValue(coreWebView, out parentForm);
      }

      //HttpRequestMessage requestMessage = this.CreateRequestMessage(e.Request);

      //ACHTUNG: stream des WebViewRequest muss komplett gepuffert werden bevor wir ihn in die asp-engine leiten, sonst friert alles ein!
      HttpRequestMessage requestMessage = this.CreateBufferedRequestMessage(e.Request);
      CoreWebView2Deferral deferral = e.GetDeferral();
  
      Action requestProxyMethod = () => {
        try {

          Task<HttpResponseMessage> responseAwaitingTaks;

          DevLogger.LogTrace($"{DateTime.Now.Second} GetTestClient()");
          using (HttpClient client = _HttpClientFactory()) {

            //Task<HttpResponseMessage> responseAwaitingTaks = this._HttpClient.SendAsync(requestMessage);
            DevLogger.LogTrace($"{DateTime.Now.Second} REQUEST (SendAsync): {requestMessage.RequestUri}");
            responseAwaitingTaks = _Host.GetTestClient().SendAsync(requestMessage);

            while (!responseAwaitingTaks.IsCompleted) {
              Application.DoEvents();
              Thread.Sleep(1);
            }

          }

          HttpResponseMessage responseMessage = responseAwaitingTaks.Result;
          DevLogger.LogTrace($"{DateTime.Now.Second} RESPONSE '{responseMessage.ReasonPhrase}' from: {requestMessage.RequestUri}");

          //Action stepBack = () => {

            Stream responseStream = responseMessage.Content.ReadAsStream();
            string responseHeaders = this.BuildResponseHeaderString(responseMessage);

            e.Response = coreWebView.Environment.CreateWebResourceResponse(
              responseStream,
              (int)responseMessage.StatusCode,
              responseMessage.ReasonPhrase,
              responseHeaders
            );

            DevLogger.LogTrace($"{DateTime.Now.Second} deferral.Complete()");
            deferral.Complete();
          //};

          //if (parentForm != null) {
          //  parentForm.Invoke(stepBack);
          //}
          //else {
          //  stepBack.Invoke();
          //}

        }
        catch (Exception ex) {
          DevLogger.LogError(ex);

          Action stepBackOnError = () => {

            string errorMessage = $"Internal Server Error";

            //UNSAFE
            errorMessage = ex.Message;

            string errorPageHtml = $"<html><body><p>{errorMessage}</p></body></html>";

            byte[] errorBytes = Encoding.UTF8.GetBytes(errorPageHtml);
            MemoryStream errorStream = new MemoryStream(errorBytes);

            e.Response = coreWebView.Environment.CreateWebResourceResponse(
              errorStream,
              500,
              errorMessage,
              "Content-Type: text/html\r\n"
            );

            deferral.Complete();
          };

          if (parentForm != null) {
            parentForm.Invoke(stepBackOnError);
          }
          else {
            stepBackOnError.Invoke();
          }
        }
      };
      
      
      //dont wait to avoid blocking whe messageloop     

      //Task.Run(requestProxyMethod);

      Task.Run(() => parentForm.Invoke(requestProxyMethod));

      //parentForm.Invoke(requestProxyMethod);


    }

    /// <summary>
    /// Converts a WebView2 request into an HttpRequestMessage.
    /// </summary>
    private HttpRequestMessage CreateRequestMessage(CoreWebView2WebResourceRequest webViewRequest) {
      HttpMethod method = new HttpMethod(webViewRequest.Method);
      HttpRequestMessage requestMessage = new HttpRequestMessage(method, webViewRequest.Uri);

      if (webViewRequest.Content != null) {
        requestMessage.Content = new StreamContent(webViewRequest.Content);
      }

      foreach (System.Collections.Generic.KeyValuePair<string, string> header in webViewRequest.Headers) {
        bool wasAdded = requestMessage.Headers.TryAddWithoutValidation(header.Key, header.Value);

        if (!wasAdded && requestMessage.Content != null) {
          requestMessage.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
      }

      return requestMessage;
    }

    /// <summary>
    /// Converts a WebView2 request into a fully buffered HttpRequestMessage.
    /// </summary>
    private HttpRequestMessage CreateBufferedRequestMessage(
      CoreWebView2WebResourceRequest webViewRequest
    ) {
      HttpMethod method = new HttpMethod(webViewRequest.Method);

      string uriToRedirect = webViewRequest.Uri;
      if (uriToRedirect.StartsWith("app:")) {
        uriToRedirect = "https:" + uriToRedirect.Substring(4);
      }

      HttpRequestMessage requestMessage = new HttpRequestMessage(method, uriToRedirect);

      byte[] requestBodyBytes = Array.Empty<byte>();

      if (webViewRequest.Content != null) {
        using (MemoryStream memoryStream = new MemoryStream()) {
          webViewRequest.Content.CopyTo(memoryStream);
          requestBodyBytes = memoryStream.ToArray();
        }

        requestMessage.Content = new ByteArrayContent(requestBodyBytes);
      }

      foreach (System.Collections.Generic.KeyValuePair<string, string> header in webViewRequest.Headers) {
        if (string.Equals(header.Key, "Host", StringComparison.OrdinalIgnoreCase)) {
          continue;
        }

        if (string.Equals(header.Key, "Content-Length", StringComparison.OrdinalIgnoreCase)) {
          continue;
        }

        bool wasAdded = requestMessage.Headers.TryAddWithoutValidation(header.Key, header.Value);

        if (!wasAdded && requestMessage.Content != null) {
          requestMessage.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
      }

      return requestMessage;
    }

    /// <summary>
    /// Builds the raw response header block required by WebView2.
    /// </summary>
    private string BuildResponseHeaderString(HttpResponseMessage responseMessage) {
      StringBuilder builder = new StringBuilder();

      foreach (System.Collections.Generic.KeyValuePair<string, System.Collections.Generic.IEnumerable<string>> header in responseMessage.Headers) {
        builder.Append(header.Key);
        builder.Append(": ");
        builder.Append(string.Join(", ", header.Value));
        builder.Append("\r\n");
      }

      foreach (System.Collections.Generic.KeyValuePair<string, System.Collections.Generic.IEnumerable<string>> header in responseMessage.Content.Headers) {
        builder.Append(header.Key);
        builder.Append(": ");
        builder.Append(string.Join(", ", header.Value));
        builder.Append("\r\n");
      }

      return builder.ToString();
    }

    /// <summary>
    /// Releases the in-memory host and HTTP client.
    /// </summary>
    public void Dispose() {

      if (_IsDisposed) {
        return;
      }

      _HostCancellationTokenSource.Cancel();

      _IsDisposed = true;

      _Host.Dispose();

    }

  }

}