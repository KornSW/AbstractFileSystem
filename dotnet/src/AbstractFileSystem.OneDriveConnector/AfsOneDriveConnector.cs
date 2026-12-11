using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using Utils;

namespace System.IO.Abstraction {

  /// <summary>
  /// IAfsRepository implementation for OneDrive / OneDrive for Business / SharePoint document libraries
  /// based on the Microsoft Graph REST API (v1.0). The file keys are slash separated paths
  /// (like '/sub/dir/file.txt'), relative to the configured root folder of the drive.
  /// Authentication is delegated to an IAfsOneDriveAccessTokenSource (see AfsMicrosoftIdentityClient
  /// for the device code flow, which is suitable for server-side services).
  /// </summary>
  [DebuggerDisplay("{InfoString} (AfsOneDriveConnector)")]
  public class AfsOneDriveConnector : IAfsRepository {

    /// <summary>
    /// The drive of the signed-in user (delegated access only).
    /// </summary>
    public const string DefaultDriveSelector = "me/drive";

    /// <summary>
    /// Files up to this size are uploaded with a single request, larger files via upload session.
    /// </summary>
    private const long _SimpleUploadLimitBytes = 4 * 1024 * 1024;

    /// <summary>
    /// Chunk size for upload sessions (must be a multiple of 320 KiB).
    /// </summary>
    private const int _UploadSessionChunkBytes = 10 * 320 * 1024;

    private const int _PageSize = 200;

    private static readonly TimeSpan _MetadataCacheDuration = TimeSpan.FromSeconds(30);

    private const string _ItemSelect = "id,name,size,file,folder,remoteItem,createdDateTime,lastModifiedDateTime,fileSystemInfo,parentReference";

    #region " nested types "

    /// <summary>
    /// The metadata of a driveItem (file or folder), addressed by its key.
    /// </summary>
    private class GraphItem {

      private string _Key;
      private string _Id;
      private bool _IsFolder;
      private long _Size;
      private int _ChildCount;
      private string _TimeOfCreation;
      private string _TimeOfLastWrite;
      private string _MimeType;
      private DateTime _LoadedUtc;

      public GraphItem(string key, string id, bool isFolder, long size, int childCount, string timeOfCreation, string timeOfLastWrite, string mimeType) {
        _Key = key;
        _Id = id;
        _IsFolder = isFolder;
        _Size = size;
        _ChildCount = childCount;
        _TimeOfCreation = timeOfCreation;
        _TimeOfLastWrite = timeOfLastWrite;
        _MimeType = mimeType;
        _LoadedUtc = DateTime.UtcNow;
      }

      public string Key {
        get {
          return _Key;
        }
      }

      public string Id {
        get {
          return _Id;
        }
      }

      public bool IsFolder {
        get {
          return _IsFolder;
        }
      }

      public long Size {
        get {
          return _Size;
        }
      }

      public int ChildCount {
        get {
          return _ChildCount;
        }
      }

      public string TimeOfCreation {
        get {
          return _TimeOfCreation;
        }
      }

      public string TimeOfLastWrite {
        get {
          return _TimeOfLastWrite;
        }
      }

      public string MimeType {
        get {
          return _MimeType;
        }
      }

      public DateTime LoadedUtc {
        get {
          return _LoadedUtc;
        }
      }

    }

    /// <summary>
    /// Represents an open Content-Access-Operation (addressed via OTP).
    /// Pushed content is spooled into a temporary file and uploaded when the push is completed.
    /// </summary>
    private class ContentOperation {

      private bool _IsPush;
      private string _FileKey;
      private FileStream _Spool;
      private string _DownloadUrl;
      private long _Size;
      private long _Position;

      public ContentOperation(bool isPush, string fileKey, FileStream spool, string downloadUrl, long size) {
        _IsPush = isPush;
        _FileKey = fileKey;
        _Spool = spool;
        _DownloadUrl = downloadUrl;
        _Size = size;
        _Position = 0;
      }

      public bool IsPush {
        get {
          return _IsPush;
        }
      }

      public string FileKey {
        get {
          return _FileKey;
        }
      }

      public FileStream Spool {
        get {
          return _Spool;
        }
      }

      public string DownloadUrl {
        get {
          return _DownloadUrl;
        }
        set {
          _DownloadUrl = value;
        }
      }

      public long Size {
        get {
          return _Size;
        }
      }

      public long Position {
        get {
          return _Position;
        }
        set {
          _Position = value;
        }
      }

    }

    #endregion

    private AfsGraphHttpClient _Graph;
    private string _DriveSelector;
    private string _RootPath;
    private Dictionary<string, ContentOperation> _OpenContentOperations = new Dictionary<string, ContentOperation>();
    private Dictionary<string, GraphItem> _MetadataCache = new Dictionary<string, GraphItem>(StringComparer.OrdinalIgnoreCase);

    // items of other drives, which are linked into this drive (for example folders 'shared with me', which were
    // added to 'My files'): their content is NOT addressable via the path within this drive, but only via
    // 'drives/{driveId}/items/{itemId}' (key -> Graph-relative url of the remote item)
    private Dictionary<string, string> _RemoteAnchors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    // folders which are known to be regular folders of their (parent) drive (= no remote anchor), guarded by '_RemoteAnchors'
    private HashSet<string> _PlainFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Creates a connector for the drive of the signed-in user (root folder of the drive).
    /// </summary>
    public AfsOneDriveConnector(IAfsOneDriveAccessTokenSource tokenSource) : this(tokenSource, DefaultDriveSelector, string.Empty, null, null) {
    }

    /// <summary>
    /// Creates the connector.
    /// </summary>
    /// <param name="tokenSource">Provides the bearer tokens for Microsoft Graph.</param>
    /// <param name="driveSelector">
    /// Graph-relative address of the drive: 'me/drive' (default, delegated), 'users/{upn-or-id}/drive',
    /// 'drives/{drive-id}' or 'sites/{site-id}/drive' (the last ones are also usable with app-only tokens).
    /// </param>
    /// <param name="rootPath">Optional folder within the drive which represents the root of the repository (like '/Apps/MyService').</param>
    /// <param name="httpHandler">Optional (for tests).</param>
    /// <param name="graphBaseUrl">Optional (default: 'https://graph.microsoft.com/v1.0/').</param>
    public AfsOneDriveConnector(
      IAfsOneDriveAccessTokenSource tokenSource, string driveSelector, string rootPath,
      HttpMessageHandler httpHandler, string graphBaseUrl
    ) {

      if (string.IsNullOrWhiteSpace(driveSelector)) {
        driveSelector = DefaultDriveSelector;
      }

      _DriveSelector = driveSelector.Trim().Trim('/');
      _RootPath = NormalizeRootPath(rootPath);
      _Graph = new AfsGraphHttpClient(tokenSource, graphBaseUrl, httpHandler);
    }

    #region " key / url helpers "

    private static string NormalizeRootPath(string rootPath) {

      if (string.IsNullOrWhiteSpace(rootPath)) {
        return string.Empty;
      }

      string normalized = NormalizeKey(rootPath);
      if (normalized == "/") {
        return string.Empty;
      }

      return normalized;
    }

