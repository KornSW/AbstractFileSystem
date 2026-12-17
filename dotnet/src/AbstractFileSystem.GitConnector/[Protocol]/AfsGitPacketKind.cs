namespace System.IO.Abstraction.Git {

  /// <summary>
  /// The kind of a pkt-line.
  /// </summary>
  internal enum AfsGitPacketKind {

    Data = 0,

    /// <summary>
    /// '0000'
    /// </summary>
    Flush = 1,

    /// <summary>
    /// '0001' (protocol v2 only)
    /// </summary>
    Delimiter = 2,

    /// <summary>
    /// '0002' (protocol v2 only)
    /// </summary>
    ResponseEnd = 3,

    /// <summary>
    /// No more data available.
    /// </summary>
    EndOfStream = 4

  }
}
