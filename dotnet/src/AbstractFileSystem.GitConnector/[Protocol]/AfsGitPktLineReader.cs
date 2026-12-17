using System.Globalization;
using System.Text;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// Reads pkt-lines from a (completely buffered) response.
  /// </summary>
  internal class AfsGitPktLineReader {

    private byte[] _Buffer;
    private int _Position;
    private int _End;

    private AfsGitPacketKind _Kind = AfsGitPacketKind.EndOfStream;
    private int _PayloadOffset = 0;
    private int _PayloadLength = 0;

    public AfsGitPktLineReader(byte[] buffer) : this(buffer, 0, buffer.Length) {
    }

    public AfsGitPktLineReader(byte[] buffer, int offset, int length) {
      _Buffer = buffer;
      _Position = offset;
      _End = offset + length;
    }

    public AfsGitPacketKind Kind {
      get {
        return _Kind;
      }
    }

    public byte[] Buffer {
      get {
        return _Buffer;
      }
    }

    public int PayloadOffset {
      get {
        return _PayloadOffset;
      }
    }

    public int PayloadLength {
      get {
        return _PayloadLength;
      }
    }

    /// <summary>
    /// Reads the next packet. Returns false at the end of the data.
    /// </summary>
    public bool Read() {

      _PayloadOffset = 0;
      _PayloadLength = 0;

      if (_Position >= _End) {
        _Kind = AfsGitPacketKind.EndOfStream;
        return false;
      }

      if (_Position + 4 > _End) {
        throw new AfsGitProtocolException("Invalid pkt-line (truncated length).");
      }

      string lengthHex = Encoding.ASCII.GetString(_Buffer, _Position, 4);
      int length;
      if (!int.TryParse(lengthHex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out length)) {
        throw new AfsGitProtocolException("Invalid pkt-line length '" + lengthHex + "'.");
      }

      _Position += 4;

      if (length == 0) {
        _Kind = AfsGitPacketKind.Flush;
        return true;
      }

      if (length == 1) {
        _Kind = AfsGitPacketKind.Delimiter;
        return true;
      }

      if (length == 2) {
        _Kind = AfsGitPacketKind.ResponseEnd;
        return true;
      }

      if (length < 4 || _Position + length - 4 > _End) {
        throw new AfsGitProtocolException("Invalid pkt-line (bad length).");
      }

      _Kind = AfsGitPacketKind.Data;
      _PayloadOffset = _Position;
      _PayloadLength = length - 4;
      _Position += _PayloadLength;

      return true;
    }

    /// <summary>
    /// Returns the payload as text (without a trailing line feed).
    /// Throws an exception, if the server sent an error line ('ERR ...').
    /// </summary>
    public string GetText() {

      string text = Encoding.UTF8.GetString(_Buffer, _PayloadOffset, _PayloadLength);
      if (text.EndsWith("\n", StringComparison.Ordinal)) {
        text = text.Substring(0, text.Length - 1);
      }

      if (text.StartsWith("ERR ", StringComparison.Ordinal)) {
        throw new AfsGitProtocolException("The Git server reported an error: " + text.Substring(4));
      }

      return text;
    }

  }

}
