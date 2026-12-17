using System.Collections.Generic;
using System.Linq;

namespace System.IO.Abstraction.Git {

  /// <summary>
  /// The result of a service discovery ('info/refs'): protocol version, capabilities and (protocol v0 only) refs.
  /// </summary>
  internal class AfsGitServiceInfo {

    private int _ProtocolVersion;
    private Dictionary<string, string> _Capabilities = new Dictionary<string, string>(StringComparer.Ordinal);
    private List<AfsGitRef> _Refs = new List<AfsGitRef>();

    public AfsGitServiceInfo(int protocolVersion) {
      _ProtocolVersion = protocolVersion;
    }

    /// <summary>
    /// 2 or 0 (protocol version 1 is handled like 0).
    /// </summary>
    public int ProtocolVersion {
      get {
        return _ProtocolVersion;
      }
    }

    /// <summary>
    /// Capabilities by name (the value is an empty string for flags).
    /// For protocol v0 the 'symref' capability is resolved into the 'SymrefTarget' of the HEAD ref.
    /// </summary>
    public Dictionary<string, string> Capabilities {
      get {
        return _Capabilities;
      }
    }

    /// <summary>
    /// The advertised refs (protocol v0 only - for v2 refs are requested via 'ls-refs').
    /// </summary>
    public List<AfsGitRef> Refs {
      get {
        return _Refs;
      }
    }

    public bool HasCapability(string name) {
      return _Capabilities.ContainsKey(name);
    }

    public string GetCapabilityValue(string name) {

      string value;
      if (_Capabilities.TryGetValue(name, out value)) {
        return value;
      }

      return null;
    }

    /// <summary>
    /// Returns true, if a fetch feature (like 'shallow' or 'filter') is supported.
    /// For v2 this is evaluated from the value of the 'fetch' capability, for v0 from the capability list.
    /// </summary>
    public bool SupportsFetchFeature(string feature) {

      if (_ProtocolVersion == 2) {

        string fetchFeatures = this.GetCapabilityValue("fetch");
        if (fetchFeatures == null) {
          return false;
        }

        return fetchFeatures.Split(' ').Contains(feature);
      }

      return this.HasCapability(feature);
    }

  }

}
