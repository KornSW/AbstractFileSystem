using Logging.SmartStandards;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApplicationParts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Security;
using System;
using System.IO;
using System.IO.Abstraction;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using System.Web.UJMW;
using System.Windows.Forms;

namespace AFS.TestApp {

  public partial class FormMain : Form {

    public FormMain() {
      this.InitializeComponent();

      txtPathOrUrl.KeyDown += this.TxtPathOrUrl_KeyDown;
      txtPathOrUrl.Leave += this.TxtPathOrUrl_Leave;
      txtAccessToken.KeyDown += this.TxtPathOrUrl_KeyDown;
      txtAccessToken.Leave += this.TxtPathOrUrl_Leave;

      //TODO: stattdessen connection aus registry laden und falls da ReinitConnection aufrufen
      txtPathOrUrl.Text = "C:\\Temp";
      this.ReinitConnection();
    }

    private void TxtPathOrUrl_Leave(object sender, EventArgs e) {
      this.ReinitConnection();
    }

    private void TxtPathOrUrl_KeyDown(object sender, KeyEventArgs e) {
      if (e.KeyCode == Keys.Enter) {
        this.ReinitConnection();
      }
    }

    private HttpClient _HttpClient = null;

    private void ReinitConnection(bool force = false) {
      if (this.afsExplorer == null) {
        return;
      }
      if (!force && this.afsExplorer.DataSource != null) {
        return;
      }

      this.Text = "AFS Testapp";
      try {
        if (txtPathOrUrl.Text.StartsWith("http")) {
          this.afsExplorer.DataSource = new AfsHttpRepositoryConnector(txtPathOrUrl.Text, txtAccessToken.Text);
          this.Text = $"{this.Text} ({this.afsExplorer.DataSource.GetOriginIdentity()})";
        }
        else if (txtPathOrUrl.Text.Contains("\\")) {
          string pth = txtPathOrUrl.Text;
          if (!Path.IsPathRooted(pth)) {
            pth = Path.GetFullPath(pth);
          }
          this.afsExplorer.DataSource = new AfsLocalRepository(pth);
          this.Text = $"{this.Text} ({this.afsExplorer.DataSource.GetOriginIdentity()})";
        }
        else {
          this.afsExplorer.DataSource = null;
        }
        //TODO: on success connection abspeichern in registry
      }
      catch (Exception ex) {
        MessageBox.Show(this, ex.Message, "ERROR", MessageBoxButtons.OK, MessageBoxIcon.Error);
        this.afsExplorer.DataSource = null;
      }
    }



    private void txtPathOrUrl_TextChanged(object sender, EventArgs e) {
      if (this.afsExplorer != null) {
        this.afsExplorer.DataSource = null;
      }
    }

    private void txtAccessToken_TextChanged(object sender, EventArgs e) {
      if (this.afsExplorer != null) {
        this.afsExplorer.DataSource = null;
      }
    }

    private WebViewAspNetCoreAdapter adapter;
    private Startup startup;
    private void FormMain_Load(object sender, EventArgs e) {

      FormMain formHandle = this;
      adapter = new WebViewAspNetCoreAdapter(
        typeof(Startup).Assembly,
        (args) => {
          formHandle.startup = new Startup(args.Configuration);


          //        IMvcBuilder mvcBuilder =
          //args.Services.AddControllers();

          //        mvcBuilder.PartManager.ApplicationParts.Add(
          //          new AssemblyPart(typeof(AfsRepositoryController).Assembly)
          //        );


          formHandle.startup.ConfigureServices(
             args.Services
          );
        },
        (args) => {


          ApplicationPartManager apm = args.Services.GetService<ApplicationPartManager>();
          foreach (ApplicationPart part in apm.ApplicationParts) {
            DevLogger.LogTrace(0, 99999, "ApplicationPart: " + part.Name);
          }





          //args.ApplicationBuilder.Use(async (HttpContext context, Func<Task> next) => {
          //  DevLogger.LogTrace(0, 99999, "REQ PathBase: " + context.Request.PathBase.Value);
          //  DevLogger.LogTrace(0, 99999, "REQ Path: " + context.Request.Path.Value);
          //  DevLogger.LogTrace(0, 99999, "REQ Method: " + context.Request.Method);
          //  DevLogger.LogTrace(0, 99999, "REQ Host: " + context.Request.Host.Value);

          //  await next();

          //  Endpoint endpoint = context.GetEndpoint();

          //  if (endpoint == null) {
          //    DevLogger.LogTrace(0, 99999, "MATCHED Endpoint: NULL");
          //  }
          //  else {
          //    DevLogger.LogTrace(0, 99999, "MATCHED Endpoint: " + endpoint.DisplayName);
          //  }

          //  DevLogger.LogTrace(0, 99999, "RESP Status: " + context.Response.StatusCode.ToString());
          //});





          formHandle.startup.Configure(
            args.ApplicationBuilder, args.WebHostEnvironment, args.LoggerFactory
          );

          //EndpointDataSource endpointDataSource = args.Services.GetRequiredService<EndpointDataSource>();
          //foreach (var endpoint in endpointDataSource.Endpoints) {

          //  RouteEndpoint routeEndpoint = endpoint as RouteEndpoint;

          //  if (routeEndpoint != null) {
          //    DevLogger.LogTrace(
          //      0,
          //      99999,
          //      "Route: " + routeEndpoint.RoutePattern.RawText + " => " + endpoint.DisplayName
          //    );
          //  }
          //  else {
          //    DevLogger.LogTrace(
          //      0,
          //      99999,
          //      "Endpoint: " + endpoint.DisplayName
          //    );
          //  }

          //}

        }
      );

      adapter.Attach(webView2Control, "/docs");

      //Task.Run(() => {
      //  HttpResponseMessage responseMessage = adapter.VirtualHttpClient.GetAsync("https://app.local/afs").GetAwaiter().GetResult();


      //});

    }
    private void button1_Click_1(object sender, EventArgs e) {


      Task.Run(() => {
        HttpClient client = adapter.VirtualHttpClientFactory();

        var req = new HttpRequestMessage(HttpMethod.Post, "https://app.local/afs/GetOriginIdentity");
        req.Content = new StringContent("{ }");
        req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        var result = client.SendAsync(req).GetAwaiter().GetResult();
        string rest = result.Content.ReadAsStringAsync().GetAwaiter().GetResult();

      });




    }

    private void webView2Control_Click(object sender, EventArgs e) {

    }

    private void button2_Click(object sender, EventArgs e) {
      webView2Control.CoreWebView2?.GoBack();
    }
  }

}
