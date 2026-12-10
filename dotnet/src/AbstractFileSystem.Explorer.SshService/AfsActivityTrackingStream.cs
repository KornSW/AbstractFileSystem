namespace System.IO.Abstraction.Explorer.SshService {

  /// <summary>
  /// Wraps a channel stream and reports each read/write (used for the idle timeout).
  /// </summary>
  public class AfsActivityTrackingStream : Stream {

    private Stream _Inner;
    private Action _OnActivity;

    public AfsActivityTrackingStream(Stream inner, Action onActivity) {
      _Inner = inner;
      _OnActivity = onActivity;
    }

    public override bool CanRead {
      get {
        return _Inner.CanRead;
      }
    }

    public override bool CanSeek {
      get {
        return false;
      }
    }

    public override bool CanWrite {
      get {
        return _Inner.CanWrite;
      }
    }

    public override long Length {
      get {
        throw new NotSupportedException();
      }
    }

    public override long Position {
      get {
        throw new NotSupportedException();
      }
      set {
        throw new NotSupportedException();
      }
    }

    public override void Flush() {
      _Inner.Flush();
    }

    public override int Read(byte[] buffer, int offset, int count) {

      int read = _Inner.Read(buffer, offset, count);
      _OnActivity.Invoke();

      return read;
    }

    public override void Write(byte[] buffer, int offset, int count) {

      _Inner.Write(buffer, offset, count);
      _OnActivity.Invoke();

    }

    public override long Seek(long offset, SeekOrigin origin) {
      throw new NotSupportedException();
    }

    public override void SetLength(long value) {
      throw new NotSupportedException();
    }

    protected override void Dispose(bool disposing) {

      if (disposing) {
        _Inner.Dispose();
      }

      base.Dispose(disposing);

    }

  }

}
