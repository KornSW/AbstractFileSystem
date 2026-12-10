using Microsoft.DevTunnels.Ssh.IO;
using Microsoft.DevTunnels.Ssh.Messages;
using System.Text;

namespace System.IO.Abstraction.Explorer.SshService {

  /// <summary>
  /// The 'subsystem' channel request (RFC 4254 6.5), which is not modeled by the SSH transport library.
  /// </summary>
  public class AfsSubsystemRequestMessage : ChannelRequestMessage {

    private string _SubsystemName = string.Empty;

    public string SubsystemName {
      get {
        return _SubsystemName;
      }
      set {
        _SubsystemName = value;
      }
    }

    /// <summary>
    /// Reads the subsystem name after the common channel request fields.
    /// </summary>
    protected override void OnRead(ref SshDataReader reader) {

      base.OnRead(ref reader);
      _SubsystemName = reader.ReadString(Encoding.UTF8);

    }

    /// <summary>
    /// Writes the subsystem name after the common channel request fields.
    /// </summary>
    protected override void OnWrite(ref SshDataWriter writer) {

      base.OnWrite(ref writer);
      writer.Write(_SubsystemName, Encoding.UTF8);

    }

  }

}