    /// <summary>
    /// Normalizes a key to the form '/a/b' (root = '/') and rejects path traversal.
    /// </summary>
    private static string NormalizeKey(string key) {

      if (string.IsNullOrWhiteSpace(key)) {
        return "/";
      }

      string[] segments = key.Replace('\\', '/').Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
      List<string> cleanSegments = new List<string>();

      foreach (string segment in segments) {

        string trimmed = segment.Trim();

        if (trimmed == ".") {
          continue;
        }

        // protection against path traversal ('../..') out of the repository root
        if (trimmed == "..") {
          throw new UnauthorizedAccessException("The given key is pointing outside of the repository root!");
        }

        cleanSegments.Add(segment);
      }

      if (cleanSegments.Count == 0) {
        return "/";
      }

      return "/" + string.Join("/", cleanSegments);
    }

    private static string GetDirectoryOfKey(string fileKey) {

      int lastSlashIndex = fileKey.TrimEnd('/').LastIndexOf('/');
      if (lastSlashIndex <= 0) {
        return "/";
      }

      return fileKey.Substring(0, lastSlashIndex);
    }

    private static string GetNameOfKey(string fileKey) {

      string trimmed = fileKey.TrimEnd('/');
      int lastSlashIndex = trimmed.LastIndexOf('/');

      return trimmed.Substring(lastSlashIndex + 1);
    }

    private static string CombineKey(string directory, string name) {

      string normalizedDirectory = NormalizeKey(directory);
      if (normalizedDirectory == "/") {
        return "/" + name;
      }

      return normalizedDirectory + "/" + name;
    }

    /// <summary>
    /// Returns the Graph-relative URL of the driveItem for a key (path based addressing).
    /// Keys below a remote item (like a shared folder, which was added to 'My files') are addressed
    /// relative to that remote item.
    /// </summary>
    private string ItemUrl(string key) {
      return this.BuildItemUrl(key, true);
    }

    /// <summary>
    /// Like 'ItemUrl', but if the key itself is a remote item, the URL addresses the link within this drive
    /// (and not the original item of the other drive) - required to delete or rename only the link.
    /// </summary>
    private string LinkItemUrl(string key) {
      return this.BuildItemUrl(key, false);
    }

    private string BuildItemUrl(string key, bool followRemoteItself) {

      string normalizedKey = NormalizeKey(key);
      this.ResolveRemoteAncestors(normalizedKey);

      string anchorKey;
      string anchorUrl;
      if (this.TryFindRemoteAnchor(normalizedKey, followRemoteItself, out anchorKey, out anchorUrl)) {

        string relativePath = normalizedKey.Substring(anchorKey.Length);
        if (relativePath.Length == 0) {
          return anchorUrl;
        }

        return anchorUrl + ":/" + EscapePath(relativePath) + ":";
      }

      string drivePath = this.KeyToDrivePath(normalizedKey);
      if (drivePath == "/") {
        return _DriveSelector + "/root";
      }

      return _DriveSelector + "/root:/" + EscapePath(drivePath) + ":";
    }

    private static string EscapePath(string path) {

      string[] segments = path.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);

      return string.Join("/", segments.Select((string s) => Uri.EscapeDataString(s)));
    }

    /// <summary>
    /// Finds the deepest remote anchor, which is the key itself (optional) or one of its parents.
    /// </summary>
    private bool TryFindRemoteAnchor(string normalizedKey, bool includeKeyItself, out string anchorKey, out string anchorUrl) {

      lock (_RemoteAnchors) {

        string candidate = normalizedKey;
        if (!includeKeyItself) {
          candidate = GetDirectoryOfKey(normalizedKey);
        }

        while (_RemoteAnchors.Count > 0 && candidate != "/") {

          if (_RemoteAnchors.TryGetValue(candidate, out anchorUrl)) {
            anchorKey = candidate;
            return true;
          }

          candidate = GetDirectoryOfKey(candidate);
        }

      }

      anchorKey = null;
      anchorUrl = null;
      return false;
    }

    /// <summary>
    /// Ensures, that it is known for every parent folder of the key, whether it is a remote item
    /// (usually this is already known from listing the parent folders - otherwise the folders are loaded once).
    /// </summary>
    private void ResolveRemoteAncestors(string normalizedKey) {

      string[] segments = normalizedKey.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
      string ancestorKey = string.Empty;

      for (int i = 0; i < segments.Length - 1; i++) {

        ancestorKey = ancestorKey + "/" + segments[i];

        if (this.IsAddressingKnown(ancestorKey)) {
          continue;
        }

        // the parents of 'ancestorKey' are already resolved here -> 'ItemUrl' will not probe them again
        AfsGraphResponse response = _Graph.Send(HttpMethod.Get, this.ItemUrl(ancestorKey) + "?$select=" + _ItemSelect, null);
        if (!response.IsSuccess) {
          return; // not existing (yet) -> nothing below can be a remote item
        }

        GraphItem ancestor = this.ParseItem(response.Json, ancestorKey);
        if (!ancestor.IsFolder) {
          return;
        }

      }

    }

    private bool IsAddressingKnown(string normalizedKey) {

      lock (_RemoteAnchors) {
        return _RemoteAnchors.ContainsKey(normalizedKey) || _PlainFolders.Contains(normalizedKey);
      }

    }

    /// <summary>
    /// Forgets the addressing of the key and all of its children (after deleting or moving).
    /// </summary>
    private void ForgetAddressing(string normalizedKey) {

      string prefix = normalizedKey + "/";
      Func<string, bool> isAffected = (string k) => (
        string.Equals(k, normalizedKey, StringComparison.OrdinalIgnoreCase) || k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
      );

      lock (_RemoteAnchors) {

        foreach (string anchorKey in _RemoteAnchors.Keys.Where(isAffected).ToArray()) {
          _RemoteAnchors.Remove(anchorKey);
        }

        _PlainFolders.RemoveWhere((string k) => isAffected(k));

      }

    }

    private string KeyToDrivePath(string key) {

      string normalizedKey = NormalizeKey(key);
      if (_RootPath.Length == 0) {
        return normalizedKey;
      }

      if (normalizedKey == "/") {
        return _RootPath;
      }

      return _RootPath + normalizedKey;
    }

    /// <summary>
    /// Converts an absolute drive path into a key (returns null, if the path is outside of the root folder).
    /// </summary>
    private string DrivePathToKey(string drivePath) {

      string normalized = NormalizeKey(drivePath);
      if (_RootPath.Length == 0) {
        return normalized;
      }

      if (string.Equals(normalized, _RootPath, StringComparison.OrdinalIgnoreCase)) {
        return "/";
      }

      if (!normalized.StartsWith(_RootPath + "/", StringComparison.OrdinalIgnoreCase)) {
        return null;
      }

      return normalized.Substring(_RootPath.Length);
    }

    #endregion

    #region " metadata helpers "

    private static string FormatTimestamp(string raw) {

      if (string.IsNullOrWhiteSpace(raw)) {
        return string.Empty;
      }

      DateTimeOffset parsed;
      if (DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out parsed)) {
        return parsed.LocalDateTime.ToString("O");
      }

