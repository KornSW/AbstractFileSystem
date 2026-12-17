namespace System.IO.Abstraction.Git {

  /// <summary>
  /// A (non delta) Git object with its id.
  /// </summary>
  internal class AfsGitObject {

    private string _Id;
    private AfsGitObjectType _Type;
    private byte[] _Data;

    public AfsGitObject(AfsGitObjectType type, byte[] data) {

      if (data == null) {
        throw new ArgumentNullException(nameof(data));
      }

      _Type = type;
      _Data = data;
      _Id = AfsGitHash.ComputeObjectId(type, data);
    }

    /// <summary>
    /// The object id (40 lower case hex chars).
    /// </summary>
    public string Id {
      get {
        return _Id;
      }
    }

    public AfsGitObjectType Type {
      get {
        return _Type;
      }
    }

    /// <summary>
    /// The raw (uncompressed) object content (without the 'type size\0' header).
    /// </summary>
    public byte[] Data {
      get {
        return _Data;
      }
    }

  }

}
