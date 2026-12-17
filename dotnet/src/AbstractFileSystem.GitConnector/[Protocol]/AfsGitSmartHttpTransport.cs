using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Tasks;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// The client side of the Git 'smart HTTP' protocol (protocol v2 with fallback to v0).
  /// This is the protocol of the Git command line client - so it is supported by every Git hosting platform
  /// and requires no platform specific API.
  /// </summary>
  internal class AfsGitSmartHttpTransport : IDisposable {

    private const string _UploadPack = "git-upload-pack";
    private const string _ReceivePack = "git-receive-pack";
    private const string _UserAgent = "git/2.0 (KornSW.AFS.GitConnector)";
    private const string _Agent = "KornSW.AFS.GitConnector/2.2";
    private const int _MaxRedirects = 3;

    private string _RepositoryUrl;
    private IAfsGitCredentialSource _CredentialSource;
    private HttpClient _HttpClient;
    private bool _PreferProtocolV2;

    /// <summary>
    /// Creates the transport.
    /// </summary>
    /// <param name="repositoryUrl">The (normalized) repository URL without trailing slash.</param>
    /// <param name="credentialSource">Provides the 'Authorization' header (can be null for anonymous access).</param>
    /// <param name="httpMessageHandler">An optional handler (e.g. for proxies or tests) - it is NOT disposed.</param>
    /// <param name="timeout">The timeout per HTTP request.</param>
    /// <param name="preferProtocolV2">False, to force protocol v0 (for troubleshooting).</param>
    public AfsGitSmartHttpTransport(
      string repositoryUrl, IAfsGitCredentialSource credentialSource, HttpMessageHandler httpMessageHandler,
      TimeSpan timeout, bool preferProtocolV2
    ) {

      _RepositoryUrl = repositoryUrl;
      _CredentialSource = credentialSource;
      _PreferProtocolV2 = preferProtocolV2;

      if (httpMessageHandler == null) {

        SocketsHttpHandler defaultHandler = new SocketsHttpHandler();
        defaultHandler.AllowAutoRedirect = false;
        defaultHandler.AutomaticDecompression = DecompressionMethods.All;

        _HttpClient = new HttpClient(defaultHandler, true);
      } else {
        _HttpClient = new HttpClient(httpMessageHandler, false);
      }

      _HttpClient.Timeout = timeout;
    }

    public string RepositoryUrl {
      get {
        return _RepositoryUrl;
      }
    }

    public void Dispose() {
      _HttpClient.Dispose();
    }

    #region " upload-pack (read) "

    /// <summary>
    /// Discovers the capabilities of the upload-pack service (and the refs for protocol v0).
    /// </summary>
    public AfsGitServiceInfo DiscoverUploadPack() {

      byte[] response = this.SendDiscovery(_UploadPack, _PreferProtocolV2);

      return ParseAdvertisement(response, _UploadPack);
    }

    /// <summary>
    /// Returns HEAD and all branches via the protocol v2 command 'ls-refs'.
    /// </summary>
    public List<AfsGitRef> ListRefs(AfsGitServiceInfo serviceInfo) {

      if (serviceInfo.ProtocolVersion != 2) {
        return serviceInfo.Refs;
      }

      using (MemoryStream request = new MemoryStream()) {

        this.WriteV2CommandHeader(request, "ls-refs", serviceInfo);
        AfsGitPktLineWriter.WriteText(request, "symrefs\n");
        AfsGitPktLineWriter.WriteText(request, "ref-prefix HEAD\n");
        AfsGitPktLineWriter.WriteText(request, "ref-prefix refs/heads/\n");

        string lsRefsFeatures = serviceInfo.GetCapabilityValue("ls-refs");
        if (lsRefsFeatures != null && lsRefsFeatures.Split(' ').Contains("unborn")) {
          AfsGitPktLineWriter.WriteText(request, "unborn\n");
        }

        AfsGitPktLineWriter.WriteFlush(request);

        byte[] response = this.SendCommand(_UploadPack, request.ToArray(), true);

        List<AfsGitRef> refs = new List<AfsGitRef>();
        AfsGitPktLineReader reader = new AfsGitPktLineReader(response);

        while (reader.Read() && reader.Kind == AfsGitPacketKind.Data) {

          string[] parts = reader.GetText().Split(' ');
          if (parts.Length < 2) {
            continue;
          }

          string objectId = parts[0];
          if (objectId == "unborn") {
            objectId = null;
          }

          string symrefTarget = null;
          foreach (string attribute in parts.Skip(2)) {

            if (attribute.StartsWith("symref-target:", StringComparison.Ordinal)) {
              symrefTarget = attribute.Substring("symref-target:".Length);
            }

          }

          refs.Add(new AfsGitRef(parts[1], objectId, symrefTarget));
        }

        return refs;
      }

    }

    /// <summary>
    /// Fetches a pack containing the wanted objects.
    /// </summary>
    /// <param name="serviceInfo">The result of 'DiscoverUploadPack'.</param>
    /// <param name="wantedIds">The ids of the wanted objects.</param>
    /// <param name="depth">0 = unlimited, 1 = only the wanted commits (shallow).</param>
    /// <param name="filter">An object filter like 'blob:none' (partial fetch) or null.</param>
    public byte[] FetchPack(AfsGitServiceInfo serviceInfo, string[] wantedIds, int depth, string filter) {

      if (serviceInfo.ProtocolVersion == 2) {
        return this.FetchPackV2(serviceInfo, wantedIds, depth, filter);
      }

      return this.FetchPackV0(serviceInfo, wantedIds, depth, filter);
    }

    private byte[] FetchPackV2(AfsGitServiceInfo serviceInfo, string[] wantedIds, int depth, string filter) {

      using (MemoryStream request = new MemoryStream()) {

        this.WriteV2CommandHeader(request, "fetch", serviceInfo);
        AfsGitPktLineWriter.WriteText(request, "no-progress\n");
        AfsGitPktLineWriter.WriteText(request, "ofs-delta\n");

        foreach (string wantedId in wantedIds) {
          AfsGitPktLineWriter.WriteText(request, "want " + wantedId + "\n");
        }

        if (depth > 0) {
          AfsGitPktLineWriter.WriteText(request, "deepen " + depth.ToString() + "\n");
        }

        if (!string.IsNullOrEmpty(filter)) {
          AfsGitPktLineWriter.WriteText(request, "filter " + filter + "\n");
        }

        AfsGitPktLineWriter.WriteText(request, "done\n");
        AfsGitPktLineWriter.WriteFlush(request);

        byte[] response = this.SendCommand(_UploadPack, request.ToArray(), true);

        AfsGitPktLineReader reader = new AfsGitPktLineReader(response);
        while (reader.Read()) {

          if (reader.Kind == AfsGitPacketKind.Data && reader.GetText() == "packfile") {
            return ReadSideBand(reader, true);
          }

        }

        throw new AfsGitProtocolException("The server did not send a packfile.");
      }

    }

    private byte[] FetchPackV0(AfsGitServiceInfo serviceInfo, string[] wantedIds, int depth, string filter) {

      List<string> capabilities = new List<string>();
      AddIfSupported(capabilities, serviceInfo, "multi_ack_detailed");
      AddIfSupported(capabilities, serviceInfo, "no-progress");
      AddIfSupported(capabilities, serviceInfo, "ofs-delta");

      if (serviceInfo.HasCapability("side-band-64k")) {
        capabilities.Add("side-band-64k");
      } else if (serviceInfo.HasCapability("side-band")) {
        capabilities.Add("side-band");
      } else {
        throw new AfsGitProtocolException("The server does not support side-band (required by this connector).");
      }

      if (depth > 0) {
        AddIfSupported(capabilities, serviceInfo, "shallow");
      }

      if (!string.IsNullOrEmpty(filter)) {
        AddIfSupported(capabilities, serviceInfo, "filter");
      }

      if (serviceInfo.HasCapability("agent")) {
        capabilities.Add("agent=" + _Agent);
      }

      using (MemoryStream request = new MemoryStream()) {

        for (int i = 0; i < wantedIds.Length; i++) {

          if (i == 0) {
            AfsGitPktLineWriter.WriteText(request, "want " + wantedIds[i] + " " + string.Join(" ", capabilities) + "\n");
          } else {
            AfsGitPktLineWriter.WriteText(request, "want " + wantedIds[i] + "\n");
          }

        }

        if (depth > 0) {
          AfsGitPktLineWriter.WriteText(request, "deepen " + depth.ToString() + "\n");
        }

        if (!string.IsNullOrEmpty(filter)) {
          AfsGitPktLineWriter.WriteText(request, "filter " + filter + "\n");
        }

        AfsGitPktLineWriter.WriteFlush(request);
        AfsGitPktLineWriter.WriteText(request, "done\n");

        byte[] response = this.SendCommand(_UploadPack, request.ToArray(), false);

        AfsGitPktLineReader reader = new AfsGitPktLineReader(response);
        while (reader.Read()) {

          if (reader.Kind != AfsGitPacketKind.Data) {
            continue;
          }

          // shallow/unshallow lines are skipped, the pack follows after the final NAK/ACK
          string text = reader.GetText();
          if (text == "NAK" || (text.StartsWith("ACK ", StringComparison.Ordinal) && text.Split(' ').Length == 2)) {
            return ReadSideBand(reader, true);
          }

        }

        throw new AfsGitProtocolException("The server did not send a packfile.");
      }

    }

    #endregion

    #region " receive-pack (write) "

    /// <summary>
    /// Discovers the capabilities and the current refs of the receive-pack service.
    /// </summary>
    public AfsGitServiceInfo DiscoverReceivePack() {

      byte[] response = this.SendDiscovery(_ReceivePack, false);

      return ParseAdvertisement(response, _ReceivePack);
    }

    /// <summary>
    /// Updates a ref (and uploads the pack containing the new objects).
    /// Returns null on success, otherwise the reason why the server rejected the update.
    /// </summary>
    public string PushRef(AfsGitServiceInfo serviceInfo, string refName, string oldId, string newId, byte[] pack) {

      List<string> capabilities = new List<string>();
      AddIfSupported(capabilities, serviceInfo, "report-status");

      bool useSideBand = serviceInfo.HasCapability("side-band-64k");
      if (useSideBand) {
        capabilities.Add("side-band-64k");
      }

      if (serviceInfo.HasCapability("agent")) {
        capabilities.Add("agent=" + _Agent);
      }

      using (MemoryStream request = new MemoryStream()) {

        AfsGitPktLineWriter.WriteText(request, oldId + " " + newId + " " + refName + "\0" + string.Join(" ", capabilities) + "\n");
        AfsGitPktLineWriter.WriteFlush(request);
        request.Write(pack, 0, pack.Length);

        byte[] response = this.SendCommand(_ReceivePack, request.ToArray(), false);

        if (!serviceInfo.HasCapability("report-status")) {
          // no status report available: a successful HTTP response is all we know
          return null;
        }

        byte[] report = response;
        if (useSideBand) {
          AfsGitPktLineReader sideBandReader = new AfsGitPktLineReader(response);
          report = ReadSideBand(sideBandReader, false);
        }

        AfsGitPktLineReader reader = new AfsGitPktLineReader(report);
        string rejectReason = "The server did not report the status of '" + refName + "'.";

        while (reader.Read() && reader.Kind == AfsGitPacketKind.Data) {

          string line = reader.GetText();

          if (line.StartsWith("unpack ", StringComparison.Ordinal) && line != "unpack ok") {
            throw new AfsGitProtocolException("The server could not unpack the pushed objects: " + line.Substring(7));
          }

          if (line == "ok " + refName) {
            rejectReason = null;
          } else if (line.StartsWith("ng " + refName + " ", StringComparison.Ordinal)) {
            rejectReason = line.Substring(4 + refName.Length);
          }

        }

        return rejectReason;
      }

    }

    #endregion

    #region " parsing helpers "

    private static void AddIfSupported(List<string> capabilities, AfsGitServiceInfo serviceInfo, string capability) {

      if (serviceInfo.HasCapability(capability)) {
        capabilities.Add(capability);
      }

    }

    private void WriteV2CommandHeader(Stream request, string command, AfsGitServiceInfo serviceInfo) {

      AfsGitPktLineWriter.WriteText(request, "command=" + command + "\n");

      if (serviceInfo.HasCapability("agent")) {
        AfsGitPktLineWriter.WriteText(request, "agent=" + _Agent + "\n");
      }

      if (serviceInfo.HasCapability("object-format")) {
        AfsGitPktLineWriter.WriteText(request, "object-format=sha1\n");
      }

      AfsGitPktLineWriter.WriteDelimiter(request);
    }

    /// <summary>
    /// Parses the response of 'info/refs?service=...'.
    /// </summary>
    internal static AfsGitServiceInfo ParseAdvertisement(byte[] response, string service) {

      AfsGitPktLineReader reader = new AfsGitPktLineReader(response);

      if (!reader.Read()) {
        throw new AfsGitProtocolException("The server sent an empty service advertisement.");
      }

      // smart HTTP prefix: '# service=...' + flush
      if (reader.Kind == AfsGitPacketKind.Data && reader.GetText().StartsWith("# service=", StringComparison.Ordinal)) {

        if (reader.GetText() != "# service=" + service) {
          throw new AfsGitProtocolException("The server announced an unexpected service: " + reader.GetText());
        }

        reader.Read();
        if (reader.Kind == AfsGitPacketKind.Flush) {
          reader.Read();
        }

      }

      if (reader.Kind == AfsGitPacketKind.Data && reader.GetText() == "version 2") {

        AfsGitServiceInfo v2Info = new AfsGitServiceInfo(2);
        while (reader.Read() && reader.Kind == AfsGitPacketKind.Data) {

          string line = reader.GetText();
          int equalsIndex = line.IndexOf('=');
          if (equalsIndex < 0) {
            v2Info.Capabilities[line] = string.Empty;
          } else {
            v2Info.Capabilities[line.Substring(0, equalsIndex)] = line.Substring(equalsIndex + 1);
          }

        }

        ValidateObjectFormat(v2Info);

        return v2Info;
      }

      if (reader.Kind == AfsGitPacketKind.Data && reader.GetText() == "version 1") {
        reader.Read();
      }

      AfsGitServiceInfo v0Info = new AfsGitServiceInfo(0);
      string headSymrefTarget = null;
      bool isFirstLine = true;

      while (reader.Kind == AfsGitPacketKind.Data) {

        string line = reader.GetText();
        string capabilityPart = null;

        int nulIndex = line.IndexOf('\0');
        if (nulIndex >= 0) {
          capabilityPart = line.Substring(nulIndex + 1);
          line = line.Substring(0, nulIndex);
        }

        if (isFirstLine && capabilityPart != null) {

          foreach (string capability in capabilityPart.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) {

            int equalsIndex = capability.IndexOf('=');
            if (equalsIndex < 0) {
              v0Info.Capabilities[capability] = string.Empty;
            } else {

              string name = capability.Substring(0, equalsIndex);
              string value = capability.Substring(equalsIndex + 1);

              if (name == "symref" && value.StartsWith("HEAD:", StringComparison.Ordinal)) {
                headSymrefTarget = value.Substring(5);
              }

              v0Info.Capabilities[name] = value;
            }

          }

        }

        isFirstLine = false;

        int spaceIndex = line.IndexOf(' ');
        if (spaceIndex == AfsGitHash.IdHexLength) {

          string objectId = line.Substring(0, spaceIndex);
          string refName = line.Substring(spaceIndex + 1);

          // 'capabilities^{}' is the placeholder of an empty repository, '^{}' entries are peeled tags
          if (refName != "capabilities^{}" && !refName.EndsWith("^{}", StringComparison.Ordinal)) {

            string symrefTarget = null;
            if (refName == "HEAD") {
              symrefTarget = headSymrefTarget;
            }

            v0Info.Refs.Add(new AfsGitRef(refName, objectId, symrefTarget));
          }

        }

        if (!reader.Read()) {
          break;
        }

      }

      // an unborn HEAD is not part of the ref list, but its target is announced via 'symref'
      if (headSymrefTarget != null && !v0Info.Refs.Any((AfsGitRef r) => r.Name == "HEAD")) {
        v0Info.Refs.Add(new AfsGitRef("HEAD", null, headSymrefTarget));
      }

      ValidateObjectFormat(v0Info);

      return v0Info;
    }

    private static void ValidateObjectFormat(AfsGitServiceInfo serviceInfo) {

      string objectFormat = serviceInfo.GetCapabilityValue("object-format");
      if (objectFormat != null && objectFormat != "sha1") {
        throw new AfsGitProtocolException("The repository uses the object format '" + objectFormat + "', which is not supported (only 'sha1').");
      }

    }

    /// <summary>
    /// Reads side-band multiplexed packets (band 1 = data, 2 = progress, 3 = error) until a flush packet.
    /// </summary>
    private static byte[] ReadSideBand(AfsGitPktLineReader reader, bool expectPack) {

      using (MemoryStream data = new MemoryStream()) {

        while (reader.Read() && reader.Kind == AfsGitPacketKind.Data) {

          if (reader.PayloadLength < 1) {
            continue;
          }

          byte band = reader.Buffer[reader.PayloadOffset];

          if (band == 1) {
            data.Write(reader.Buffer, reader.PayloadOffset + 1, reader.PayloadLength - 1);
          } else if (band == 3) {
            string message = Encoding.UTF8.GetString(reader.Buffer, reader.PayloadOffset + 1, reader.PayloadLength - 1);
            throw new AfsGitProtocolException("The Git server reported an error: " + message.Trim());
          }

        }

        if (expectPack && data.Length == 0) {
          throw new AfsGitProtocolException("The server sent an empty packfile.");
        }

        return data.ToArray();
      }

    }

    #endregion

    #region " HTTP "

    private byte[] SendDiscovery(string service, bool requestProtocolV2) {

      string baseUrl = _RepositoryUrl;

      for (int redirect = 0; redirect <= _MaxRedirects; redirect++) {

        string url = baseUrl + "/info/refs?service=" + service;

        using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url)) {

          this.PrepareRequest(request, requestProtocolV2);

          using (HttpResponseMessage response = this.Send(request)) {

            int statusCode = (int)response.StatusCode;
            if (statusCode >= 300 && statusCode < 400) {

              // only the redirect of a moved repository is followed - everything else is (usually) a login page
              string movedBaseUrl = this.GetMovedRepositoryUrl(request.RequestUri, response, service);
              if (movedBaseUrl == null) {
                throw new UnauthorizedAccessException(
                  "The Git server redirected the request (HTTP " + statusCode.ToString() + ") - usually to a login page. " +
                  "Please check the repository URL and the credentials."
                );
              }

              baseUrl = movedBaseUrl;
              continue;
            }

            this.EnsureSuccess(response, url);
            this.EnsureContentType(response, "application/x-" + service + "-advertisement", url);

            return ReadBody(response);
          }

        }

      }

      throw new AfsRemoteConnectionException("Too many redirects for '" + _RepositoryUrl + "'.", null);
    }

    private string GetMovedRepositoryUrl(Uri requestUri, HttpResponseMessage response, string service) {

      Uri location = response.Headers.Location;
      if (location == null) {
        return null;
      }

      if (!location.IsAbsoluteUri) {
        location = new Uri(requestUri, location);
      }

      // credentials must never be sent to another host or via an unencrypted connection
      bool isSameOrigin = (
        string.Equals(location.Host, requestUri.Host, StringComparison.OrdinalIgnoreCase) &&
        location.Port == requestUri.Port &&
        (location.Scheme == requestUri.Scheme || location.Scheme == Uri.UriSchemeHttps)
      );

      string suffix = "/info/refs?service=" + service;
      string absolute = location.GetLeftPart(UriPartial.Query);

      if (!isSameOrigin || !absolute.EndsWith(suffix, StringComparison.Ordinal)) {
        return null;
      }

      return absolute.Substring(0, absolute.Length - suffix.Length);
    }

    private byte[] SendCommand(string service, byte[] body, bool protocolV2) {

      string url = _RepositoryUrl + "/" + service;

      using (HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Post, url)) {

        this.PrepareRequest(request, protocolV2);

        request.Content = new ByteArrayContent(body);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-" + service + "-request");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/x-" + service + "-result"));

        using (HttpResponseMessage response = this.Send(request)) {

          int statusCode = (int)response.StatusCode;
          if (statusCode >= 300 && statusCode < 400) {
            throw new UnauthorizedAccessException(
              "The Git server redirected the request (HTTP " + statusCode.ToString() + ") - usually to a login page. " +
              "Please check the credentials."
            );
          }

          this.EnsureSuccess(response, url);
          this.EnsureContentType(response, "application/x-" + service + "-result", url);

          return ReadBody(response);
        }

      }

    }

    private static byte[] ReadBody(HttpResponseMessage response) {

      using (Stream body = response.Content.ReadAsStream()) {
        using (MemoryStream buffer = new MemoryStream()) {
          body.CopyTo(buffer);
          return buffer.ToArray();
        }
      }

    }

    private void PrepareRequest(HttpRequestMessage request, bool protocolV2) {

      request.Headers.TryAddWithoutValidation("User-Agent", _UserAgent);

      if (protocolV2) {
        request.Headers.TryAddWithoutValidation("Git-Protocol", "version=2");
      }

      if (_CredentialSource != null) {

        string authorization = _CredentialSource.GetAuthorizationHeaderValue(new Uri(_RepositoryUrl));
        if (!string.IsNullOrEmpty(authorization)) {
          request.Headers.TryAddWithoutValidation("Authorization", authorization);
        }

      }

    }

    private HttpResponseMessage Send(HttpRequestMessage request) {

      try {
        return _HttpClient.Send(request, HttpCompletionOption.ResponseContentRead);
      } catch (HttpRequestException ex) {
        throw new AfsRemoteConnectionException("The Git server '" + request.RequestUri.Host + "' could not be reached: " + ex.Message, ex);
      } catch (TaskCanceledException ex) {
        throw new AfsRemoteConnectionException("The request to the Git server '" + request.RequestUri.Host + "' timed out.", ex);
      }

    }

    private void EnsureSuccess(HttpResponseMessage response, string url) {

      int statusCode = (int)response.StatusCode;
      if (statusCode >= 200 && statusCode < 300) {
        return;
      }

      if (statusCode == 401 || statusCode == 403) {
        throw new UnauthorizedAccessException(
          "The Git server denied the access (HTTP " + statusCode.ToString() + "). Please check the credentials " +
          "(and the permissions/scopes of the access token)."
        );
      }

      if (statusCode == 404) {
        throw new AfsRemoteConnectionException(
          "The Git repository was not found (HTTP 404) - or the credentials have no access to it: " + _RepositoryUrl, null
        );
      }

      throw new AfsRemoteConnectionException(
        "The Git server responded with HTTP " + statusCode.ToString() + " (" + response.ReasonPhrase + ") for " + url, null
      );
    }

    private void EnsureContentType(HttpResponseMessage response, string expectedContentType, string url) {

      string actualContentType = null;
      if (response.Content.Headers.ContentType != null) {
        actualContentType = response.Content.Headers.ContentType.MediaType;
      }

      if (!string.Equals(actualContentType, expectedContentType, StringComparison.OrdinalIgnoreCase)) {
        throw new AfsRemoteConnectionException(
          "The server at '" + _RepositoryUrl + "' does not speak the Git smart HTTP protocol (unexpected content type '" +
          actualContentType + "'). Please check the repository URL.", null
        );
      }

    }

    #endregion

  }

}
