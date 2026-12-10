using Microsoft.VisualStudio.TestTools.UnitTesting;
using Security.AccessTokenHandling;
using System.Collections.Generic;
using System.IO.Abstraction.Explorer.Security;
using System.IO.Abstraction.Explorer.Ssh;

namespace System.IO.Abstraction.Explorer {

  [TestClass]
  public class AfsSshSecurityTests {

    private class FakeIntrospector : IAccessTokenIntrospector {

      private Dictionary<string, object> _Claims;

      public FakeIntrospector(Dictionary<string, object> claims) {
        _Claims = claims;
      }

      public void IntrospectAccessToken(string rawToken, out bool isActive, out Dictionary<string, object> claims) {
        isActive = (rawToken == "valid");
        claims = _Claims;
      }

    }

    [TestMethod]
    public void ScpCommand_AcceptsOnlyStrictScpServerCommands() {

      AfsScpCommand sink = AfsScpCommand.TryParse("scp -r -p -t -- '/Data/My Folder'");
      Assert.IsNotNull(sink);
      Assert.IsTrue(sink.IsSink);
      Assert.IsTrue(sink.IsRecursive);
      Assert.IsTrue(sink.PreserveTimes);
      Assert.AreEqual("/Data/My Folder", sink.Path);

      AfsScpCommand source = AfsScpCommand.TryParse("scp -f \"/Data/a b.txt\"");
      Assert.IsNotNull(source);
      Assert.IsFalse(source.IsSink);
      Assert.AreEqual("/Data/a b.txt", source.Path);

      Assert.IsNull(AfsScpCommand.TryParse("scp -t /x; rm -rf /"));
      Assert.IsNull(AfsScpCommand.TryParse("scp -t /x | cat"));
      Assert.IsNull(AfsScpCommand.TryParse("scp -t $(whoami)"));
      Assert.IsNull(AfsScpCommand.TryParse("scp -t `id`"));
      Assert.IsNull(AfsScpCommand.TryParse("scp -t -f /x"));
      Assert.IsNull(AfsScpCommand.TryParse("scp -S evil -t /x"));
      Assert.IsNull(AfsScpCommand.TryParse("scp /x"));
      Assert.IsNull(AfsScpCommand.TryParse("bash -c ls"));
      Assert.IsNull(AfsScpCommand.TryParse("scp -t /a /b"));

    }

    [TestMethod]
    public void Authenticator_ValidatesPasswordsAndKeys() {

      AfsSshUserDefinition user = new AfsSshUserDefinition();
      user.UserName = "backup";
      user.PasswordHash = AfsPasswordHash.CreateSha256("pw");
      user.AuthorizedKeys = new string[] { "ecdsa-sha2-nistp256 AQIDBA== backup@host" };
      user.ReadOnly = true;

      AfsSshServiceSettings settings = new AfsSshServiceSettings();
      settings.Users = new AfsSshUserDefinition[] { user };

      AfsSshAuthenticator authenticator = new AfsSshAuthenticator(settings, null);

      AfsSshLoginResult login = authenticator.AuthenticatePassword("BACKUP", "pw");
      Assert.IsNotNull(login);
      Assert.AreEqual("backup", login.ProfileId);
      Assert.IsTrue(login.IsReadOnly);

      Assert.IsNull(authenticator.AuthenticatePassword("backup", "wrong"));
      Assert.IsNull(authenticator.AuthenticatePassword("unknown", "pw"));
      Assert.IsNull(authenticator.AuthenticatePassword("bearer", "valid"));

      Assert.IsNotNull(authenticator.AuthenticatePublicKey("backup", new byte[] { 1, 2, 3, 4 }));
      Assert.IsNull(authenticator.AuthenticatePublicKey("backup", new byte[] { 1, 2, 3, 5 }));

    }

    [TestMethod]
    public void Authenticator_ValidatesBearerTokens() {

      Dictionary<string, object> claims = new Dictionary<string, object>();
      claims["sub"] = "alice";
      claims["scope"] = "API:Other API:AfsSftpAccess";
      claims["exp"] = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();

      AfsSshServiceSettings settings = new AfsSshServiceSettings();
      settings.AllowBearerLogin = true;

      AfsSshAuthenticator authenticator = new AfsSshAuthenticator(settings, new FakeIntrospector(claims));

      AfsSshLoginResult login = authenticator.AuthenticatePassword("bearer", "valid");
      Assert.IsNotNull(login);
      Assert.AreEqual("alice", login.ProfileId);
      Assert.IsTrue(login.ExpiresUtc < DateTime.MaxValue);

      Assert.IsNull(authenticator.AuthenticatePassword("bearer", "invalid"));

      claims["scope"] = "API:Other";
      Assert.IsNull(authenticator.AuthenticatePassword("bearer", "valid"));

      claims["scope"] = "API:AfsSftpAccess";
      claims["exp"] = DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeSeconds();
      Assert.IsNull(authenticator.AuthenticatePassword("bearer", "valid"));

    }

    [TestMethod]
    public void ConnectionGuard_LimitsSessionsAndBansIps() {

      DateTime now = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);

      AfsSshServiceSettings settings = new AfsSshServiceSettings();
      settings.MaxSessions = 3;
      settings.MaxSessionsPerIp = 2;
      settings.BanAfterFailures = 3;
      settings.BanMinutes = 10;

      AfsSshConnectionGuard guard = new AfsSshConnectionGuard(settings, () => now);
      string reason;

      Assert.IsTrue(guard.TryAcquireConnection("1.1.1.1", out reason));
      Assert.IsTrue(guard.TryAcquireConnection("1.1.1.1", out reason));
      Assert.IsFalse(guard.TryAcquireConnection("1.1.1.1", out reason));
      Assert.IsTrue(guard.TryAcquireConnection("2.2.2.2", out reason));
      Assert.IsFalse(guard.TryAcquireConnection("3.3.3.3", out reason));

      guard.ReleaseConnection("1.1.1.1");
      Assert.IsTrue(guard.TryAcquireConnection("3.3.3.3", out reason));

      TimeSpan first = guard.RegisterFailure("9.9.9.9");
      TimeSpan second = guard.RegisterFailure("9.9.9.9");
      Assert.IsTrue(second > first);
      Assert.IsFalse(guard.IsBanned("9.9.9.9"));

      guard.RegisterFailure("9.9.9.9");
      Assert.IsTrue(guard.IsBanned("9.9.9.9"));

      now = now.AddMinutes(11);
      Assert.IsFalse(guard.IsBanned("9.9.9.9"));

    }

  }

}
