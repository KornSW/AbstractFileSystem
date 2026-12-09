using System.Collections.Generic;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Exposes the AfsAggregationPipe of the current profile (composed from its mount configuration) as IAfsRepository.
  /// Every call is forwarded to the (cached) pipe of the profile, which is resolved per request -
  /// this allows to publish the whole virtual tree as a regular IAfsRepository endpoint (UJMW).
  /// </summary>
  public class AfsCurrentProfileRepository : IAfsRepository {

    private AfsExplorerSessionManager _SessionManager;

    public AfsCurrentProfileRepository(AfsExplorerSessionManager sessionManager) {
      _SessionManager = sessionManager;
    }

    /// <summary>
    /// Returns the aggregation pipe of the current profile.
    /// </summary>
    private IAfsRepository Current {
      get {
        return _SessionManager.GetCurrentRepository();
      }
    }

    public string GetOriginIdentity() {
      return this.Current.GetOriginIdentity();
    }

    public AfsRepositoryCapabilities GetCapabilities() {
      return this.Current.GetCapabilities();
    }

    public AfsAttributeDescriptor[] GetAvailableAttributes() {
      return this.Current.GetAvailableAttributes();
    }

    public bool CanDelete(string[] fileKeys) {
      return this.Current.CanDelete(fileKeys);
    }

    public bool CanOverwrite(string[] fileKeys) {
      return this.Current.CanOverwrite(fileKeys);
    }

    public bool CanDownloadContent(string[] fileKeys) {
      return this.Current.CanDownloadContent(fileKeys);
    }

    public bool CanUpdateAttributes(string[] fileKeys) {
      return this.Current.CanUpdateAttributes(fileKeys);
    }

    public string[] ListAllFiles(string sortingAttributeName, int limit = 100, int skip = 0) {
      return this.Current.ListAllFiles(sortingAttributeName, limit, skip);
    }

    public string[] SearchFilesByAttribute(Dictionary<string, string> attributesToFilter, string sortingAttributeName, int limit = 100, int skip = 0) {
      IAfsRepository current = this.Current;
      return current.SearchFilesByAttribute(NormalizeAttributeNames(current, attributesToFilter), sortingAttributeName, limit, skip);
    }

    public string[] SearchFilesByContent(string textWithinContent, Dictionary<string, string> attributesToFilter, string sortingAttributeName, int limit = 100, int skip = 0) {
      IAfsRepository current = this.Current;
      return current.SearchFilesByContent(textWithinContent, NormalizeAttributeNames(current, attributesToFilter), sortingAttributeName, limit, skip);
    }

    public Dictionary<string, string>[] LoadFileAttributes(string[] fileKeys, string[] includedAttributeNames) {
      return this.Current.LoadFileAttributes(fileKeys, includedAttributeNames);
    }

    public bool CheckFileExists(string fileKey) {
      return this.Current.CheckFileExists(fileKey);
    }

    public bool UpdateKey(string oldFileKey, string newFileKey) {
      return this.Current.UpdateKey(oldFileKey, newFileKey);
    }

    public Dictionary<string, string> UpdateAttributes(Dictionary<string, string> attributes) {
      IAfsRepository current = this.Current;
      return current.UpdateAttributes(NormalizeAttributeNames(current, attributes));
    }

    public bool TryBeginCreateNewFile(Dictionary<string, string> attributeValues, string contentType, out string contentPushOtp, out string intendedFileKeyOnSuccess) {
      IAfsRepository current = this.Current;
      return current.TryBeginCreateNewFile(NormalizeAttributeNames(current, attributeValues), contentType, out contentPushOtp, out intendedFileKeyOnSuccess);
    }

    public bool TryBeginOverwriteFile(string fileKey, string contentType, out string contentPushOtp) {
      return this.Current.TryBeginOverwriteFile(fileKey, contentType, out contentPushOtp);
    }

    public bool TryBeginAppendFileContent(string fileKey, out string contentPushOtp) {
      return this.Current.TryBeginAppendFileContent(fileKey, out contentPushOtp);
    }

    public bool TryBeginPullFileContent(string fileKey, out string contentType, out long contentSizeBytes, out string contentPullOtp) {
      return this.Current.TryBeginPullFileContent(fileKey, out contentType, out contentSizeBytes, out contentPullOtp);
    }

    public void ContentOperationComplete(string contentPushOrPullOtp) {
      this.Current.ContentOperationComplete(contentPushOrPullOtp);
    }

    public bool TryPushFileContent(ref string contentPushOtp, byte[] content, bool willContinuePush) {
      return this.Current.TryPushFileContent(ref contentPushOtp, content, willContinuePush);
    }

    public bool TryPullFileContent(ref string contentPullOtp, out byte[] content, bool willContinuePull, long byteOffset, long byteCount) {
      return this.Current.TryPullFileContent(ref contentPullOtp, out content, willContinuePull, byteOffset, byteCount);
    }

    public bool TryDeleteFile(string fileKey) {
      return this.Current.TryDeleteFile(fileKey);
    }

    public byte[] LoadThumnail(string fileKey, int sizePx, bool square) {
      return this.Current.LoadThumnail(fileKey, sizePx, square);
    }

    public string[] GetValueRange(string attributeName, string filter, out bool isReadOnly) {
      return this.Current.GetValueRange(attributeName, filter, out isReadOnly);
    }

    public bool TryAddToValueRange(string attributeName, string valueToAdd) {
      return this.Current.TryAddToValueRange(attributeName, valueToAdd);
    }

    public bool TryRemoveFromValueRange(string attributeName, string valueToRemove) {
      return this.Current.TryRemoveFromValueRange(attributeName, valueToRemove);
    }

    /// <summary>
    /// Restores the exact spelling of the attribute names (keys) of an incoming dictionary.
    /// Some UJMW clients (for example the UJMW.DynamicClient) are serializing dictionary keys in camelCase
    /// ('directory' instead of 'Directory'), but the repositories are matching attribute names case-sensitive.
    /// Keys, which are not matching any available attribute, are passed through unchanged.
    /// </summary>
    internal static Dictionary<string, string> NormalizeAttributeNames(IAfsRepository repository, Dictionary<string, string> attributes) {

      if (attributes == null || attributes.Count == 0) {
        return attributes;
      }

      Dictionary<string, string> exactNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
      foreach (AfsAttributeDescriptor descriptor in repository.GetAvailableAttributes()) {
        if (!exactNames.ContainsKey(descriptor.AttributeName)) {
          exactNames.Add(descriptor.AttributeName, descriptor.AttributeName);
        }
      }

      Dictionary<string, string> result = new Dictionary<string, string>();

      foreach (KeyValuePair<string, string> attribute in attributes) {

        string exactName;
        if (!exactNames.TryGetValue(attribute.Key, out exactName)) {
          exactName = attribute.Key;
        }

        // an exactly spelled key wins over a re-cased duplicate
        if (!result.ContainsKey(exactName) || attribute.Key == exactName) {
          result[exactName] = attribute.Value;
        }

      }

      return result;
    }

  }

}
