using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// An in-process Git HTTP server for tests: every request is passed to the original 'git http-backend' (CGI),
  /// which is the reference implementation of the smart HTTP protocol.
  /// </summary>
  internal class GitHttpBackendHandler : HttpMessageHandler {

    private string _ProjectRoot;
    private List<string> _RequestLog = new List<string>();

    public GitHttpBackendHandler(string projectRoot) {
      _ProjectRoot = projectRoot;
      this.EnableProtocolV2 = true;
    }

    /// <summary>
    /// If set, every request without exactly this 'Authorization' header is rejected with 401.
    /// </summary>
    public string RequiredAuthorization { get; set; }

    /// <summary>
    /// If false, the server behaves like a server without protocol v2 support.
    /// </summary>
    public bool EnableProtocolV2 { get; set; }

    public string[] GetRequestLog() {
      lock (_RequestLog) {
        return _RequestLog.ToArray();
      }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) {
      return Task.FromResult(this.Send(request, cancellationToken));
    }

    protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) {

      lock (_RequestLog) {
        _RequestLog.Add(request.Method.Method + " " + request.RequestUri.PathAndQuery);
      }

      if (this.RequiredAuthorization != null) {

        string authorization = null;
        IEnumerable<string> values;
        if (request.Headers.TryGetValues("Authorization", out values)) {
          authorization = string.Join(",", values);
        }

        if (authorization != this.RequiredAuthorization) {
          HttpResponseMessage denied = new HttpResponseMessage(HttpStatusCode.Unauthorized);
          denied.Headers.TryAddWithoutValidation("WWW-Authenticate", "Basic realm=\"test\"");
          denied.Content = new ByteArrayContent(new byte[0]);
          return denied;
        }

      }

      byte[] body = new byte[0];
      string contentType = string.Empty;
      if (request.Content != null) {
        body = request.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
        if (request.Content.Headers.ContentType != null) {
          contentType = request.Content.Headers.ContentType.ToString();
        }
      }

      string gitProtocol = null;
      IEnumerable<string> protocolValues;
      if (this.EnableProtocolV2 && request.Headers.TryGetValues("Git-Protocol", out protocolValues)) {
        gitProtocol = string.Join(":", protocolValues);
      }

      ProcessStartInfo startInfo = new ProcessStartInfo("git", "http-backend");
      startInfo.UseShellExecute = false;
      startInfo.RedirectStandardInput = true;
      startInfo.RedirectStandardOutput = true;
      startInfo.RedirectStandardError = true;
      startInfo.CreateNoWindow = true;
      startInfo.Environment["GIT_PROJECT_ROOT"] = _ProjectRoot;
      startInfo.Environment["GIT_HTTP_EXPORT_ALL"] = "1";
      startInfo.Environment["PATH_INFO"] = Uri.UnescapeDataString(request.RequestUri.AbsolutePath);
      startInfo.Environment["QUERY_STRING"] = request.RequestUri.Query.TrimStart('?');
      startInfo.Environment["REQUEST_METHOD"] = request.Method.Method;
      startInfo.Environment["CONTENT_TYPE"] = contentType;
      startInfo.Environment["CONTENT_LENGTH"] = body.Length.ToString();
      startInfo.Environment["REMOTE_USER"] = "tester";
      startInfo.Environment["REMOTE_ADDR"] = "127.0.0.1";
      startInfo.Environment.Remove("GIT_PROTOCOL");
      startInfo.Environment.Remove("GIT_DIR");
      if (gitProtocol != null) {
        startInfo.Environment["GIT_PROTOCOL"] = gitProtocol;
      }

      byte[] output;
      using (Process process = Process.Start(startInfo)) {

        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        Task writeTask = Task.Run(() => {
          process.StandardInput.BaseStream.Write(body, 0, body.Length);
          process.StandardInput.BaseStream.Flush();
          process.StandardInput.Close();
        });

        using (MemoryStream buffer = new MemoryStream()) {
          process.StandardOutput.BaseStream.CopyTo(buffer);
          output = buffer.ToArray();
        }

        writeTask.Wait();
        process.WaitForExit();
        stderrTask.Wait();
      }

      return ParseCgiResponse(output);
    }

    private static HttpResponseMessage ParseCgiResponse(byte[] output) {

      int headerEnd = -1;
      int bodyStart = -1;
      for (int i = 0; i < output.Length - 1; i++) {
        if (output[i] == '\n' && output[i + 1] == '\n') {
          headerEnd = i;
          bodyStart = i + 2;
          break;
        }
        if (i < output.Length - 3 && output[i] == '\r' && output[i + 1] == '\n' && output[i + 2] == '\r' && output[i + 3] == '\n') {
          headerEnd = i;
          bodyStart = i + 4;
          break;
        }
      }

      if (headerEnd < 0) {
        throw new InvalidOperationException("Invalid CGI response: " + Encoding.UTF8.GetString(output));
      }

      string[] headerLines = Encoding.ASCII.GetString(output, 0, headerEnd).Replace("\r", "").Split('\n');

      HttpStatusCode status = HttpStatusCode.OK;
      Dictionary<string, string> headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      foreach (string line in headerLines) {
        int colon = line.IndexOf(':');
        if (colon <= 0) {
          continue;
        }
        string name = line.Substring(0, colon).Trim();
        string value = line.Substring(colon + 1).Trim();
        if (name.Equals("Status", StringComparison.OrdinalIgnoreCase)) {
          status = (HttpStatusCode)int.Parse(value.Split(' ')[0]);
        } else {
          headers[name] = value;
        }
      }

      byte[] content = new byte[output.Length - bodyStart];
      Buffer.BlockCopy(output, bodyStart, content, 0, content.Length);

      HttpResponseMessage response = new HttpResponseMessage(status);
      response.Content = new ByteArrayContent(content);

      foreach (KeyValuePair<string, string> header in headers) {
        if (!response.Headers.TryAddWithoutValidation(header.Key, header.Value)) {
          response.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
      }

      return response;
    }

  }

}
