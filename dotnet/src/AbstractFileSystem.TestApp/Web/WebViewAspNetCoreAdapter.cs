using Logging.SmartStandards;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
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
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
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

    private readonly IHost _Host;
    private readonly HttpClient _HttpClient;
    private bool _IsDisposed;

    public HttpClient VirtualHttpClient {
      get {
        return _HttpClient; 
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
      application.Start();
      IHost host = application;

      _Host = host;
      //_HttpClient = _Host.GetTestClient();
      _HttpClient = application.GetTestClient();
      _HttpClient.BaseAddress = new Uri("https://app.local");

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

      string baseAddress = _HttpClient.BaseAddress.ToString();
      if (!baseAddress.EndsWith("/")) {
        baseAddress = baseAddress + "/";
      }
      coreWebView2.AddWebResourceRequestedFilter(
        baseAddress + "*",
        CoreWebView2WebResourceContext.All
      );

      coreWebView2.WebResourceRequested += this.OnWebResourceRequested;

      coreWebView2.Settings.AreDevToolsEnabled = true;
      coreWebView2.Settings.IsWebMessageEnabled = true;
      coreWebView2.Settings.AreDefaultContextMenusEnabled = true;


      if (!string.IsNullOrWhiteSpace(navigateTo)) {

        if (
          !navigateTo.StartsWith("http://", StringComparison.CurrentCultureIgnoreCase) &&
          !navigateTo.StartsWith("https://", StringComparison.CurrentCultureIgnoreCase)
        ) {
          if (navigateTo.StartsWith("/")) {
            navigateTo = baseAddress + navigateTo.Substring(1);
          }
          else {
            navigateTo = baseAddress + navigateTo;
          }
        }

        coreWebView2.Navigate(navigateTo);
      }

    }

    /// <summary>
    /// Forwards a WebView2 request into the in-memory ASP.NET Core pipeline.
    /// </summary>
    private void OnWebResourceRequested(object sender, CoreWebView2WebResourceRequestedEventArgs e) {
      CoreWebView2 coreWebView = (CoreWebView2)sender;

      System.Windows.Forms.Form parentForm = null;
      lock (_FormsPerCoreWebview) {
        _FormsPerCoreWebview.TryGetValue(coreWebView, out parentForm);
      }
      
      HttpRequestMessage requestMessage = this.CreateRequestMessage(e.Request);
      CoreWebView2Deferral deferral = e.GetDeferral();

      //dont wait to avoid blocking whe messageloop
      Task.Run(() => {
        try {

          //Task<HttpResponseMessage> responseAwaitingTaks = this._HttpClient.SendAsync(requestMessage);
          Task<HttpResponseMessage> responseAwaitingTaks = _Host.GetTestClient().SendAsync(requestMessage);
     
          while (!responseAwaitingTaks.IsCompleted) {    
            Application.DoEvents();
            Thread.Yield();
          }

          HttpResponseMessage responseMessage = responseAwaitingTaks.Result;

          Action stepBack = () => {

            Stream responseStream = responseMessage.Content.ReadAsStream();
            string responseHeaders = this.BuildResponseHeaderString(responseMessage);

            e.Response = coreWebView.Environment.CreateWebResourceResponse(
              responseStream,
              (int)responseMessage.StatusCode,
              responseMessage.ReasonPhrase,
              responseHeaders
            );

            deferral.Complete();
          };

          if (parentForm != null) {
            parentForm.Invoke(stepBack);
          }
          else {
            stepBack.Invoke();
          }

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
      });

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
      if (this._IsDisposed) {
        return;
      }

      this._IsDisposed = true;

      this._HttpClient.Dispose();
      this._Host.Dispose();
    }

  }

}