      return raw;
    }

    private GraphItem ParseItem(JObject json, string key) {

      string id = AfsMicrosoftIdentityClient.GetString(json, "id");
      JObject folder = json["folder"] as JObject;
      JObject file = json["file"] as JObject;

      // a link to an item of another drive (like a folder 'shared with me', which was added to 'My files'):
      // the facets are only present on the remote item and its content must be addressed via the other drive
      JObject remoteItem = json["remoteItem"] as JObject;
      if (remoteItem != null) {

        if (folder == null) {
          folder = remoteItem["folder"] as JObject;
        }
        if (file == null) {
          file = remoteItem["file"] as JObject;
        }

        string remoteId = AfsMicrosoftIdentityClient.GetString(remoteItem, "id");
        string remoteDriveId = string.Empty;
        JObject remoteParentReference = remoteItem["parentReference"] as JObject;
        if (remoteParentReference != null) {
          remoteDriveId = AfsMicrosoftIdentityClient.GetString(remoteParentReference, "driveId");
        }

        if (!string.IsNullOrEmpty(remoteId) && !string.IsNullOrEmpty(remoteDriveId)) {
          id = remoteId;
          lock (_RemoteAnchors) {
            _RemoteAnchors[key] = "drives/" + Uri.EscapeDataString(remoteDriveId) + "/items/" + Uri.EscapeDataString(remoteId);
          }
        }

      }
      else if (folder != null) {
        lock (_RemoteAnchors) {
          _PlainFolders.Add(key);
        }
      }

      bool isFolder = (folder != null);
      long size = 0;
      long.TryParse(AfsMicrosoftIdentityClient.GetString(json, "size"), out size);
      if (size == 0 && remoteItem != null) {
        long.TryParse(AfsMicrosoftIdentityClient.GetString(remoteItem, "size"), out size);
      }

      int childCount = 0;
      if (folder != null) {
        childCount = AfsMicrosoftIdentityClient.GetInt(folder, "childCount", 0);
      }

      string mimeType = string.Empty;
      if (file != null) {
        mimeType = AfsMicrosoftIdentityClient.GetString(file, "mimeType");
      }

      string created = AfsMicrosoftIdentityClient.GetString(json, "createdDateTime");
      string modified = AfsMicrosoftIdentityClient.GetString(json, "lastModifiedDateTime");

      // the file system info represents the timestamps of the original (client side) file
      JObject fileSystemInfo = json["fileSystemInfo"] as JObject;
      if (fileSystemInfo != null) {

        string fsCreated = AfsMicrosoftIdentityClient.GetString(fileSystemInfo, "createdDateTime");
        string fsModified = AfsMicrosoftIdentityClient.GetString(fileSystemInfo, "lastModifiedDateTime");

        if (!string.IsNullOrEmpty(fsCreated)) {
          created = fsCreated;
        }
        if (!string.IsNullOrEmpty(fsModified)) {
          modified = fsModified;
        }

      }

      GraphItem item = new GraphItem(
        key, id, isFolder, size, childCount,
        FormatTimestamp(created), FormatTimestamp(modified), mimeType
      );

      this.PutIntoCache(item);

      return item;
    }

    private void PutIntoCache(GraphItem item) {

      lock (_MetadataCache) {
        _MetadataCache[item.Key] = item;
      }

    }

    private void InvalidateCache() {

      lock (_MetadataCache) {
        _MetadataCache.Clear();
      }

    }

    /// <summary>
    /// Loads the metadata of an item (null, if it does not exist).
    /// </summary>
    private GraphItem TryGetItem(string key, bool allowCached) {

      string normalizedKey = NormalizeKey(key);

      if (allowCached) {
        lock (_MetadataCache) {
          GraphItem cached;
          if (_MetadataCache.TryGetValue(normalizedKey, out cached) && DateTime.UtcNow - cached.LoadedUtc < _MetadataCacheDuration) {
            return cached;
          }
        }
      }

      AfsGraphResponse response = _Graph.Send(HttpMethod.Get, this.ItemUrl(normalizedKey) + "?$select=" + _ItemSelect, null);

      if (response.StatusCode == HttpStatusCode.NotFound) {
        return null;
      }
      if (!response.IsSuccess) {
        throw response.CreateException("Loading the item '" + normalizedKey + "'");
      }

      return this.ParseItem(response.Json, normalizedKey);
    }

    /// <summary>
    /// Lists the direct children of a folder (empty, if the folder does not exist).
    /// </summary>
    private List<GraphItem> ListChildren(string directoryKey) {

      string normalizedDirectory = NormalizeKey(directoryKey);
      List<GraphItem> result = new List<GraphItem>();

      string url = this.ItemUrl(normalizedDirectory) + "/children?$top=" + _PageSize.ToString() + "&$select=" + _ItemSelect;

      while (!string.IsNullOrEmpty(url)) {

        AfsGraphResponse response = _Graph.Send(HttpMethod.Get, url, null);

        if (response.StatusCode == HttpStatusCode.NotFound) {
          return result;
        }
        if (!response.IsSuccess) {
          throw response.CreateException("Listing the folder '" + normalizedDirectory + "'");
        }

        JObject page = response.Json;
        JArray values = page["value"] as JArray;

        if (values != null) {
          foreach (JToken value in values) {

            JObject itemJson = value as JObject;
            if (itemJson == null) {
              continue;
            }

            string name = AfsMicrosoftIdentityClient.GetString(itemJson, "name");
            result.Add(this.ParseItem(itemJson, CombineKey(normalizedDirectory, name)));

          }
        }

        url = AfsMicrosoftIdentityClient.GetString(page, "@odata.nextLink");
      }

      return result;
    }

    private IEnumerable<GraphItem> EnumerateFilesRecursive(string directoryKey) {

      List<GraphItem> children = this.ListChildren(directoryKey);

      foreach (GraphItem child in children) {
        if (!child.IsFolder) {
          yield return child;
        }
      }

      foreach (GraphItem child in children) {
        if (child.IsFolder) {
          foreach (GraphItem file in this.EnumerateFilesRecursive(child.Key)) {
            yield return file;
          }
        }
      }

    }

    private void CollectFolderKeysRecursive(string directoryKey, List<string> target) {

      foreach (GraphItem child in this.ListChildren(directoryKey)) {
        if (child.IsFolder) {
          target.Add(child.Key);
          this.CollectFolderKeysRecursive(child.Key, target);
        }
      }

    }

    private Dictionary<string, string> BuildAttributes(string fileKey, GraphItem item, string[] includedAttributeNames) {

      Dictionary<string, string> attributes = new Dictionary<string, string>();

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.FileFullName)) {
        attributes[AfsWellknownAttributeNames.FileFullName] = fileKey;
      }

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.Directory)) {
        attributes[AfsWellknownAttributeNames.Directory] = GetDirectoryOfKey(fileKey);
      }

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.FileName)) {
        attributes[AfsWellknownAttributeNames.FileName] = GetNameOfKey(fileKey);
      }

      if (item == null) {
        // vanished or inaccessible file -> only the name based attributes are available
        return attributes;
      }

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.FileSizeBytes)) {
        attributes[AfsWellknownAttributeNames.FileSizeBytes] = item.Size.ToString(CultureInfo.InvariantCulture);
      }

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.TimeOfCreation)) {
        attributes[AfsWellknownAttributeNames.TimeOfCreation] = item.TimeOfCreation;
      }

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.TimeOfLastWrite)) {
        attributes[AfsWellknownAttributeNames.TimeOfLastWrite] = item.TimeOfLastWrite;
      }

      return attributes;
    }

    private static bool RequiresMetadata(string[] includedAttributeNames) {

      return (
        includedAttributeNames.Contains(AfsWellknownAttributeNames.FileSizeBytes) ||
        includedAttributeNames.Contains(AfsWellknownAttributeNames.TimeOfCreation) ||
        includedAttributeNames.Contains(AfsWellknownAttributeNames.TimeOfLastWrite)
      );
    }

    private static string GetValueOrEmpty(IDictionary<string, string> attributes, string attributeName) {

      string value;
      if (attributes.TryGetValue(attributeName, out value) && value != null) {
        return value;
      }

      return string.Empty;
    }

    private static bool EvaluateAttribFilter(IDictionary<string, string> attributes, IDictionary<string, string> filter) {

      foreach (KeyValuePair<string, string> condition in filter) {

        string actualValue = GetValueOrEmpty(attributes, condition.Key);

        if (condition.Key == AfsWellknownAttributeNames.Directory && condition.Value != null && condition.Value.Contains("*")) {

          // directory patterns are matched against the full key ('/sub/*' -> direct children)
          string fullName = GetValueOrEmpty(attributes, AfsWellknownAttributeNames.FileFullName);
          if (!Minimatcher.Check(fullName, condition.Value.TrimEnd('/') + "/*")) {
            return false;
          }

        }
        else if (condition.Value != null && condition.Value.Contains("*")) {

          if (!Minimatcher.Check(actualValue, condition.Value)) {
            return false;
          }

        }
        else if (condition.Key == AfsWellknownAttributeNames.Directory) {

          if (!string.Equals(actualValue, NormalizeKey(condition.Value), StringComparison.OrdinalIgnoreCase)) {
            return false;
          }

        }
        else if (actualValue != condition.Value) {
          return false;
        }

      }

      return true;
    }

    private static string[] SortAndPage(IEnumerable<Dictionary<string, string>> attributeSets, string sortingAttributeName, int limit, int skip) {

      bool descending = false;
      if (string.IsNullOrWhiteSpace(sortingAttributeName)) {
        sortingAttributeName = AfsWellknownAttributeNames.FileFullName;
      }
      else if (sortingAttributeName.StartsWith("^")) {
        descending = true;
        sortingAttributeName = sortingAttributeName.Substring(1);
      }

      IEnumerable<Dictionary<string, string>> sorted;
      if (descending) {
        sorted = attributeSets.OrderByDescending((Dictionary<string, string> a) => GetValueOrEmpty(a, sortingAttributeName), StringComparer.OrdinalIgnoreCase);
      }
      else {
        sorted = attributeSets.OrderBy((Dictionary<string, string> a) => GetValueOrEmpty(a, sortingAttributeName), StringComparer.OrdinalIgnoreCase);
      }

      if (skip < 0) {
        skip = 0;
      }
      if (limit < 0) {
        limit = int.MaxValue;
      }

      return sorted.Skip(skip).Take(limit).Select(
        (Dictionary<string, string> a) => a[AfsWellknownAttributeNames.FileFullName]
      ).ToArray();
    }

    private static string StripSortPrefix(string sortingAttributeName) {

      if (string.IsNullOrWhiteSpace(sortingAttributeName)) {
        return AfsWellknownAttributeNames.FileFullName;
      }

      return sortingAttributeName.TrimStart('^');
    }

    /// <summary>
    /// Ensures that a folder (and all of its parents) exist and returns its Graph id.
    /// </summary>
    private string EnsureFolder(string directoryKey) {

      string normalizedDirectory = NormalizeKey(directoryKey);

      GraphItem existing = this.TryGetItem(normalizedDirectory, true);
      if (existing != null) {

        if (!existing.IsFolder) {
          throw new IOException("The path '" + normalizedDirectory + "' is a file and not a folder.");
        }

        return existing.Id;
      }

      if (normalizedDirectory == "/") {
        return this.EnsureRootPathFolder();
      }

      this.EnsureFolder(GetDirectoryOfKey(normalizedDirectory));

      JObject body = new JObject();
      body["name"] = GetNameOfKey(normalizedDirectory);
      body["folder"] = new JObject();
      body["@microsoft.graph.conflictBehavior"] = "fail";

      AfsGraphResponse response = _Graph.SendJson(HttpMethod.Post, this.ItemUrl(GetDirectoryOfKey(normalizedDirectory)) + "/children", body);

      if (response.StatusCode == HttpStatusCode.Conflict) {

        // created concurrently by another party
        GraphItem concurrent = this.TryGetItem(normalizedDirectory, false);
        if (concurrent == null || !concurrent.IsFolder) {
          throw new IOException("The folder '" + normalizedDirectory + "' could not be created.");
        }

        return concurrent.Id;
      }

      if (!response.IsSuccess) {
        throw response.CreateException("Creating the folder '" + normalizedDirectory + "'");
      }

      return this.ParseItem(response.Json, normalizedDirectory).Id;
    }

    /// <summary>
    /// Creates the configured root path (segment by segment, relative to the drive root).
    /// </summary>
    private string EnsureRootPathFolder() {

      if (_RootPath.Length == 0) {
        throw new IOException("The root folder of the drive '" + _DriveSelector + "' could not be accessed.");
      }

      string[] segments = _RootPath.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
      string parentUrl = _DriveSelector + "/root";
      string currentId = string.Empty;
      string currentPath = string.Empty;

      foreach (string segment in segments) {

        currentPath = currentPath + "/" + segment;

        JObject body = new JObject();
        body["name"] = segment;
        body["folder"] = new JObject();
        body["@microsoft.graph.conflictBehavior"] = "fail";

        AfsGraphResponse response = _Graph.SendJson(HttpMethod.Post, parentUrl + "/children", body);

        if (response.IsSuccess) {
          currentId = AfsMicrosoftIdentityClient.GetString(response.Json, "id");
        }
        else if (response.StatusCode == HttpStatusCode.Conflict) {

          string escapedPath = string.Join("/", currentPath.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries).Select((string s) => Uri.EscapeDataString(s)));
          AfsGraphResponse existing = _Graph.Send(HttpMethod.Get, _DriveSelector + "/root:/" + escapedPath + ":?$select=id", null);
          if (!existing.IsSuccess) {
            throw existing.CreateException("Loading the folder '" + currentPath + "'");
          }

          currentId = AfsMicrosoftIdentityClient.GetString(existing.Json, "id");
        }
        else {
          throw response.CreateException("Creating the folder '" + currentPath + "'");
        }

        parentUrl = _DriveSelector + "/items/" + Uri.EscapeDataString(currentId);
      }

      return currentId;
    }

    /// <summary>
    /// Ensures that the root folder of the repository exists (useful once after the setup).
    /// </summary>
    public void EnsureRootFolderExists() {
      this.EnsureFolder("/");
    }

    #endregion

    #region " info / capabilities "

    public AfsRepositoryCapabilities GetCapabilities() {
      return new AfsRepositoryCapabilities {
        CanCreateNewFile = true,
        CanCreateOverwriteFile = true,
        CanAppendContent = true,
        CanDeleteFile = true,
        CanDownloadFileContent = true,
        CanListFilesAndAttributes = true,
        CanLoadThumnails = true,
        CanSearchFilesByContent = true,
        CanUpdateKeys = true,
        CanUpdateAttributes = true
      };
    }

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    internal virtual string InfoString {
      get {
        return this.GetOriginIdentity();
      }
    }

    public string GetOriginIdentity() {

      string rootPath = _RootPath;
      if (rootPath.Length == 0) {
        rootPath = "/";
      }

      return "onedrive://" + _DriveSelector + rootPath;
    }

    /// <summary>
    /// Loads the metadata of the drive (can be used to verify the connection and the permissions).
    /// Returns a short human readable description and throws an AfsGraphException on failure.
    /// </summary>
    public string GetDriveDescription() {

      AfsGraphResponse response = _Graph.Send(HttpMethod.Get, _DriveSelector + "?$select=id,name,driveType,owner,quota", null);
      if (!response.IsSuccess) {
        throw response.CreateException("Accessing the drive '" + _DriveSelector + "'");
      }

      JObject json = response.Json;
      string description = AfsMicrosoftIdentityClient.GetString(json, "name");
      string driveType = AfsMicrosoftIdentityClient.GetString(json, "driveType");
      if (!string.IsNullOrEmpty(driveType)) {
        description = description + " (" + driveType + ")";
      }

      JObject owner = json["owner"] as JObject;
      if (owner != null) {

        JObject ownerUser = owner["user"] as JObject;
        if (ownerUser == null) {
          ownerUser = owner["group"] as JObject;
        }
        if (ownerUser != null) {
          description = description + ", owner: " + AfsMicrosoftIdentityClient.GetString(ownerUser, "displayName");
        }

      }

      JObject quota = json["quota"] as JObject;
      if (quota != null) {

        long used = 0;
        long total = 0;
        long.TryParse(AfsMicrosoftIdentityClient.GetString(quota, "used"), out used);
        long.TryParse(AfsMicrosoftIdentityClient.GetString(quota, "total"), out total);

        if (total > 0) {
          description = description + ", used " + (used / (1024 * 1024)).ToString() + " MB of " + (total / (1024 * 1024)).ToString() + " MB";
        }

      }

      if (_RootPath.Length > 0) {
        description = description + ", root folder: " + _RootPath;
      }

      return description;
    }

    public AfsAttributeDescriptor[] GetAvailableAttributes() {
      return new AfsAttributeDescriptor[] {
        AfsWellknownAttributes.FileFullName(),
        AfsWellknownAttributes.FileName(updatable: true),
        AfsWellknownAttributes.Directory(updatable: true),
        AfsWellknownAttributes.FileSizeBytes(),
        AfsWellknownAttributes.TimeOfCreation(),
        AfsWellknownAttributes.TimeOfLastWrite()
      };
    }

    public bool CanDelete(string[] fileKeys) {
      return true;
    }

    public bool CanDownloadContent(string[] fileKeys) {
      return true;
    }

    public bool CanOverwrite(string[] fileKeys) {
      return true;
    }

    public bool CanUpdateAttributes(string[] fileKeys) {
      return true;
    }

    #endregion

    #region " listing / search "

    public string[] ListAllFiles(string sortingAttributeName, int limit, int skip) {

      string[] includedAttributes = new string[] { AfsWellknownAttributeNames.FileFullName, StripSortPrefix(sortingAttributeName) };

      IEnumerable<Dictionary<string, string>> attributeSets = this.EnumerateFilesRecursive("/").Select(
        (GraphItem item) => this.BuildAttributes(item.Key, item, includedAttributes)
      );

      return SortAndPage(attributeSets, sortingAttributeName, limit, skip);
    }

    public string[] SearchFilesByAttribute(Dictionary<string, string> attributesToFilter, string sortingAttributeName, int limit, int skip) {

      if (attributesToFilter == null) {
        attributesToFilter = new Dictionary<string, string>();
      }

      Dictionary<string, string> remainingFilter = new Dictionary<string, string>(attributesToFilter);
      IEnumerable<GraphItem> candidates;

      string directoryFilter;
      if (remainingFilter.TryGetValue(AfsWellknownAttributeNames.Directory, out directoryFilter) && directoryFilter != null && !directoryFilter.Contains("*")) {

        // fast path: only the direct children of one folder are requested
        remainingFilter.Remove(AfsWellknownAttributeNames.Directory);
        candidates = this.ListChildren(directoryFilter).Where((GraphItem i) => !i.IsFolder);

      }
      else {
        candidates = this.EnumerateFilesRecursive("/");
      }

      List<string> includedAttributes = remainingFilter.Keys.ToList();
      includedAttributes.Add(StripSortPrefix(sortingAttributeName));
      includedAttributes.Add(AfsWellknownAttributeNames.FileFullName);
      string[] included = includedAttributes.Distinct().ToArray();

      IEnumerable<Dictionary<string, string>> attributeSets = candidates.Select(
        (GraphItem item) => this.BuildAttributes(item.Key, item, included)
      ).Where(
        (Dictionary<string, string> a) => EvaluateAttribFilter(a, remainingFilter)
      );

      return SortAndPage(attributeSets, sortingAttributeName, limit, skip);
    }

    /// <summary>
    /// Uses the Graph search (which covers file names and indexed content).
    /// </summary>
    public string[] SearchFilesByContent(string textWithinContent, Dictionary<string, string> attributesToFilter, string sortingAttributeName, int limit, int skip) {

      if (string.IsNullOrWhiteSpace(textWithinContent)) {
        return this.SearchFilesByAttribute(attributesToFilter, sortingAttributeName, limit, skip);
      }

      if (attributesToFilter == null) {
        attributesToFilter = new Dictionary<string, string>();
      }

      string query = Uri.EscapeDataString(textWithinContent.Replace("'", "''"));
      string url = this.ItemUrl("/") + "/search(q='" + query + "')?$top=" + _PageSize.ToString();

      List<GraphItem> hits = new List<GraphItem>();

      while (!string.IsNullOrEmpty(url)) {

        AfsGraphResponse response = _Graph.Send(HttpMethod.Get, url, null);
        if (!response.IsSuccess) {
          throw response.CreateException("Searching for '" + textWithinContent + "'");
        }

        JObject page = response.Json;
        JArray values = page["value"] as JArray;

        if (values != null) {
          foreach (JToken value in values) {

            JObject itemJson = value as JObject;
            if (itemJson == null || itemJson["file"] == null) {
              continue;
            }

            string key = this.ResolveKeyOfSearchHit(itemJson);
            if (key != null) {
              hits.Add(this.ParseItem(itemJson, key));
            }

          }
        }

        url = AfsMicrosoftIdentityClient.GetString(page, "@odata.nextLink");
      }

      List<string> includedAttributes = attributesToFilter.Keys.ToList();
      includedAttributes.Add(StripSortPrefix(sortingAttributeName));
      includedAttributes.Add(AfsWellknownAttributeNames.FileFullName);
      string[] included = includedAttributes.Distinct().ToArray();

      IEnumerable<Dictionary<string, string>> attributeSets = hits.Select(
        (GraphItem item) => this.BuildAttributes(item.Key, item, included)
      ).Where(
        (Dictionary<string, string> a) => EvaluateAttribFilter(a, attributesToFilter)
      );

      return SortAndPage(attributeSets, sortingAttributeName, limit, skip);
    }

    private string ResolveKeyOfSearchHit(JObject itemJson) {

      string name = AfsMicrosoftIdentityClient.GetString(itemJson, "name");
      JObject parentReference = itemJson["parentReference"] as JObject;
      if (parentReference == null) {
        return null;
      }

      string parentPath = AfsMicrosoftIdentityClient.GetString(parentReference, "path");

      if (string.IsNullOrEmpty(parentPath)) {

        // some search results (personal accounts) are not containing the path -> load it explicitly
        string driveId = AfsMicrosoftIdentityClient.GetString(parentReference, "driveId");
        string itemId = AfsMicrosoftIdentityClient.GetString(itemJson, "id");
        if (string.IsNullOrEmpty(driveId) || string.IsNullOrEmpty(itemId)) {
          return null;
        }

        AfsGraphResponse response = _Graph.Send(
          HttpMethod.Get, "drives/" + Uri.EscapeDataString(driveId) + "/items/" + Uri.EscapeDataString(itemId) + "?$select=id,name,parentReference", null
        );
        if (!response.IsSuccess) {
          return null;
        }

        JObject loadedParentReference = response.Json["parentReference"] as JObject;
        if (loadedParentReference == null) {
          return null;
        }

        parentPath = AfsMicrosoftIdentityClient.GetString(loadedParentReference, "path");
      }

      int rootMarkerIndex = parentPath.IndexOf("root:", StringComparison.OrdinalIgnoreCase);
      if (rootMarkerIndex < 0) {
        return null;
      }

      string parentDrivePath = Uri.UnescapeDataString(parentPath.Substring(rootMarkerIndex + 5));
      string parentKey = this.DrivePathToKey(parentDrivePath);
      if (parentKey == null) {
        return null; // outside of the configured root folder
      }

      return CombineKey(parentKey, name);
    }

    public Dictionary<string, string>[] LoadFileAttributes(string[] fileKeys, string[] includedAttributeNames) {

      List<Dictionary<string, string>> result = new List<Dictionary<string, string>>();
      bool requiresMetadata = RequiresMetadata(includedAttributeNames);

      foreach (string fileKey in fileKeys) {

        string normalizedKey = NormalizeKey(fileKey);

        GraphItem item = null;
        if (requiresMetadata) {
          item = this.TryGetItem(normalizedKey, true);
        }

        result.Add(this.BuildAttributes(normalizedKey, item, includedAttributeNames));
      }

      return result.ToArray();
    }

    public bool CheckFileExists(string fileKey) {

      GraphItem item = this.TryGetItem(fileKey, true);

      return (item != null && !item.IsFolder);
    }

    #endregion

    #region " move / rename / delete "

    /// <summary>
    /// Moves/renames a file (both keys are representing the full name).
    /// </summary>
    public bool UpdateKey(string oldFileKey, string newFileKey) {

      string oldKey = NormalizeKey(oldFileKey);
      string newKey = NormalizeKey(newFileKey);

      GraphItem item = this.TryGetItem(oldKey, false);
      if (item == null || item.IsFolder) {
        return false;
      }

      bool caseOnlyRename = string.Equals(oldKey, newKey, StringComparison.OrdinalIgnoreCase);
      if (!caseOnlyRename && this.TryGetItem(newKey, false) != null) {
        return false;
      }

      return this.MoveItem(item, newKey);
    }

    private bool MoveItem(GraphItem item, string newKey) {

      JObject body = new JObject();
      body["name"] = GetNameOfKey(newKey);

      if (!string.Equals(GetDirectoryOfKey(item.Key), GetDirectoryOfKey(newKey), StringComparison.OrdinalIgnoreCase)) {
        JObject parentReference = new JObject();
        parentReference["id"] = this.EnsureFolder(GetDirectoryOfKey(newKey));
        body["parentReference"] = parentReference;
      }

      body["@microsoft.graph.conflictBehavior"] = "fail";

      // a link to a remote item: only the link is renamed/moved (never the original of the other drive)
      AfsGraphResponse response = _Graph.SendJson(new HttpMethod("PATCH"), this.LinkItemUrl(item.Key), body);
      this.InvalidateCache();
      this.ForgetAddressing(item.Key);

      if (response.StatusCode == HttpStatusCode.Conflict || response.StatusCode == HttpStatusCode.NotFound) {
        return false;
      }
      if (!response.IsSuccess) {
        throw response.CreateException("Moving '" + item.Key + "' to '" + newKey + "'");
      }

      return true;
    }

    /// <summary>
    /// Supports renaming (FileName) and moving (Directory). Returns all attributes which are
    /// different to the given ones (including the new key).
    /// </summary>
    public Dictionary<string, string> UpdateAttributes(Dictionary<string, string> attributes) {

      string fileKey;
      if (attributes == null || !attributes.TryGetValue(AfsWellknownAttributeNames.FileFullName, out fileKey)) {
        return null;
      }

      string normalizedKey = NormalizeKey(fileKey);
      GraphItem item = this.TryGetItem(normalizedKey, false);
      if (item == null || item.IsFolder) {
        return null;
      }

      string newDirectory;
      if (!attributes.TryGetValue(AfsWellknownAttributeNames.Directory, out newDirectory) || string.IsNullOrWhiteSpace(newDirectory)) {
        newDirectory = GetDirectoryOfKey(normalizedKey);
      }

      string newFileName;
      if (!attributes.TryGetValue(AfsWellknownAttributeNames.FileName, out newFileName) || string.IsNullOrWhiteSpace(newFileName)) {
        newFileName = GetNameOfKey(normalizedKey);
      }

      string newFileKey = CombineKey(newDirectory, newFileName);

      if (!string.Equals(newFileKey, normalizedKey, StringComparison.Ordinal)) {

        bool caseOnlyRename = string.Equals(newFileKey, normalizedKey, StringComparison.OrdinalIgnoreCase);
        if (!caseOnlyRename && this.TryGetItem(newFileKey, false) != null) {
          return null;
        }

        if (!this.MoveItem(item, newFileKey)) {
          return null;
        }

      }

      // build the diff between the requested and the effective values
      GraphItem effectiveItem = this.TryGetItem(newFileKey, false);
      Dictionary<string, string> effectiveAttributes = this.BuildAttributes(newFileKey, effectiveItem, attributes.Keys.ToArray());
      Dictionary<string, string> differences = new Dictionary<string, string>();

      foreach (KeyValuePair<string, string> effectiveAttribute in effectiveAttributes) {

        string requestedValue;
        attributes.TryGetValue(effectiveAttribute.Key, out requestedValue);
        if (!string.Equals(requestedValue, effectiveAttribute.Value, StringComparison.Ordinal)) {
          differences[effectiveAttribute.Key] = effectiveAttribute.Value;
        }

      }

      return differences;
    }

    public bool TryDeleteFile(string fileKey) {

      string normalizedKey = NormalizeKey(fileKey);
      GraphItem item = this.TryGetItem(normalizedKey, false);
      if (item == null || item.IsFolder) {
        return false;
      }

      // a link to a remote item: only the link is removed (never the original of the other drive)
      AfsGraphResponse response = _Graph.Send(HttpMethod.Delete, this.LinkItemUrl(normalizedKey), null);
      this.InvalidateCache();
      this.ForgetAddressing(normalizedKey);

      if (response.StatusCode == HttpStatusCode.NotFound) {
        return false;
      }
      if (!response.IsSuccess) {
        throw response.CreateException("Deleting '" + normalizedKey + "'");
      }

      return true;
    }

    /// <summary>
    /// Loads a thumbnail (as delivered by OneDrive) or null, if no thumbnail is available.
    /// </summary>
    public byte[] LoadThumnail(string fileKey, int sizePx, bool square) {

      string size;
      if (square) {
        size = "c" + sizePx.ToString(CultureInfo.InvariantCulture) + "x" + sizePx.ToString(CultureInfo.InvariantCulture) + "_crop";
      }
      else if (sizePx <= 96) {
        size = "small";
      }
      else if (sizePx <= 176) {
        size = "medium";
      }
      else {
        size = "large";
      }

      AfsGraphResponse response = _Graph.Send(HttpMethod.Get, this.ItemUrl(fileKey) + "/thumbnails/0/" + size + "/content", null);
      if (!response.IsSuccess || response.Body.Length == 0) {
        return null;
      }

      return response.Body;
    }

    #endregion

    #region " Content-Access-Operations "

    private string RegisterContentOperation(ContentOperation operation) {

      string otp = Guid.NewGuid().ToString("N");
      lock (_OpenContentOperations) {
        _OpenContentOperations[otp] = operation;
      }

      return otp;
    }

    private ContentOperation TakeContentOperation(string otp) {

      if (string.IsNullOrWhiteSpace(otp)) {
        return null;
      }

      lock (_OpenContentOperations) {
        ContentOperation operation;
        if (_OpenContentOperations.TryGetValue(otp, out operation)) {
          _OpenContentOperations.Remove(otp);
          return operation;
        }
      }

      return null;
    }

    private static FileStream CreateSpool() {

      string spoolFile = Path.Combine(Path.GetTempPath(), "afs-onedrive-" + Guid.NewGuid().ToString("N") + ".tmp");

      return new FileStream(spoolFile, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
    }

    public bool TryBeginCreateNewFile(
      Dictionary<string, string> attributeValues, string contentType,
      out string contentPushOtp, out string intendedFileKeyOnSuccess
    ) {

      contentPushOtp = null;
      intendedFileKeyOnSuccess = null;

      if (attributeValues == null) {
        return false;
      }

      string fileKey;
      if (!attributeValues.TryGetValue(AfsWellknownAttributeNames.FileFullName, out fileKey) || string.IsNullOrWhiteSpace(fileKey)) {

        string directory;
        string fileName;
        attributeValues.TryGetValue(AfsWellknownAttributeNames.Directory, out directory);
        attributeValues.TryGetValue(AfsWellknownAttributeNames.FileName, out fileName);

        if (string.IsNullOrWhiteSpace(fileName)) {
          return false;
        }
        if (string.IsNullOrWhiteSpace(directory)) {
          directory = "/";
        }

        fileKey = CombineKey(directory, fileName);
      }

      string normalizedKey = NormalizeKey(fileKey);
      if (normalizedKey == "/") {
        return false;
      }

      this.EnsureFolder(GetDirectoryOfKey(normalizedKey));

      // the empty file is created immediately (this also reserves the name)
      AfsGraphResponse response = _Graph.Send(
        HttpMethod.Put, this.ItemUrl(normalizedKey) + "/content?@microsoft.graph.conflictBehavior=fail",
        () => new ByteArrayContent(new byte[0])
      );
      this.InvalidateCache();

      if (response.StatusCode == HttpStatusCode.Conflict) {
        return false;
      }
      if (!response.IsSuccess) {
        throw response.CreateException("Creating '" + normalizedKey + "'");
      }

      contentPushOtp = this.RegisterContentOperation(new ContentOperation(true, normalizedKey, CreateSpool(), null, 0));
      intendedFileKeyOnSuccess = normalizedKey;

      return true;
    }

    public bool TryBeginOverwriteFile(string fileKey, string contentType, out string contentPushOtp) {

      contentPushOtp = null;

      string normalizedKey = NormalizeKey(fileKey);
      if (!this.CheckFileExists(normalizedKey)) {
        return false;
      }

      contentPushOtp = this.RegisterContentOperation(new ContentOperation(true, normalizedKey, CreateSpool(), null, 0));

      return true;
    }

    /// <summary>
    /// OneDrive has no native append -> the current content is downloaded into the spool and re-uploaded on completion.
    /// </summary>
    public bool TryBeginAppendFileContent(string fileKey, out string contentPushOtp) {

      contentPushOtp = null;

      string normalizedKey = NormalizeKey(fileKey);
      GraphItem item = this.TryGetItem(normalizedKey, false);
      if (item == null || item.IsFolder) {
        return false;
      }

      FileStream spool = CreateSpool();

      if (item.Size > 0) {

        AfsGraphResponse response = _Graph.Send(HttpMethod.Get, this.ItemUrl(normalizedKey) + "/content", null);
        if (!response.IsSuccess) {
          spool.Dispose();
          throw response.CreateException("Downloading '" + normalizedKey + "'");
        }

        spool.Write(response.Body, 0, response.Body.Length);
      }

      contentPushOtp = this.RegisterContentOperation(new ContentOperation(true, normalizedKey, spool, null, 0));

      return true;
    }

    public bool TryBeginPullFileContent(
      string fileKey, out string contentType, out long contentSizeBytes, out string contentPullOtp
    ) {

      contentType = null;
      contentSizeBytes = 0;
      contentPullOtp = null;

      string normalizedKey = NormalizeKey(fileKey);
      string downloadUrl;
      long size;
      string mimeType;

      if (!this.TryLoadDownloadInfo(normalizedKey, out downloadUrl, out size, out mimeType)) {
        return false;
      }

      if (string.IsNullOrEmpty(mimeType)) {
        mimeType = "application/octet-stream";
      }

      contentType = mimeType;
      contentSizeBytes = size;
      contentPullOtp = this.RegisterContentOperation(new ContentOperation(false, normalizedKey, null, downloadUrl, size));

      return true;
    }

    private bool TryLoadDownloadInfo(string normalizedKey, out string downloadUrl, out long size, out string mimeType) {

      downloadUrl = null;
      size = 0;
      mimeType = null;

      // without '$select' the response contains the pre-authenticated '@microsoft.graph.downloadUrl'
      AfsGraphResponse response = _Graph.Send(HttpMethod.Get, this.ItemUrl(normalizedKey), null);
      if (response.StatusCode == HttpStatusCode.NotFound) {
        return false;
      }
      if (!response.IsSuccess) {
        throw response.CreateException("Loading '" + normalizedKey + "'");
      }

      JObject json = response.Json;
      GraphItem item = this.ParseItem(json, normalizedKey);
      if (item.IsFolder) {
        return false;
      }

      downloadUrl = AfsMicrosoftIdentityClient.GetString(json, "@microsoft.graph.downloadUrl");
      size = item.Size;
      mimeType = item.MimeType;

      return true;
    }

    public void ContentOperationComplete(string contentPushOrPullOtp) {

      ContentOperation operation = this.TakeContentOperation(contentPushOrPullOtp);
      if (operation == null) {
        return;
      }

      if (operation.IsPush) {

        // same semantics as the local repository: everything pushed so far will be persisted
        try {
          this.UploadSpool(operation);
        }
        finally {
          operation.Spool.Dispose();
        }

      }

    }

    public bool TryPushFileContent(ref string contentPushOtp, byte[] content, bool willContinuePush) {

      ContentOperation operation = this.TakeContentOperation(contentPushOtp);
      if (operation == null || !operation.IsPush) {
        return false;
      }

      if (content != null && content.Length > 0) {
        operation.Spool.Write(content, 0, content.Length);
      }

      if (willContinuePush) {
        contentPushOtp = this.RegisterContentOperation(operation);
        return true;
      }

      contentPushOtp = null;

      try {
        this.UploadSpool(operation);
      }
      finally {
        operation.Spool.Dispose();
      }

      return true;
    }

    private void UploadSpool(ContentOperation operation) {

      FileStream spool = operation.Spool;
      long totalBytes = spool.Length;
      spool.Position = 0;

      try {

        if (totalBytes <= _SimpleUploadLimitBytes) {

          byte[] content = new byte[totalBytes];
          ReadExactly(spool, content, (int)totalBytes);

          AfsGraphResponse response = _Graph.Send(
            HttpMethod.Put, this.ItemUrl(operation.FileKey) + "/content?@microsoft.graph.conflictBehavior=replace",
            () => new ByteArrayContent(content)
          );

          if (!response.IsSuccess) {
            throw response.CreateException("Uploading '" + operation.FileKey + "'");
          }

          return;
        }

        this.UploadViaSession(operation.FileKey, spool, totalBytes);

      }
      finally {
        this.InvalidateCache();
      }

    }

    private void UploadViaSession(string fileKey, FileStream spool, long totalBytes) {

      JObject item = new JObject();
      item["@microsoft.graph.conflictBehavior"] = "replace";
      JObject body = new JObject();
      body["item"] = item;

      AfsGraphResponse sessionResponse = _Graph.SendJson(HttpMethod.Post, this.ItemUrl(fileKey) + "/createUploadSession", body);
      if (!sessionResponse.IsSuccess) {
        throw sessionResponse.CreateException("Creating an upload session for '" + fileKey + "'");
      }

      string uploadUrl = AfsMicrosoftIdentityClient.GetString(sessionResponse.Json, "uploadUrl");
      if (string.IsNullOrEmpty(uploadUrl)) {
        throw new IOException("The upload session for '" + fileKey + "' did not provide an upload url.");
      }

      long offset = 0;

      while (offset < totalBytes) {

        int count = (int)Math.Min(_UploadSessionChunkBytes, totalBytes - offset);
        byte[] chunk = new byte[count];
        spool.Position = offset;
        ReadExactly(spool, chunk, count);

        long rangeStart = offset;

        // the upload url is pre-authenticated -> no bearer token must be sent
        AfsGraphResponse chunkResponse = _Graph.Send(
          HttpMethod.Put, uploadUrl,
          () => {
            ByteArrayContent chunkContent = new ByteArrayContent(chunk);
            chunkContent.Headers.ContentRange = new ContentRangeHeaderValue(rangeStart, rangeStart + count - 1, totalBytes);
            return chunkContent;
          },
          null, false
        );

        if (!chunkResponse.IsSuccess) {
          _Graph.Send(HttpMethod.Delete, uploadUrl, null, null, false);
          throw chunkResponse.CreateException("Uploading '" + fileKey + "' (offset " + offset.ToString(CultureInfo.InvariantCulture) + ")");
        }

        offset += count;
      }

    }

    private static void ReadExactly(Stream source, byte[] target, int count) {

      int totalRead = 0;
      while (totalRead < count) {

        int read = source.Read(target, totalRead, count - totalRead);
        if (read <= 0) {
          throw new EndOfStreamException();
        }

        totalRead += read;
      }

    }

    public bool TryPullFileContent(
      ref string contentPullOtp, out byte[] content, bool willContinuePull, long byteOffset, long byteCount
    ) {

      content = null;

      ContentOperation operation = this.TakeContentOperation(contentPullOtp);
      if (operation == null || operation.IsPush) {
        return false;
      }

      long start = operation.Position;
      if (byteOffset >= 0) {
        start = Math.Min(byteOffset, operation.Size);
      }

      long remaining = operation.Size - start;
      if (byteCount < 0 || byteCount > remaining) {
        byteCount = remaining;
      }

      if (byteCount <= 0) {
        content = new byte[0];
      }
      else {
        content = this.DownloadRange(operation, start, byteCount);
      }

      operation.Position = start + content.Length;

      if (willContinuePull) {
        contentPullOtp = this.RegisterContentOperation(operation);
      }
      else {
        contentPullOtp = null;
      }

      return true;
    }

    private byte[] DownloadRange(ContentOperation operation, long start, long count) {

      long end = start + count - 1;

      for (int attempt = 0; attempt < 2; attempt++) {

        if (string.IsNullOrEmpty(operation.DownloadUrl)) {
          this.RefreshDownloadUrl(operation);
        }

        AfsGraphResponse response = _Graph.Send(
          HttpMethod.Get, operation.DownloadUrl, null,
          (HttpRequestMessage request) => { request.Headers.Range = new RangeHeaderValue(start, end); },
          false
        );

        if (response.StatusCode == HttpStatusCode.PartialContent) {
          return response.Body;
        }

        if (response.StatusCode == HttpStatusCode.OK) {

          // the server ignored the range header -> cut the requested part out of the full content
          long available = Math.Max(0, Math.Min(count, response.Body.LongLength - start));
          byte[] part = new byte[available];
          if (available > 0) {
            Array.Copy(response.Body, start, part, 0, available);
          }

          return part;
        }

        // the pre-authenticated url is short-living (about 1 hour) -> renew it once
        operation.DownloadUrl = null;
      }

      throw new IOException("The content of '" + operation.FileKey + "' could not be downloaded.");
    }

    private void RefreshDownloadUrl(ContentOperation operation) {

      string downloadUrl;
      long size;
      string mimeType;

      if (!this.TryLoadDownloadInfo(operation.FileKey, out downloadUrl, out size, out mimeType) || string.IsNullOrEmpty(downloadUrl)) {
        throw new FileNotFoundException("The file '" + operation.FileKey + "' is not available anymore.");
      }

      operation.DownloadUrl = downloadUrl;
    }

    #endregion

    #region " ManagedValueRange "

    /// <summary>
    /// For the 'Directory' attribute, this returns folder keys (like '/sub/dir').
    /// A filter like '/sub/*' returns only the direct children (non recursive).
    /// </summary>
    public string[] GetValueRange(string attributeName, string filter, out bool isReadOnly) {

      isReadOnly = false;

      if (attributeName != AfsWellknownAttributeNames.Directory) {
        isReadOnly = true;
        return null;
      }

      if (!string.IsNullOrWhiteSpace(filter) && filter.EndsWith("/*") && !filter.Substring(0, filter.Length - 2).Contains("*")) {

        // fast path: direct children only
        string parentKey = filter.Substring(0, filter.Length - 2);

        return this.ListChildren(parentKey).Where(
          (GraphItem i) => i.IsFolder
        ).Select(
          (GraphItem i) => i.Key
        ).ToArray();
      }

      List<string> allFolderKeys = new List<string>();
      this.CollectFolderKeysRecursive("/", allFolderKeys);

      if (string.IsNullOrWhiteSpace(filter) || filter == "*" || filter == "**") {
        return allFolderKeys.ToArray();
      }

      return Minimatcher.FilterMulti(allFolderKeys, filter).ToArray();
    }

    /// <summary>
    /// For the 'Directory' attribute, this creates a new folder.
    /// </summary>
    public bool TryAddToValueRange(string attributeName, string valueToAdd) {

      if (attributeName != AfsWellknownAttributeNames.Directory || string.IsNullOrWhiteSpace(valueToAdd)) {
        return false;
      }

      string normalizedKey = NormalizeKey(valueToAdd);
      GraphItem existing = this.TryGetItem(normalizedKey, false);
      if (existing != null && !existing.IsFolder) {
        return false;
      }

      this.EnsureFolder(normalizedKey);

      return true;
    }

    /// <summary>
    /// For the 'Directory' attribute, this removes an EMPTY folder.
    /// </summary>
    public bool TryRemoveFromValueRange(string attributeName, string valueToRemove) {

      if (attributeName != AfsWellknownAttributeNames.Directory || string.IsNullOrWhiteSpace(valueToRemove)) {
        return false;
      }

      string normalizedKey = NormalizeKey(valueToRemove);
      if (normalizedKey == "/") {
        return false; // the root itself cannot be removed
      }

      GraphItem folder = this.TryGetItem(normalizedKey, false);
      if (folder == null || !folder.IsFolder || folder.ChildCount > 0) {
        return false;
      }

      // a link to a remote folder: only the link is removed (never the original of the other drive)
      AfsGraphResponse response = _Graph.Send(HttpMethod.Delete, this.LinkItemUrl(normalizedKey), null);
      this.InvalidateCache();
      this.ForgetAddressing(normalizedKey);

      return response.IsSuccess;
    }

    #endregion

  }

}
