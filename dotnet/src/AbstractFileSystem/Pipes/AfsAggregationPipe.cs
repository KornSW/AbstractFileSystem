using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using Utils;

namespace System.IO.Abstraction {

  /// <summary>
  /// Allows to merge multiple AFS repository sources into one tree by specifing corresponding mount-points.
  /// The keys of the aggregated tree are virtual paths (like '/mountPoint/sub/file.txt'), the hierarchy
  /// is represented via the 'Directory' attribute (managed value range), which also contains the
  /// (virtual) directories, that are only present because of the mount-points.
  /// The pipe itself is a regular IAfsRepository, so it can be wrapped by further pipes or exposed as endpoint.
  /// </summary>
  [DebuggerDisplay("{InfoString} (AfsAggregationPipe)")]
  public class AfsAggregationPipe : IAfsRepository, IAfsLocalPathResolver {

    /// <summary>
    /// One source repository, which is mounted at a certain (virtual) path within the aggregated tree.
    /// </summary>
    [DebuggerDisplay("{MountPoint}")]
    public class AfsAggregationMountpoint {

      private string _MountPoint;
      private bool _IsReadOnly;
      private Func<IAfsRepository> _SourceRepositoryFactory;
      private IAfsRepository _SourceRepository = null;
      private string _CreationError = null;
      private AfsAttributeDescriptor[] _SourceAttributes = null;
      private object _SyncRoot = new object();

      /// <summary>
      /// Mounts an already existing repository instance.
      /// </summary>
      /// <param name="sourceRepository">An AFS Repsitory that contains the files to be accessed.</param>
      /// <param name="mountPoint">The virtual path within the aggregated tree (like '/' or '/documents').</param>
      /// <param name="isReadOnly">If true, all write-operations will be rejected for this mount-point.</param>
      public AfsAggregationMountpoint(IAfsRepository sourceRepository, string mountPoint = "/", bool isReadOnly = false) {

        if (sourceRepository == null) {
          throw new ArgumentNullException(nameof(sourceRepository));
        }

        _SourceRepository = sourceRepository;
        _SourceRepositoryFactory = () => sourceRepository;
        _MountPoint = NormalizePath(mountPoint);
        _IsReadOnly = isReadOnly;

      }

      /// <summary>
      /// Mounts a repository, which will be created on first access (via the given factory).
      /// If the creation fails, the mount-point is treated as 'unavailable': it will be skipped
      /// by enumerating operations and addressing operations will throw an InvalidOperationException.
      /// </summary>
      /// <param name="sourceRepositoryFactory">A factory method to create the AFS Repsitory that contains the files to be accessed.</param>
      /// <param name="mountPoint">The virtual path within the aggregated tree (like '/' or '/documents').</param>
      /// <param name="isReadOnly">If true, all write-operations will be rejected for this mount-point.</param>
      public AfsAggregationMountpoint(Func<IAfsRepository> sourceRepositoryFactory, string mountPoint = "/", bool isReadOnly = false) {

        if (sourceRepositoryFactory == null) {
          throw new ArgumentNullException(nameof(sourceRepositoryFactory));
        }

        _SourceRepositoryFactory = sourceRepositoryFactory;
        _MountPoint = NormalizePath(mountPoint);
        _IsReadOnly = isReadOnly;

      }

      /// <summary>
      /// The (normalized) virtual path, where the source repository is mounted (like '/' or '/documents').
      /// </summary>
      public string MountPoint {
        get {
          return _MountPoint;
        }
      }

      public bool IsReadOnly {
        get {
          return _IsReadOnly;
        }
      }

      /// <summary>
      /// The source repository (created on first access). Throws an InvalidOperationException, if it could not be created.
      /// </summary>
      public IAfsRepository SourceRepository {
        get {

          IAfsRepository sourceRepository;
          if (!this.TryGetSourceRepository(out sourceRepository)) {
            throw new InvalidOperationException("The mount-point '" + _MountPoint + "' is not available: " + _CreationError);
          }

          return sourceRepository;
        }
      }

      /// <summary>
      /// Returns false (instead of throwing), if the source repository could not be created.
      /// </summary>
      public bool TryGetSourceRepository(out IAfsRepository sourceRepository) {

        lock (_SyncRoot) {

          if (_SourceRepository == null && _CreationError == null) {
            try {
              _SourceRepository = _SourceRepositoryFactory.Invoke();
              if (_SourceRepository == null) {
                _CreationError = "The factory did not return a repository.";
              }
            }
            catch (Exception ex) {
              _CreationError = ex.Message;
            }
          }

          sourceRepository = _SourceRepository;

          return (sourceRepository != null);
        }

      }

      /// <summary>
      /// The attribute descriptors of the source repository (cached).
      /// </summary>
      internal AfsAttributeDescriptor[] SourceAttributes {
        get {

          if (_SourceAttributes == null) {

            AfsAttributeDescriptor[] descriptors = this.SourceRepository.GetAvailableAttributes();
            if (descriptors == null) {
              descriptors = new AfsAttributeDescriptor[0];
            }

            _SourceAttributes = descriptors;
          }

          return _SourceAttributes;
        }
      }

      /// <summary>
      /// The name of the attribute, which represents the file key within the source repository.
      /// </summary>
      public string SourceKeyAttributeName {
        get {

          AfsAttributeDescriptor[] descriptors = this.SourceAttributes;
          if (descriptors.Length > 0) {
            return descriptors[0].AttributeName;
          }

          return AfsWellknownAttributeNames.FileFullName;
        }
      }

      /// <summary>
      /// True, if the source repository is organizing its files in directories (via the 'Directory' attribute).
      /// </summary>
      public bool IsHierarchical {
        get {
          return this.HasSourceAttribute(AfsWellknownAttributeNames.Directory);
        }
      }

      /// <summary>
      /// True, if the keys of the source repository are path-like (starting with '/').
      /// </summary>
      internal bool HasRootedKeys {
        get {

          if (this.IsHierarchical) {
            return true;
          }

          return (this.SourceKeyAttributeName == AfsWellknownAttributeNames.FileFullName);
        }
      }

      internal bool HasSourceAttribute(string attributeName) {

        return this.SourceAttributes.Any(
          (AfsAttributeDescriptor d) => d.AttributeName == attributeName
        );

      }

    }

    private const string _OtpSeparator = "|";

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private AfsAggregationMountpoint[] _MountPoints;

