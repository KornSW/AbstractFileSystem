using System.Collections.Generic;

namespace System.IO.Abstraction {

  /// <summary>
  /// An entry of a remote directory listing.
  /// </summary>
  public class AfsRemoteEntry {

    private string _Name = string.Empty;
    private bool _IsDirectory = false;
    private long _Size = 0;
    private DateTime _LastWriteUtc = DateTime.MinValue;
    private DateTime _CreatedUtc = DateTime.MinValue;

    public string Name {
      get {
        return _Name;
      }
      set {
        _Name = value;
      }
    }

    public bool IsDirectory {
      get {
        return _IsDirectory;
      }
      set {
        _IsDirectory = value;
      }
    }

    /// <summary>
    /// The content size in bytes (-1 = unknown; see 'AfsRemoteRepositoryBase.ResolveContentSize').
    /// </summary>
    public long Size {
      get {
        return _Size;
      }
      set {
        _Size = value;
      }
    }

    /// <summary>
    /// DateTime.MinValue = unknown.
    /// </summary>
    public DateTime LastWriteUtc {
      get {
        return _LastWriteUtc;
      }
      set {
        _LastWriteUtc = value;
      }
    }

    /// <summary>
    /// DateTime.MinValue = unknown (most FTP/SFTP servers do not provide a creation time).
    /// </summary>
    public DateTime CreatedUtc {
      get {
        return _CreatedUtc;
      }
      set {
        _CreatedUtc = value;
      }
    }

  }

  /// <summary>
  /// A connected session to a remote file server (e.g. FTP/FTPS, SFTP or Git). All paths are absolute server paths ('/a/b').
  /// Sessions are NOT thread safe - they are leased exclusively from an 'AfsRemoteSessionPool'.
  /// </summary>
  public interface IAfsRemoteFileSession : IDisposable {

    /// <summary>
    /// False, if the underlying connection was lost (the pool discards such sessions).
    /// </summary>
    bool IsConnected { get; }

    /// <summary>
    /// Returns the entries of a directory (without '.' and '..'), or null if the directory does not exist.
    /// </summary>
    AfsRemoteEntry[] ListDirectory(string path);

    /// <summary>
    /// Opens a read stream starting at the given offset. The stream must be disposed before the session is used again.
    /// </summary>
    Stream OpenRead(string path, long offset);

    /// <summary>
    /// Uploads the content (overwrites the file or appends to it).
    /// </summary>
    void Upload(Stream content, string path, bool append);

    void CreateDirectory(string path);

    void DeleteFile(string path);

    /// <summary>
    /// Deletes an EMPTY directory.
    /// </summary>
    void DeleteDirectory(string path);

    void Rename(string fromPath, string toPath);

    /// <summary>
    /// Returns a short (human readable) description of the server/session (for connection tests).
    /// </summary>
    string DescribeServer();

  }

  /// <summary>
  /// Thrown, if the remote server cannot be reached or the session could not be established
  /// (in contrast to 'normal' failures like missing files).
  /// </summary>
  public class AfsRemoteConnectionException : IOException {

    public AfsRemoteConnectionException(string message, Exception innerException) : base(message, innerException) {
    }

  }

}
