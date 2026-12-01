using System.Collections.Generic;

namespace System.IO.Abstraction.Explorer {

  /// <summary>
  /// Helpers for the chunked (OTP based) content access of IAfsRepository.
  /// </summary>
  public static class AfsContentTransfer {

    /// <summary>
    /// Size of the blocks, which are transferred per call.
    /// </summary>
    public const int ChunkSize = 1024 * 1024;

    /// <summary>
    /// Reads the whole content of a file into the given target stream.
    /// </summary>
    public static void ReadFileToStream(IAfsRepository repository, string fileKey, Stream target) {

      string contentType;
      long contentSizeBytes;
      string pullOtp;

      if (!repository.TryBeginPullFileContent(fileKey, out contentType, out contentSizeBytes, out pullOtp)) {
        throw new IOException("The file could not be opened for reading.");
      }

      long offset = 0;
      try {

        while (true) {

          long remaining = contentSizeBytes - offset;
          long count = Math.Max(0, Math.Min(ChunkSize, remaining));
          bool willContinue = (remaining - count) > 0;

          byte[] content;
          if (!repository.TryPullFileContent(ref pullOtp, out content, willContinue, offset, count)) {
            pullOtp = null;
            throw new IOException("The file content could not be read.");
          }

          if (!willContinue) {
            pullOtp = null;
          }

          if (content == null || content.Length == 0) {
            break;
          }

          target.Write(content, 0, content.Length);
          offset += content.Length;

          if (!willContinue) {
            break;
          }

        }

      }
      finally {

        if (pullOtp != null) {
          repository.ContentOperationComplete(pullOtp);
        }

      }

    }

    /// <summary>
    /// Pushes the whole content of the given source stream (using an already opened push operation).
    /// </summary>
    public static long WriteStreamToFile(IAfsRepository repository, string pushOtp, Stream source) {

      long totalBytes = 0;
      byte[] currentChunk = ReadChunk(source);

      try {

        while (true) {

          byte[] nextChunk = new byte[0];
          if (currentChunk.Length > 0) {
            nextChunk = ReadChunk(source);
          }
          bool willContinue = (nextChunk.Length > 0);

          if (!repository.TryPushFileContent(ref pushOtp, currentChunk, willContinue)) {
            pushOtp = null;
            throw new IOException("The file content could not be written.");
          }

          totalBytes += currentChunk.Length;

          if (!willContinue) {
            pushOtp = null;
            break;
          }

          currentChunk = nextChunk;

        }

      }
      finally {

        if (pushOtp != null) {
          repository.ContentOperationComplete(pushOtp);
        }

      }

      return totalBytes;
    }

    /// <summary>
    /// Copies the content of a file into a NEW file (also across different repositories).
    /// </summary>
    public static void CopyFile(
      IAfsRepository sourceRepository, string sourceFileKey,
      IAfsRepository targetRepository, Dictionary<string, string> creationAttributes
    ) {

      string contentType;
      long contentSizeBytes;
      string pullOtp;

      if (!sourceRepository.TryBeginPullFileContent(sourceFileKey, out contentType, out contentSizeBytes, out pullOtp)) {
        throw new IOException("The source file could not be opened for reading.");
      }

      string pushOtp = null;
      long offset = 0;

      try {

        string intendedFileKey;
        if (!targetRepository.TryBeginCreateNewFile(creationAttributes, contentType, out pushOtp, out intendedFileKey)) {
          pushOtp = null;
          throw new IOException("The target file could not be created.");
        }

        while (true) {

          long remaining = contentSizeBytes - offset;
          long count = Math.Max(0, Math.Min(ChunkSize, remaining));
          bool willContinue = (remaining - count) > 0;

          byte[] content;
          if (!sourceRepository.TryPullFileContent(ref pullOtp, out content, willContinue, offset, count)) {
            pullOtp = null;
            throw new IOException("The source file content could not be read.");
          }

          if (!willContinue) {
            pullOtp = null;
          }

          if (content == null) {
            content = new byte[0];
          }

          // the source delivers less than announced -> finish the target file
          if (willContinue && content.Length == 0) {
            willContinue = false;
          }

          if (!targetRepository.TryPushFileContent(ref pushOtp, content, willContinue)) {
            pushOtp = null;
            throw new IOException("The target file content could not be written.");
          }

          if (!willContinue) {
            pushOtp = null;
            break;
          }

          offset += content.Length;

        }

      }
      finally {

        if (pullOtp != null) {
          sourceRepository.ContentOperationComplete(pullOtp);
        }
        if (pushOtp != null) {
          targetRepository.ContentOperationComplete(pushOtp);
        }

      }

    }

    private static byte[] ReadChunk(Stream source) {

      byte[] buffer = new byte[ChunkSize];
      int totalRead = 0;

      while (totalRead < ChunkSize) {

        int read = source.Read(buffer, totalRead, ChunkSize - totalRead);
        if (read <= 0) {
          break;
        }
        totalRead += read;

      }

      if (totalRead < ChunkSize) {
        Array.Resize(ref buffer, totalRead);
      }

      return buffer;
    }

  }

}
