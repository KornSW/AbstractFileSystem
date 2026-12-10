using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.IO.Abstraction.Explorer.Security;
using System.Net;

namespace System.IO.Abstraction.Explorer {

  [TestClass]
  public class AfsSecurityTests {

    private class FakeResolver : IAfsHostNameResolver {

      private Dictionary<string, IPAddress[]> _Entries = new Dictionary<string, IPAddress[]>(StringComparer.OrdinalIgnoreCase);

      public void Set(string hostName, params string[] addresses) {

        List<IPAddress> parsed = new List<IPAddress>();
        foreach (string address in addresses) {
          parsed.Add(IPAddress.Parse(address));
        }
        _Entries[hostName] = parsed.ToArray();

      }

      public IPAddress[] Resolve(string hostName) {

        IPAddress[] addresses;
        if (_Entries.TryGetValue(hostName, out addresses)) {
          return addresses;
        }

        return new IPAddress[0];
      }

    }

    [TestMethod]
    public void AllowList_Empty_AllowsEverything() {

      AfsClientAllowList list = AfsClientAllowList.Parse("", new FakeResolver());

      Assert.IsTrue(list.IsUnrestricted);
      Assert.IsTrue(list.IsAllowed(IPAddress.Parse("8.8.8.8")));
    }

    [TestMethod]
    public void AllowList_SingleCidrAndRange_AreMatched() {

      AfsClientAllowList list = AfsClientAllowList.Parse("10.0.0.0/8;192.168.1.10-192.168.1.50;203.0.113.7;2001:db8::/32", new FakeResolver());

      Assert.IsTrue(list.IsAllowed(IPAddress.Parse("10.1.2.3")));
      Assert.IsTrue(list.IsAllowed(IPAddress.Parse("192.168.1.10")));
      Assert.IsTrue(list.IsAllowed(IPAddress.Parse("192.168.1.50")));
      Assert.IsTrue(list.IsAllowed(IPAddress.Parse("203.0.113.7")));
      Assert.IsTrue(list.IsAllowed(IPAddress.Parse("2001:db8:1::5")));

      Assert.IsFalse(list.IsAllowed(IPAddress.Parse("11.0.0.1")));
      Assert.IsFalse(list.IsAllowed(IPAddress.Parse("192.168.1.51")));
      Assert.IsFalse(list.IsAllowed(IPAddress.Parse("203.0.113.8")));
      Assert.IsFalse(list.IsAllowed(IPAddress.Parse("2001:db9::1")));
      Assert.IsFalse(list.IsAllowed(null));
    }

    [TestMethod]
    public void AllowList_Ipv4MappedIpv6_IsNormalized() {

      AfsClientAllowList list = AfsClientAllowList.Parse("127.0.0.1", new FakeResolver());

      Assert.IsTrue(list.IsAllowed(IPAddress.Parse("::ffff:127.0.0.1")));
    }

    [TestMethod]
    public void AllowList_HostName_IsResolved() {

      FakeResolver resolver = new FakeResolver();
      resolver.Set("office.example-dyndns.org", "198.51.100.20");

      AfsClientAllowList list = AfsClientAllowList.Parse("office.example-dyndns.org", resolver);

      Assert.IsTrue(list.IsAllowed(IPAddress.Parse("198.51.100.20")));
      Assert.IsFalse(list.IsAllowed(IPAddress.Parse("198.51.100.21")));

      resolver.Set("office.example-dyndns.org", "198.51.100.21");
      Assert.IsTrue(list.IsAllowed(IPAddress.Parse("198.51.100.21")));
    }

    [TestMethod]
    public void AllowList_InvalidEntries_FailAtParsing() {

      string[] invalidDefinitions = new string[] {
        "10.0.0.0/33",
        "10.0.0.5-10.0.0.1",
        "10.0.0.1-::1",
        "bad host!",
        "1.2.3.4/x"
      };

      foreach (string definition in invalidDefinitions) {

        bool failed = false;
        try {
          AfsClientAllowList.Parse(definition, new FakeResolver());
        }
        catch (FormatException) {
          failed = true;
        }

        Assert.IsTrue(failed, "expected a FormatException for '" + definition + "'");

      }

    }

    [TestMethod]
    public void PasswordHash_Sha256_KnownValue() {

      // SHA256("password")
      string configured = "SHA256$5e884898da28047151d0e56f8dc6292773603d0d6aabbdd62a11ef721d1542d8";

      Assert.AreEqual(configured, AfsPasswordHash.CreateSha256("password"));
      Assert.IsTrue(AfsPasswordHash.Verify("password", configured));
      Assert.IsTrue(AfsPasswordHash.Verify("password", configured.ToUpperInvariant().Replace("SHA256$", "sha256$")));
      Assert.IsFalse(AfsPasswordHash.Verify("Password", configured));
    }

    [TestMethod]
    public void PasswordHash_Pbkdf2_RoundTrip() {

      string configured = AfsPasswordHash.CreatePbkdf2("secret", 1000);

      Assert.IsTrue(configured.StartsWith(AfsPasswordHash.Pbkdf2Prefix));
      Assert.IsTrue(AfsPasswordHash.Verify("secret", configured));
      Assert.IsFalse(AfsPasswordHash.Verify("secret2", configured));
    }

    [TestMethod]
    public void PasswordHash_InvalidFormats_AreRejected() {

      Assert.IsFalse(AfsPasswordHash.Verify("x", null));
      Assert.IsFalse(AfsPasswordHash.Verify("x", ""));
      Assert.IsFalse(AfsPasswordHash.Verify("x", "MD5$abc"));
      Assert.IsFalse(AfsPasswordHash.Verify("x", "SHA256$zz"));
      Assert.IsFalse(AfsPasswordHash.Verify("x", "PBKDF2-SHA256$1$###$###"));
      Assert.IsFalse(AfsPasswordHash.VerifyDummy("x"));
    }

  }

}
