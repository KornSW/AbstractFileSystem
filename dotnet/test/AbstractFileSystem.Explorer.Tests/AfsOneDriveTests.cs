using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Fake HTTP endpoint: routes requests to a delegate and records them.
  /// </summary>
  internal class FakeHttpHandler : HttpMessageHandler {

    private Func<HttpRequestMessage, string, HttpResponseMessage> _Responder;
    private List<string> _Requests = new List<string>();

    public FakeHttpHandler(Func<HttpRequestMessage, string, HttpResponseMessage> responder) {
      _Responder = responder;
    }

    public List<string> Requests {
      get {
        return _Requests;
      }
    }

    /// <summary>
    /// Synchronous entry point (used by HttpClient.Send).
    /// </summary>
    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) {

      string body = string.Empty;
      if (request.Content != null) {
        body = Encoding.UTF8.GetString(request.Content.ReadAsByteArrayAsync().Result);
      }

      lock (_Requests) {
        _Requests.Add(request.Method.Method + " " + request.RequestUri.ToString());
      }

      return _Responder.Invoke(request, body);
    }

    /// <summary>
    /// Asynchronous entry point.
    /// </summary>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
      return Task.FromResult(this.Send(request, cancellationToken));
    }

    public static HttpResponseMessage Json(HttpStatusCode statusCode, string json) {

      HttpResponseMessage response = new HttpResponseMessage(statusCode);
      response.Content = new StringContent(json, Encoding.UTF8, "application/json");

      return response;
    }

  }

  [TestClass]
  public class AfsOneDriveTests {

    private const string _ClientId = "11111111-2222-3333-4444-555555555555";

    [TestMethod]
    public void IdentityClient_DeviceCodeFlow_ReturnsChallengeAndTokens() {

      int pollCount = 0;

      FakeHttpHandler handler = new FakeHttpHandler((HttpRequestMessage request, string body) => {

        string url = request.RequestUri.ToString();

        if (url.EndsWith("/common/oauth2/v2.0/devicecode")) {
          Assert.IsTrue(body.Contains("offline_access"));
          return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"device_code\":\"DC\",\"user_code\":\"ABCD-1234\",\"verification_uri\":\"https://microsoft.com/devicelogin\",\"expires_in\":900,\"interval\":5}");
        }

        if (url.EndsWith("/common/oauth2/v2.0/token")) {

          pollCount++;
          if (pollCount == 1) {
            return FakeHttpHandler.Json(HttpStatusCode.BadRequest, "{\"error\":\"authorization_pending\"}");
          }

          return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"access_token\":\"AT\",\"refresh_token\":\"RT\",\"expires_in\":3600}");
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
      });

      AfsMicrosoftIdentityClient client = new AfsMicrosoftIdentityClient(null, null, _ClientId, null, handler);

      AfsOAuthDeviceCodeResult challenge = client.StartDeviceCodeFlow(null);
      Assert.AreEqual("ABCD-1234", challenge.UserCode);
      Assert.AreEqual("DC", challenge.DeviceCode);

      AfsOAuthTokenResult tokens;
      string error;

      Assert.AreEqual(AfsOAuthPollState.Pending, client.PollDeviceCodeFlow("DC", out tokens, out error));
      Assert.AreEqual(AfsOAuthPollState.Succeeded, client.PollDeviceCodeFlow("DC", out tokens, out error));
      Assert.AreEqual("AT", tokens.AccessToken);
      Assert.AreEqual("RT", tokens.RefreshToken);

    }

    [TestMethod]
    public void RefreshTokenSource_PersistsRotatedRefreshToken() {

      FakeHttpHandler handler = new FakeHttpHandler((HttpRequestMessage request, string body) => {
        Assert.IsTrue(body.Contains("refresh_token=RT1"));
        return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"access_token\":\"AT\",\"refresh_token\":\"RT2\",\"expires_in\":3600}");
      });

      AfsMicrosoftIdentityClient client = new AfsMicrosoftIdentityClient(null, null, _ClientId, null, handler);

      string storedRefreshToken = "RT1";
      AfsRefreshTokenAccessTokenSource source = new AfsRefreshTokenAccessTokenSource(
        client, null, () => storedRefreshToken, (string newToken) => { storedRefreshToken = newToken; }
      );

      Assert.AreEqual("AT", source.GetAccessToken());
      Assert.AreEqual("RT2", storedRefreshToken);

      // the second call must be served from the cache (otherwise the fake would assert 'RT1')
      Assert.AreEqual("AT", source.GetAccessToken());
      Assert.AreEqual(1, handler.Requests.Count);

    }

    [TestMethod]
    public void Connector_ListsFilesAndDownloadsContent() {

      FakeHttpHandler handler = new FakeHttpHandler((HttpRequestMessage request, string body) => {

        string url = Uri.UnescapeDataString(request.RequestUri.ToString());

        if (request.RequestUri.Host == "download.example") {
          Assert.IsNull(request.Headers.Authorization, "pre-authenticated urls must not receive the bearer token");
          HttpResponseMessage download = new HttpResponseMessage(HttpStatusCode.OK);
          download.Content = new ByteArrayContent(Encoding.UTF8.GetBytes("Hello"));
          return download;
        }

        Assert.AreEqual("Bearer TOKEN", request.Headers.Authorization.ToString());

        if (url.Contains("/me/drive/root:/Apps/Test:/children")) {
          return FakeHttpHandler.Json(HttpStatusCode.OK,
            "{\"value\":[{\"id\":\"1\",\"name\":\"hello.txt\",\"size\":5,\"file\":{\"mimeType\":\"text/plain\"},\"lastModifiedDateTime\":\"2024-01-01T10:00:00Z\"}]}"
          );
        }

        if (url.Contains("/me/drive/root:/Apps/Test/hello.txt:")) {
          return FakeHttpHandler.Json(HttpStatusCode.OK,
            "{\"id\":\"1\",\"name\":\"hello.txt\",\"size\":5,\"file\":{\"mimeType\":\"text/plain\"},\"@microsoft.graph.downloadUrl\":\"https://download.example/hello\"}"
          );
        }

        return FakeHttpHandler.Json(HttpStatusCode.NotFound, "{\"error\":{\"code\":\"itemNotFound\",\"message\":\"not found\"}}");
      });

      AfsOneDriveConnector connector = new AfsOneDriveConnector(
        new AfsStaticAccessTokenSource("TOKEN"), "me/drive", "/Apps/Test", handler, null
      );

      string[] files = connector.ListAllFiles(AfsWellknownAttributeNames.FileFullName, 100, 0);
      CollectionAssert.AreEqual(new string[] { "/hello.txt" }, files);

      string contentType;
      long size;
      string otp;
      Assert.IsTrue(connector.TryBeginPullFileContent("/hello.txt", out contentType, out size, out otp));
      Assert.AreEqual("text/plain", contentType);
      Assert.AreEqual(5L, size);

      byte[] content;
      Assert.IsTrue(connector.TryPullFileContent(ref otp, out content, false, 0, -1));
      Assert.AreEqual("Hello", Encoding.UTF8.GetString(content));

      Assert.IsFalse(connector.CheckFileExists("/missing.txt"));

    }

    [TestMethod]
    public void Connector_RejectsPathTraversal() {

      FakeHttpHandler handler = new FakeHttpHandler((HttpRequestMessage request, string body) => {
        return new HttpResponseMessage(HttpStatusCode.NotFound);
      });

      AfsOneDriveConnector connector = new AfsOneDriveConnector(
        new AfsStaticAccessTokenSource("TOKEN"), "me/drive", "/Apps/Test", handler, null
      );

      Assert.ThrowsException<UnauthorizedAccessException>(() => connector.CheckFileExists("/../secret.txt"));

    }

    [TestMethod]
    public void Connector_BrowsesIntoSharedFoldersOfOtherDrives() {

      FakeHttpHandler handler = new FakeHttpHandler((HttpRequestMessage request, string body) => {

        string url = Uri.UnescapeDataString(request.RequestUri.ToString());

        // own drive: a folder 'shared with me', which was added to 'My files' (only the 'remoteItem' has the folder facet)
        if (url.Contains("/me/drive/root/children")) {
          return FakeHttpHandler.Json(HttpStatusCode.OK,
            "{\"value\":[{\"id\":\"LINK\",\"name\":\"Team\",\"size\":0,\"remoteItem\":{\"id\":\"R1\",\"folder\":{\"childCount\":1},\"parentReference\":{\"driveId\":\"OTHER\"}}}]}"
          );
        }

        // the content is only reachable via the other drive
        if (url.Contains("/drives/OTHER/items/R1/children")) {
          return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"value\":[{\"id\":\"R2\",\"name\":\"Sub\",\"folder\":{\"childCount\":1}}]}");
        }
        if (url.Contains("/drives/OTHER/items/R1:/Sub:/children")) {
          return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"value\":[{\"id\":\"R3\",\"name\":\"doc.txt\",\"size\":3,\"file\":{\"mimeType\":\"text/plain\"}}]}");
        }

        if (request.Method == HttpMethod.Get && url.Contains("/drives/OTHER/items/R1?")) {
          return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"id\":\"R1\",\"name\":\"Team\",\"folder\":{\"childCount\":0}}");
        }

        if (request.Method == HttpMethod.Delete && url.Contains("/me/drive/root:/Team:")) {
          return new HttpResponseMessage(HttpStatusCode.NoContent);
        }

        return FakeHttpHandler.Json(HttpStatusCode.NotFound, "{\"error\":{\"code\":\"itemNotFound\",\"message\":\"not found\"}}");
      });

      AfsOneDriveConnector connector = new AfsOneDriveConnector(
        new AfsStaticAccessTokenSource("TOKEN"), "me/drive", null, handler, null
      );

      bool isReadOnly;
      string[] folders = connector.GetValueRange(AfsWellknownAttributeNames.Directory, null, out isReadOnly);
      CollectionAssert.Contains(folders, "/Team");
      CollectionAssert.Contains(folders, "/Team/Sub");

      string[] files = connector.ListAllFiles(AfsWellknownAttributeNames.FileFullName, 100, 0);
      CollectionAssert.AreEqual(new string[] { "/Team/Sub/doc.txt" }, files);

      // removing the (empty) link must never address the original folder of the other drive
      Assert.IsTrue(connector.TryRemoveFromValueRange(AfsWellknownAttributeNames.Directory, "/Team"));
      Assert.IsTrue(handler.Requests.Any((string r) => r.StartsWith("DELETE") && Uri.UnescapeDataString(r).Contains("/me/drive/root:/Team:")));
      Assert.IsFalse(handler.Requests.Any((string r) => r.StartsWith("DELETE") && r.Contains("/drives/OTHER/")));

    }

    [TestMethod]
    public void ConnectionManager_GeneratesConnectionIdAndDefaultScopes() {

      AfsOneDriveConnectionManager manager = new AfsOneDriveConnectionManager(null, new AfsPlainTextSecretProtector());

      AfsOneDriveConnectionInfo noName = new AfsOneDriveConnectionInfo();
      noName.ClientId = _ClientId;
      Assert.AreNotEqual(string.Empty, manager.SaveConnection(noName));

      AfsOneDriveConnectionInfo info = new AfsOneDriveConnectionInfo();
      info.DisplayName = "My OneDrive";
      info.ClientId = _ClientId;
      Assert.AreEqual(string.Empty, manager.SaveConnection(info));

      AfsOneDriveConnectionInfo saved = manager.GetConnections().Single();
      Assert.IsFalse(string.IsNullOrWhiteSpace(saved.ConnectionId));
      Assert.AreEqual("My OneDrive", saved.DisplayName);
      Assert.AreEqual(AfsMicrosoftIdentityClient.DefaultDelegatedScopes, saved.Scopes);

    }

    [TestMethod]
    public void ConnectionManager_DeviceLoginStoresRefreshTokenAndHidesSecrets() {

      FakeHttpHandler handler = new FakeHttpHandler((HttpRequestMessage request, string body) => {

        if (request.RequestUri.ToString().EndsWith("/devicecode")) {
          return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"device_code\":\"DC\",\"user_code\":\"CODE\",\"verification_uri\":\"https://microsoft.com/devicelogin\",\"expires_in\":900,\"interval\":0}");
        }

        if (body.Contains("grant_type=refresh_token")) {
          return FakeHttpHandler.Json(HttpStatusCode.OK, "{\"access_token\":\"AT2\",\"refresh_token\":\"RT2\",\"expires_in\":3600}");
        }

        // id token payload: {"preferred_username":"user@example.com"}
        return FakeHttpHandler.Json(HttpStatusCode.OK,
          "{\"access_token\":\"AT\",\"refresh_token\":\"RT\",\"expires_in\":3600,\"id_token\":\"x.eyJwcmVmZXJyZWRfdXNlcm5hbWUiOiJ1c2VyQGV4YW1wbGUuY29tIn0.y\"}"
        );
      });

      string directory = Path.Combine(Path.GetTempPath(), "AfsOneDriveTests", Guid.NewGuid().ToString("N"));

      try {

        AfsOneDriveConnectionManager manager = new AfsOneDriveConnectionManager(
          directory, new AfsPlainTextSecretProtector(),
          (AfsOneDriveConnectionRecord r) => new AfsMicrosoftIdentityClient(null, r.TenantId, r.ClientId, null, handler)
        );

        AfsOneDriveConnectionInfo info = new AfsOneDriveConnectionInfo();
        info.ConnectionId = "main";
        info.ClientId = _ClientId;
        info.ClientSecret = "SECRET";
        Assert.AreEqual(string.Empty, manager.SaveConnection(info));

        Assert.AreEqual("NotAuthorized", manager.GetConnection("main").Status);
        Assert.AreEqual(string.Empty, manager.GetConnection("main").ClientSecret);

        AfsDeviceLoginState started = manager.BeginDeviceLogin("main");
        Assert.AreEqual("Pending", started.State);
        Assert.AreEqual("CODE", started.UserCode);

        Thread.Sleep(1100);
        AfsDeviceLoginState finished = manager.PollDeviceLogin("main");
        Assert.AreEqual("Succeeded", finished.State, finished.Message);
        Assert.AreEqual("user@example.com", finished.AccountName);

        AfsOneDriveConnectionInfo authorized = manager.GetConnection("main");
        Assert.AreEqual("Authorized", authorized.Status);

        // a new manager instance (= service restart) must be able to use the persisted refresh token
        AfsOneDriveConnectionManager restarted = new AfsOneDriveConnectionManager(
          directory, new AfsPlainTextSecretProtector(),
          (AfsOneDriveConnectionRecord r) => new AfsMicrosoftIdentityClient(null, r.TenantId, r.ClientId, null, handler)
        );
        Assert.AreEqual("AT2", restarted.GetTokenSource("main").GetAccessToken());

        string persisted = File.ReadAllText(Path.Combine(directory, "onedrive-connections.json"));
        Assert.IsTrue(persisted.Contains("RT2"), "the rotated refresh token must be persisted");

      }
      finally {
        if (Directory.Exists(directory)) {
          Directory.Delete(directory, true);
        }
      }

    }

    [TestMethod]
    public void ConnectionManager_ValidatesInput() {

      AfsOneDriveConnectionManager manager = new AfsOneDriveConnectionManager(null, new AfsPlainTextSecretProtector());

      AfsOneDriveConnectionInfo invalidId = new AfsOneDriveConnectionInfo();
      invalidId.ConnectionId = "../x";
      invalidId.ClientId = _ClientId;
      Assert.AreNotEqual(string.Empty, manager.SaveConnection(invalidId));

      AfsOneDriveConnectionInfo appOnlyCommon = new AfsOneDriveConnectionInfo();
      appOnlyCommon.ConnectionId = "app";
      appOnlyCommon.ClientId = _ClientId;
      appOnlyCommon.AuthMode = "AppOnly";
      appOnlyCommon.TenantId = "common";
      Assert.AreNotEqual(string.Empty, manager.SaveConnection(appOnlyCommon));

    }

    [TestMethod]
    public void ProviderFactory_RequiresExistingConnection() {

      AfsOneDriveConnectionManager manager = new AfsOneDriveConnectionManager(null, new AfsPlainTextSecretProtector());
      AfsOneDriveRepositoryProviderFactory factory = new AfsOneDriveRepositoryProviderFactory(manager);

      AfsMountPointDefinition mount = new AfsMountPointDefinition();
      mount.MountPath = "/OneDrive";
      mount.ProviderType = AfsOneDriveRepositoryProviderFactory.ProviderTypeName;
      mount.Settings = new Dictionary<string, string>();
      mount.Settings[AfsOneDriveRepositoryProviderFactory.ConnectionIdSetting] = "unknown";

      Assert.ThrowsException<ArgumentException>(() => factory.CreateRepository(mount));

      AfsOneDriveConnectionInfo info = new AfsOneDriveConnectionInfo();
      info.ConnectionId = "unknown";
      info.ClientId = _ClientId;
      manager.SaveConnection(info);

      Assert.IsInstanceOfType(factory.CreateRepository(mount), typeof(AfsOneDriveConnector));

    }

    [TestMethod]
    public void AuthRequirements_OnlyAdministrationRequiresScope() {

      AfsBackendAdministrationSettings settings = new AfsBackendAdministrationSettings();
      AfsExplorerAuthRequirementsProvider provider = new AfsExplorerAuthRequirementsProvider(settings);

      string tokenSource;
      string[] permissions;

      Assert.IsFalse(provider.IsAuthtokenRequired(typeof(IAfsRepository), null, out tokenSource, out permissions));
      Assert.AreEqual(0, permissions.Length);

      Assert.IsTrue(provider.IsAuthtokenRequired(typeof(IAfsBackendAdministrationService), null, out tokenSource, out permissions));
      CollectionAssert.AreEqual(new string[] { AfsBackendAdministrationSettings.DefaultRequiredApiPermission }, permissions);

    }

    [TestMethod]
    public void AdministrationIntrospection_RejectsNonValidatingModes() {

      Assert.IsNull(AfsBackendAdministrationIntrospection.CreateFromConfig(null));

      global::Security.AccessTokenHandling.AuthTokenConfig config = new global::Security.AccessTokenHandling.AuthTokenConfig();
      config.ValidationMode = global::Security.AccessTokenHandling.WellknownValidationModes.IMPLICIT_WHEN_USED;
      Assert.IsNull(AfsBackendAdministrationIntrospection.CreateFromConfig(config), "dummy introspectors must never protect the administration");

    }

    /// <summary>
    /// Reproduces the WebService setup: LOCAL_JWT_VALIDATION with a shared secret and a HS256 token
    /// containing the scope 'API:AfsAdministration'.
    /// </summary>
    [TestMethod]
    public void AdministrationTokenValidation_AcceptsHs256TokenWithScope() {

      string secret = "qwertyuiopasdfghjklzxcvbnm123456";

      global::Security.AccessTokenHandling.AuthTokenConfig config = new global::Security.AccessTokenHandling.AuthTokenConfig();
      config.ValidationMode = global::Security.AccessTokenHandling.WellknownValidationModes.LOCAL_JWT_VALIDATION;
      config.JwtValidationKey = secret;

      AfsBackendAdministrationSettings settings = new AfsBackendAdministrationSettings();
      settings.IsEnabled = true;
      settings.Introspector = AfsBackendAdministrationIntrospection.CreateFromConfig(config);
      Assert.IsNotNull(settings.Introspector);

      Dictionary<string, object> claims = new Dictionary<string, object>();
      claims["iss"] = "Online JWT Builder";
      claims["sub"] = "jrocket@example.com";
      claims["exp"] = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds();
      claims["scope"] = "API:AfsAdministration";
      string token = global::Jose.JWT.Encode(claims, Encoding.ASCII.GetBytes(secret), global::Jose.JwsAlgorithm.HS256);

      AfsExplorerAuthRequirementsProvider requirements = new AfsExplorerAuthRequirementsProvider(settings);
      global::Security.AccessTokenHandling.IAccessTokenIntrospector introspector = settings.Introspector;
      global::Security.AccessTokenHandling.AccessTokenValidator.ConfigureTokenValidation(
        requirements,
        (string tokenSource, Type contractType, Reflection.MethodInfo targetMethod, string callingMachine, Func<string> tryReadJwtIssuer) => introspector
      );

      Reflection.MethodInfo method = typeof(IAfsBackendAdministrationService).GetMethod(nameof(IAfsBackendAdministrationService.GetBackendDisplayName));

      int httpReturnCode = 200;
      string reason = null;
      bool granted = global::Security.AccessTokenHandling.AccessTokenValidator.TryValidateHttpAuthHeader(
        "Bearer " + token, typeof(IAfsBackendAdministrationService), method, "localhost", ref httpReturnCode, ref reason
      );
      Assert.IsTrue(granted, "HTTP " + httpReturnCode + ": " + reason);

      httpReturnCode = 200;
      reason = null;
      string wrongToken = global::Jose.JWT.Encode(claims, Encoding.ASCII.GetBytes("another-secret-another-secret-12"), global::Jose.JwsAlgorithm.HS256);
      granted = global::Security.AccessTokenHandling.AccessTokenValidator.TryValidateHttpAuthHeader(
        "Bearer " + wrongToken, typeof(IAfsBackendAdministrationService), method, "localhost", ref httpReturnCode, ref reason
      );
      Assert.IsFalse(granted);
      Assert.AreEqual(401, httpReturnCode);

    }

  }

}