    /// <summary>
    /// Creates the aggregation of the given mount-points (nested mount-points are supported, the deepest one wins).
    /// </summary>
    public AfsAggregationPipe(params AfsAggregationMountpoint[] mountPoints) {

      if (mountPoints == null) {
        mountPoints = new AfsAggregationMountpoint[0];
      }

      HashSet<string> usedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
      foreach (AfsAggregationMountpoint mountPoint in mountPoints) {

        if (mountPoint == null) {
          throw new ArgumentException("Empty mount-points are not allowed.", nameof(mountPoints));
        }
        if (!usedPaths.Add(mountPoint.MountPoint)) {
          throw new ArgumentException("The mount-point '" + mountPoint.MountPoint + "' is used more than once.", nameof(mountPoints));
        }

      }

      // longest paths first, so that nested mount-points are winning
      _MountPoints = mountPoints.OrderByDescending(
        (AfsAggregationMountpoint m) => m.MountPoint.Length
      ).ToArray();

    }

    /// <summary>
    /// The mount-points (ordered by descending path length).
    /// </summary>
    public AfsAggregationMountpoint[] MountPoints {
      get {
        return _MountPoints;
      }
    }

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    internal virtual string InfoString {
      get {
        return string.Join(", ", _MountPoints.Select((AfsAggregationMountpoint m) => m.MountPoint));
      }
    }

    public string GetOriginIdentity() {

      StringBuilder identity = new StringBuilder("afs-aggregation:");

      foreach (AfsAggregationMountpoint mountPoint in _MountPoints.OrderBy((AfsAggregationMountpoint m) => m.MountPoint, StringComparer.OrdinalIgnoreCase)) {

        IAfsRepository sourceRepository;
        string sourceIdentity = "unavailable";
        if (mountPoint.TryGetSourceRepository(out sourceRepository)) {
          sourceIdentity = sourceRepository.GetOriginIdentity();
        }

        identity.Append("[" + mountPoint.MountPoint + "=" + sourceIdentity + "]");

      }

      return identity.ToString();
    }

    public AfsRepositoryCapabilities GetCapabilities() {

      AfsRepositoryCapabilities result = new AfsRepositoryCapabilities();
      result.CanListFilesAndAttributes = true;

      foreach (AfsAggregationMountpoint mountPoint in this.GetAvailableMountPoints()) {

        AfsRepositoryCapabilities source = mountPoint.SourceRepository.GetCapabilities();
        if (source == null) {
          continue;
        }

        result.CanSearchFilesByContent = result.CanSearchFilesByContent || source.CanSearchFilesByContent;
        result.CanLoadThumnails = result.CanLoadThumnails || source.CanLoadThumnails;
        result.CanDownloadFileContent = result.CanDownloadFileContent || source.CanDownloadFileContent;

        if (!mountPoint.IsReadOnly) {
          result.CanUpdateKeys = result.CanUpdateKeys || source.CanUpdateKeys;
          result.CanUpdateAttributes = result.CanUpdateAttributes || source.CanUpdateAttributes;
          result.CanCreateNewFile = result.CanCreateNewFile || source.CanCreateNewFile;
          result.CanCreateOverwriteFile = result.CanCreateOverwriteFile || source.CanCreateOverwriteFile;
          result.CanAppendContent = result.CanAppendContent || source.CanAppendContent;
          result.CanDeleteFile = result.CanDeleteFile || source.CanDeleteFile;
        }

      }

      return result;
    }

    /// <summary>
    /// The first attribute is always 'FileFullName' (the virtual path), followed by 'FileName' and 'Directory'
    /// and all further attributes, which are provided by any of the source repositories.
    /// </summary>
    public AfsAttributeDescriptor[] GetAvailableAttributes() {

      List<AfsAttributeDescriptor> result = new List<AfsAttributeDescriptor>();
      result.Add(AfsWellknownAttributes.FileFullName());
      result.Add(AfsWellknownAttributes.FileName(updatable: true));
      result.Add(AfsWellknownAttributes.Directory(updatable: true));

      foreach (AfsAggregationMountpoint mountPoint in this.GetAvailableMountPoints()) {

        foreach (AfsAttributeDescriptor descriptor in mountPoint.SourceAttributes) {

          bool alreadyPresent = result.Any(
            (AfsAttributeDescriptor d) => d.AttributeName == descriptor.AttributeName
          );
          if (!alreadyPresent) {
            result.Add(descriptor);
          }

        }

      }

      return result.ToArray();
    }

    #region " pre-checks for certain file operations "

    public bool CanDelete(string[] fileKeys) {
      return this.CheckForAll(fileKeys, true, (IAfsRepository r, string[] keys) => r.CanDelete(keys));
    }

    public bool CanDownloadContent(string[] fileKeys) {
      return this.CheckForAll(fileKeys, false, (IAfsRepository r, string[] keys) => r.CanDownloadContent(keys));
    }

    public bool CanOverwrite(string[] fileKeys) {
      return this.CheckForAll(fileKeys, true, (IAfsRepository r, string[] keys) => r.CanOverwrite(keys));
    }

    public bool CanUpdateAttributes(string[] fileKeys) {
      return this.CheckForAll(fileKeys, true, (IAfsRepository r, string[] keys) => r.CanUpdateAttributes(keys));
    }

    private bool CheckForAll(string[] fileKeys, bool requiresWriteAccess, Func<IAfsRepository, string[], bool> check) {

      if (fileKeys == null || fileKeys.Length == 0) {
        return true;
      }

      Dictionary<AfsAggregationMountpoint, List<string>> sourceKeysPerMountPoint = new Dictionary<AfsAggregationMountpoint, List<string>>();

      foreach (string fileKey in fileKeys) {

        AfsAggregationMountpoint mountPoint;
        string sourceKey;
        if (!this.TryResolveFileKey(fileKey, out mountPoint, out sourceKey)) {
          return false;
        }
        if (requiresWriteAccess && mountPoint.IsReadOnly) {
          return false;
        }

        if (!sourceKeysPerMountPoint.ContainsKey(mountPoint)) {
          sourceKeysPerMountPoint[mountPoint] = new List<string>();
        }
        sourceKeysPerMountPoint[mountPoint].Add(sourceKey);

      }

      foreach (KeyValuePair<AfsAggregationMountpoint, List<string>> entry in sourceKeysPerMountPoint) {

        if (!check.Invoke(entry.Key.SourceRepository, entry.Value.ToArray())) {
          return false;
        }

      }

      return true;
    }

    #endregion

    #region " listing and searching "

    public string[] ListAllFiles(string sortingAttributeName, int limit = 100, int skip = 0) {
      return this.SearchFilesByAttribute(null, sortingAttributeName, limit, skip);
    }

