using System;
using System.Collections.Generic;

namespace System.IO.Abstraction {

  /// <summary>
  /// One in-memory cached metadata result of the 'AfsCachingPipe' (listings, searches, attributes, value ranges, ...).
  /// </summary>
  internal class AfsCacheMetadataEntry {

    private object _Value;
    private DateTime _ExpiresUtc;
    private HashSet<string> _LoadedAttributeNames;

    /// <summary>
    /// Creates a new entry.
    /// </summary>
    /// <param name="value">The cached result (can be null).</param>
    /// <param name="expiresUtc">The point in time, when the entry becomes invalid.</param>
    /// <param name="loadedAttributeNames">Only for file attributes: the names of the attributes, which have been requested.</param>
    public AfsCacheMetadataEntry(object value, DateTime expiresUtc, HashSet<string> loadedAttributeNames) {
      _Value = value;
      _ExpiresUtc = expiresUtc;
      _LoadedAttributeNames = loadedAttributeNames;
    }

    public object Value {
      get {
        return _Value;
      }
    }

    public DateTime ExpiresUtc {
      get {
        return _ExpiresUtc;
      }
    }

    /// <summary>
    /// Only for file attributes (otherwise null): the attribute names, which have been requested from the inner repository.
    /// </summary>
    public HashSet<string> LoadedAttributeNames {
      get {
        return _LoadedAttributeNames;
      }
    }

    public bool IsExpired(DateTime utcNow) {
      return (_ExpiresUtc <= utcNow);
    }

  }

}
