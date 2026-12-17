namespace System.IO.Abstraction.Git {

  /// <summary>
  /// A session on top of the (shared) remote branch state. Git over HTTP is stateless, so sessions are lightweight.
  /// Every write operation results in exactly one commit.
  /// </summary>
  internal class AfsGitFileSession : IAfsRemoteFileSession {

    private AfsGitRemoteBranch _Branch;

    public AfsGitFileSession(AfsGitRemoteBranch branch) {
      _Branch = branch;
    }

    public bool IsConnected {
      get {
        return true;
      }
    }

    public AfsRemoteEntry[] ListDirectory(string path) {
      return _Branch.ListDirectory(path);
    }

    public Stream OpenRead(string path, long offset) {

      byte[] content = _Branch.ReadFile(path);

      MemoryStream stream = new MemoryStream(content, false);
      stream.Position = Math.Min(offset, content.Length);

      return stream;
    }

    public void Upload(Stream content, string path, bool append) {

      byte[] newContent;
      using (MemoryStream buffer = new MemoryStream()) {
        content.CopyTo(buffer);
        newContent = buffer.ToArray();
      }

      if (append) {

        _Branch.Commit("Append to", path, (AfsGitTreeBuilder builder) => {

          byte[] existingContent = new byte[0];
          AfsGitTreeEntry existingFile = builder.GetFile(path);
          if (existingFile != null) {
            existingContent = _Branch.ReadBlob(existingFile.ObjectId);
          }

          byte[] combined = new byte[existingContent.Length + newContent.Length];
          Buffer.BlockCopy(existingContent, 0, combined, 0, existingContent.Length);
          Buffer.BlockCopy(newContent, 0, combined, existingContent.Length, newContent.Length);

          builder.SetFile(path, combined);
        });

      } else {
        _Branch.Commit("Upload", path, (AfsGitTreeBuilder builder) => builder.SetFile(path, newContent));
      }

    }

    public void CreateDirectory(string path) {
      _Branch.Commit("Create directory", path, (AfsGitTreeBuilder builder) => builder.CreateDirectory(path));
    }

    public void DeleteFile(string path) {
      _Branch.Commit("Delete", path, (AfsGitTreeBuilder builder) => builder.DeleteFile(path));
    }

    public void DeleteDirectory(string path) {
      _Branch.Commit("Delete directory", path, (AfsGitTreeBuilder builder) => builder.DeleteDirectory(path));
    }

    public void Rename(string fromPath, string toPath) {
      _Branch.Commit("Move", fromPath + "' to '" + toPath.TrimStart('/'), (AfsGitTreeBuilder builder) => builder.MoveFile(fromPath, toPath));
    }

    public string DescribeServer() {
      return _Branch.Describe();
    }

    public void Dispose() {
      // the branch state is owned by the connector
    }

  }

}