    public string[] SearchFilesByAttribute(Dictionary<string, string> attributesToFilter, string sortingAttributeName, int limit = 100, int skip = 0) {

      return this.SearchFilesCore(
        attributesToFilter, sortingAttributeName, limit, skip,
        (AfsAggregationMountpoint mountPoint, Dictionary<string, string> sourceFilter, string sourceSorting, int sourceLimit) => {

          IAfsRepository sourceRepository = mountPoint.SourceRepository;
          if (sourceFilter.Count == 0) {
            return sourceRepository.ListAllFiles(sourceSorting, sourceLimit, 0);
          }

          return sourceRepository.SearchFilesByAttribute(sourceFilter, sourceSorting, sourceLimit, 0);
        }
      );

    }

    public string[] SearchFilesByContent(string textWithinContent, Dictionary<string, string> attributesToFilter, string sortingAttributeName, int limit = 100, int skip = 0) {

      return this.SearchFilesCore(
        attributesToFilter, sortingAttributeName, limit, skip,
        (AfsAggregationMountpoint mountPoint, Dictionary<string, string> sourceFilter, string sourceSorting, int sourceLimit) => {

          IAfsRepository sourceRepository = mountPoint.SourceRepository;
          AfsRepositoryCapabilities capabilities = sourceRepository.GetCapabilities();
          if (capabilities == null || !capabilities.CanSearchFilesByContent) {
            return new string[0];
          }

          return sourceRepository.SearchFilesByContent(textWithinContent, sourceFilter, sourceSorting, sourceLimit, 0);
        }
      );

    }

    private delegate string[] SourceSearchDelegate(
      AfsAggregationMountpoint mountPoint, Dictionary<string, string> sourceFilter, string sourceSorting, int sourceLimit
    );

    /// <summary>
    /// Executes a search on all affected mount-points and merges the results
    /// (incl. sorting and paging on the level of the aggregated tree).
    /// </summary>
    private string[] SearchFilesCore(
      Dictionary<string, string> attributesToFilter, string sortingAttributeName, int limit, int skip,
      SourceSearchDelegate sourceSearch
    ) {

      if (attributesToFilter == null) {
        attributesToFilter = new Dictionary<string, string>();
      }
      if (limit <= 0) {
        return new string[0];
      }
      if (skip < 0) {
        skip = 0;
      }

      bool descending = false;
      string sortingAttribute = sortingAttributeName;
      if (string.IsNullOrWhiteSpace(sortingAttribute)) {
        sortingAttribute = AfsWellknownAttributeNames.FileFullName;
      }
      else if (sortingAttribute.StartsWith("^")) {
        descending = true;
        sortingAttribute = sortingAttribute.Substring(1);
      }

      // each source has to deliver enough entries to fill the requested page after merging
      long requiredCount = (long)skip + limit;
      int requiredCountPerSource = int.MaxValue;
      if (requiredCount < int.MaxValue) {
        requiredCountPerSource = (int)requiredCount;
      }

      List<string> aggregateKeys = new List<string>();

      foreach (AfsAggregationMountpoint mountPoint in _MountPoints) {

        // cheap pre-check (based on paths only), so that unaffected sources are not created at all
        if (!this.CouldContainMatches(mountPoint, attributesToFilter)) {
          continue;
        }

        IAfsRepository sourceRepository;
        if (!mountPoint.TryGetSourceRepository(out sourceRepository)) {
          continue;
        }

        Dictionary<string, string> sourceFilter;
        Dictionary<string, string> postFilter;
        if (!this.TryTranslateFilter(mountPoint, attributesToFilter, out sourceFilter, out postFilter)) {
          continue;
        }

        int sourceLimit = requiredCountPerSource;
        if (postFilter.Count > 0) {
          sourceLimit = int.MaxValue;
        }

        string sourceSorting;
        if (mountPoint.HasSourceAttribute(sortingAttribute)) {
          sourceSorting = sortingAttributeName;
          if (string.IsNullOrWhiteSpace(sourceSorting)) {
            sourceSorting = sortingAttribute;
          }
        }
        else {
          // the source cannot sort by this attribute -> we need all entries to sort them on our own
          sourceSorting = mountPoint.SourceKeyAttributeName;
          sourceLimit = int.MaxValue;
        }

        string[] sourceKeys = sourceSearch.Invoke(mountPoint, sourceFilter, sourceSorting, sourceLimit);
        if (sourceKeys == null) {
          continue;
        }

        List<string> mountPointKeys = sourceKeys.Select(
          (string sourceKey) => this.ToAggregateKey(mountPoint, sourceKey)
        ).Where(
          (string aggregateKey) => this.IsOwnedBy(aggregateKey, mountPoint)
        ).ToList();

        if (postFilter.Count > 0) {
          mountPointKeys = this.ApplyPostFilter(mountPointKeys, postFilter);
        }

        aggregateKeys.AddRange(mountPointKeys);

      }

      IEnumerable<string> sortedKeys = this.Sort(aggregateKeys, sortingAttribute, descending);

      return sortedKeys.Skip(skip).Take(limit).ToArray();
    }

    /// <summary>
    /// Returns false, if the path-based conditions of the filter are excluding the given mount-point
    /// (evaluated without accessing the source repository).
    /// </summary>
    private bool CouldContainMatches(AfsAggregationMountpoint mountPoint, Dictionary<string, string> filter) {

      foreach (KeyValuePair<string, string> condition in filter) {

        bool isPathCondition = (condition.Key == AfsWellknownAttributeNames.Directory || condition.Key == AfsWellknownAttributeNames.FileFullName);
        if (!isPathCondition || condition.Value == null) {
          continue;
        }

        if (!IsPattern(condition.Value)) {

          if (!IsSameOrBelow(NormalizePath(condition.Value), mountPoint.MountPoint)) {
            return false;
          }

        }
        else {

          string literalPrefix = GetLiteralPrefix(condition.Value);
          if (!IsSameOrBelow(literalPrefix, mountPoint.MountPoint) && !IsSameOrBelow(mountPoint.MountPoint, literalPrefix)) {
            return false;
          }

        }

      }

      return true;
    }

