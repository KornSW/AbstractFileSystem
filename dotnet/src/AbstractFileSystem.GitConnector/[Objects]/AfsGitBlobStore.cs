using System.Collections.Generic;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// A thread safe store for blob contents: pinned blobs (which are never evicted, used when the server does not
  /// support fetching single blobs) and a size limited LRU cache. Additionally all known blob sizes are kept.
  /// </summary>
  internal class AfsGitBlobStore {

    private object _SyncRoot = new object();
    private long _MaxCacheBytes;
    private long _CachedBytes = 0;
    private Dictionary<string, byte[]> _PinnedBlobs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
    private Dictionary<string, LinkedListNode<KeyValuePair<string, byte[]>>> _CachedBlobs = (
      new Dictionary<string, LinkedListNode<KeyValuePair<string, byte[]>>>(StringComparer.Ordinal)
    );
    private LinkedList<KeyValuePair<string, byte[]>> _UsageOrder = new LinkedList<KeyValuePair<string, byte[]>>();
    private Dictionary<string, long> _KnownSizes = new Dictionary<string, long>(StringComparer.Ordinal);

    public AfsGitBlobStore(long maxCacheBytes) {
      _MaxCacheBytes = maxCacheBytes;
    }

    /// <summary>
    /// Adds a blob (pinned blobs are never evicted).
    /// </summary>
    public void Add(string id, byte[] data, bool pin) {

      lock (_SyncRoot) {

        _KnownSizes[id] = data.Length;

        if (pin) {
          _PinnedBlobs[id] = data;
          return;
        }

        if (_PinnedBlobs.ContainsKey(id) || _CachedBlobs.ContainsKey(id) || data.Length > _MaxCacheBytes) {
          return;
        }

        LinkedListNode<KeyValuePair<string, byte[]>> node = _UsageOrder.AddFirst(new KeyValuePair<string, byte[]>(id, data));
        _CachedBlobs[id] = node;
        _CachedBytes += data.Length;

        while (_CachedBytes > _MaxCacheBytes && _UsageOrder.Last != null) {
          LinkedListNode<KeyValuePair<string, byte[]>> oldest = _UsageOrder.Last;
          _UsageOrder.RemoveLast();
          _CachedBlobs.Remove(oldest.Value.Key);
          _CachedBytes -= oldest.Value.Value.Length;
        }

      }

    }

    /// <summary>
    /// Replaces all pinned blobs (used when a new complete snapshot was loaded).
    /// </summary>
    public void ReplacePinned(IEnumerable<AfsGitObject> blobs) {

      lock (_SyncRoot) {

        _PinnedBlobs.Clear();
        foreach (AfsGitObject blob in blobs) {
          _PinnedBlobs[blob.Id] = blob.Data;
          _KnownSizes[blob.Id] = blob.Data.Length;
        }

      }

    }

    public bool TryGet(string id, out byte[] data) {

      lock (_SyncRoot) {

        if (_PinnedBlobs.TryGetValue(id, out data)) {
          return true;
        }

        LinkedListNode<KeyValuePair<string, byte[]>> node;
        if (_CachedBlobs.TryGetValue(id, out node)) {
          _UsageOrder.Remove(node);
          _UsageOrder.AddFirst(node);
          data = node.Value.Value;
          return true;
        }

      }

      data = null;
      return false;
    }

    /// <summary>
    /// Returns the size of a blob or -1, if it was never loaded.
    /// </summary>
    public long GetKnownSize(string id) {

      lock (_SyncRoot) {

        long size;
        if (_KnownSizes.TryGetValue(id, out size)) {
          return size;
        }

      }

      return -1;
    }

    /// <summary>
    /// Returns a blob as object (used to resolve deltas against known objects) or null.
    /// </summary>
    public AfsGitObject Lookup(string id) {

      byte[] data;
      if (this.TryGet(id, out data)) {
        return new AfsGitObject(AfsGitObjectType.Blob, data);
      }

      return null;
    }

  }

}
