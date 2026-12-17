using System.Globalization;
using System.Text;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// Writes pkt-lines.
  /// </summary>
  internal static class AfsGitPktLineWriter {

    private const int _MaxPayload = 65516;

    public static void WriteText(Stream target, string text) {
      WriteData(target, Encoding.UTF8.GetBytes(text));
    }

    public static void WriteData(Stream target, byte[] payload) {

      if (payload.Length > _MaxPayload) {
        throw new ArgumentException("The pkt-line payload is too large.", nameof(payload));
      }

      byte[] header = Encoding.ASCII.GetBytes((payload.Length + 4).ToString("x4", CultureInfo.InvariantCulture));
      target.Write(header, 0, 4);
      target.Write(payload, 0, payload.Length);
    }

    public static void WriteFlush(Stream target) {
      target.Write(new byte[] { (byte)'0', (byte)'0', (byte)'0', (byte)'0' }, 0, 4);
    }

    public static void WriteDelimiter(Stream target) {
      target.Write(new byte[] { (byte)'0', (byte)'0', (byte)'0', (byte)'1' }, 0, 4);
    }

  }

}
