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
    private string _baseAddress = "https://app.local";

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

          TestServer testServer = (TestServer)_Host.Services.GetRequiredService<IServer>();
          testServer.AllowSynchronousIO = true;

          _HttpClientFactory = () => {
            HttpClient newClient;
            //newClient = application.GetTestClient();
            //newClient =  _Host.GetTestClient();

            HttpMessageHandler handler = testServer.CreateHandler();
            newClient = new HttpClient(handler);

            newClient.BaseAddress = new Uri("https://app.local");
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

      //TODO: wie auch immer das assehen soll
      //parentForm.unload += (object sender, EventArgs e) => {
      //  lock (_AttachedWebviews) {
      //    _AttachedWebviews.Remove(webView2);
      //  }
      //};

      if (webView2.CoreWebView2 == null) {

        webView2.CoreWebView2InitializationCompleted += (object sender, CoreWebView2InitializationCompletedEventArgs e) => {
          if (!e.IsSuccess) {
            throw new InvalidOperationException("WebView2 initialization failed.", e.InitializationException);
          }
          this.Attach(webView2.CoreWebView2, parentForm, navigateTo);
        };

        //start the task but dont wait to avoid blocking whe messageloop
        //-> the event handler will be called once initialization is complete
        webView2.EnsureCoreWebView2Async();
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
            navigateTo = _baseAddress + navigateTo.Substring(1);
          }
          else {
            navigateTo = _baseAddress + navigateTo;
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

      coreWebView2.BasicAuthenticationRequested += (object sender, CoreWebView2BasicAuthenticationRequestedEventArgs e) => {
        DevLogger.LogTrace($"Basic auth requested for {e.Uri}");
      };
      coreWebView2.NotificationReceived += (object sender, CoreWebView2NotificationReceivedEventArgs e) => {
        DevLogger.LogTrace($"Notification received: {e.Notification.Title}");
      };
      coreWebView2.ProcessFailed += (object sender, CoreWebView2ProcessFailedEventArgs e) => {
        DevLogger.LogError($"WebView2 process failed with reason: {e.ProcessFailedKind}");
      };
      coreWebView2.ServerCertificateErrorDetected += (object sender, CoreWebView2ServerCertificateErrorDetectedEventArgs e) => {
        DevLogger.LogError($"Certificate error detected for {e.RequestUri} with error: {e.ErrorStatus}");
      };
      coreWebView2.WebMessageReceived += (object sender, CoreWebView2WebMessageReceivedEventArgs e) => {
        DevLogger.LogTrace($"Web message received: {e.WebMessageAsJson}");
      };

      if (!_baseAddress.EndsWith("/")) {
        _baseAddress = _baseAddress + "/";
      }

      //coreWebView2.AddHostObjectToScript
      //coreWebView2.AddScriptToExecuteOnDocumentCreatedAsync

      coreWebView2.AddWebResourceRequestedFilter(
        "*", //baseAddress + "*",
        CoreWebView2WebResourceContext.All
      );

      coreWebView2.NewWindowRequested += this.OnNewWindowRequested;
      coreWebView2.WebResourceRequested += this.OnWebResourceRequested;
      coreWebView2.WindowCloseRequested += this.UnwireWindow;
    }

    private void UnwireWindow(object sender, object e) {
      CoreWebView2 coreWebView2 = (CoreWebView2)sender;

      coreWebView2.NewWindowRequested -= this.OnNewWindowRequested;
      coreWebView2.WebResourceRequested -= this.OnWebResourceRequested;
      coreWebView2.WindowCloseRequested -= this.UnwireWindow;
    }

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

      HttpRequestMessage requestMessage =
        new HttpRequestMessage(method, webViewRequest.Uri);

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

        bool wasAdded =
          requestMessage.Headers.TryAddWithoutValidation(header.Key, header.Value);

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