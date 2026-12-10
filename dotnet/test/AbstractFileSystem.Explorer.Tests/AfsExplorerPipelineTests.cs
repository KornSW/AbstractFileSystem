using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Hosts the ASP.NET Core pipeline in-memory (like the Desktop host does) and verifies,
  /// that the UI and the initial API calls are answered.
  /// </summary>
  [TestClass]
  public class AfsExplorerPipelineTests {

    private static WebApplication CreateDesktopLikeApplication() {
      return CreateDesktopLikeApplication(new AfsMountPointDefinition[0]);
    }

    private static WebApplication CreateDesktopLikeApplication(AfsMountPointDefinition[] mountPoints) {

      WebApplicationBuilder builder = WebApplication.CreateBuilder();
      builder.WebHost.UseTestServer();

      builder.Services.AddControllers().AddNewtonsoftJson();
      builder.Services.AddAfsExplorer((AfsExplorerOptions options) => {
        options.HostKind = "Desktop";
        options.HostDisplayName = "Test";
        options.AllowMountConfiguration = true;
        options.DefaultMountPointsFactory = (string profileId) => mountPoints;
        options.BackendAdministration.IsEnabled = true;
        options.BackendAdministration.IsTrustedHost = true;
      });

      WebApplication app = builder.Build();
      app.MapControllers();
      app.MapAfsExplorer();
      app.Start();

      return app;
    }

    private static string Send(HttpClient client, HttpMethod method, string url, out int statusCode) {

      HttpRequestMessage request = new HttpRequestMessage(method, url);
      if (method == HttpMethod.Post) {
        request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
      }

      HttpResponseMessage response = client.SendAsync(request).GetAwaiter().GetResult();
      statusCode = (int)response.StatusCode;

      return response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
    }

    [TestMethod]
    public void DesktopPipeline_ServesUiAndInitialApiCalls() {

      using (WebApplication app = CreateDesktopLikeApplication()) {

        HttpClient client = app.GetTestClient();
        List<string> failures = new List<string>();

        string[] getUrls = new string[] { "/afs-explorer/", "/afs-explorer/app.js", "/afs-explorer/app.css" };
        foreach (string url in getUrls) {

          int status;
          string body = Send(client, HttpMethod.Get, url, out status);
          if (status != 200) {
            failures.Add("GET " + url + " -> " + status + ": " + body);
          }

        }

        string[] postUrls = new string[] {
          "/afs-explorer/api/explorer/GetHostInfo",
          "/afs-explorer/api/mounts/GetProviderTypes",
          "/afs-explorer/api/mounts/GetMountPoints",
          "/afs-explorer/api/repository/GetBackendDisplayName"
        };
        foreach (string url in postUrls) {

          int status;
          string body = Send(client, HttpMethod.Post, url, out status);
          if (status != 200 || body.Contains("\"fault\":\"")) {
            failures.Add("POST " + url + " -> " + status + ": " + body);
          }

        }

        Assert.AreEqual(0, failures.Count, string.Join(Environment.NewLine, failures));

      }

    }

    [TestMethod]
    public void DesktopPipeline_UnreachableUjmwMount_DoesNotBlockStartup() {

      AfsMountPointDefinition localMount = new AfsMountPointDefinition();
      localMount.MountPath = "/Temp";
      localMount.ProviderType = AfsLocalRepositoryProviderFactory.ProviderTypeName;
      localMount.Settings = new Dictionary<string, string>();
      localMount.Settings[AfsLocalRepositoryProviderFactory.RootDirectorySetting] = Path.GetTempPath();

      AfsMountPointDefinition ujmwMount = new AfsMountPointDefinition();
      ujmwMount.MountPath = "/Svc";
      ujmwMount.ProviderType = "ujmw";
      ujmwMount.Settings = new Dictionary<string, string>();
      ujmwMount.Settings["Url"] = "http://localhost:5281/afs-explorer/api/repository";

      using (WebApplication app = CreateDesktopLikeApplication(new AfsMountPointDefinition[] { localMount, ujmwMount })) {

        HttpClient client = app.GetTestClient();
        client.Timeout = TimeSpan.FromSeconds(120);
        List<string> failures = new List<string>();

        string[] postUrls = new string[] {
          "/afs-explorer/api/explorer/GetHostInfo",
          "/afs-explorer/api/explorer/ListSubDirectories",
          "/afs-explorer/api/explorer/ListDirectoryQuick"
        };
        foreach (string url in postUrls) {

          Diagnostics.Stopwatch watch = Diagnostics.Stopwatch.StartNew();
          HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, url);
          request.Content = new StringContent("{\"path\":\"/\"}", Encoding.UTF8, "application/json");
          HttpResponseMessage response = client.SendAsync(request).GetAwaiter().GetResult();
          string body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
          watch.Stop();

          if ((int)response.StatusCode != 200 || body.Contains("\"fault\":\"") || watch.ElapsedMilliseconds > 10000) {
            failures.Add(url + " -> " + (int)response.StatusCode + " in " + watch.ElapsedMilliseconds + " ms: " + body);
          }

        }

        Assert.AreEqual(0, failures.Count, string.Join(Environment.NewLine, failures));

      }

    }

  }

}
