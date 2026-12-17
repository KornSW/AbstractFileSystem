namespace System.IO.Abstraction.Git {

  /// <summary>
  /// The Git object types (the numeric values are the type ids used within pack files).
  /// </summary>
  internal enum AfsGitObjectType {

    Commit = 1,

    Tree = 2,

    Blob = 3,

    Tag = 4,

    OfsDelta = 6,

    RefDelta = 7

  }

}
