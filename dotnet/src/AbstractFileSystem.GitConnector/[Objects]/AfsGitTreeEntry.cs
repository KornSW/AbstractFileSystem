namespace System.IO.Abstraction.Git {

  /// <summary>
  /// An entry of a Git tree object.
  /// </summary>
  internal class AfsGitTreeEntry {

    public const string ModeDirectory = "40000";
    public const string ModeFile = "100644";
    public const string ModeExecutable = "100755";
    public const string ModeSymlink = "120000";
    public const string ModeSubmodule = "160000";

    private string _Mode;
    private string _Name;
    private string _ObjectId;

    public AfsGitTreeEntry(string mode, string name, string objectId) {
      _Mode = mode;
      _Name = name;
      _ObjectId = objectId;
    }

    /// <summary>
    /// The octal mode as written within the tree object (e.g. '100644' or '40000').
    /// </summary>
    public string Mode {
      get {
        return _Mode;
      }
    }

    public string Name {
      get {
        return _Name;
      }
    }

    public string ObjectId {
      get {
        return _ObjectId;
      }
    }

    public bool IsDirectory {
      get {
        return (_Mode == ModeDirectory);
      }
    }

    /// <summary>
    /// True for regular/executable files and symlinks (which are exposed as files containing the link target).
    /// </summary>
    public bool IsFile {
      get {
        return (_Mode == ModeFile || _Mode == ModeExecutable || _Mode == ModeSymlink || _Mode == "100664");
      }
    }

    public bool IsSubmodule {
      get {
        return (_Mode == ModeSubmodule);
      }
    }

  }

}
