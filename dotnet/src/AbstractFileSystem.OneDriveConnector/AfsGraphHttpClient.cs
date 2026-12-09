using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;

namespace System.IO.Abstraction {

  /// <summary>
  /// Thrown, if Microsoft Graph returns an unexpected error.
  /// </summary>
  public class AfsGraphException : IOException {

    private HttpStatusCode _StatusCode;
    private string _GraphErrorCode;

    public AfsGraphException(HttpStatusCode statusCode, string graphErrorCode, string message) : base(message) {
      _StatusCode = statusCode;
      _GraphErrorCode = graphErrorCode;
    }

    public HttpStatusCode StatusCode {
      get {
        return _StatusCode;
      }
    }

    public string GraphErrorCode {
      get {
        return _GraphErrorCode;
      }
    }

  }

  /// <summary>
  /// The (buffered) result of a Graph request.
  /// </summary>
  internal class AfsGraphResponse {

    private HttpStatusCode _StatusCode;
    private byte[] _Body;
    private string _ContentType;

    public AfsGraphResponse(HttpStatusCode statusCode, byte[] body, string contentType) {
      _StatusCode = statusCode;
      _Body = body;
      _ContentType = contentType;
    }

    public HttpStatusCode StatusCode {
      get {
        return _StatusCode;
      }
    }

    public bool IsSuccess {
      get {
        int code = (int)_StatusCode;
        return (code >= 200 && code < 300);
      }
    }

    public byte[] Body {
      get {
        return _Body;
      }
    }

    public string ContentType {
      get {
        return _ContentType;
      }
    }

    public JObject Json {
      get {
        return AfsMicrosoftIdentityClient.ParseJsonOrEmpty(Encoding.UTF8.GetString(_Body));
      }
    }

    /// <summary>
    /// Throws an AfsGraphException containing the Graph error details.
    /// </summary>
    public AfsGraphException CreateException(string operation) {

      JObject json = this.Json;
      string code = string.Empty;
      string message = string.Empty;

      JObject error = json["error"] as JObject;
      if (error != null) {
        code = AfsMicrosoftIdentityClient.GetString(error, "code");
        message = AfsMicrosoftIdentityClient.GetString(error, "message");
      }

      if (string.IsNullOrEmpty(message)) {
        message = "HTTP " + ((int)_StatusCode).ToString();
      }

      return new AfsGraphException(_StatusCode, code, operation + " failed: " + message + " (" + code + ")");
    }

  }

  /// <summary>
  /// Synchronous HTTP helper for Microsoft Graph (bearer authentication, a single retry after '401'
  /// and retries with 'Retry-After' for throttling (429) and transient errors (503/504)).
  /// </summary>
  internal class AfsGraphHttpClient {

    public const string DefaultGraphBaseUrl = "https://graph.microsoft.com/v1.0/";

    private const int _MaxThrottlingRetries = 4;

    private static HttpClient _SharedHttpClient = new HttpClient() { Timeout = TimeSpan.FromMinutes(10) };

    private HttpClient _HttpClient;
    private IAfsOneDriveAccessTokenSource _TokenSource;
    private string _BaseUrl;

    public AfsGraphHttpClient(IAfsOneDriveAccessTokenSource tokenSource, string baseUrl, HttpMessageHandler httpHandler) {

      if (tokenSource == null) {
        throw new ArgumentNullException(nameof(tokenSource));
      }

      if (string.IsNullOrWhiteSpace(baseUrl)) {
        baseUrl = DefaultGraphBaseUrl;
      }
      if (!baseUrl.EndsWith("/")) {
        baseUrl = baseUrl + "/";
      }

      _TokenSource = tokenSource;
      _BaseUrl = baseUrl;

      if (httpHandler == null) {
        _HttpClient = _SharedHttpClient;
      }
      else {
        _HttpClient = new HttpClient(httpHandler) { Timeout = TimeSpan.FromMinutes(10) };
      }

    }

    /// <summary>
    /// Sends an authenticated request to Graph (relative URLs are combined with the base url).
    /// </summary>
    public AfsGraphResponse Send(HttpMethod method, string url, Func<HttpContent> contentFactory) {
      return this.Send(method, url, contentFactory, null, true);
    }

    /// <summary>
    /// Sends an authenticated request with a JSON body.
    /// </summary>
    public AfsGraphResponse SendJson(HttpMethod method, string url, JObject body) {

      string json = body.ToString(Formatting.None);

      return this.Send(
        method, url,
        () => new StringContent(json, Encoding.UTF8, "application/json"),
        null, true
      );

    }

    /// <summary>
    /// Sends a request. 'authenticate' must be false for pre-authenticated URLs (upload sessions, download urls).
    /// </summary>
    public AfsGraphResponse Send(
      HttpMethod method, string url, Func<HttpContent> contentFactory,
      Action<HttpRequestMessage> configureRequest, bool authenticate
    ) {

      string absoluteUrl = url;
      if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) {
        absoluteUrl = _BaseUrl + url.TrimStart('/');
      }

      bool unauthorizedRetryDone = false;
      int throttlingRetries = 0;

      while (true) {

        AfsGraphResponse response = this.SendOnce(method, absoluteUrl, contentFactory, configureRequest, authenticate);

        if (response.StatusCode == HttpStatusCode.Unauthorized && authenticate && !unauthorizedRetryDone) {

          // the token could be revoked/expired before its calculated expiration
          _TokenSource.InvalidateAccessToken();
          unauthorizedRetryDone = true;
          continue;
        }

        bool isTransient = (
          (int)response.StatusCode == 429 ||
          response.StatusCode == HttpStatusCode.ServiceUnavailable ||
          response.StatusCode == HttpStatusCode.GatewayTimeout
        );

        if (isTransient && throttlingRetries < _MaxThrottlingRetries) {
          throttlingRetries++;
          Thread.Sleep(TimeSpan.FromSeconds(Math.Min(30, 2 * throttlingRetries)));
          continue;
        }

        return response;
      }

    }

    private AfsGraphResponse SendOnce(
      HttpMethod method, string absoluteUrl, Func<HttpContent> contentFactory,
      Action<HttpRequestMessage> configureRequest, bool authenticate
    ) {

      using (HttpRequestMessage request = new HttpRequestMessage(method, absoluteUrl)) {

        if (authenticate) {
          request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _TokenSource.GetAccessToken());
        }

        if (contentFactory != null) {
          request.Content = contentFactory.Invoke();
        }

        if (configureRequest != null) {
          configureRequest.Invoke(request);
        }

        using (HttpResponseMessage response = _HttpClient.Send(request)) {

          byte[] body;
          using (MemoryStream buffer = new MemoryStream()) {
            response.Content.ReadAsStream().CopyTo(buffer);
            body = buffer.ToArray();
          }

          string contentType = string.Empty;
          if (response.Content.Headers.ContentType != null) {
            contentType = response.Content.Headers.ContentType.MediaType;
          }

          return new AfsGraphResponse(response.StatusCode, body, contentType);
        }

      }

    }

  }

}