    /// <summary>
    /// Translates the filter of the aggregated tree into a filter for the given mount-point.
    /// Returns false, if the mount-point cannot contain any matching file.
    /// Path-based conditions which cannot be translated are returned as 'postFilter' (to be evaluated on aggregate keys).
    /// </summary>
    private bool TryTranslateFilter(
      AfsAggregationMountpoint mountPoint, Dictionary<string, string> filter,
      out Dictionary<string, string> sourceFilter, out Dictionary<string, string> postFilter
    ) {

      sourceFilter = new Dictionary<string, string>();
      postFilter = new Dictionary<string, string>();

      foreach (KeyValuePair<string, string> condition in filter) {

        bool isDirectory = (condition.Key == AfsWellknownAttributeNames.Directory);
        bool isFileFullName = (condition.Key == AfsWellknownAttributeNames.FileFullName);

        if ((!isDirectory && !isFileFullName) || condition.Value == null) {
          sourceFilter[condition.Key] = condition.Value;
          continue;
        }

        if (!IsPattern(condition.Value)) {

          string path = NormalizePath(condition.Value);
          if (!IsSameOrBelow(path, mountPoint.MountPoint)) {
            return false;
          }

          string relativePath = GetRelative(path, mountPoint.MountPoint);

          if (isDirectory) {
            if (mountPoint.IsHierarchical) {
              sourceFilter[AfsWellknownAttributeNames.Directory] = relativePath;
            }
            else if (relativePath != "/") {
              return false; // flat repositories are only containing files within the root of the mount-point
            }
          }
          else {
            postFilter[condition.Key] = path;
          }

          continue;
        }

        string literalPrefix = GetLiteralPrefix(condition.Value);

        if (isDirectory && mountPoint.IsHierarchical && IsSameOrBelow(literalPrefix, mountPoint.MountPoint)) {
          sourceFilter[AfsWellknownAttributeNames.Directory] = ToRelativePattern(condition.Value, mountPoint.MountPoint);
        }
        else if (IsSameOrBelow(literalPrefix, mountPoint.MountPoint) || IsSameOrBelow(mountPoint.MountPoint, literalPrefix)) {
          postFilter[condition.Key] = condition.Value;
        }
        else {
          return false;
        }

      }

      return true;
    }

    private static string ToRelativePattern(string pattern, string mountPath) {

      string normalizedPattern = pattern.Replace('\\', '/');
      if (!normalizedPattern.StartsWith("/")) {
        normalizedPattern = "/" + normalizedPattern;
      }
      if (mountPath == "/") {
        return normalizedPattern;
      }

      string remainder = normalizedPattern.Substring(mountPath.Length);
      if (!remainder.StartsWith("/")) {
        remainder = "/" + remainder;
      }

      return remainder;
    }

    private List<string> ApplyPostFilter(List<string> aggregateKeys, Dictionary<string, string> postFilter) {

      Options options = new Options();
      options.NoCase = true;

      return aggregateKeys.Where((string aggregateKey) => {

        foreach (KeyValuePair<string, string> condition in postFilter) {

          string value = condition.Value;

          if (condition.Key == AfsWellknownAttributeNames.Directory) {
            // same semantic as in the AfsLocalRepository: the pattern is addressing the directory of the file
            if (!Minimatcher.Check(aggregateKey, value.TrimEnd('/') + "/*", options)) {
              return false;
            }
          }
          else if (IsPattern(value)) {
            if (!Minimatcher.Check(aggregateKey, value, options)) {
              return false;
            }
          }
          else if (!string.Equals(aggregateKey, value, StringComparison.OrdinalIgnoreCase)) {
            return false;
          }

        }

        return true;
      }).ToList();

    }

    private IEnumerable<string> Sort(List<string> aggregateKeys, string sortingAttribute, bool descending) {

      if (sortingAttribute == AfsWellknownAttributeNames.FileFullName) {

        if (descending) {
          return aggregateKeys.OrderByDescending((string k) => k, StringComparer.OrdinalIgnoreCase);
        }

        return aggregateKeys.OrderBy((string k) => k, StringComparer.OrdinalIgnoreCase);
      }

      Dictionary<string, string>[] attributes = this.LoadFileAttributes(aggregateKeys.ToArray(), new string[] { sortingAttribute });
      Dictionary<string, string> sortingValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

      for (int i = 0; i < aggregateKeys.Count; i++) {

        string value;
        if (attributes[i] == null || !attributes[i].TryGetValue(sortingAttribute, out value) || value == null) {
          value = string.Empty;
        }
        sortingValues[aggregateKeys[i]] = value;

      }

      if (descending) {
        return aggregateKeys.OrderByDescending((string k) => sortingValues[k], StringComparer.OrdinalIgnoreCase);
      }

      return aggregateKeys.OrderBy((string k) => sortingValues[k], StringComparer.OrdinalIgnoreCase);
    }

    #endregion

    #region " attributes "

    public Dictionary<string, string>[] LoadFileAttributes(string[] fileKeys, string[] includedAttributeNames) {

      if (fileKeys == null) {
        return new Dictionary<string, string>[0];
      }
      if (includedAttributeNames == null) {
        includedAttributeNames = this.GetAvailableAttributes().Select((AfsAttributeDescriptor d) => d.AttributeName).ToArray();
      }

      Dictionary<string, string>[] result = new Dictionary<string, string>[fileKeys.Length];
      Dictionary<AfsAggregationMountpoint, List<int>> indicesPerMountPoint = new Dictionary<AfsAggregationMountpoint, List<int>>();
      string[] sourceKeys = new string[fileKeys.Length];

      for (int i = 0; i < fileKeys.Length; i++) {

        AfsAggregationMountpoint mountPoint;
        string sourceKey;
        if (!this.TryResolveFileKey(fileKeys[i], out mountPoint, out sourceKey)) {
          result[i] = new Dictionary<string, string>();
          continue;
        }

        sourceKeys[i] = sourceKey;
        if (!indicesPerMountPoint.ContainsKey(mountPoint)) {
          indicesPerMountPoint[mountPoint] = new List<int>();
        }
        indicesPerMountPoint[mountPoint].Add(i);

      }

      foreach (KeyValuePair<AfsAggregationMountpoint, List<int>> entry in indicesPerMountPoint) {

        AfsAggregationMountpoint mountPoint = entry.Key;
        string[] keysOfMountPoint = entry.Value.Select((int i) => sourceKeys[i]).ToArray();

        Dictionary<string, string>[] sourceAttributes = mountPoint.SourceRepository.LoadFileAttributes(keysOfMountPoint, includedAttributeNames);

        for (int j = 0; j < entry.Value.Count; j++) {

          int index = entry.Value[j];
          Dictionary<string, string> sourceAttributesOfFile = null;
          if (sourceAttributes != null && j < sourceAttributes.Length) {
            sourceAttributesOfFile = sourceAttributes[j];
          }

          result[index] = this.ToAggregateAttributes(sourceAttributesOfFile, fileKeys[index], includedAttributeNames);

        }

      }

      return result;
    }

