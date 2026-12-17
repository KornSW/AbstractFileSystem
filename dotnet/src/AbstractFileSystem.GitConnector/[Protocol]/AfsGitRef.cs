namespace System.IO.Abstraction.Git {

  /// <summary>
  /// A reference (branch, tag or HEAD) as announced by the server.
  /// </summary>
  internal class AfsGitRef {

    private string _Name;
    private string _ObjectId;
    private string _SymrefTarget;

    public AfsGitRef(string name, string objectId, string symrefTarget) {
      _Name = name;
      _ObjectId = objectId;
      _SymrefTarget = symrefTarget;
    }

    /// <summary>
    /// The full name (e.g. 'refs/heads/main' or 'HEAD').
    /// </summary>
    public string Name {
      get {
        return _Name;
      }
    }

    /// <summary>
    /// The id of the referenced object or null for unborn refs.
    /// </summary>
    public string ObjectId {
      get {
        return _ObjectId;
      }
    }

    /// <summary>
    /// For symbolic refs (like 'HEAD') the name of the target ref, otherwise null.
    /// </summary>
    public string SymrefTarget {
      get {
        return _SymrefTarget;
      }
    }

  }

}
