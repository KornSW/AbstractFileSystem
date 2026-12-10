using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace System.IO.Abstraction.Explorer.Security {

  /// <summary>
  /// Resolves host names (for example DynDNS names) to IP addresses.
  /// </summary>
  public interface IAfsHostNameResolver {

    /// <summary>
    /// Returns the current addresses of the given host name (an empty array, if it cannot be resolved).
    /// </summary>
    IPAddress[] Resolve(string hostName);

  }

  /// <summary>
  /// Default resolver based on the system DNS, with a short cache (DynDNS names are changing their address).
  /// </summary>
  public class AfsDnsHostNameResolver : IAfsHostNameResolver {

    private class CacheEntry {

      private IPAddress[] _Addresses;
      private DateTime _ExpiresUtc;

      public CacheEntry(IPAddress[] addresses, DateTime expiresUtc) {
        _Addresses = addresses;
        _ExpiresUtc = expiresUtc;
      }

      public IPAddress[] Addresses {
        get {
          return _Addresses;
        }
      }

      public DateTime ExpiresUtc {
        get {
          return _ExpiresUtc;
        }
      }

    }

    private TimeSpan _CacheDuration;
    private Dictionary<string, CacheEntry> _Cache = new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
    private object _SyncRoot = new object();

    /// <summary>
    /// Creates the resolver with a cache duration of 60 seconds.
    /// </summary>
    public AfsDnsHostNameResolver() : this(TimeSpan.FromSeconds(60)) {
    }

    /// <summary>
    /// Creates the resolver.
    /// </summary>
    public AfsDnsHostNameResolver(TimeSpan cacheDuration) {
      _CacheDuration = cacheDuration;
    }

    /// <summary>
    /// Resolves the host name (cached).
    /// </summary>
    public IPAddress[] Resolve(string hostName) {

      DateTime now = DateTime.UtcNow;

      lock (_SyncRoot) {

        CacheEntry cached;
        if (_Cache.TryGetValue(hostName, out cached) && cached.ExpiresUtc > now) {
          return cached.Addresses;
        }

      }

      IPAddress[] addresses;
      try {
        addresses = Dns.GetHostAddresses(hostName);
      }
      catch (SocketException) {
        // unresolvable names are simply not matching (fail closed)
        addresses = new IPAddress[0];
      }

      lock (_SyncRoot) {
        _Cache[hostName] = new CacheEntry(addresses, now.Add(_CacheDuration));
      }

      return addresses;
    }

  }

  /// <summary>
  /// IP allowlist for internet-facing endpoints (WebService and SshService).
  /// Syntax: semicolon separated entries - single addresses ('203.0.113.7', '::1'), CIDR ranges ('10.0.0.0/8'),
  /// address ranges ('192.168.1.10-192.168.1.50') and host names ('office.example-dyndns.org', resolved shortly
  /// before matching). An empty list allows every client.
  /// </summary>
  public class AfsClientAllowList {

    private enum EntryKind {
      Range,
      HostName
    }

    private class Entry {

      private EntryKind _Kind;
      private byte[] _Lower;
      private byte[] _Upper;
      private string _HostName;

      public Entry(EntryKind kind, byte[] lower, byte[] upper, string hostName) {
        _Kind = kind;
        _Lower = lower;
        _Upper = upper;
        _HostName = hostName;
      }

      public EntryKind Kind {
        get {
          return _Kind;
        }
      }

      public byte[] Lower {
        get {
          return _Lower;
        }
      }

      public byte[] Upper {
        get {
          return _Upper;
        }
      }

      public string HostName {
        get {
          return _HostName;
        }
      }

    }

    private Entry[] _Entries;
    private IAfsHostNameResolver _Resolver;
    private string _Definition;

    private AfsClientAllowList(Entry[] entries, IAfsHostNameResolver resolver, string definition) {
      _Entries = entries;
      _Resolver = resolver;
      _Definition = definition;
    }

    /// <summary>
    /// True, if no entries are configured (= every client is allowed).
    /// </summary>
    public bool IsUnrestricted {
      get {
        return (_Entries.Length == 0);
      }
    }

    /// <summary>
    /// The definition string, which this allowlist was parsed from.
    /// </summary>
    public string Definition {
      get {
        return _Definition;
      }
    }

    /// <summary>
    /// Parses an allowlist using the system DNS for host name entries.
    /// Throws a FormatException for invalid entries (so that a misconfiguration fails at startup).
    /// </summary>
    public static AfsClientAllowList Parse(string definition) {

      return Parse(definition, new AfsDnsHostNameResolver());
    }

    /// <summary>
    /// Parses an allowlist. Throws a FormatException for invalid entries.
    /// </summary>
    public static AfsClientAllowList Parse(string definition, IAfsHostNameResolver resolver) {

      if (resolver == null) {
        throw new ArgumentNullException(nameof(resolver));
      }

      if (definition == null) {
        definition = string.Empty;
      }

      List<Entry> entries = new List<Entry>();
      string[] rawEntries = definition.Split(new char[] { ';', ',', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries);

      foreach (string rawEntry in rawEntries) {

        string entryText = rawEntry.Trim();
        if (entryText.Length == 0) {
          continue;
        }

        entries.Add(ParseEntry(entryText));

      }

      return new AfsClientAllowList(entries.ToArray(), resolver, definition);
    }

    private static Entry ParseEntry(string entryText) {

      int slashIndex = entryText.IndexOf('/');
      if (slashIndex > 0) {
        return ParseCidr(entryText, slashIndex);
      }

      int dashIndex = entryText.IndexOf('-');
      IPAddress single;

      if (IPAddress.TryParse(entryText, out single)) {
        byte[] bytes = Normalize(single).GetAddressBytes();
        return new Entry(EntryKind.Range, bytes, bytes, null);
      }

      if (dashIndex > 0) {

        IPAddress lower;
        IPAddress upper;
        string lowerText = entryText.Substring(0, dashIndex).Trim();
        string upperText = entryText.Substring(dashIndex + 1).Trim();

        if (IPAddress.TryParse(lowerText, out lower) && IPAddress.TryParse(upperText, out upper)) {

          byte[] lowerBytes = Normalize(lower).GetAddressBytes();
          byte[] upperBytes = Normalize(upper).GetAddressBytes();

          if (lowerBytes.Length != upperBytes.Length) {
            throw new FormatException("The address range '" + entryText + "' mixes IPv4 and IPv6.");
          }
          if (Compare(lowerBytes, upperBytes) > 0) {
            throw new FormatException("The address range '" + entryText + "' has a lower bound greater than the upper bound.");
          }

          return new Entry(EntryKind.Range, lowerBytes, upperBytes, null);
        }

      }

      if (IsValidHostName(entryText)) {
        return new Entry(EntryKind.HostName, null, null, entryText);
      }

      throw new FormatException("The allowlist entry '" + entryText + "' is invalid.");
    }

    private static Entry ParseCidr(string entryText, int slashIndex) {

      string addressText = entryText.Substring(0, slashIndex).Trim();
      string prefixText = entryText.Substring(slashIndex + 1).Trim();

      IPAddress address;
      int prefixLength;

      if (!IPAddress.TryParse(addressText, out address) || !int.TryParse(prefixText, out prefixLength)) {
        throw new FormatException("The CIDR entry '" + entryText + "' is invalid.");
      }

      byte[] bytes = Normalize(address).GetAddressBytes();
      int maxPrefix = bytes.Length * 8;

      if (prefixLength < 0 || prefixLength > maxPrefix) {
        throw new FormatException("The prefix length of the CIDR entry '" + entryText + "' is out of range.");
      }

      byte[] lower = new byte[bytes.Length];
      byte[] upper = new byte[bytes.Length];

      for (int i = 0; i < bytes.Length; i++) {

        int bitsInThisByte = Math.Max(0, Math.Min(8, prefixLength - (i * 8)));
        byte mask = (byte)(0xFF << (8 - bitsInThisByte));
        if (bitsInThisByte == 0) {
          mask = 0;
        }

        lower[i] = (byte)(bytes[i] & mask);
        upper[i] = (byte)(bytes[i] | (byte)~mask);

      }

      return new Entry(EntryKind.Range, lower, upper, null);
    }

    private static bool IsValidHostName(string text) {

      if (text.Length > 253) {
        return false;
      }

      string[] labels = text.TrimEnd('.').Split('.');

      foreach (string label in labels) {

        if (label.Length == 0 || label.Length > 63) {
          return false;
        }
        if (label.StartsWith("-") || label.EndsWith("-")) {
          return false;
        }

        foreach (char c in label) {
          if (!(char.IsLetterOrDigit(c) && c < 128) && c != '-') {
            return false;
          }
        }

      }

      return true;
    }

    /// <summary>
    /// Converts IPv4-mapped IPv6 addresses ('::ffff:1.2.3.4') into IPv4 addresses.
    /// </summary>
    private static IPAddress Normalize(IPAddress address) {

      if (address.AddressFamily == AddressFamily.InterNetworkV6 && address.IsIPv4MappedToIPv6) {
        return address.MapToIPv4();
      }

      return address;
    }

    private static int Compare(byte[] left, byte[] right) {

      for (int i = 0; i < left.Length; i++) {

        if (left[i] != right[i]) {
          return left[i].CompareTo(right[i]);
        }

      }

      return 0;
    }

    private static bool IsInRange(byte[] address, byte[] lower, byte[] upper) {

      if (address.Length != lower.Length) {
        return false;
      }

      return (Compare(address, lower) >= 0 && Compare(address, upper) <= 0);
    }

    /// <summary>
    /// Returns true, if the given client address is allowed (null addresses are rejected, unless the list is unrestricted).
    /// </summary>
    public bool IsAllowed(IPAddress clientAddress) {

      if (_Entries.Length == 0) {
        return true;
      }

      if (clientAddress == null) {
        return false;
      }

      byte[] clientBytes = Normalize(clientAddress).GetAddressBytes();

      foreach (Entry entry in _Entries) {

        if (entry.Kind == EntryKind.Range) {

          if (IsInRange(clientBytes, entry.Lower, entry.Upper)) {
            return true;
          }

        }
        else {

          IPAddress[] resolved = _Resolver.Resolve(entry.HostName);
          if (resolved == null) {
            continue;
          }

          foreach (IPAddress resolvedAddress in resolved) {

            byte[] resolvedBytes = Normalize(resolvedAddress).GetAddressBytes();
            if (resolvedBytes.Length == clientBytes.Length && Compare(resolvedBytes, clientBytes) == 0) {
              return true;
            }

          }

        }

      }

      return false;
    }

  }

}