    private Dictionary<string, string> ToAggregateAttributes(Dictionary<string, string> sourceAttributes, string aggregateKey, string[] includedAttributeNames) {

      Dictionary<string, string> result = new Dictionary<string, string>();
      if (sourceAttributes != null) {
        foreach (KeyValuePair<string, string> attribute in sourceAttributes) {
          result[attribute.Key] = attribute.Value;
        }
      }

      string normalizedKey = NormalizePath(aggregateKey);

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.FileFullName)) {
        result[AfsWellknownAttributeNames.FileFullName] = normalizedKey;
      }

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.Directory)) {
        result[AfsWellknownAttributeNames.Directory] = GetParent(normalizedKey);
      }

      if (includedAttributeNames.Contains(AfsWellknownAttributeNames.FileName)) {
        string fileName;
        if (!result.TryGetValue(AfsWellknownAttributeNames.FileName, out fileName) || string.IsNullOrEmpty(fileName)) {
          result[AfsWellknownAttributeNames.FileName] = GetName(normalizedKey);
        }
      }

      return result;
    }

    public bool CheckFileExists(string fileKey) {

      AfsAggregationMountpoint mountPoint;
      string sourceKey;
      if (!this.TryResolveFileKey(fileKey, out mountPoint, out sourceKey)) {
        return false;
      }

      return mountPoint.SourceRepository.CheckFileExists(sourceKey);
    }

    /// <summary>
    /// Renames/moves a file within one mount-point (moving files between different mount-points is not supported
    /// and needs to be done by copying the content).
    /// </summary>
    public bool UpdateKey(string oldFileKey, string newFileKey) {

      AfsAggregationMountpoint oldMountPoint;
      string oldSourceKey;
      AfsAggregationMountpoint newMountPoint;
      string newSourceKey;

      if (!this.TryResolveFileKey(oldFileKey, out oldMountPoint, out oldSourceKey)) {
        return false;
      }
      if (!this.TryResolveFileKey(newFileKey, out newMountPoint, out newSourceKey)) {
        return false;
      }
      if (!ReferenceEquals(oldMountPoint, newMountPoint) || oldMountPoint.IsReadOnly) {
        return false;
      }

      return oldMountPoint.SourceRepository.UpdateKey(oldSourceKey, newSourceKey);
    }

    public Dictionary<string, string> UpdateAttributes(Dictionary<string, string> attributes) {

      string aggregateKey;
      if (attributes == null || !attributes.TryGetValue(AfsWellknownAttributeNames.FileFullName, out aggregateKey)) {
        return null;
      }

      AfsAggregationMountpoint mountPoint;
      string sourceKey;
      if (!this.TryResolveFileKey(aggregateKey, out mountPoint, out sourceKey) || mountPoint.IsReadOnly) {
        return null;
      }

      Dictionary<string, string> sourceAttributes = new Dictionary<string, string>(attributes);
      sourceAttributes.Remove(AfsWellknownAttributeNames.FileFullName);
      sourceAttributes[mountPoint.SourceKeyAttributeName] = sourceKey;

      string requestedDirectory;
      if (sourceAttributes.TryGetValue(AfsWellknownAttributeNames.Directory, out requestedDirectory) && !string.IsNullOrWhiteSpace(requestedDirectory)) {

        string normalizedDirectory = NormalizePath(requestedDirectory);
        if (!ReferenceEquals(this.FindMountPoint(normalizedDirectory), mountPoint)) {
          return null; // moving between mount-points is not supported
        }

        string relativeDirectory = GetRelative(normalizedDirectory, mountPoint.MountPoint);
        if (mountPoint.IsHierarchical) {
          sourceAttributes[AfsWellknownAttributeNames.Directory] = relativeDirectory;
        }
        else if (relativeDirectory == "/") {
          sourceAttributes.Remove(AfsWellknownAttributeNames.Directory);
        }
        else {
          return null;
        }

      }

      Dictionary<string, string> sourceDifferences = mountPoint.SourceRepository.UpdateAttributes(sourceAttributes);
      if (sourceDifferences == null) {
        return null;
      }

      Dictionary<string, string> differences = new Dictionary<string, string>();
      foreach (KeyValuePair<string, string> difference in sourceDifferences) {

        if (difference.Key == AfsWellknownAttributeNames.FileFullName && mountPoint.HasRootedKeys) {
          differences[difference.Key] = this.ToAggregateKey(mountPoint, difference.Value);
        }
        else if (difference.Key == AfsWellknownAttributeNames.Directory && difference.Value != null) {
          differences[difference.Key] = CombinePath(mountPoint.MountPoint, difference.Value);
        }
        else {
          differences[difference.Key] = difference.Value;
        }

      }

      // the differences are calculated by the source (based on relative values) -> remove entries, which are equal in the aggregated notation
      foreach (string attributeName in differences.Keys.ToArray()) {

        string requestedValue;
        if (attributes.TryGetValue(attributeName, out requestedValue) && requestedValue != null) {

          bool isPathAttribute = (attributeName == AfsWellknownAttributeNames.Directory || attributeName == AfsWellknownAttributeNames.FileFullName);
          if (isPathAttribute && differences[attributeName] != null && string.Equals(NormalizePath(requestedValue), differences[attributeName], StringComparison.Ordinal)) {
            differences.Remove(attributeName);
          }

        }

      }

      return differences;
    }

    #endregion

    #region " Content-Access-Operations "

    public bool TryBeginCreateNewFile(Dictionary<string, string> attributeValues, string contentType, out string contentPushOtp, out string intendedFileKeyOnSuccess) {

      contentPushOtp = null;
      intendedFileKeyOnSuccess = null;

      if (attributeValues == null) {
        return false;
      }

      string aggregateKey;
      if (!attributeValues.TryGetValue(AfsWellknownAttributeNames.FileFullName, out aggregateKey) || string.IsNullOrWhiteSpace(aggregateKey)) {

        string directory;
        string fileName;
        attributeValues.TryGetValue(AfsWellknownAttributeNames.Directory, out directory);
        attributeValues.TryGetValue(AfsWellknownAttributeNames.FileName, out fileName);

        if (string.IsNullOrWhiteSpace(fileName)) {
          return false;
        }

        aggregateKey = CombinePath(NormalizePath(directory), fileName);
      }

      AfsAggregationMountpoint mountPoint;
      string sourceKey;
      if (!this.TryResolveFileKey(aggregateKey, out mountPoint, out sourceKey) || mountPoint.IsReadOnly) {
        return false;
      }

      string relativeKey = GetRelative(NormalizePath(aggregateKey), mountPoint.MountPoint);

      Dictionary<string, string> sourceAttributes = new Dictionary<string, string>(attributeValues);
      sourceAttributes.Remove(AfsWellknownAttributeNames.FileFullName);
      sourceAttributes[AfsWellknownAttributeNames.FileName] = GetName(relativeKey);

      if (mountPoint.IsHierarchical) {
        sourceAttributes[AfsWellknownAttributeNames.Directory] = GetParent(relativeKey);
      }
      else if (GetParent(relativeKey) != "/") {
        return false; // flat repositories are only containing files within the root of the mount-point
      }
      else {
        sourceAttributes.Remove(AfsWellknownAttributeNames.Directory);
      }

      if (mountPoint.SourceKeyAttributeName == AfsWellknownAttributeNames.FileFullName) {
        sourceAttributes[AfsWellknownAttributeNames.FileFullName] = relativeKey;
      }

      string sourceOtp;
      string sourceIntendedKey;
      if (!mountPoint.SourceRepository.TryBeginCreateNewFile(sourceAttributes, contentType, out sourceOtp, out sourceIntendedKey)) {
        return false;
      }

      contentPushOtp = this.EncodeOtp(mountPoint, sourceOtp);
      intendedFileKeyOnSuccess = this.ToAggregateKey(mountPoint, sourceIntendedKey);

      return true;
    }

    public bool TryBeginOverwriteFile(string fileKey, string contentType, out string contentPushOtp) {

      contentPushOtp = null;

      AfsAggregationMountpoint mountPoint;
      string sourceKey;
      if (!this.TryResolveFileKey(fileKey, out mountPoint, out sourceKey) || mountPoint.IsReadOnly) {
        return false;
      }

      string sourceOtp;
      if (!mountPoint.SourceRepository.TryBeginOverwriteFile(sourceKey, contentType, out sourceOtp)) {
        return false;
      }

      contentPushOtp = this.EncodeOtp(mountPoint, sourceOtp);

      return true;
    }

    public bool TryBeginAppendFileContent(string fileKey, out string contentPushOtp) {

      contentPushOtp = null;

      AfsAggregationMountpoint mountPoint;
      string sourceKey;
      if (!this.TryResolveFileKey(fileKey, out mountPoint, out sourceKey) || mountPoint.IsReadOnly) {
        return false;
      }

      string sourceOtp;
      if (!mountPoint.SourceRepository.TryBeginAppendFileContent(sourceKey, out sourceOtp)) {
        return false;
      }

      contentPushOtp = this.EncodeOtp(mountPoint, sourceOtp);

      return true;
    }

    public bool TryBeginPullFileContent(string fileKey, out string contentType, out long contentSizeBytes, out string contentPullOtp) {

      contentType = null;
      contentSizeBytes = 0;
      contentPullOtp = null;

      AfsAggregationMountpoint mountPoint;
      string sourceKey;
      if (!this.TryResolveFileKey(fileKey, out mountPoint, out sourceKey)) {
        return false;
      }

      string sourceOtp;
      if (!mountPoint.SourceRepository.TryBeginPullFileContent(sourceKey, out contentType, out contentSizeBytes, out sourceOtp)) {
        return false;
      }

      contentPullOtp = this.EncodeOtp(mountPoint, sourceOtp);

      return true;
    }

    public void ContentOperationComplete(string contentPushOrPullOtp) {

      AfsAggregationMountpoint mountPoint;
      string sourceOtp;
      if (!this.TryDecodeOtp(contentPushOrPullOtp, out mountPoint, out sourceOtp)) {
        return;
      }

      mountPoint.SourceRepository.ContentOperationComplete(sourceOtp);

    }

    public bool TryPushFileContent(ref string contentPushOtp, byte[] content, bool willContinuePush) {

      AfsAggregationMountpoint mountPoint;
      string sourceOtp;
      if (!this.TryDecodeOtp(contentPushOtp, out mountPoint, out sourceOtp)) {
        return false;
      }

      bool success = mountPoint.SourceRepository.TryPushFileContent(ref sourceOtp, content, willContinuePush);
      contentPushOtp = this.EncodeOtp(mountPoint, sourceOtp);

      return success;
    }

    public bool TryPullFileContent(ref string contentPullOtp, out byte[] content, bool willContinuePull, long byteOffset, long byteCount) {

      content = null;

      AfsAggregationMountpoint mountPoint;
      string sourceOtp;
      if (!this.TryDecodeOtp(contentPullOtp, out mountPoint, out sourceOtp)) {
        return false;
      }

      bool success = mountPoint.SourceRepository.TryPullFileContent(ref sourceOtp, out content, willContinuePull, byteOffset, byteCount);
      contentPullOtp = this.EncodeOtp(mountPoint, sourceOtp);

      return success;
    }

    /// <summary>
    /// The OTP of the aggregation is a composition of the mount-point index and the OTP of the source repository.
    /// </summary>
    private string EncodeOtp(AfsAggregationMountpoint mountPoint, string sourceOtp) {

      if (sourceOtp == null) {
        return null;
      }

      int index = Array.IndexOf(_MountPoints, mountPoint);

      return index.ToString() + _OtpSeparator + sourceOtp;
    }

    private bool TryDecodeOtp(string otp, out AfsAggregationMountpoint mountPoint, out string sourceOtp) {

      mountPoint = null;
      sourceOtp = null;

      if (string.IsNullOrWhiteSpace(otp)) {
        return false;
      }

      int separatorIndex = otp.IndexOf(_OtpSeparator, StringComparison.Ordinal);
      if (separatorIndex <= 0) {
        return false;
      }

      int index;
      if (!int.TryParse(otp.Substring(0, separatorIndex), out index) || index < 0 || index >= _MountPoints.Length) {
        return false;
      }

      mountPoint = _MountPoints[index];
      sourceOtp = otp.Substring(separatorIndex + _OtpSeparator.Length);

      return true;
    }

    #endregion

    public bool TryDeleteFile(string fileKey) {

      AfsAggregationMountpoint mountPoint;
      string sourceKey;
      if (!this.TryResolveFileKey(fileKey, out mountPoint, out sourceKey) || mountPoint.IsReadOnly) {
        return false;
      }

      return mountPoint.SourceRepository.TryDeleteFile(sourceKey);
    }

    public byte[] LoadThumnail(string fileKey, int sizePx, bool square) {

      AfsAggregationMountpoint mountPoint;
      string sourceKey;
      if (!this.TryResolveFileKey(fileKey, out mountPoint, out sourceKey)) {
        return null;
      }

      return mountPoint.SourceRepository.LoadThumnail(sourceKey, sizePx, square);
    }

    #region " ManagedValueRange "

    /// <summary>
    /// For the 'Directory' attribute, this returns the directory keys of the aggregated tree (incl. the
    /// virtual directories, which are present because of the mount-points). A filter like '/sub/*' returns
    /// only the direct children (non recursive). For other attributes the value ranges of all sources are merged.
    /// </summary>
    public string[] GetValueRange(string attributeName, string filter, out bool isReadOnly) {

      if (attributeName != AfsWellknownAttributeNames.Directory) {
        return this.GetMergedValueRange(attributeName, filter, out isReadOnly);
      }

      isReadOnly = !_MountPoints.Any((AfsAggregationMountpoint m) => !m.IsReadOnly);

      List<string> virtualDirectories = this.GetVirtualDirectories();
      HashSet<string> result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

      string parentPath;
      if (TryParseDirectChildFilter(filter, out parentPath)) {

        foreach (string virtualDirectory in virtualDirectories) {
          if (string.Equals(GetParent(virtualDirectory), parentPath, StringComparison.OrdinalIgnoreCase)) {
            result.Add(virtualDirectory);
          }
        }

        AfsAggregationMountpoint mountPoint = this.FindMountPoint(parentPath);
        if (mountPoint != null && this.IsAvailableAndHierarchical(mountPoint)) {

          string relativeParent = GetRelative(parentPath, mountPoint.MountPoint);
          string sourceFilter = relativeParent.TrimEnd('/') + "/*";

          this.AddSourceDirectories(mountPoint, sourceFilter, parentPath, result);
        }

        return result.ToArray();
      }

      foreach (string virtualDirectory in virtualDirectories) {
        result.Add(virtualDirectory);
      }
      foreach (AfsAggregationMountpoint mountPoint in this.GetAvailableMountPoints()) {
        if (mountPoint.IsHierarchical) {
          this.AddSourceDirectories(mountPoint, null, null, result);
        }
      }

      if (string.IsNullOrWhiteSpace(filter) || filter == "*" || filter == "**") {
        return result.ToArray();
      }

      Options options = new Options();
      options.NoCase = true;

      return Minimatcher.Filter(result, filter.Replace('\\', '/'), options).ToArray();
    }

    private bool IsAvailableAndHierarchical(AfsAggregationMountpoint mountPoint) {

      IAfsRepository sourceRepository;
      if (!mountPoint.TryGetSourceRepository(out sourceRepository)) {
        return false;
      }

      return mountPoint.IsHierarchical;
    }

    private void AddSourceDirectories(AfsAggregationMountpoint mountPoint, string sourceFilter, string requiredParentPath, HashSet<string> target) {

      bool sourceIsReadOnly;
      string[] sourceDirectories = mountPoint.SourceRepository.GetValueRange(AfsWellknownAttributeNames.Directory, sourceFilter, out sourceIsReadOnly);
      if (sourceDirectories == null) {
        return;
      }

      foreach (string sourceDirectory in sourceDirectories) {

        string aggregateDirectory = CombinePath(mountPoint.MountPoint, sourceDirectory);

        // directories, which are shadowed by a nested mount-point are owned by that one (and already present as virtual directory)
        if (!this.IsOwnedBy(aggregateDirectory, mountPoint)) {
          continue;
        }
        if (requiredParentPath != null && !string.Equals(GetParent(aggregateDirectory), requiredParentPath, StringComparison.OrdinalIgnoreCase)) {
          continue;
        }

        target.Add(aggregateDirectory);

      }

    }

    private string[] GetMergedValueRange(string attributeName, string filter, out bool isReadOnly) {

      isReadOnly = true;
      HashSet<string> result = new HashSet<string>(StringComparer.Ordinal);
      bool anySourceProvidedRange = false;

      foreach (AfsAggregationMountpoint mountPoint in this.GetAvailableMountPoints()) {

        if (!mountPoint.HasSourceAttribute(attributeName)) {
          continue;
        }

        bool sourceIsReadOnly;
        string[] values = mountPoint.SourceRepository.GetValueRange(attributeName, filter, out sourceIsReadOnly);
        if (values == null) {
          continue;
        }

        anySourceProvidedRange = true;
        foreach (string value in values) {
          result.Add(value);
        }

      }

      if (!anySourceProvidedRange) {
        return null;
      }

      return result.ToArray();
    }

    /// <summary>
    /// For the 'Directory' attribute, this creates a new directory within the responsible mount-point.
    /// </summary>
    public bool TryAddToValueRange(string attributeName, string valueToAdd) {

      AfsAggregationMountpoint mountPoint;
      string relativeDirectory;
      if (!this.TryResolveDirectoryForWrite(attributeName, valueToAdd, out mountPoint, out relativeDirectory)) {
        return false;
      }

      return mountPoint.SourceRepository.TryAddToValueRange(AfsWellknownAttributeNames.Directory, relativeDirectory);
    }

    /// <summary>
    /// For the 'Directory' attribute, this removes an (empty) directory within the responsible mount-point.
    /// Mount-points and virtual directories cannot be removed.
    /// </summary>
    public bool TryRemoveFromValueRange(string attributeName, string valueToRemove) {

      AfsAggregationMountpoint mountPoint;
      string relativeDirectory;
      if (!this.TryResolveDirectoryForWrite(attributeName, valueToRemove, out mountPoint, out relativeDirectory)) {
        return false;
      }

      return mountPoint.SourceRepository.TryRemoveFromValueRange(AfsWellknownAttributeNames.Directory, relativeDirectory);
    }

    private bool TryResolveDirectoryForWrite(string attributeName, string directory, out AfsAggregationMountpoint mountPoint, out string relativeDirectory) {

      mountPoint = null;
      relativeDirectory = null;

      if (attributeName != AfsWellknownAttributeNames.Directory || string.IsNullOrWhiteSpace(directory)) {
        return false;
      }

      string normalizedDirectory = NormalizePath(directory);
      if (this.GetVirtualDirectories().Contains(normalizedDirectory, StringComparer.OrdinalIgnoreCase)) {
        return false; // mount-points and their parents are not owned by any source
      }

      mountPoint = this.FindMountPoint(normalizedDirectory);
      if (mountPoint == null || mountPoint.IsReadOnly || !this.IsAvailableAndHierarchical(mountPoint)) {
        mountPoint = null;
        return false;
      }

      relativeDirectory = GetRelative(normalizedDirectory, mountPoint.MountPoint);

      return true;
    }

    #endregion

    #region " mount-point resolution "

    /// <summary>
    /// Resolves the (deepest) mount-point, which contains the given path, and the path relative to it ('/' = root of the mount-point).
    /// Returns false, if the path is not located within any mount-point (for example a purely virtual directory).
    /// The source repository is NOT created by this method.
    /// </summary>
    public bool TryResolveMountPoint(string path, out AfsAggregationMountpoint mountPoint, out string relativePath) {

      string normalizedPath = NormalizePath(path);

      mountPoint = this.FindMountPoint(normalizedPath);
      if (mountPoint == null) {
        relativePath = null;
        return false;
      }

      relativePath = GetRelative(normalizedPath, mountPoint.MountPoint);

      return true;
    }

    /// <summary>
    /// True, if the given path is the root or a parent of any mount-point path
    /// (= a directory, which is only present because of the mount-points).
    /// </summary>
    public bool IsVirtualDirectory(string path) {

      string normalizedPath = NormalizePath(path);
      if (normalizedPath == "/") {
        return true;
      }

      return _MountPoints.Any(
        (AfsAggregationMountpoint m) => m.MountPoint.StartsWith(normalizedPath + "/", StringComparison.OrdinalIgnoreCase)
      );

    }

    /// <summary>
    /// Resolves a key or directory of the aggregated tree to a local path, if the responsible source repository
    /// supports this (see 'IAfsLocalPathResolver'). Unavailable mount-points are returning false.
    /// </summary>
    public bool TryResolveLocalPath(string fileKeyOrDirectory, out string localPath) {

      localPath = null;

      AfsAggregationMountpoint mountPoint;
      string relativePath;
      if (!this.TryResolveMountPoint(fileKeyOrDirectory, out mountPoint, out relativePath)) {
        return false;
      }

      IAfsRepository sourceRepository;
      if (!mountPoint.TryGetSourceRepository(out sourceRepository)) {
        return false;
      }

      IAfsLocalPathResolver resolver = sourceRepository as IAfsLocalPathResolver;
      if (resolver == null) {
        return false;
      }

      return resolver.TryResolveLocalPath(relativePath, out localPath);
    }

    private IEnumerable<AfsAggregationMountpoint> GetAvailableMountPoints() {

      foreach (AfsAggregationMountpoint mountPoint in _MountPoints) {

        IAfsRepository sourceRepository;
        if (mountPoint.TryGetSourceRepository(out sourceRepository)) {
          yield return mountPoint;
        }

      }

    }

    /// <summary>
    /// Returns the (deepest) mount-point, which contains the given (normalized) path, or null.
    /// </summary>
    private AfsAggregationMountpoint FindMountPoint(string normalizedPath) {

      foreach (AfsAggregationMountpoint mountPoint in _MountPoints) {
        if (IsSameOrBelow(normalizedPath, mountPoint.MountPoint)) {
          return mountPoint;
        }
      }

      return null;
    }

    private bool IsOwnedBy(string aggregatePath, AfsAggregationMountpoint mountPoint) {
      return ReferenceEquals(this.FindMountPoint(NormalizePath(aggregatePath)), mountPoint);
    }

    /// <summary>
    /// Returns all mount-point paths and their parents (except the root).
    /// </summary>
    private List<string> GetVirtualDirectories() {

      HashSet<string> result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

      foreach (AfsAggregationMountpoint mountPoint in _MountPoints) {

        string path = mountPoint.MountPoint;
        while (path != "/") {
          result.Add(path);
          path = GetParent(path);
        }

      }

      return result.ToList();
    }

    private bool TryResolveFileKey(string aggregateKey, out AfsAggregationMountpoint mountPoint, out string sourceKey) {

      mountPoint = null;
      sourceKey = null;

      if (string.IsNullOrWhiteSpace(aggregateKey)) {
        return false;
      }

      string normalizedKey = NormalizePath(aggregateKey);
      if (normalizedKey == "/") {
        return false;
      }

      AfsAggregationMountpoint candidate = this.FindMountPoint(normalizedKey);
      if (candidate == null) {
        return false;
      }

      string relativeKey = GetRelative(normalizedKey, candidate.MountPoint);
      if (relativeKey == "/") {
        return false; // the mount-point itself is a directory and not a file
      }

      mountPoint = candidate;
      if (mountPoint.HasRootedKeys) {
        sourceKey = relativeKey;
      }
      else {
        sourceKey = relativeKey.Substring(1);
      }

      return true;
    }

    private string ToAggregateKey(AfsAggregationMountpoint mountPoint, string sourceKey) {

      if (sourceKey == null) {
        return null;
      }

      return CombinePath(mountPoint.MountPoint, sourceKey);
    }

    #endregion

    #region " path helpers "

    /// <summary>
    /// Normalizes a path to the form '/a/b' (root = '/'). Relative segments ('..') are rejected.
    /// </summary>
    internal static string NormalizePath(string path) {

      if (string.IsNullOrWhiteSpace(path)) {
        return "/";
      }

      string[] segments = path.Replace('\\', '/').Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
      StringBuilder builder = new StringBuilder();

      foreach (string segment in segments) {

        if (segment == ".") {
          continue;
        }
        if (segment == "..") {
          // protection against path traversal out of a mount-point
          throw new ArgumentException("Relative path segments ('..') are not allowed.");
        }

        builder.Append('/');
        builder.Append(segment);

      }

      if (builder.Length == 0) {
        return "/";
      }

      return builder.ToString();
    }

    private static string CombinePath(string basePath, string relativePath) {

      string normalizedRelativePath = NormalizePath(relativePath);
      if (normalizedRelativePath == "/") {
        return basePath;
      }
      if (basePath == "/") {
        return normalizedRelativePath;
      }

      return basePath + normalizedRelativePath;
    }

    private static bool IsSameOrBelow(string path, string basePath) {

      if (basePath == "/") {
        return true;
      }
      if (string.Equals(path, basePath, StringComparison.OrdinalIgnoreCase)) {
        return true;
      }

      return path.StartsWith(basePath + "/", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetRelative(string path, string basePath) {

      if (string.Equals(path, basePath, StringComparison.OrdinalIgnoreCase)) {
        return "/";
      }
      if (basePath == "/") {
        return path;
      }

      return path.Substring(basePath.Length);
    }

    private static string GetParent(string normalizedPath) {

      int lastSlashIndex = normalizedPath.LastIndexOf('/');
      if (lastSlashIndex <= 0) {
        return "/";
      }

      return normalizedPath.Substring(0, lastSlashIndex);
    }

    private static string GetName(string normalizedPath) {
      return normalizedPath.Substring(normalizedPath.LastIndexOf('/') + 1);
    }

    private static bool IsPattern(string value) {
      return (value.IndexOfAny(new char[] { '*', '?', '[', '{' }) >= 0);
    }

    /// <summary>
    /// Returns the (normalized) leading part of a glob pattern, which does not contain any wildcards.
    /// </summary>
    private static string GetLiteralPrefix(string pattern) {

      string[] segments = pattern.Replace('\\', '/').Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
      StringBuilder builder = new StringBuilder();

      foreach (string segment in segments) {

        if (IsPattern(segment) || segment == "." || segment == "..") {
          break;
        }

        builder.Append('/');
        builder.Append(segment);

      }

      if (builder.Length == 0) {
        return "/";
      }

      return builder.ToString();
    }

    private static bool TryParseDirectChildFilter(string filter, out string parentPath) {

      parentPath = null;

      if (string.IsNullOrWhiteSpace(filter) || !filter.EndsWith("/*")) {
        return false;
      }

      string parent = filter.Substring(0, filter.Length - 2);
      if (IsPattern(parent)) {
        return false;
      }

      parentPath = NormalizePath(parent);

      return true;
    }

    #endregion

  }

}
