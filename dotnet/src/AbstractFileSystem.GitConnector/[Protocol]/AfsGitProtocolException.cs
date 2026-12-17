namespace System.IO.Abstraction.Git {

  /// <summary>
  /// Thrown, if the server response violates the Git protocol or if the server reports an error.
  /// </summary>
  public class AfsGitProtocolException : IOException {

    public AfsGitProtocolException(string message) : base(message) {
    }

    public AfsGitProtocolException(string message, Exception innerException) : base(message, innerException) {
    }

  }

}
